# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Create a separate positive pre-release suite from the reviewed historical recordings."""

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import tempfile

from google.protobuf.internal.encoder import _VarintBytes

import build
import recordings


FIXTURES = json.loads(Path(__file__).with_name("fixtures.json").read_text())
WHEELS = "quadrupleMOIMST.bin"
SOLAR = "scenarioDeployingSolarArrays_UnityViz.bin"
MODELS = {
    "ItokawaHayabusaHIFI.obj": "./models/Itokawa/ItokawaHayabusa.obj",
    "triangularPanel.obj": "./models/triangularPanel.obj",
}
COMPANIONS = ("testRelPath", "TestImages_postProcessingTest1", "TestImages_twoInstCams_DepthRenderRateOn2nd10ns")

# Test geometry from Basilisk's scenarioMomentumDumping.py. The original axes cannot be recovered.
C = 2 ** -0.5
AXES = ((C, 0, C), (0, C, C), (-C, 0, C), (0, -C, C))


def verify(path, expected):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    if digest.hexdigest() != expected:
        raise ValueError(f"SHA-256 mismatch for {path}. Check the input version against fixtures.json.")


def check_tail(error, info):
    """Accept only the reviewed frame boundary and payload lengths."""
    if (error.count, error.available, error.declared) != (
        info["messages"], info.get("final_payload_bytes"), info.get("declared_bytes")
    ):
        raise ValueError(f"Unexpected truncation: {error}") from error


def update_frame(name, frame):
    if name == WHEELS:
        for wheel, axis in zip(frame.spacecraft[0].reactionWheels, AXES, strict=True):
            wheel.position[:] = (0, 0, 0)  # [m] synthetic placeholders
            wheel.spinAxisVector[:] = axis
    else:
        for model in frame.settings.customModels:
            filename = Path(model.modelPath).name
            if filename in MODELS:
                model.modelPath = MODELS[filename]


def prepare_recording(source, destination, message_type, info):
    verify(source, info["original_sha256"])
    count = 0
    with destination.open("xb") as stream:
        try:
            for frame in recordings.frames(source, message_type):
                update_frame(source.name, frame)
                payload = frame.SerializeToString()
                stream.write(_VarintBytes(len(payload)))
                stream.write(payload)
                count += 1
        except recordings.TruncatedFrame as error:
            check_tail(error, info)
        else:
            if "final_payload_bytes" in info:
                raise ValueError(f"Missing expected truncation in {source}")
    if count != info["messages"]:
        raise ValueError(f"Unexpected message count in {source}: {count}")
    verify(destination, info["prepared_sha256"])


def prepare(suite, output, basilisk):
    """Stage the complete suite beside its destination and publish only after verification."""
    if output.is_symlink():
        raise ValueError("Use a new output directory without a symbolic link at the destination.")
    suite, output, basilisk = suite.resolve(), output.resolve(), basilisk.resolve()
    if not suite.is_dir():
        raise ValueError("Supply the unpacked suite directory behind any Finder alias.")
    if output.exists() or any(output.is_relative_to(p) for p in (suite, basilisk, build.REPO)):
        raise ValueError("Use a new output directory outside the original suite and both checkouts.")

    message_type = recordings.schema(basilisk)
    names = sorted(set(recordings.inventory(suite)).union(FIXTURES["recordings"]))
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as work:
        staged = Path(work) / "suite"
        staged.mkdir()
        for folder in COMPANIONS:
            shutil.copytree(suite / folder, staged / folder, ignore=shutil.ignore_patterns("*.bin"))
        for name, expected in FIXTURES["models"].items():
            relative = Path(name).relative_to("models")
            if ".." in relative.parts:
                raise ValueError(f"Invalid model path: {name}")
            destination = staged / name
            destination.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(basilisk / "examples/dataForExamples" / relative, destination)
            verify(destination, expected)

        for name in names:
            if Path(name).is_absolute() or ".." in Path(name).parts:
                raise ValueError(f"Invalid recording path: {name}")
            destination = staged / name
            destination.parent.mkdir(parents=True, exist_ok=True)
            if name in FIXTURES["recordings"]:
                prepare_recording(suite / name, destination, message_type, FIXTURES["recordings"][name])
                print("Verified", name, flush=True)
            else:
                shutil.copyfile(suite / name, destination)

        (staged / "PREPARED.txt").write_text(
            "Vizard acceptance fixtures. The four wheel mounts in quadrupleMOIMST.bin are synthetic.\n"
            "Two partial final messages were omitted. Itokawa and panel references use local models.\n"
        )
        staged.rename(output)
    print(f"Prepared {len(names)} recordings in {output}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--suite", required=True, type=Path, help="Original PreReleaseTestSuite directory")
    parser.add_argument("--output", required=True, type=Path, help="New directory for the positive suite")
    parser.add_argument("--basilisk", type=Path, default=build.REPO.parent / "basilisk")
    args = parser.parse_args()
    prepare(args.suite.expanduser(), args.output.expanduser(), args.basilisk.expanduser())
