# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Regression tests for the positive copies and the separate original-file checks."""

import hashlib
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import Mock, patch

import negative
import player
import prepare
import recordings


class FixtureTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.suite = self.root / "originals"
        self.suite.mkdir()
        self.output = self.root / "prepared"
        self.source = self.suite / "sample.bin"
        self.source.write_bytes(b"\x01a\x03bc")
        self.info = {
            "messages": 1, "final_payload_bytes": 2, "declared_bytes": 3,
            "original_sha256": hashlib.sha256(self.source.read_bytes()).hexdigest(),
            "prepared_sha256": hashlib.sha256(b"\x01a").hexdigest(),
        }
        self.schema = Mock()
        frame = self.schema.FromString.return_value
        frame.settings.customModels = []
        frame.SerializeToString.return_value = b"a"

    def test_only_the_expected_incomplete_payload_can_be_dropped(self):
        prepare.prepare_recording(self.source, self.output, self.schema, self.info)
        self.assertEqual(self.output.read_bytes(), b"\x01a")
        self.assertEqual(self.source.read_bytes(), b"\x01a\x03bc")
        self.assertIn("2 of 3", negative.check_truncation(self.source, self.schema, self.info))
        for field in ("messages", "final_payload_bytes", "declared_bytes"):
            info = dict(self.info, **{field: 99})
            with self.subTest(field=field), self.assertRaisesRegex(ValueError, "Unexpected truncation"):
                negative.check_truncation(self.source, self.schema, info)

    def test_unexpected_scan_success_fails_the_negative_test(self):
        with patch.object(recordings, "scan", return_value="no errors"):
            with self.assertRaisesRegex(ValueError, "accepted"):
                negative.check_truncation(self.source, self.schema, self.info)

    def test_rejects_foreign_original_before_import(self):
        self.source.write_bytes(b"\x01b\x03bc")
        with self.assertRaisesRegex(ValueError, "SHA-256"):
            prepare.prepare_recording(self.source, self.output, self.schema, self.info)
        self.assertFalse(self.output.exists())
        self.schema.FromString.assert_not_called()

    def test_output_cannot_overlap_or_replace_inputs(self):
        self.output.symlink_to(self.root / "missing")
        for dest in (self.suite, self.source, self.suite / "child", self.root, self.output):
            with self.subTest(dest=dest), self.assertRaisesRegex(ValueError, "new output"):
                prepare.prepare(self.suite, dest, self.root / "basilisk")
        self.assertEqual(self.source.read_bytes(), b"\x01a\x03bc")

    def test_incomplete_staging_is_never_published(self):
        info = dict(self.info, prepared_sha256="incorrect")
        fixtures = {"models": {}, "recordings": {self.source.name: info}}
        with patch.object(prepare, "FIXTURES", fixtures), patch.object(prepare, "COMPANIONS", ()), \
                patch.object(recordings, "schema", return_value=self.schema), \
                patch.object(recordings, "inventory", return_value=[self.source.name]):
            with self.assertRaisesRegex(ValueError, "SHA-256"):
                prepare.prepare(self.suite, self.output, self.root / "basilisk")
        self.assertEqual(list(self.root.iterdir()), [self.suite])

    def test_only_the_two_model_references_change(self):
        paths = ["/old/ItokawaHayabusaHIFI.obj", "/old/triangularPanel.obj", "CYLINDER", "./another.obj"]
        models = [SimpleNamespace(modelPath=p) for p in paths]
        prepare.update_frame(prepare.SOLAR, SimpleNamespace(settings=SimpleNamespace(customModels=models)))
        self.assertEqual([m.modelPath for m in models],
                         ["./models/Itokawa/ItokawaHayabusa.obj", "./models/triangularPanel.obj", *paths[2:]])

    def test_synthetic_mounts_preserve_telemetry_and_require_four_wheels(self):
        wheels = [SimpleNamespace(position=[], spinAxisVector=[], wheelSpeed=i, wheelTorque=-i)
                  for i in range(4)]
        frame = SimpleNamespace(spacecraft=[SimpleNamespace(reactionWheels=wheels)])
        prepare.update_frame(prepare.WHEELS, frame)
        self.assertEqual(len({tuple(w.spinAxisVector) for w in wheels}), 4)
        for index, wheel in enumerate(wheels):
            self.assertAlmostEqual(sum(x * x for x in wheel.spinAxisVector), 1)
            self.assertEqual(wheel.position, [0, 0, 0])
            self.assertEqual((wheel.wheelSpeed, wheel.wheelTorque), (index, -index))
        wheels.pop()
        with self.assertRaises(ValueError):
            prepare.update_frame(prepare.WHEELS, frame)


class NegativePlaybackTests(unittest.TestCase):
    def test_truncation_requires_the_right_index_and_recovery_order(self):
        expected = negative.expected_warnings(Path("asteroid.bin"), None,
                                              {"final_payload_bytes": 559, "messages": 18321})
        warn = "Parsing failed on message 18321 in file with exception:"
        recovery = "Moving to next message."
        negative.check_warnings(warn + "\n" + recovery, expected, truncated=True)
        for text in (warn, recovery + "\n" + warn, warn.replace("18321", "18322") + "\n" + recovery):
            with self.subTest(text=text), self.assertRaises(ValueError):
                negative.check_warnings(text, expected, truncated=True)

    def test_requires_all_four_wheel_indices_without_unrelated_diagnostics(self):
        expected = negative.expected_warnings(Path(prepare.WHEELS), None, {})
        wheels = [f"Skipping reaction wheel {i} on inertial because its mount geometry is invalid."
                  for i in range(4)]
        negative.check_warnings("\n".join(wheels), expected)
        for lines in (wheels[:3], wheels + ["Failed to load texture"], ["Skipping reaction wheel 1"]):
            with self.subTest(lines=lines), self.assertRaises(ValueError):
                negative.check_warnings("\n".join(lines), expected)
        with self.assertRaisesRegex(RuntimeError, "NullReference"):
            negative.check_warnings("\n".join(wheels + ["NullReferenceException: mesh"]), expected)

    def test_missing_model_requires_both_messages_for_the_recorded_path(self):
        frame = Mock()
        frame.settings.customModels = [SimpleNamespace(modelPath="/missing/ItokawaHayabusaHIFI.obj")]
        with patch.object(recordings, "frames", return_value=iter([frame])):
            expected = negative.expected_warnings(Path("planetOBJCustomColor.bin"), None, {})
        lines = ["Could not import model at: /missing/ItokawaHayabusaHIFI.obj, file not found.",
                 "/missing/ItokawaHayabusaHIFI.obj asset load failed."]
        negative.check_warnings("\n".join(lines), expected)
        with self.assertRaises(ValueError):
            negative.check_warnings(lines[0] + "\nother.obj asset load failed.", expected)

    def test_solar_panel_warnings_depend_on_the_original_absolute_path(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "triangularPanel.obj"
            frame = Mock()
            frame.settings.customModels = [SimpleNamespace(modelPath=str(path))] * 20
            info = prepare.FIXTURES["recordings"][prepare.SOLAR]
            parse = f"Parsing failed on message {info['messages']} in file with exception:"
            for present in (False, True):
                if present:
                    path.touch()
                with self.subTest(present=present), patch.object(recordings, "frames", return_value=iter([frame])):
                    expected = negative.expected_warnings(Path(prepare.SOLAR), None, info)
                    warnings = {parse}
                    if not present:
                        warnings.update((f"Could not import model at: {path}, file not found.",
                                         f"{path} asset load failed."))
                    self.assertEqual(expected, warnings)

    def test_silence_and_player_exit_are_not_expected_warnings(self):
        with patch.object(prepare, "verify"), patch.object(player, "startup") as start:
            with self.assertRaisesRegex(ValueError, "did not report"):
                negative.check_playback(None, None, Path(prepare.WHEELS), None, {"original_sha256": ""})
            start.side_effect = RuntimeError("Player exited early")
            with self.assertRaisesRegex(RuntimeError, "exited early"):
                negative.check_playback(None, None, Path(prepare.WHEELS), None, {"original_sha256": ""})

    def test_negative_inventory_keeps_seven_cases(self):
        report = Mock()
        negative.run(SimpleNamespace(suite=Path("original"), app=None, output=Path("logs")), report, None)
        calls = report.check.call_args_list
        self.assertEqual(len(calls), 7)
        self.assertEqual(sum(c.args[2] == negative.check_truncation for c in calls), 2)
        self.assertEqual({c.args[1] for c in calls if c.args[2] == negative.check_playback}, {
            "scenarioAsteroidArrival_UnityViz.bin", "scenarioDeployingSolarArrays_UnityViz.bin",
            "planetOBJCustomColor.bin", "planetOBJReq0WeirdScale4.bin", "quadrupleMOIMST.bin",
        })


if __name__ == "__main__":
    unittest.main()
