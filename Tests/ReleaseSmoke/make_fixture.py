# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Optional regeneration from the Vizard checkout and a built sibling Basilisk."""
import base64
import json
from pathlib import Path
import sys

folder = Path(__file__).resolve().parent
sys.path.insert(0, str(folder.parent / "Acceptance"))
import live
import recordings


def encode(message):
    return base64.b64encode(message.SerializeToString()).decode("ascii")


def add_frame(scene, msg, frame):
    msg.currentTime.frameNumber = frame
    msg.currentTime.simTimeElapsed = frame * 1_000_000_000  # [ns]
    scene["live"].append(encode(msg))
    playback = type(msg)()
    playback.CopyFrom(msg)
    del playback.cameras[1:]
    playback.cameras[0].renderRate = 1_000_000_000  # [ns]
    playback.liveSettings.playbackPaused = True
    scene["playback"].append(encode(playback))
    msg.ClearField("settings")


def planet_frames(message_type):
    # Synthetic inertial poses, with physical radii [km] and mu [km^3/s^2].
    source = message_type()
    source.epoch.year, source.epoch.month, source.epoch.day = 2026, 1, 1
    for name, radius, mu in (("earth", 6378.14, 398600.44), ("mars", 3396.19, 42828.31),
                             ("venus", 6051.8, 324858.6), ("sun", 695508, 132712440018)):
        source.celestialBodies.add(bodyName=name, radiusEq=radius, mu=mu,
                                   rotation=[1, 0, 0, 0, 1, 0, 0, 0, 1])
    planets = {}
    for name in ("earth", "mars", "venus"):
        msg = live.planet_scene(source, name)
        frames = {"live": [], "playback": []}
        for frame in range(1, 4):
            add_frame(frames, msg, frame)
        planets[name] = frames
    return planets


def generate():
    message_type = recordings.schema(folder.parents[2] / "basilisk")
    msg = live.scene(message_type, -5)  # [m]
    camera = msg.cameras.add()
    camera.CopyFrom(msg.cameras[0])
    camera.cameraID = 2
    camera.resolution[:] = [320, 192]
    camera.renderMode = 1
    camera.depthMapClippingPlanes[:] = [0.1, 100]  # [m]
    scene = {"live": [], "playback": []}
    for frame, offset in enumerate((-5, 0, 5), start=1):  # [m]
        msg.spacecraft[1].position[1] = offset
        add_frame(scene, msg, frame)
    scene["planets"] = planet_frames(message_type)
    (folder / "scene.json").write_text(json.dumps(scene, indent=2) + "\n", encoding="utf-8", newline="\n")


if __name__ == "__main__":
    generate()
