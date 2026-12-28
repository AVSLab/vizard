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

    def test_linux_file_browser_layouts(self):
        """Check the packaged plug-in and run ldd on that same file in both layouts."""
        for version, plugin in (("2.4.1", "Plugins/libFileBrowser.so"),
                                ("2.5.0-b8", "Plugins/AnyCPU/libFileBrowser.so")):
            with self.subTest(version=version):
                exe = self.linux_player(version)
                library = exe.parent / "Vizard_Data" / plugin
                library.parent.mkdir(parents=True)
                library.write_bytes(b"plugin")
                rc.check_player(exe, "Linux", version)
                with patch.object(rc.subprocess, "run", return_value=Mock(returncode=0, stdout="ok")) as run:
                    rc.linux_libraries(exe, self.folder)
                self.assertEqual([call.args[0] for call in run.call_args_list],
                                 [["ldd", exe], ["ldd", exe.parent / "UnityPlayer.so"], ["ldd", library]])
                self.assertIn(str(library.relative_to(exe.parent)), (self.folder / "libraries.txt").read_text())

    def test_linux_rejects_missing_misplaced_and_empty_file_browser(self):
        version = "2.5.0-b8"
        exe = self.linux_player(version)
        plugins = exe.parent / "Vizard_Data/Plugins"
        with self.assertRaisesRegex(RuntimeError, "Missing libFileBrowser"):
            rc.check_player(exe, "Linux", version)
        for path, content in (("Other", b"plugin"), ("AnyCPU", b""), ("", b"")):
            with self.subTest(path=path):
                library = plugins / path / "libFileBrowser.so"
                library.parent.mkdir(parents=True, exist_ok=True)
                library.write_bytes(content)
                with self.assertRaisesRegex(RuntimeError, "Missing libFileBrowser"):
                    rc.check_player(exe, "Linux", version)
                library.unlink()

    def linux_player(self, version):
        """Stage an extracted player so the tests also run without unzip on Windows."""
        root = self.folder / version / "Vizard_Linux"
        data = root / "Vizard_Data"
        exe = root / "Vizard.x86_64"
        for file in (exe, root / "UnityPlayer.so", data / "Managed/Assembly-CSharp.dll",
                     data / "Managed/Assembly-CSharp-firstpass.dll", data / "StreamingAssets/aa/catalog.json",
                     data / "MonoBleedingEdge/x86_64/libmonobdwgc-2.0.so"):
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_bytes(b"x")
        exe.chmod(0o755)
        (data / "StreamingAssets/aa/settings.json").write_text(json.dumps({"m_buildTarget": "StandaloneLinux64"}))
        (data / "globalgamemanagers").write_bytes(len(version).to_bytes(4, "little") + version.encode())
        return exe

    def test_missing_library_fails_even_if_ldd_exits_zero(self):
        result = Mock(returncode=0, stdout="libgtk-3.so.0 => not found")
        with patch.object(rc.subprocess, "run", return_value=result), self.assertRaisesRegex(
                RuntimeError, "Unresolved Linux dependencies"):
            rc.linux_libraries(self.folder / "Vizard.x86_64", self.folder)

    def test_windows_player_version_and_platform(self):
        archive = self.folder / "candidate.zip"
        name = rc.TARGETS["Windows"][0]
        candidate = "2.5.0-b8"
        for platform, version, error in (("StandaloneLinux64", candidate.encode(), "platform"),
                                         ("StandaloneWindows64", b"12.5.0-b8", "version"),
                                         ("StandaloneWindows64", b"2.5.0-b7", "version"),
                                         ("StandaloneWindows64", candidate.encode(), None)):
            with self.subTest(platform=platform, version=version):
                with zipfile.ZipFile(archive, "w") as z:
                    for f in ("Vizard.exe", "UnityPlayer.dll", "MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll",
                              "Vizard_Data/Managed/Assembly-CSharp.dll", "Vizard_Data/Managed/Assembly-CSharp-firstpass.dll",
                              "Vizard_Data/StreamingAssets/aa/catalog.json"):
                        z.writestr("Vizard/" + f, b"x")
                    z.writestr("Vizard/Vizard_Data/StreamingAssets/aa/settings.json",
                               json.dumps({"m_buildTarget": platform}))
                    z.writestr("Vizard/Vizard_Data/globalgamemanagers", len(version).to_bytes(4, "little") + version + b"\0")
                manifest = {"version": candidate, "sha256": {name: hashlib.sha256(archive.read_bytes()).hexdigest()}}
                (self.folder / "candidate.json").write_text(json.dumps(manifest))
                expected = self.assertRaisesRegex(RuntimeError, error) if error else nullcontext()
                with patch.object(rc, "HERE", self.folder), expected:
                    rc.unpack("Windows", archive, self.folder, self.folder)


class AtmosphereTests(TemporaryCase):
    def test_platform_hd_download_and_wrong_hash(self):
        for target in ("Windows", "Linux"):
            name = f"Vizard_HD_Materials_{target}.zip"
            source = self.folder / name
            source.write_bytes(b"stale")
            with patch.object(rc, "download") as download, self.assertRaisesRegex(RuntimeError, "Wrong candidate"):
                rc.verified_archive(name, None, self.folder, self.folder, "Assets/")
            download.assert_called_once_with("Assets/" + name, source)

    def test_catalog_must_include_all_planets_and_referenced_bundles(self):
        archive = self.folder / "materials.zip"
        bundle = "vizard_hd_materials_assets.bundle"
        for missing, error in (("venus", "Missing venus"), ("bundle", "bundle mismatch"), (None, None)):
            work = self.folder / str(missing)
            work.mkdir()
            ids = [f"Assets/Mesh_{name}Material_HD.mat" for name in rc.PLANETS if name != missing]
            ids.append("Resources\\CustomModels\\" + bundle)
            with zipfile.ZipFile(archive, "w") as z:
                z.writestr("Vizard_HD_Materials_catalog.json", json.dumps({"m_InternalIds": ids}))
                z.writestr("Vizard_HD_Materials_catalog.hash", b"hash")
                if missing != "bundle":
                    z.writestr(bundle, b"assets")
            expected = self.assertRaisesRegex(RuntimeError, error) if error else nullcontext()
            with self.subTest(missing=missing), expected:
                self.assertTrue((rc.unpack_hd(archive, work) / bundle).is_file())

    def test_unsafe_hd_member_is_rejected(self):
        archive = self.folder / "materials.zip"
        with zipfile.ZipFile(archive, "w") as z:
            z.writestr("../vizard_hd_materials_fake.bundle", b"bad")
        with self.assertRaisesRegex(RuntimeError, "Invalid HD member"):
            rc.unpack_hd(archive, self.folder)
        self.assertFalse((self.folder / "vizard_hd_materials_fake.bundle").exists())

    def test_profile_cleanup_on_failure_and_existing_catalog_preserved(self):
        hd = self.folder / "materials"
        hd.mkdir()
        (hd / "catalog.json").write_text("new")
        models = self.folder / "CustomModels"
        catalog = models / "catalog.json"
        with self.assertRaisesRegex(RuntimeError, "capture failed"), rc.installed_hd(models, hd):
            self.assertEqual(catalog.read_text(), "new")
            raise RuntimeError("capture failed")
        self.assertFalse(catalog.exists())
        catalog.write_text("existing")
        with self.assertRaisesRegex(RuntimeError, "clean player profile"), rc.installed_hd(models, hd):
            self.fail("Must never replace an existing catalog")
        self.assertEqual(catalog.read_text(), "existing")

    def test_late_or_wrong_material_fails_scheduled_capture(self):
        log = self.folder / "player.log"
        shot = self.folder / "Screenshots/InstrumentCamera1_256x256_1000000000.png"
        shot.parent.mkdir()
        shot.write_bytes(b"image")
        recording = self.folder / "mars test.bin"
        write = f"Took screenshot to: {shot}\n"
        marker = "Mesh_marsMaterial_HD(Clone)\n"
        for lines in (write + marker, "Mesh_earthMaterial_HD(Clone)\n" + write, marker + write):
            log.write_text(f"Playing back message file: {recording}\n" + lines, encoding="utf-8")
            expected = nullcontext() if lines.startswith(marker) else self.assertRaisesRegex(RuntimeError, "mars HD")
            with patch.object(rc, "player", return_value=nullcontext((Mock(), log))), \
                    patch.object(rc.time, "sleep"), expected:
                self.assertEqual(rc.scheduled_image(None, "Linux", self.folder, [b"x"], "mars"), b"image")

    def test_live_capture_requires_material_before_wait(self):
        log = self.folder / "player.log"
        log.write_text("Mesh_venusMaterial_HD(Clone)\n")
        capture = Mock(return_value=b"png")
        with patch.object(rc, "session", return_value=nullcontext((Mock(), capture, log))), \
                patch.object(rc.time, "sleep") as wait, self.assertRaisesRegex(RuntimeError, "earth HD"):
            rc.planet_live(None, "Windows", self.folder, [1, 2, 3], "earth", True)
        capture.assert_called_once_with(1, "earth-hd")
        wait.assert_not_called()

    def test_missing_delayed_and_invalid_hd_images_fail(self):
        def png(fill, foreground=False):
            image = Image.new("RGB", (256, 256))
            draw = ImageDraw.Draw(image)
            draw.ellipse((57, 57, 198, 198), fill=fill)
            if fill in ("lightgray", "gray"):
                draw.rectangle((110, 110, 145, 145), fill="darkgray")
            if foreground:
                draw.rectangle((120, 120, 135, 135), fill="black")
            data = BytesIO()
            image.save(data, format="PNG")
            return data.getvalue()

        hd, standard, blank, pink = map(png, ("lightgray", "gray", "black", "magenta"))
        rc.compare_atmosphere("earth", standard, hd, hd, hd)
        white = png("white")
        with self.assertRaisesRegex(RuntimeError, "surface detail"):
            rc.compare_atmosphere("earth", standard, white, white, white)
        with self.assertRaisesRegex(RuntimeError, "surface detail"):
            rc.compare_atmosphere("earth", standard, hd, hd, png("white", foreground=True))
        for first, settled, scheduled, error in ((standard, hd, hd, "delayed"), (hd, hd, standard, "delayed"),
                                                  (standard, standard, standard, "Missing"),
                                                  (hd, blank, hd, "centered"), (pink, pink, pink, "Magenta")):
            with self.assertRaisesRegex(RuntimeError, error):
                rc.compare_atmosphere("earth", standard, first, settled, scheduled)

    def test_failed_earth_does_not_skip_mars_and_venus_or_pass_job(self):
        models = self.folder / "CustomModels"
        hd = self.folder / "assets"
        hd.mkdir()
        (hd / "test.bundle").write_bytes(b"data")
        with patch.object(rc, "playback"), patch.object(rc, "live"), \
                patch.object(rc, "planet_live", side_effect=lambda *args: (b"a", b"b") if args[-1] else b"c"), \
                patch.object(rc, "scheduled_image", return_value=b"d"), \
                patch.object(rc, "compare_atmosphere", side_effect=[RuntimeError("black"), None, None]) as compare, \
                self.assertRaises(ExceptionGroup) as failure:
            rc.exercise(None, "Linux", self.folder, models, hd)
        self.assertEqual([call.args[0] for call in compare.call_args_list], ["earth", "mars", "venus"])
        self.assertEqual(str(failure.exception.exceptions[0]), "black")
        self.assertFalse(list(models.iterdir()))

    def test_comparison_preserves_linux_failures_and_restores_flags(self):
        modes = []

        def exercise(exe, target, out, models, hd):
            modes.append((out.name, rc.FLAGS[target]))
            if out.name == "OpenGL":
                raise RuntimeError("failed render")

        with patch.object(rc, "exercise", side_effect=exercise), self.assertRaises(ExceptionGroup) as failure:
            rc.compare_linux_graphics(None, self.folder, None, None)
        self.assertEqual(modes, [("OpenGL", ["-force-glcore"]), ("Automatic", []), ("Vulkan", ["-force-vulkan"])])
        self.assertEqual(rc.FLAGS["Linux"], ["-force-glcore"])
        self.assertEqual(str(failure.exception.exceptions[0]), "failed render")

    def test_every_planet_has_live_and_scheduled_frames(self):
        planets = json.loads((rc.HERE / "scene.json").read_text())["planets"]
        self.assertEqual(set(rc.PLANETS), {"earth", "mars", "venus"})
        self.assertEqual(set(planets), set(rc.PLANETS))
        for name in rc.PLANETS:
            for key in ("live", "playback"):
                frames = rc.decode_frames(planets[name], key)
                self.assertEqual(len(frames), 3)
                self.assertTrue(all(name.encode() in frame for frame in frames))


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
