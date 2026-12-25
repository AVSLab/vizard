# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Compare scheduled and diagnostic captures with the approved 1024-pixel references."""

from pathlib import Path
import shutil
import tempfile
import time

import numpy as np
from PIL import Image

from player import diagnostics, launch, read_log
from recordings import schedule_earth
from report import Review


POST = "postProcessingTest1"
DEPTH = "twoInstCams_DepthRenderRateOn2nd10ns"
GOLD_BSKSAT_DEPTH = Path(__file__).resolve().parent / "references" / "BSKSat-gold-depth-12007.png"
CAPTURES = {
    POST: [(1, 854), (1, 1333)],
    DEPTH: [(1, 12007), (2, 12007)],
}


def pixels(path):
    with Image.open(path) as image:
        if image.format != "PNG" or image.size != (1024, 1024):
            raise ValueError(f"Unexpected format or dimensions in {path.name}")
        return np.asarray(image.convert("RGB"), dtype=float)


def difference(reference, actual, depth=False):
    if depth:
        # Compare decoded depth. Small changes can carry across RGB channels.
        weights = np.array([1 / 255, 1 / 255**2, 1 / 255**3])
        reference, actual = reference @ weights, actual @ weights
    return float(np.abs(reference - actual).mean())


def compare(suite, case, camera, message, image):
    depth = case == DEPTH and camera == 2
    if depth and message == 12007:
        # The shared suite records the pre-2.5 BSKSat silhouette at this exposure.
        reference = GOLD_BSKSAT_DEPTH
    else:
        name = f"InstrumentCamera{camera}{'Depth' if depth else ''}"
        reference = suite / f"TestImages_{case}" / f"{name}_1024x1024_{message * 100_000_000}.png"
    expected, observed = pixels(reference), pixels(image)
    error = difference(expected, observed, depth)
    # Provisional review limits on the reference Mac. Never replace the baseline automatically.
    limit = 0.001 if depth else 2.0
    units = "normalized depth" if depth else "RGB (0–255)"
    detail = f"Mean absolute {units} difference {error:.6g}, review limit {limit}"
    # Very dark images can lose every foreground object and still have a low mean error.
    blank = observed.max() == observed.min() and expected.max() != expected.min()
    if error > limit or blank or (not depth and error > expected.mean()):
        raise Review(detail + ". Inspect the captured image.")
    return detail


def scheduled_capture(app, suite, folder, message_type):
    """Exercise the released player on the ordinary file playback path."""
    with tempfile.TemporaryDirectory() as temp:
        recording = Path(temp) / "scheduled.bin"
        schedule_earth(suite / f"{POST}.bin", recording, message_type)
        with launch(app, folder, recording) as (child, log, home):
            suffix = "InstrumentCamera1_1024x1024_85400000000.png"
            deadline = time.monotonic() + 90
            while child.poll() is None and time.monotonic() < deadline:
                text = read_log(log)
                if suffix in text:
                    break
                time.sleep(0.2)
            else:
                raise RuntimeError(f"Missing scheduled image, player status {child.poll()}")
            shots = list(home.rglob(suffix))
            if len(shots) != 1 or text.count(suffix) != 1:
                raise ValueError("Expected one scheduled capture in isolated home")
            image = folder / suffix
            shutil.copyfile(shots[0], image)
            warnings = diagnostics(text)
            detail = compare(suite, POST, 1, 854, image)
            if warnings:
                raise Review(detail + ". " + " / ".join(warnings))
            return detail
