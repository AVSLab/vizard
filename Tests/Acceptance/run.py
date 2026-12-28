# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Run macOS Vizard pre-release checks. See README.md for external test data."""

import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
from pathlib import Path
import plistlib
import subprocess
import sys
import tempfile

import build
import images
import live
import negative
import opnav
import player
import recordings
from report import Report
import scenes


def arguments():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--suite", required=True, type=Path, help="Unpacked PreReleaseTestSuite directory")
    parser.add_argument("--output", required=True, type=Path, help="New results directory outside the inputs")
    parser.add_argument("--app", type=Path, default=build.REPO.parent / "vizardBuilds/Vizard.app")
    parser.add_argument("--basilisk", type=Path, default=build.REPO.parent / "basilisk")
    parser.add_argument("--scenes", action="store_true", help="Build and run the diagnostic cases")
    parser.add_argument("--unity", type=Path, default=build.default_editor(), help="Unity Editor executable")
    parser.add_argument("--opnav", action="store_true", help="Exercise loopback DirectComm and nine OpNav scenarios")
    parser.add_argument("--negative", action="store_true",
                        help="Run only the seven expected diagnostics against the original recordings")
    args = parser.parse_args()
    if args.negative and (args.scenes or args.opnav):
        parser.error("--negative runs separately from --scenes and --opnav")
    for name, path in vars(args).items():
        if isinstance(path, Path):
            setattr(args, name, path.expanduser().resolve())
    if sys.platform != "darwin":
        parser.error("The player checks currently require macOS")
    if not args.suite.is_dir():
        parser.error("Supply the actual directory behind any Finder alias")
    if not (args.app / "Contents/MacOS/Vizard").is_file():
        parser.error("Supply a macOS Vizard.app with --app")
    inputs = (build.REPO, args.app, args.basilisk, args.suite, player.USER_DATA)
    if args.output.exists() or any(args.output.is_relative_to(p) for p in inputs):
        parser.error("Supply a new results directory outside the application, checkouts, profile and suite")
    return args


def revision(path):
    return subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=path, text=True).strip()


def main():
    args = arguments()
    info = plistlib.loads((args.app / "Contents/Info.plist").read_bytes())
    version = info["CFBundleShortVersionString"]
    assembly = args.app / "Contents/Resources/Data/Managed/Assembly-CSharp.dll"
    metadata = {
        "candidate": f"Vizard {version} at {args.app}",
        "assembly_sha256": hashlib.sha256(assembly.read_bytes()).hexdigest(),
        "source": revision(build.REPO),
        "basilisk": revision(args.basilisk),
        "suite": str(args.suite),
        "opnav": args.opnav,
        "scenes": args.scenes,
    }
    message_type = recordings.schema(args.basilisk)
    args.output.mkdir(parents=True)
    report = Report(args.output)
    if args.negative:
        metadata["negative"] = True
        negative.run(args, report, message_type)
    elif args.scenes:
        metadata["editor"] = str(args.unity)
        # Overlap diagnostic compilation with scans and ordinary startup checks.
        with tempfile.TemporaryDirectory(prefix="vizard-diagnostic-", dir="/private/tmp") as work:
            with ThreadPoolExecutor(max_workers=1) as executor:
                future = executor.submit(
                    build.build, Path(work), args.unity, args.output / "unity.log", version
                )
                app = check_release(args, report, message_type, future)
            if app:
                scenes.run(report, app, args.suite, args.basilisk)
    else:
        check_release(args, report, message_type)
    return report.finish(metadata)


def check_release(args, report, message_type, diagnostic_build=None):
    paths = recordings.inventory(args.suite)
    for name in paths:
        report.check("Recording", name, recordings.scan, args.suite / name, message_type)

    report.check("Profile", "fresh", player.startup, args.app, args.output / "fresh", None, "fresh")
    if (player.USER_DATA / player.SETTINGS).is_file():
        report.check("Profile", "existing", player.startup, args.app, args.output / "existing", None, "existing")

    def playback(name):
        folder = args.output / "playback" / name
        report.check("Playback", name, player.startup, args.app, folder, args.suite / name)

    # Compiling shaders can starve the player's asynchronous HD material loads.
    # Finish the build before measuring any scheduled or live camera exposures.
    scheduled = []
    for name in paths:
        if Path(name).stem in player.SCHEDULES:
            scheduled.append(name)
        else:
            playback(name)
    app = None
    if diagnostic_build is not None:
        app = report.check("Unity", "Diagnostic build", diagnostic_build.result)
    for name in scheduled:
        playback(name)
    report.check("Scheduled", "Earth at 85.4 s", images.scheduled_capture, args.app,
                 args.suite, args.output / "scheduled", message_type)
    if args.opnav:
        report.check("Live", "DirectComm occupied port", live.occupied_port, args.app,
                     args.output / "occupied-port")
        report.check("Live", "DirectComm recovery", live.reconnect, args.app,
                     args.output / "reconnect", message_type)
        for mode in ("-noDisplay", "-directComm"):
            folder = args.output / mode[1:]
            report.check("Live", f"Instrument switching {mode}", live.instruments,
                         args.app, folder / "instruments", message_type, mode)
            for name in ("earth", "mars", "venus"):
                report.check("Live", f"First {name} image {mode}", live.atmosphere,
                             args.app, folder / name, args.suite, message_type, name, mode)
        report.check("Live", "Basilisk OpNav", opnav.run, args.app, args.basilisk, args.output / "live")
    return app


if __name__ == "__main__":
    sys.exit(main())
