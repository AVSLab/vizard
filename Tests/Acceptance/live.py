# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Exercise the macOS player through the live protobuf interface over loopback."""

from contextlib import contextmanager
from io import BytesIO
import socket
import time

import numpy as np
from PIL import Image

import player
import recordings


@contextmanager
def session(app, folder, mode, profile="assets", diagnostic=False):
    import zmq

    with socket.socket() as port:
        port.bind(("127.0.0.1", 0))
        address = f"tcp://127.0.0.1:{port.getsockname()[1]}"
    with zmq.Context() as context, context.socket(zmq.REQ) as peer:
        peer.linger = 0
        peer.sndtimeo = peer.rcvtimeo = 20_000  # ms
        peer.connect(address)
        with player.launch(app, folder, mode=profile, diagnostic=diagnostic, extra=(mode, address)) as (child, log, _):
            def request(command, *parts):
                peer.send_multipart([command, *parts])
                return peer.recv_multipart()

            if request(b"PING") != [b"PONG"]:
                raise RuntimeError("Missing PONG")
            yield (request, child) if diagnostic else request
            if not diagnostic and child.poll() is not None:
                raise RuntimeError(f"Unexpected player exit {child.returncode}")
        warnings = player.diagnostics(player.read_log(log))
        if warnings:
            raise ValueError(f"Unexpected diagnostics: {warnings[:3]}")


def scene(message_type, y):
    """An instrument looks down -X at a distinct illuminated target 24 m away."""
    msg = message_type()
    settings = msg.settings
    settings.mainCameraTarget = "Chaser"
    settings.forceStartAtSpacecraftLocalView = 1
    settings.orbitLinesOn = settings.trueTrajectoryLinesOn = -1
    settings.ambient = 1
    for name, xyz, side, rgb in (("Chaser", [0, 0, 0], .5, [255, 0, 0]),
                                 ("Target", [-24, y, 0], 4, [255, 195, 60])):  # m
        msg.spacecraft.add(spacecraftName=name, position=xyz, velocity=[0] * 3, rotation=[0] * 3)
        settings.customModels.add(modelPath="CUBE", simBodiesToModify=[name], scale=[side] * 3,
                                  rotation=[0] * 3, offset=[0] * 3, shader=-1, color=rgb + [255])
    msg.cameras.add(cameraID=1, parentName="Chaser", fieldOfView=50, resolution=[256, 256],
                    cameraPos_B=[-.4, 0, 0], cameraDir_B=[0] * 3, skybox="black")
    return msg


def update(request, msg, frame, rejection=None):
    msg.currentTime.frameNumber = frame
    msg.currentTime.simTimeElapsed = frame * 1_000_000_000  # ns
    reply = request(b"SIM_UPDATE", b"", b"", msg.SerializeToString())
    if rejection is None:
        if reply != [b"OK"]:
            raise ValueError(f"Frame {frame} rejected: {reply}")
    elif len(reply) != 2 or reply[0] != b"SCENE_MISMATCH" or rejection not in reply[1]:
        raise ValueError(f"Expected rejection for {rejection!r}, got {reply}")


def capture(request, folder, label, camera=1, size=(256, 256)):
    reply = request(f"REQUEST_IMAGE_{camera}".encode())
    if len(reply) != 2 or int.from_bytes(reply[0], "big") != len(reply[1]):
        raise ValueError(f"Invalid image reply for {label}: {reply[0][:40]!r}")
    (folder / (label + ".png")).write_bytes(reply[1])
    with Image.open(BytesIO(reply[1])) as image:
        if image.format != "PNG" or image.size != size:
            raise ValueError(f"Wrong format or size for {label}: {image.format} {image.size}")
        return np.array(image.convert("RGB"))


def target_column(rgb):
    rows, columns = np.where(rgb.max(axis=2) > 30)
    if len(rows) < 100:
        raise ValueError("No visible target")
    return float(columns.mean())


def occupied_port(app, folder):
    """A failed bind must return to the startup screen and allow a clean shutdown."""
    expected = "Creation of ResponseSocket failed. Returning to Basilisk Startup Screen."
    with socket.socket() as owner:
        owner.bind(("127.0.0.1", 0))
        owner.listen()
        address = f"tcp://127.0.0.1:{owner.getsockname()[1]}"
        with player.launch(app, folder, extra=("-directComm", address)) as (child, log, _):
            deadline = time.monotonic() + 30  # [s]
            while expected not in player.read_log(log):
                if child.poll() is not None or time.monotonic() >= deadline:
                    raise RuntimeError(f"Missing occupied-port diagnostic. See {log}")
                time.sleep(0.1)  # [s]
            if child.poll() is not None:
                raise RuntimeError("Player exited after a failed bind")

    # player.launch requests shutdown and kills the player if it hangs in NetMQ cleanup.
    if child.returncode != 0:
        raise RuntimeError(f"Player failed to shut down after a failed bind (exit {child.returncode})")
    warnings = player.diagnostics(player.read_log(log))
    if warnings != [expected]:
        raise ValueError(f"Unexpected diagnostics: {warnings[:3]}")
    return "Rejected occupied port and exited cleanly"


def reconnect(app, folder, message_type):
    with session(app, folder, "-directComm") as request:
        time.sleep(12)  # [s] Send the first SIM_UPDATE after the GUI's ten-second deadline.
        first = scene(message_type, -5)
        update(request, first, 1)
        first.ClearField("settings")
        update(request, first, 2)
        before = target_column(capture(request, folder, "before"))
        changed = scene(message_type, 5)
        del changed.spacecraft[1]
        update(request, changed, 1, b"Expected 2 spacecraft, received 1")
        if request(b"REQUEST_INPUT") != [b"ERROR"] or request(b"REQUEST_IMAGE_1")[0] != b"IMAGE_ERROR":
            raise ValueError("Rejected peer received input or image data")
        update(request, first, 3, b"compatible scene setup")
        update(request, scene(message_type, 5), 1)
        after = target_column(capture(request, folder, "recovered"))
        if request(b"REQUEST_INPUT")[0] != b"VIZARD_INPUT":
            raise ValueError("Compatible restart did not restore input")
        if not (before < 100 and after > 156):
            raise ValueError(f"Target in wrong position: {before:.1f} -> {after:.1f}")
        return f"Rejected incompatible scene and recovered, target columns {before:.1f} -> {after:.1f}"


def instruments(app, folder, message_type, mode):
    with session(app, folder, mode) as request:
        msg = scene(message_type, -5)
        camera = msg.cameras.add()
        camera.CopyFrom(msg.cameras[0])
        camera.cameraID = 2
        camera.resolution[:] = [320, 192]
        camera.renderMode = 1
        camera.depthMapClippingPlanes[:] = [.1, 100]  # m
        update(request, msg, 1)
        msg.ClearField("settings")
        msg.spacecraft[1].position[1] = 0
        update(request, msg, 2)
        color = capture(request, folder, "first")
        depth = capture(request, folder, "depth", camera=2, size=(320, 192))
        msg.spacecraft[1].position[1] = 5
        update(request, msg, 3)
        restored = capture(request, folder, "color")
        distance = depth[96, 160] @ np.array([1 / 255, 1 / 255**2, 1 / 255**3]) * 100  # m
        # The near face is 24 m minus the 2 m half-width and the 0.4 m camera offset.
        if abs(distance - 21.6) > .1:
            raise ValueError(f"Expected target at 21.6 m, measured {distance:.3f} m")
        first, last = target_column(color), target_column(restored)
        if abs(first - 127.5) > 2 or abs(last - 188) > 4:
            raise ValueError(f"Wrong camera pose or stale frame: {first:.1f} -> {last:.1f}")
        return f"Target columns {first:.1f} -> {last:.1f}, depth {distance:.3f} m"


def planet_scene(source, name):
    msg = scene(type(source), 0)
    del msg.spacecraft[1]
    del msg.settings.customModels[1]
    msg.settings.ambient = -1
    msg.epoch.CopyFrom(source.epoch)
    for key in (name, "sun"):
        body = msg.celestialBodies.add()
        body.CopyFrom(next(b for b in source.celestialBodies if b.bodyName == key))
        body.position[:] = [0, 0, 0] if key == name else [1e11, 5e10, 2e10]  # m
        body.velocity[:] = [0] * 3
    radius = msg.celestialBodies[0].radiusEq * 1000  # m
    msg.spacecraft[0].position[:] = [4 * radius, 0, 0]
    msg.spacecraft[0].velocity[:] = [0, 3000, 0]  # m/s
    return msg


def atmosphere(app, folder, suite, message_type, name, mode):
    source = next(recordings.frames(suite / "solarSystem_locationsX400.bin", message_type))
    msg = planet_scene(source, name)
    results = []
    for profile in ("assets", "fresh"):
        output = folder / profile
        with session(app, output, mode, profile) as request:
            update(request, msg, 1)
            update(request, msg, 2)
            first = capture(request, output, "first")
            results.append(first)
            if profile == "assets":
                time.sleep(1)  # s, only after the immediate exposure
                update(request, msg, 3)
                results.append(capture(request, output, "later"))
    return compare_atmosphere(*results)


def compare_atmosphere(first, settled, fallback):
    # At four radii with a 50 degree vertical field of view, the limb is at
    # 71 pixels. Compare that annulus separately from the disk and the sky.
    y, x = np.indices((256, 256))
    radius = np.hypot(x - 127.5, y - 127.5)
    limb = (radius > 62) & (radius < 74)
    for image in (first, settled, fallback):
        disk = image[radius < 50]
        if disk.mean() - image[radius > 85].mean() < 20:
            raise ValueError("Missing centered planet against dark sky")
        # The rear atmosphere can erase the surface while leaving a bright rim.
        if disk.std(axis=0).max() < 2 or np.median(disk, axis=0).min() >= 250:
            raise ValueError("Missing planet surface detail")
    reference = settled[limb].astype(float)
    drift = np.abs(first[limb] - reference).mean()
    contrast = np.abs(fallback[limb] - reference).mean()
    # The smallest measured HD versus standard difference was 20 levels (Mars).
    if drift > 2 or contrast < 8:
        raise ValueError(f"Early or missing HD material: drift {drift:.2f}, contrast {contrast:.2f}")
    return f"First-to-settled limb difference {drift:.2f}, HD-to-standard {contrast:.2f}"
