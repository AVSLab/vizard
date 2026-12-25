# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Drive and verify the Unity probe against the original suite and Basilisk examples."""

from itertools import islice
import re
import sys
import tempfile
import time
from pathlib import Path

import live
import recordings
from images import CAPTURES, compare
from player import FATAL, launch, read_log

# Minimum number of checks in each case. Missing dispatch or an empty loop must fail.
# The large-file case exercises a second recording through the reload control.
SUITE = {
    "playbackPausedRealTime2xb": 6,
    "multiSCwEffThRw_TxGsGst2": 12,
    "groundTracksWithBodySetColorChange": 53,
    "forceLocMarkersHiding": 15,
    "fullLocFadingAndHiding": 15,
    "quadMapTest": 32,
    "cubesatRelOrbit": 24,
    "scWithoutNames": 2,
    "earthCamTgtHaloOrbit": 2,
    "relativePathTest4": 2,
    "asteroidArrival_originInAsteroid": 7,
    "postProcessingTest1": 7,
    "twoInstCams_DepthRenderRateOn2nd10ns": 5,
    "quadrupleMOIMST": 13,
}
# IDs are independent of filenames. The Basilisk asteroid arrival is Bennu.
PREPARED = {
    "planetOBJCustomColor": ("planetOBJCustomColor", 5),
    "planetOBJReq0WeirdScale4": ("planetOBJReq0WeirdScale4", 4),
    "ryuguArrival": ("scenarioAsteroidArrival_UnityViz", 4),
    "scenarioDeployingSolarArrays_UnityViz": ("scenarioDeployingSolarArrays_UnityViz", 10),
    "wheelDisplays": ("quadrupleMOIMST", 5),
}
EXAMPLES = {
    "scenarioSimpleDocking_UnityViz": ("mujoco/_VizFiles", 27),
    "scenarioAsteroidLanding_UnityViz": ("mujoco/_VizFiles", 10),
    "scenarioAsteroidArrival_UnityViz": ("_VizFiles", 19),
    "scenarioBasicOrbit_UnityViz": ("_VizFiles", 2),
}


def verify_schedule(text):
    """Count actual writes per visit, including files overwritten on a later visit."""
    pending, visits = [], []
    for line in text.splitlines():
        if line.startswith("Took screenshot to:"):
            match = re.search(r"InstrumentCamera(\d+)_1024x1024_(\d+)\.png$", line)
            if not match:
                raise ValueError(f"Unexpected capture {line}")
            pending.append(tuple(map(int, match.groups())))
        if line.startswith("ACCEPT VISIT "):
            n = int(line.split()[-1])
            visits.append(n)
            timestamp = n * 100_000_000  # ns
            expected = [(1, timestamp)]
            if n in (5, 10):
                expected.append((2, timestamp))
            if sorted(pending) != expected:
                raise ValueError(f"Visit {n} expected {expected}, got {pending}")
            pending.clear()
    if visits != [*range(1, 11), 5] or pending:
        raise ValueError(f"Incomplete schedule or extra captures: {visits}, {pending}")


def verify(case, text, status, minimum):
    failures = [line for line in text.splitlines() if line.startswith("ACCEPT FAIL") or FATAL.search(line)]
    if failures:
        raise RuntimeError(" / ".join(failures[:3]))
    passed = len(re.findall(r"^ACCEPT PASS ", text, re.M))
    completed = re.findall(r"^ACCEPT COMPLETE (.*)$", text, re.M)
    if status != 0 or completed != [case + " 0"] or passed < minimum:
        raise RuntimeError(f"Exit {status}, completion {completed}, {passed} of {minimum} checks")
    if case == "scenarioBasicOrbit_UnityViz" and "All pixel color depth checks passed." not in text:
        raise RuntimeError("No passing depth pixel test result")
    if case == "cameraSchedule":
        verify_schedule(text)
    return f"{passed} assertions"


def run_scene(app, recording, folder, minimum):
    with launch(app, folder, recording, diagnostic=True) as (child, log, _):
        deadline = time.monotonic() + (240 if recording.stem == "quadrupleMOIMST" else 75)
        while child.poll() is None:
            if time.monotonic() >= deadline:
                raise TimeoutError(f"Scene timed out. See {log}")
            if FATAL.search(read_log(log)):
                break
            time.sleep(0.3)
        return verify(folder.name, read_log(log), child.poll(), minimum)


def broadcast(app, suite, basilisk, folder):
    """Wait for both subscriptions, then send each requested packet exactly once."""
    import zmq

    message = recordings.schema(basilisk)
    sync_type = sys.modules[message.__module__].VizBroadcastSyncSettings

    def dialog(items, text):
        items.add(eventHandlerID="event-43", displayString=text, userOptions=[text + " option"])

    def frame(number, setup=False, event=None):
        msg = live.scene(message, 0)
        msg.ClearField("cameras")
        if not setup:
            msg.ClearField("settings")
        msg.currentTime.frameNumber = number
        msg.currentTime.simTimeElapsed = number * 100_000_000  # ns
        if event:
            dialog(msg.vizEventDialogs, event)
        pub.send_multipart([b"SIM_UPDATE", msg.SerializeToString()])

    with zmq.Context() as context, context.socket(zmq.XPUB) as pub:
        pub.linger = 0
        pub.setsockopt(zmq.XPUB_VERBOSE, 1)
        port = pub.bind_to_random_port("tcp://127.0.0.1")
        args = ("-acceptPublisher", f"tcp://127.0.0.1:{port}")
        with launch(app, folder, diagnostic=True, extra=args) as (child, log, _):
            topics = set()
            deadline = time.monotonic() + 45  # s
            while topics != {b"SIM_UPDATE", b"SYNC_SETTINGS"}:
                if child.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError(f"Expected both subscriptions, received {topics}")
                if pub.poll(100):
                    packet = pub.recv()
                    if packet[:1] != b"\x01" or packet[1:] in topics:
                        raise RuntimeError(f"Unexpected subscription {packet!r}")
                    topics.add(packet[1:])
            frame(41)
            frame(42, setup=True)
            for stage in ("event", "Trainer", "Revised", "close", "Old", "restart"):
                deadline = time.monotonic() + 40  # s
                while True:
                    text = read_log(log)
                    if child.poll() is not None or FATAL.search(text) or time.monotonic() > deadline:
                        raise RuntimeError(f"Viewer stopped before {stage}. See {log}")
                    if pub.poll(10):
                        raise RuntimeError(f"Unexpected subscription change {pub.recv()!r}")
                    if f"ACCEPT REQUEST {stage}" in text.splitlines():
                        break
                if stage == "event":
                    frame(43, event="Event 43")
                elif stage == "restart":
                    frame(1, setup=True, event="Restart")
                else:
                    sync = sync_type(forceTrainerSettings=True)
                    if stage != "close":
                        dialog(sync.currentEventDialogs, stage)
                    pub.send_multipart([b"SYNC_SETTINGS", sync.SerializeToString()])
            status = child.wait(timeout=25)
    return verify(folder.name, read_log(log), status, 24)


def station_links(app, suite, basilisk, folder):
    message = recordings.schema(basilisk)
    source = next(recordings.frames(suite / "fullLocFadingAndHiding.bin", message))

    def samples():
        altitudes = (400000, 600000, 500000, 500000, 400000, 400000, 400000, 400000, 400000)  # m
        for n, altitude in enumerate(altitudes, 1):
            msg = live.scene(message, 0)
            msg.ClearField("cameras")
            msg.currentTime.frameNumber = n
            msg.currentTime.simTimeElapsed = n * 1_000_000_000  # ns
            earth = msg.celestialBodies.add()
            earth.CopyFrom(source.celestialBodies[0])
            radius = earth.radiusEq * 1000  # m
            station = msg.locations.add(stationName="Relay", parentBodyName="earth", label="Relay",
                                        r_GP_P=[radius, 0, 0], gHat_P=[1, 0, 0], fieldOfView=90,  # deg
                                        range=500000, isHidden=n == 6)  # m
            station.color.extend([255, 0, 0, 255] if n < 4 else [0, 255, 0, 255])
            receiver, other = msg.spacecraft
            receiver.position[:] = [radius + altitude, 0, 0]
            receiver.rotation[1] = 1 if n == 4 else 0  # half-turn about Y
            # At 5 the 4 m cube blocks Chaser. At 9 it clears the same link by 3 m.
            lateral = {5: 0, 8: 0, 9: 5}.get(n, 800000)  # m
            other.position[:] = [radius + (399950 if n == 8 else 200000), lateral, 0]  # m
            for craft in msg.spacecraft:
                craft.velocity[1] = 7600  # m/s
            if n == 1:
                msg.settings.showLocationCommLines = msg.settings.showLocationLabels = 1
                msg.settings.useSimpleLocationMarkers = -1
            else:
                msg.ClearField("settings")
            yield msg

    with tempfile.TemporaryDirectory() as temp:
        recording = Path(temp) / "links.bin"
        recordings.write_frames(recording, samples())
        return run_scene(app, recording, folder, 120)


def sparse_tracks(app, suite, basilisk, folder):
    def samples():
        source = suite / "groundTracksWithBodySetColorChange.bin"
        for n, msg in enumerate(islice(recordings.frames(source, recordings.schema(basilisk)), 710), 1):
            if n not in (1, 301, 701):
                for craft in msg.spacecraft:
                    craft.ClearField("groundTrackLineColor")
            yield msg

    with tempfile.TemporaryDirectory() as temp:
        recording = Path(temp) / "tracks.bin"
        recordings.write_frames(recording, samples())
        return run_scene(app, recording, folder, 53)


def buffered_history(app, suite, basilisk, folder):
    with tempfile.TemporaryDirectory() as temp:
        recording = Path(temp) / "history.bin"
        recordings.write_frames(recording, recordings.history_samples(suite, recordings.schema(basilisk)))
        return run_scene(app, recording, folder, 69)


def live_history(app, suite, basilisk, folder):
    samples = recordings.history_samples(suite, recordings.schema(basilisk))
    with live.session(app, folder, "-directComm", diagnostic=True) as (request, child):
        for msg in samples:
            live.update(request, msg, msg.currentTime.frameNumber)
        status = child.wait(timeout=60)
    return verify(folder.name, read_log(folder / "player.log"), status, 21)


def small_orbit(app, suite, basilisk, folder):
    with tempfile.TemporaryDirectory() as temp:
        recording = Path(temp) / "smallOrbit.bin"
        recordings.small_orbit(basilisk / "examples/_VizFiles/scenarioBasicOrbit_UnityViz.bin",
                               recording, recordings.schema(basilisk))
        return run_scene(app, recording, folder, 7)


def camera_schedule(app, suite, basilisk, folder):
    with tempfile.TemporaryDirectory() as temp:
        recording = Path(temp) / "cameraSchedule.bin"
        recordings.schedule_pair(suite / "renderRateOnTwoCams1000_and_5000ns.bin",
                                 recording, recordings.schema(basilisk))
        return run_scene(app, recording, folder, 12)


GENERATED = {
    "stationLinks": station_links,
    "broadcast": broadcast,
    "sparseTracks": sparse_tracks,
    "bufferedHistory": buffered_history,
    "liveHistory": live_history,
    "smallOrbit": small_orbit,
    "cameraSchedule": camera_schedule,
}


def run(report, app, suite, basilisk):
    for name, check in GENERATED.items():
        report.check("Scene", name, check, app, suite, basilisk, report.output / "scenes" / name)
    cases = {name: (suite, name, count) for name, count in SUITE.items()}
    if (suite / "PREPARED.txt").is_file():
        for name, (recording, count) in PREPARED.items():
            cases[name] = (suite, recording, count)
    for name, (subdir, count) in EXAMPLES.items():
        cases[name] = (basilisk / "examples" / subdir, name, count)
    for name, (root, recording, count) in cases.items():
        folder = report.output / "scenes" / name
        report.check("Scene", name, run_scene, app, root / f"{recording}.bin", folder, count)
        for camera, message in CAPTURES.get(name, []):
            capture = folder / f"InstrumentCamera{camera}-{message}.png"
            report.check("Image", capture.name, compare, suite, name, camera, message, capture)
