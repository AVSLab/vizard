# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Validate length-delimited VizMessage recordings without loading the whole file."""

import mmap
from itertools import islice
from pathlib import Path
import sys

from google.protobuf.internal.decoder import _DecodeVarint32
from google.protobuf.internal.encoder import _VarintBytes

from check_schema import check_schema
from report import Review


class TruncatedFrame(Review):
    """A complete length prefix followed by only part of the final payload."""

    def __init__(self, count, available, declared):
        super().__init__(f"After {count} messages, final payload has {available} of {declared} bytes")
        self.count = count
        self.available = available
        self.declared = declared


def schema(basilisk):
    check_schema(basilisk)
    folder = basilisk / "src/utilities/vizProtobuffer"
    if not (folder / "vizMessage_pb2.py").is_file():
        raise FileNotFoundError(f"Build Basilisk with vizInterface enabled. Missing schema in {folder}")
    sys.path.insert(0, str(folder))
    from vizMessage_pb2 import VizMessage
    return VizMessage


def inventory(suite):
    """Include new recordings and report missing manifest entries explicitly."""
    expected = Path(__file__).with_name("recordings.txt").read_text().splitlines()
    found = {p.relative_to(suite).as_posix() for p in suite.rglob("*.bin") if p.is_file()}
    return sorted(found.union(expected))


def frames(path, message_type):
    size = path.stat().st_size
    if not size:
        raise ValueError("Empty recording")
    with path.open("rb") as stream, mmap.mmap(stream.fileno(), 0, access=mmap.ACCESS_READ) as data:
        pos = count = 0
        while pos < size:
            length, start = _DecodeVarint32(data, pos)
            end = start + length
            if end > size:
                raise TruncatedFrame(count, size - start, length)
            message = message_type.FromString(data[start:end])
            if not message.HasField("currentTime"):
                raise ValueError(f"Message {count + 1} has no timestamp")
            yield message
            pos = end
            count += 1


def scan(path, message_type):
    count = 0
    for message in frames(path, message_type):
        count += 1
    return f"{count} messages, last time {message.currentTime.simTimeElapsed / 1e9:g} s"


def schedule_earth(source, destination, message_type):
    """Enable the 85.4 s exposure in a temporary copy, preserving the recorded states."""
    with destination.open("xb") as stream:
        for index, message in enumerate(frames(source, message_type)):
            if not index or (message.cameras and message.cameras[0].updateCameraParameters):
                message.cameras[0].renderRate = 85_400_000_000  # ns
            payload = message.SerializeToString()
            stream.write(_VarintBytes(len(payload)))
            stream.write(payload)


def schedule_pair(source, destination, message_type):
    """Write ten paused samples with camera periods of 100 and 500 ms."""
    rates = {1: 100_000_000, 2: 500_000_000}  # ns
    samples = list(islice(frames(source, message_type), 10))
    if len(samples) != 10:
        raise ValueError("Need ten samples for the schedule check")
    with destination.open("xb") as stream:
        for index, sample in enumerate(samples, 1):
            cameras = sample.cameras
            if (sample.currentTime.simTimeElapsed != index * 100_000_000
                    or sorted(c.cameraID for c in cameras) != [1, 2]):
                raise ValueError(f"Unexpected schedule input at sample {index}")
            sample.liveSettings.playbackPaused = True
            for camera in cameras:
                camera.renderRate = rates[camera.cameraID]
            payload = sample.SerializeToString()
            stream.write(_VarintBytes(len(payload)))
            stream.write(payload)


def small_orbit(source, destination, message_type):
    """Use a circular orbit with an analytic projection and the standard 6U model."""
    msg = next(frames(source, message_type))
    radius = 7_000_000  # m
    earth = next(b for b in msg.celestialBodies if b.bodyName == "earth")
    craft = msg.spacecraft[0]
    craft.modelDictionaryKey = "6USat"
    craft.position[:] = [radius, 0, 0]
    craft.velocity[:] = [0, (earth.mu * 1e9 / radius)**.5, 0]  # m/s
    msg.settings.forceStartAtSpacecraftLocalView = 1
    msg.settings.orbitLinesOn = 1
    msg.settings.trueTrajectoryLinesOn = -1
    msg.settings.osculatingOrbitLineRange[:] = [-180, 180]  # degrees
    msg.liveSettings.playbackPaused = True
    payload = msg.SerializeToString()
    destination.write_bytes(_VarintBytes(len(payload)) + payload)


def history_samples(suite, message_type):
    """Two short runs with sparsely updated devices and overlays."""
    station = next(frames(suite / "fullLocFadingAndHiding.bin", message_type)).locations[0]
    for i, msg in enumerate(islice(frames(suite / "quadMapTest.bin", message_type), 160)):
        run = int(i >= 100)
        frame = i + 1 - 100 * run
        msg.currentTime.frameNumber = frame
        msg.currentTime.simTimeElapsed = frame * 1e9  # ns
        del msg.spacecraft[1:]
        if i == 0:
            msg.settings.Clear()
            msg.settings.mainCameraTarget = msg.spacecraft[0].spacecraftName
            msg.settings.atmospheresOff = 1
            setup = msg.settings
            epoch = msg.epoch
            quad = next(q for q in msg.quadMaps if q.ID == 99)
        msg.ClearField("quadMaps")
        craft = msg.spacecraft[0]
        rw = craft.reactionWheels.add(wheelSpeed=frame)
        if frame == 1:
            msg.settings.CopyFrom(setup)
            msg.settings.messageBufferSize = 1024  # bytes, rounded up by the player
            msg.settings.trueTrajectoryLinesOn = 1
            msg.epoch.CopyFrom(epoch)
            msg.epoch.year = 2020 + run
            rw.spinAxisVector[:] = [1, 0, 0]
            rw.position[:] = [0, 0, 0]  # m
            rw.maxSpeed = 500  # rad/s
            rw.maxTorque = 1  # N m
        if i in (0, 21, 100):
            msg.cameras.add(cameraID=1, parentName=craft.spacecraftName,
                            fieldOfView={0: 50, 21: 37, 100: 60}[i], resolution=[256, 256],
                            cameraPos_B=[0, 0, 1], cameraDir_B=[0, 0, 0],
                            updateCameraParameters=i == 21)
        if i == 21:
            msg.quadMaps.add().CopyFrom(quad)
            msg.quadMaps[0].label = "Retained map"
            msg.locations.add().CopyFrom(station)
            msg.locations[0].label = "Retained station"
            msg.vizEventDialogs.add(eventHandlerID="history", displayString="Retained dialog",
                                    userOptions=["Continue"], useSimElapsedTimeForDuration=True,
                                    durationOfDisplay=50e9)  # ns
        if i == 23:
            craft.trueTrajectoryLineColor[:] = [245, 35, 15, 255]
        yield msg


def write_frames(destination, samples):
    with destination.open("xb") as stream:
        for sample in samples:
            payload = sample.SerializeToString()
            stream.write(_VarintBytes(len(payload)))
            stream.write(payload)
