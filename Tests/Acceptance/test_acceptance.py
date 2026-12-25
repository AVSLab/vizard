# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Unit tests for the runner. No recordings, Unity installation or running player required."""

from contextlib import redirect_stdout
from io import StringIO
import json
from pathlib import Path
import re
import tempfile
import unittest
from unittest.mock import Mock, patch

import numpy as np

from check_schema import check_schema
import images
import player
import recordings
import run
from report import Report, Review
import scenes


class SchemaTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        self.basilisk = root / "Basilisk checkout"
        project = root / "VizardUnityProject"
        self.source = self.basilisk / "src/utilities/vizProtobuffer/vizMessage.proto"
        self.mirror = project / "Assets/Protobufs/vizMessage.proto"
        self.source.parent.mkdir(parents=True)
        self.mirror.parent.mkdir(parents=True)
        self.source.write_bytes(b"optional int32 heliocentricShadowLimit = 66;\n")
        repo_patch = patch("check_schema.REPO", root)
        repo_patch.start()
        self.addCleanup(repo_patch.stop)

    def test_schema_allows_different_line_endings(self):
        self.mirror.write_bytes(self.source.read_bytes().replace(b"\n", b"\r\n"))
        check_schema(self.basilisk)

    def test_schema_mismatch_stops_loading_before_generated_bindings(self):
        for change in (b"int32 heliocentricShadowLimit = 66;\n",
                       b"optional int32 heliocentricShadowLimit = 67;\n"):
            with self.subTest(change=change):
                self.mirror.write_bytes(change)
                with self.assertRaises(ValueError) as error:
                    recordings.schema(self.basilisk)
                self.assertIn("-optional int32 heliocentricShadowLimit = 66;", str(error.exception))
                self.assertIn("+" + change.decode().strip(), str(error.exception))

    def test_missing_mirror_reports_its_path(self):
        with self.assertRaises(FileNotFoundError) as error:
            check_schema(self.basilisk)
        self.assertEqual(Path(error.exception.filename), self.mirror)


class RecordingTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.file = self.root / "sample.bin"

    def test_manifest_keeps_missing_files_and_distinct_relative_names(self):
        self.file.touch()
        (self.root / "nested").mkdir()
        (self.root / "nested/sample.bin").touch()
        names = recordings.inventory(self.root)
        self.assertIn("quadrupleMOIMST.bin", names)
        self.assertIn("sample.bin", names)
        self.assertIn("nested/sample.bin", names)

    def test_incomplete_final_payload_keeps_complete_count(self):
        self.file.write_bytes(b"\x01a\x03bc")
        with self.assertRaisesRegex(Review, "After 1 messages.*2 of 3"):
            list(recordings.frames(self.file, Mock()))

    def test_empty_and_untimed_inputs_fail(self):
        self.file.touch()
        with self.assertRaisesRegex(ValueError, "Empty"):
            recordings.scan(self.file, Mock())
        self.file.write_bytes(b"\x01a")
        schema = Mock()
        schema.FromString.return_value.HasField.return_value = False
        with self.assertRaisesRegex(ValueError, "no timestamp"):
            recordings.scan(self.file, schema)


class PlayerTests(unittest.TestCase):
    def test_material_import_warning_is_fatal_only_for_active_shaders(self):
        for shader in ("Vizard/BSKSat Thermal", "glTF/PbrMetallicRoughness"):
            with self.subTest(shader=shader), self.assertRaises(RuntimeError):
                player.diagnostics(f"WARNING: Shader Unsupported: '{shader}' - All subshaders removed")
        self.assertFalse(player.FATAL.search("Shader Unsupported: 'Shader Graphs/glTF-unlit-Blend'"))

    def test_caught_parse_diagnostic_cannot_mask_player_exception(self):
        line = "Parsing failed on message 2118 in file with exception:"
        self.assertEqual(player.diagnostics(line), [line])
        with self.assertRaisesRegex(RuntimeError, "NullReference"):
            player.diagnostics(line + "\nNullReferenceException: missing target")

    def test_missing_assets_and_invalid_wheels_are_flagged(self):
        text = "model.obj asset load failed.\nSkipping reaction wheel 0 on inertial"
        self.assertEqual(player.diagnostics(text), text.splitlines())

    def test_windows_model_requires_registration_and_success_for_the_same_key(self):
        key = r"..\..\testRelPath\teddybear.obj"
        queued = f"Loading custom model from: {key} with OBJ runtime importer.\n"
        loaded = f"{key} asset loaded successfully.\n"
        player.check_windows_model(queued + loaded)
        for text in ("", queued, loaded, loaded + queued, queued + "other\\" + loaded,
                     queued + loaded.replace("\\", "/")):
            with self.subTest(text=text), self.assertRaises(RuntimeError):
                player.check_windows_model(text)

    def test_scheduled_writes_require_the_right_cameras_and_times(self):
        case = "renderRateOnTwoCams1000_and_5000ns"
        a = "Took screenshot to: /tmp/InstrumentCamera1_1024x1024_100000000.png\n"
        b = "Took screenshot to: /tmp/InstrumentCamera2_1024x1024_100000000.png\n"
        loaded = "Mesh_earthMaterial_HD(Clone)\n"
        self.assertEqual(player.check_schedule(case, b + loaded + a), 2)
        for text in ("", loaded + a, loaded + a + a + b, loaded + a + b.replace("_100000000", "_100002000"),
                     b + a, b + a + loaded):
            with self.subTest(text=text), self.assertRaises(ValueError):
                player.check_schedule(case, text)

    def test_color_image_can_follow_depth_after_the_startup_window(self):
        case = Path("renderRateOnTwoCams1000_and_5000ns.bin")
        startup = ("Initializing Metal device caps:\nMy platform is: OSXPlayer\n"
                   f"Playing back message file: {case}\n")
        depth = "Took screenshot to: /tmp/InstrumentCamera2_1024x1024_100000000.png\n"
        color = "Mesh_earthMaterial_HD(Clone)\nTook screenshot to: /tmp/InstrumentCamera1_1024x1024_100000000.png\n"
        process = Mock()
        process.poll.return_value = None
        for late in (color, "", color.replace("_100000000", "_200000000"), color + color):
            with self.subTest(late=late), patch.object(player, "launch") as launch, \
                    patch.object(player, "read_log") as read_log, patch.object(player, "time") as timer:
                launch.return_value.__enter__.return_value = (process, None, None)
                timer.monotonic.side_effect = [0, 0, 3, 8, 10, 18]  # [s]
                read_log.side_effect = lambda _: startup + depth + (late if timer.sleep.call_count >= 3 else "")
                if late == color:
                    self.assertIn("2 scheduled writes", player.startup(None, None, case))
                else:
                    with self.assertRaises(ValueError):
                        player.startup(None, None, case)

    def test_camera_checks_follow_the_diagnostic_build(self):
        args = Mock(suite=Path("recordings"), output=Path("out"), opnav=False)
        ordinary = "ordinary.bin"
        paired = f"{player.PAIRED_CAMERAS}.bin"
        report = Mock()
        with patch.object(recordings, "inventory", return_value=[paired, ordinary]):
            run.check_release(args, report, Mock(), diagnostic_build=Mock())
        checks = [(call.args[0], call.args[1]) for call in report.check.call_args_list]
        relevant = [check for check in checks if check[0] in ("Playback", "Unity", "Scheduled")]
        self.assertEqual(relevant, [("Playback", ordinary), ("Unity", "Diagnostic build"),
                                    ("Playback", paired), ("Scheduled", "Earth at 85.4 s")])

    def test_process_exit_is_not_a_successful_start(self):
        process = Mock()
        process.poll.return_value = 0
        with patch.object(player, "launch") as launch:
            launch.return_value.__enter__.return_value = (process, None, None)
            with self.assertRaisesRegex(RuntimeError, "exited early"):
                player.startup(None, None)


class SceneTests(unittest.TestCase):
    def test_dispatch_and_fixture_inventory(self):
        source = Path(__file__).with_name("AcceptanceProbe.cs").read_text()
        names = set(re.findall(r'case "([^"]+)":', source))
        self.assertEqual(names, scenes.GENERATED.keys() | scenes.SUITE.keys() | scenes.PREPARED.keys() | scenes.EXAMPLES.keys())
        manifest = Path(__file__).with_name("recordings.txt").read_text().splitlines()
        self.assertTrue(all(name + ".bin" in manifest for name in scenes.SUITE))
        self.assertTrue(all(name + ".bin" in manifest for name, _ in scenes.PREPARED.values()))
        self.assertFalse(scenes.PREPARED.keys() & (scenes.EXAMPLES.keys() | scenes.SUITE.keys()))

    def test_prepared_and_basilisk_asteroids_do_not_replace_each_other(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            suite = root / "suite"
            suite.mkdir()
            report = Mock(output=root / "report")
            case = "scenarioAsteroidArrival_UnityViz"
            for prepared in (False, True):
                if prepared:
                    (suite / "PREPARED.txt").touch()
                report.reset_mock()
                scenes.run(report, Path("Vizard.app"), suite, root / "basilisk")
                paths = {c.args[1]: (c.args[4], c.args[5].name) for c in report.check.call_args_list
                         if c.args[2] is scenes.run_scene}
                self.assertEqual(paths[case], (root / "basilisk/examples/_VizFiles" / (case + ".bin"), case))
                self.assertEqual("ryuguArrival" in paths, prepared)
                if prepared:
                    self.assertEqual(paths["ryuguArrival"], (suite / (case + ".bin"), "ryuguArrival"))

    def test_camera_schedule_requires_every_capture_and_one_write_per_visit(self):
        lines = []
        for n in [*range(1, 11), 5]:
            for camera in ([1, 2] if n % 5 == 0 else [1]):
                lines.append(f"Took screenshot to: /tmp/InstrumentCamera{camera}_1024x1024_{n}00000000.png")
            lines.append(f"ACCEPT VISIT {n}")
        scenes.verify_schedule("\n".join(lines))
        for bad in (lines[1:], lines[:-3], lines + [lines[0]], [lines[0]] + lines,
                    [lines[0].replace("Camera1", "Camera2")] + lines[1:]):
            with self.assertRaises(ValueError):
                scenes.verify_schedule("\n".join(bad))

    def test_false_success_markers_cannot_pass(self):
        text = "ACCEPT PASS initial\nACCEPT COMPLETE sample 0\n"
        self.assertEqual(scenes.verify("sample", text, 0, 1), "1 assertions")
        for invalid, status, minimum in [
            ("", 0, 1), (text, None, 1), (text, 1, 1), (text, 0, 2),
            (text.replace("sample", "different"), 0, 1), (text * 2, 0, 1),
            (text + "ACCEPT FAIL wrong body\n", 0, 1),
            (text + "IndexOutOfRangeException: missing sample\n", 0, 1),
        ]:
            with self.subTest(text=invalid, status=status), self.assertRaises(RuntimeError):
                scenes.verify("sample", invalid, status, minimum)

    def test_depth_requires_actual_pixel_result(self):
        case = "scenarioBasicOrbit_UnityViz"
        text = f"ACCEPT PASS button consumed\nACCEPT COMPLETE {case} 0\n"
        with self.assertRaisesRegex(RuntimeError, "pixel"):
            scenes.verify(case, text, 0, 1)

    def test_depth_uses_decoded_values_at_byte_carry(self):
        a = np.array([[[0., 254., 0.]]])
        b = np.array([[[1., 0., 0.]]])
        self.assertGreater(images.difference(a, b), 80)
        self.assertAlmostEqual(images.difference(a, b, depth=True), 1 / 255**2)

    def test_gold_bsk_sat_reference_is_specific_to_one_depth_exposure(self):
        suite = Path("suite")
        folder = suite / f"TestImages_{images.DEPTH}"
        gold = Path(__file__).resolve().parent / "references" / "BSKSat-gold-depth-12007.png"
        samples = np.arange(12).reshape(2, 2, 3)
        for camera, message, expected in (
            (2, 12007, gold),
            (1, 12007, folder / "InstrumentCamera1_1024x1024_1200700000000.png"),
            (2, 12008, folder / "InstrumentCamera2Depth_1024x1024_1200800000000.png"),
        ):
            with self.subTest(camera=camera, message=message), patch.object(
                images, "pixels", return_value=samples
            ) as pixels:
                images.compare(suite, images.DEPTH, camera, message, Path("observed.png"))
                self.assertEqual(pixels.call_args_list[0].args, (expected,))

    def test_blank_capture_requires_review_even_for_dark_reference(self):
        reference = np.zeros((8, 8, 3))
        reference[0, 0] = 1
        with patch.object(images, "pixels", side_effect=[reference, np.zeros_like(reference)]):
            with self.assertRaises(Review):
                images.compare(Path("."), images.POST, 1, 1333, None)


class ReportTests(unittest.TestCase):
    def test_failure_takes_precedence_and_remaining_checks_still_run(self):
        with tempfile.TemporaryDirectory() as tmp, redirect_stdout(StringIO()):
            report = Report(Path(tmp))
            meta = {"candidate": "unit test"}
            report.check("test", "ok", lambda: "started")
            self.assertEqual(report.finish(meta), 0)
            report.check("test", "warning", Mock(side_effect=Review("missing model")))
            self.assertEqual(report.finish(meta), 2)
            report.check("test", "failure", Mock(side_effect=TimeoutError("timeout")))
            report.check("test", "next", lambda: "completed")
            self.assertEqual(report.finish(meta), 1)
            data = json.loads((Path(tmp) / "results.json").read_text())
            self.assertEqual(data["counts"], {"PASS": 2, "REVIEW": 1, "FAIL": 1})


if __name__ == "__main__":
    unittest.main()
