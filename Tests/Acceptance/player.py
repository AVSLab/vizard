# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Run one macOS player at a time. Only terminate the process this harness started."""

from contextlib import contextmanager
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import time

from build import UNSUPPORTED_MATERIAL
from report import Review


USER_DATA = Path.home() / "Library/Application Support/Vizard/Vizard"
SETTINGS = "VizardPersistentSettings.bin"
WINDOWS_MODEL_CASES = {"BackwardSlashTest", "backwardSlashTest2", "backwardSlashTest3"}
PAIRED_CAMERAS = "renderRateOnTwoCams1000_and_5000ns"
FIRST_PAIR = {(1, 100_000_000), (2, 100_000_000)}  # (camera ID, timestamp [ns])
SCHEDULES = {
    PAIRED_CAMERAS: {1: 1000, 2: 5000},
    "twoInstCams_DepthRenderRateOn2nd10ns": {2: 10},
}
FATAL = re.compile(UNSUPPORTED_MATERIAL + r"|\b\w*Exception:|Native Crash Reporting|Missing Script|Shader error|"
                   r"DllNotFound|EntryPointNotFound|unsupported shader|^\[Error\]", re.I)
WARNING = re.compile(r"Skipping (?:reaction wheel|light|thruster|coarse sun sensor|transceiver)|"
                     r"Parsing failed|Unable to load|Could not load|Timed out loading the HD atmosphere|Failed to |failed\.|"
                     r"not found|does not exist|cannot find|invalid path", re.I)


def profile(home, mode="assets"):
    """Use a private home for preferences, downloaded catalogs and generated images."""
    target = home / "Library/Application Support/com.Vizard.Vizard"
    models = target / "Resources/CustomModels"
    models.mkdir(parents=True)
    for name in ("VizardData/Screenshots", "Documents/VizardData/Screenshots", "tmp"):
        (home / name).mkdir(parents=True)
    if mode != "fresh":
        for src in (USER_DATA / "Resources/CustomModels").glob("*"):
            if src.is_file() and src.suffix.lower() in {".bundle", ".json", ".hash"}:
                # APFS clones avoid copying hundreds of MB per launch.
                if subprocess.run(["cp", "-c", src, models], capture_output=True).returncode:
                    shutil.copy2(src, models)
    if mode == "existing":
        shutil.copy2(USER_DATA / SETTINGS, target)
    return dict(os.environ, HOME=str(home), CFFIXED_USER_HOME=str(home),
                XDG_CACHE_HOME=str(home / "cache"), TMPDIR=str(home / "tmp") + "/")


@contextmanager
def launch(app, folder, recording=None, mode="assets", diagnostic=False, extra=()):
    folder.mkdir(parents=True)
    log = folder / "player.log"
    command = [app / "Contents/MacOS/Vizard", "-batchmode", "-logFile", log,
               "-screen-width", "1280", "-screen-height", "800", *extra]
    if recording:
        if not recording.is_file():
            raise FileNotFoundError(recording)
        command.extend(["-loadFile", recording])
    with tempfile.TemporaryDirectory(prefix="vizard-player-") as tmp:
        home = Path(tmp)
        env = profile(home, mode)
        if diagnostic:
            env["VIZARD_TEST_RESULTS"] = str(folder)
            env["VIZARD_TEST_CASE"] = folder.name
        with (folder / "stdout.log").open("wb") as output:
            child = subprocess.Popen(command, cwd=folder, env=env, stdout=output,
                                     stderr=subprocess.STDOUT)
            try:
                yield child, log, home
            finally:
                if child.poll() is None:
                    child.terminate()
                    try:
                        child.wait(timeout=6)
                    except subprocess.TimeoutExpired:
                        child.kill()
                        child.wait()


def read_log(log):
    return log.read_text(errors="replace") if log.exists() else ""


def diagnostics(text):
    lines = text.splitlines()
    # Vizard logs a caught parse failure with a trailing "exception:".
    fatal = [line for line in lines if FATAL.search(line) and not line.startswith("Parsing failed")]
    if fatal:
        raise RuntimeError(" / ".join(fatal[:3]))
    return list(dict.fromkeys(line.strip() for line in lines if WARNING.search(line)))


def check_windows_model(text):
    """Require preloading and successful import with the original recording key."""
    key = r"..\..\testRelPath\teddybear.obj"
    queued = f"Loading custom model from: {key} with OBJ runtime importer."
    loaded = f"{key} asset loaded successfully."
    # Consume complete lines in order so a path with the same suffix cannot pass.
    lines = iter(text.splitlines())
    if queued not in lines or loaded not in lines:
        raise RuntimeError(f"Missing model registration or completed import for {key}")


def scheduled_writes(text):
    return [(int(cam), int(t)) for cam, t in re.findall(
        r"Took screenshot to: .*?InstrumentCamera(\d+)_1024x1024_(\d+)\.png", text)]


def check_schedule(name, text):
    rates = SCHEDULES[name]
    shots = scheduled_writes(text)
    if {camera for camera, _ in shots} != set(rates):
        raise ValueError(f"Missing or unexpected cameras. Expected {list(rates)}, got {shots[:5]}")
    if len(set(shots)) != len(shots) or any(t % rates[cam] for cam, t in shots):
        raise ValueError("Duplicate or off-schedule camera write")
    if name == PAIRED_CAMERAS:
        if not FIRST_PAIR.issubset(shots):
            raise ValueError("Expected both color and depth at the first 100 ms sample")
        before_color = text.partition("InstrumentCamera1_1024x1024_100000000.png")[0]
        if "Mesh_earthMaterial_HD(Clone)" not in before_color.splitlines():
            raise ValueError("First color exposure preceded Earth's HD material")
    return len(shots)


def startup(app, folder, recording=None, mode="assets"):
    markers = ["Initializing Metal device caps:", "My platform is: OSXPlayer"]
    if recording:
        markers.append(f"Playing back message file: {recording}")
    with launch(app, folder, recording, mode) as (child, log, _):
        start = time.monotonic()
        ready = None
        while child.poll() is None:
            elapsed = time.monotonic() - start
            if ready is None:
                text = read_log(log)
                if all(marker in text for marker in markers) and (
                    not recording or markers[-1] in text.splitlines()
                ):
                    ready = elapsed
                elif elapsed > 90:
                    raise TimeoutError("No startup acknowledgement")
            elif elapsed - ready >= 3:
                # Depth may finish immediately while color waits up to 15 seconds for HD.
                if (not recording or recording.stem != PAIRED_CAMERAS or elapsed - ready >= 18
                        or FIRST_PAIR.issubset(scheduled_writes(read_log(log)))):
                    break
            time.sleep(0.2)
        else:
            raise RuntimeError(f"Player exited early with status {child.returncode}")
        text = read_log(log)
        warnings = diagnostics(text)
        detail = f"Acknowledged in {ready:.2f} s"
        if recording and recording.stem in WINDOWS_MODEL_CASES:
            check_windows_model(text)
            detail += ", teddy bear OBJ loaded"
        if recording and recording.stem in SCHEDULES:
            detail += f", {check_schedule(recording.stem, text)} scheduled writes"
        if warnings:
            raise Review(detail + ". " + " / ".join(warnings))
        return detail + f", {text.count('Material_HD(Clone)')} HD material load entries"
