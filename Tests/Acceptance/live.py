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


@contextmanager
def session(app, folder, mode):
    import zmq

    with socket.socket() as port:
        port.bind(("127.0.0.1", 0))
        address = f"tcp://127.0.0.1:{port.getsockname()[1]}"
    with zmq.Context() as context, context.socket(zmq.REQ) as peer:
        peer.linger = 0
        peer.sndtimeo = peer.rcvtimeo = 20_000  # ms
        peer.connect(address)
        with player.launch(app, folder, extra=(mode, address)) as (child, log, _):
            def request(command, *parts):
                peer.send_multipart([command, *parts])
                return peer.recv_multipart()

            if request(b"PING") != [b"PONG"]:
                raise RuntimeError("Missing PONG")
            yield request
            if child.poll() is not None:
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


def reconnect(app, folder, message_type):
    with session(app, folder, "-directComm") as request:
        time.sleep(3)  # s, longer than the old half-second startup timeout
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
