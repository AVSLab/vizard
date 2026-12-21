# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Drive and verify the Unity probe against the original suite and three Basilisk examples."""

import re
import time

from images import CAPTURES, compare
from player import FATAL, launch, read_log

# Minimum number of checks in each case. Missing dispatch or an empty loop must fail.
# The large-file case exercises a second recording through the reload control.
SUITE = {
    "playbackPausedRealTime2xb": 6,
    "multiSCwEffThRw_TxGsGst2": 12,
    "groundTracksWithBodySetColorChange": 32,
    "forceLocMarkersHiding": 15,
    "fullLocFadingAndHiding": 15,
    "quadMapTest": 32,
    "cubesatRelOrbit": 3,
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
    "scenarioDeployingSolarArrays_UnityViz": ("scenarioDeployingSolarArrays_UnityViz", 5),
    "wheelDisplays": ("quadrupleMOIMST", 5),
}
EXAMPLES = {
    "scenarioAsteroidLanding_UnityViz": ("mujoco/_VizFiles", 10),
    "scenarioAsteroidArrival_UnityViz": ("_VizFiles", 7),
    "scenarioBasicOrbit_UnityViz": ("_VizFiles", 2),
}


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


def run(report, app, suite, basilisk):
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
