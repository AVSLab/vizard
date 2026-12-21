# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Check the seven known findings on the five unchanged historical inputs."""

from pathlib import Path

import player
import prepare
import recordings
from report import Review


def check_truncation(source, message_type, info):
    prepare.verify(source, info["original_sha256"])
    try:
        recordings.scan(source, message_type)
    except recordings.TruncatedFrame as error:
        prepare.check_tail(error, info)
        return str(error)
    raise ValueError("Scanner accepted a known incomplete recording")


def expected_warnings(source, message_type, info):
    if source.name == prepare.WHEELS:
        return {f"Skipping reaction wheel {i} on inertial because its mount geometry is invalid."
                for i in range(4)}

    expected = set()
    if "final_payload_bytes" in info:
        expected.add(f"Parsing failed on message {info['messages']} in file with exception:")
        if source.name != prepare.SOLAR:
            return expected

    # Both OBJ cases must exercise the missing file. The historical solar panel
    # path can still resolve on the recording author's Mac.
    first = next(recordings.frames(source, message_type))
    paths = {model.modelPath for model in first.settings.customModels if model.modelPath.endswith(".obj")}
    if len(paths) != 1:
        raise ValueError(f"Expected a single distinct OBJ path in {source.name}")
    path = paths.pop()
    if source.name != prepare.SOLAR or not Path(path).is_file():
        expected.update((f"Could not import model at: {path}, file not found.",
                         f"{path} asset load failed."))
    return expected


def check_warnings(text, expected, truncated=False):
    observed = set(player.diagnostics(text))
    if observed != expected:
        raise ValueError(f"Missing {sorted(expected - observed)}, unexpected {sorted(observed - expected)}")
    if truncated:
        lines = iter(text.splitlines())
        if not any(line.startswith("Parsing failed on message ") for line in lines) or \
                "Moving to next message." not in lines:
            raise ValueError("Missing parse recovery diagnostic")
    return " / ".join(sorted(observed))


def check_playback(app, folder, source, message_type, info):
    prepare.verify(source, info["original_sha256"])
    expected = expected_warnings(source, message_type, info)
    try:
        player.startup(app, folder, source)
    except Review:
        # Match whole diagnostics. Startup timeouts, crashes and fatal errors
        # propagate as failures just as they do for the positive recordings.
        return check_warnings(player.read_log(folder / "player.log"), expected, "final_payload_bytes" in info)
    raise ValueError(f"Player did not report {sorted(expected)}")


def run(args, report, message_type):
    for name, info in prepare.FIXTURES["recordings"].items():
        source = args.suite / name
        if "final_payload_bytes" in info:
            report.check("Expected truncation", name, check_truncation, source, message_type, info)
        report.check("Expected playback warnings", name, check_playback, args.app,
                     args.output / "playback" / name, source, message_type, info)
