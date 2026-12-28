# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Check live test failure paths without opening a socket."""

from pathlib import Path
from types import SimpleNamespace
import unittest
from unittest.mock import Mock

import numpy as np

import live


class LiveTests(unittest.TestCase):
    def test_rejection_requires_the_expected_reason(self):
        msg = SimpleNamespace(currentTime=SimpleNamespace(), SerializeToString=lambda: b"test")
        send = Mock(return_value=[b"SCENE_MISMATCH", b"Expected 2 spacecraft, received 1."])
        live.update(send, msg, 1, b"Expected 2 spacecraft")
        send.assert_called_once_with(b"SIM_UPDATE", b"", b"", b"test")
        for response in ([b"OK"], [b"SCENE_MISMATCH"], [b"SCENE_MISMATCH", b"Invalid camera"]):
            send.return_value = response
            with self.assertRaises(ValueError):
                live.update(send, msg, 1, b"Expected 2 spacecraft")

    def test_error_or_truncated_response_cannot_pass_as_an_image(self):
        for reply in ([b"IMAGE_ERROR", b"failed"], [b"\x00\x05", b"abc"], [b"ERROR"]):
            with self.assertRaises(ValueError):
                live.capture(Mock(return_value=reply), Path("."), "invalid")

    def test_missing_delayed_and_blank_atmospheres_fail(self):
        y, x = np.indices((256, 256))
        disk = np.hypot(x - 127.5, y - 127.5) < 71
        hd = np.zeros((256, 256, 3), dtype=np.uint8)
        hd[disk] = np.where(x[disk, None] < 128, 130, 150)
        fallback = hd // 2
        live.compare_atmosphere(hd, hd, fallback)
        for first, later, standard in ((fallback, hd, fallback), (hd, hd, hd),
                                       (hd, hd, np.zeros_like(hd))):
            with self.assertRaises(ValueError):
                live.compare_atmosphere(first, later, standard)

    def test_white_planet_cannot_pass_as_stable_hd(self):
        y, x = np.indices((256, 256))
        radius = np.hypot(x - 127.5, y - 127.5)
        standard = np.zeros((256, 256, 3), dtype=np.uint8)
        standard[radius < 71] = np.where(x[radius < 71, None] < 128, 65, 80)
        white = standard.copy()
        # Retain a contrasting limb so the old limb-only comparison passes.
        white[radius < 71] = 255
        with self.assertRaisesRegex(ValueError, "surface detail"):
            live.compare_atmosphere(white, white, standard)
        # A foreground target adds variation even when the surface is gone.
        white[120:136, 120:136] = 0
        with self.assertRaisesRegex(ValueError, "surface detail"):
            live.compare_atmosphere(white, white, standard)

    def test_target_must_be_visible(self):
        image = np.zeros((256, 256, 3))
        with self.assertRaises(ValueError):
            live.target_column(image)
        image[100:130, 60:71] = 255
        self.assertEqual(live.target_column(image), 65)
