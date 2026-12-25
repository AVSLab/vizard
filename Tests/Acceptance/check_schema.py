# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Verify that Vizard ships a copy of Basilisk's vizMessage.proto."""

import argparse
from difflib import unified_diff
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]


def check_schema(basilisk):
    """Compare the two source files, normalizing platform-specific line endings."""
    source = basilisk / "src/utilities/vizProtobuffer/vizMessage.proto"
    mirror = REPO / "VizardUnityProject/Assets/Protobufs/vizMessage.proto"
    expected = source.read_text(encoding="utf-8")
    actual = mirror.read_text(encoding="utf-8")
    if expected != actual:
        diff = unified_diff(expected.splitlines(keepends=True), actual.splitlines(keepends=True),
                            fromfile=str(source), tofile=str(mirror), n=2)
        raise ValueError(
            "The Vizard schema differs from Basilisk. Update the Basilisk source first, "
            "copy it to Vizard and regenerate the bindings.\n" + "".join(diff)
        )


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--basilisk", type=Path, default=REPO.parent / "basilisk")
    args = parser.parse_args()
    try:
        check_schema(args.basilisk.expanduser().resolve())
    except (OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")
    print("Vizard and Basilisk vizMessage.proto files match.")
