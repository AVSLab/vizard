# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Exercise the RC checks without a network, graphics device or Vizard installation."""

from contextlib import nullcontext
import hashlib
from io import BytesIO
import json
from pathlib import Path
import stat
import tempfile
import unittest
from unittest.mock import Mock, patch
import urllib.error
import zipfile

from PIL import Image, ImageDraw

import check_rc as rc


class TemporaryCase(unittest.TestCase):
    def setUp(self):
        home = tempfile.TemporaryDirectory()
        self.addCleanup(home.cleanup)
        self.folder = Path(home.name)


class PackageTests(TemporaryCase):
    def test_download_uses_only_the_candidate_url(self):
        response = BytesIO(b"test")
        response.status = 200
        with patch.object(rc.urllib.request, "build_opener") as build:
            build.return_value.open.return_value = response
            rc.download(rc.TARGETS["Windows"][0], self.folder / "candidate.zip")
        build.return_value.open.assert_called_once_with(
            "https://hanspeterschaub.info/bskFiles/Vizard_Windows64-rc.zip", timeout=60)
        self.assertIs(build.call_args.args[0], rc.NoRedirect)
        headers = dict(build.return_value.addheaders)
        self.assertIn("AVSLab-Vizard-ReleaseSmoke/", headers["User-Agent"])
        self.assertIn("https://github.com/AVSLab/vizard", headers["User-Agent"])
        self.assertEqual((self.folder / "candidate.zip").read_bytes(), b"test")

    def test_redirect_does_not_follow_a_release_link(self):
        request = rc.urllib.request.Request(rc.BASE + "Vizard_Linux-rc.zip")
        with self.assertRaises(urllib.error.HTTPError):
            rc.NoRedirect().redirect_request(request, None, 302, "", {}, rc.BASE + "Vizard_Linux.zip")

    def test_wrong_digest_stops_before_extraction(self):
        archive = self.folder / "old.zip"
        archive.write_bytes(b"stale")
        with patch.object(rc, "extract") as extract, self.assertRaisesRegex(RuntimeError, "Wrong candidate"):
            rc.unpack("Linux", archive, self.folder, self.folder)
        extract.assert_not_called()
        self.assertEqual((self.folder / "sha256.txt").read_text(),
                         hashlib.sha256(b"stale").hexdigest() + "  Vizard_Linux-rc.zip\n")

    def test_unsafe_names_and_symlinks_are_rejected_before_extracting(self):
        archive = self.folder / "sample.zip"
        root = self.folder / "out"
        for name in ("../file", "Vizard/../file", "Vizard/C:/file", "Vizard/link"):
            with self.subTest(name=name), zipfile.ZipFile(archive, "w") as z:
                info = zipfile.ZipInfo(name)
                if name.endswith("link"):
                    info.create_system = 3
                    info.external_attr = stat.S_IFLNK << 16
                z.writestr(info, b"../file")
            with self.assertRaisesRegex(RuntimeError, "Invalid ZIP member"):
                rc.extract(archive, root, "Vizard/Vizard.exe", False)
            self.assertFalse(root.exists())

    def test_missing_linux_execute_bit_fails(self):
        archive = self.folder / "sample.zip"
        player = "Vizard_Linux/Vizard.x86_64"
        with zipfile.ZipFile(archive, "w") as z:
            z.writestr(player, b"not executable")
        with self.assertRaisesRegex(RuntimeError, "execute bit"):
            rc.extract(archive, self.folder / "out", player, True)

    def test_missing_library_fails_even_if_ldd_exits_zero(self):
        result = Mock(returncode=0, stdout="libgtk-3.so.0 => not found")
        with patch.object(rc.subprocess, "run", return_value=result), self.assertRaisesRegex(
                RuntimeError, "Unresolved Linux dependencies"):
            rc.linux_libraries(self.folder / "Vizard.x86_64", self.folder)

    def test_windows_player_version_and_platform(self):
        archive = self.folder / "candidate.zip"
        name = rc.TARGETS["Windows"][0]
        for platform, version, error in (("StandaloneLinux64", b"2.4.1", "platform"),
                                         ("StandaloneWindows64", b"12.4.1", "version"),
                                         ("StandaloneWindows64", b"2.4.1", None)):
            with self.subTest(platform=platform, version=version):
                with zipfile.ZipFile(archive, "w") as z:
                    for f in ("Vizard.exe", "UnityPlayer.dll", "MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll",
                              "Vizard_Data/Managed/Assembly-CSharp.dll", "Vizard_Data/Managed/Assembly-CSharp-firstpass.dll",
                              "Vizard_Data/StreamingAssets/aa/catalog.json"):
                        z.writestr("Vizard/" + f, b"x")
                    z.writestr("Vizard/Vizard_Data/StreamingAssets/aa/settings.json",
                               json.dumps({"m_buildTarget": platform}))
                    z.writestr("Vizard/Vizard_Data/globalgamemanagers", len(version).to_bytes(4, "little") + version + b"\0")
                manifest = {"version": "2.4.1", "sha256": {name: hashlib.sha256(archive.read_bytes()).hexdigest()}}
                (self.folder / "candidate.json").write_text(json.dumps(manifest))
                expected = self.assertRaisesRegex(RuntimeError, error) if error else nullcontext()
                with patch.object(rc, "HERE", self.folder), expected:
                    rc.unpack("Windows", archive, self.folder, self.folder)


def color(x):
    image = Image.new("RGB", (256, 256))
    if x is not None:
        ImageDraw.Draw(image).rectangle((x - 12, 116, x + 12, 140), fill="orange")
    data = BytesIO()
    image.save(data, format="PNG")
    return data.getvalue()


class PlayerTests(TemporaryCase):
    def test_blank_image_rejected(self):
        with self.assertRaisesRegex(RuntimeError, "Missing or implausibly"):
            rc.column(color(None))

    def test_live_render_checks_motion_and_metric_depth(self):
        def depth(value):
            data = BytesIO()
            image = Image.new("RGB", (320, 192))
            image.putpixel((160, 96), (value, 0, 0))
            image.save(data, format="PNG")
            return data.getvalue()

        first = color(128)
        moved = color(188)
        rc.check_live_images(first, depth(55), moved)
        with self.assertRaisesRegex(RuntimeError, "stale image"):
            rc.check_live_images(first, depth(55), first)
        with self.assertRaisesRegex(RuntimeError, "Wrong depth"):
            rc.check_live_images(first, depth(30), moved)

    def test_paused_playback_checks_timestamp_and_write_count(self):
        folder = self.folder / "Screenshots"
        folder.mkdir()
        recording = self.folder / "Two cubes test.bin"
        log = self.folder / "player.log"
        child = Mock()
        child.poll.return_value = None
        for timestamp, count, error in ((1000000000, 1, None), (2000000000, 1, "Wrong camera"),
                                         (1000000000, 2, "Repeated")):
            with self.subTest(timestamp=timestamp, count=count):
                shot = folder / f"InstrumentCamera1_256x256_{timestamp}.png"
                shot.write_bytes(color(67))
                log.write_text(f"Playing back message file: {recording}\n" + f"Took screenshot to: {shot}\n" * count,
                               encoding="utf-8")
                expected = self.assertRaisesRegex(RuntimeError, error) if error else nullcontext()
                with patch.object(rc, "player", return_value=nullcontext((child, log))), \
                        patch.object(rc.time, "sleep"), patch.object(rc, "TIMEOUT", 0), expected:
                    rc.playback(None, "Windows", self.folder, [b"abc"])
                self.assertEqual(recording.read_bytes(), b"\x03abc")

    def test_timeout_and_exceptions_are_failures(self):
        log = self.folder / "player.log"
        child = Mock()
        child.poll.return_value = None
        for text, problem in (("", "No scheduled"), ("DllNotFoundException: foo", "DllNotFound"),
                              ("Shader error", "Shader error")):
            log.write_text(text)
            with patch.object(rc, "player", return_value=nullcontext((child, log))), \
                    patch.object(rc, "TIMEOUT", 0), self.assertRaisesRegex(RuntimeError, problem):
                rc.playback(None, "Linux", self.folder, [b"abc"])

    def test_cleanup_on_failure_and_no_null_graphics(self):
        for target, flag in (("Windows", "-force-driver-type-warp"), ("Linux", "-force-glcore")):
            with patch.object(rc.subprocess, "Popen") as launch:
                launch.return_value.poll.return_value = None
                with self.assertRaisesRegex(RuntimeError, "Missing platform"):
                    with rc.player("unused", target, self.folder / target):
                        pass
                args = launch.call_args.args[0]
                self.assertIn(flag, args)
                self.assertIn("-batchmode", args)
                self.assertNotIn("-nographics", args)
                launch.return_value.terminate.assert_called_once()
                launch.return_value.wait.assert_called_once()


if __name__ == "__main__":
    unittest.main()
