# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Exercise the exact desktop RC ZIP on an ephemeral runner. No Unity editor needed."""
import argparse
import base64
from contextlib import contextmanager, ExitStack
import hashlib
from io import BytesIO
import json
import os
import platform
from pathlib import Path
import re
import shutil
import socket
import stat
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
import zipfile

from PIL import Image, ImageChops, ImageStat
import zmq

HERE = Path(__file__).resolve().parent
BASE = "https://hanspeterschaub.info/bskFiles/"
TARGETS = {
    "Windows": ("Vizard_Windows64-rc.zip", "Vizard/Vizard.exe", "UnityPlayer.dll", "StandaloneWindows64"),
    "Linux": ("Vizard_Linux-rc.zip", "Vizard_Linux/Vizard.x86_64", "UnityPlayer.so", "StandaloneLinux64"),
}
PLANETS = ("earth", "mars", "venus")
FLAGS = {"Windows": ["-force-d3d11", "-force-driver-type-warp"],
         "Linux": ["-force-glcore"], "OSX": []}
MAX_DOWNLOAD = 1024**3  # [bytes] Current compressed players are below 200 MiB.
TIMEOUT = 90  # [s]
ERROR = re.compile(r"\b\w*Exception:|Native Crash Reporting|Missing Script|Shader error|"
                   r"DllNotFound|EntryPointNotFound|unsupported shader|Parsing failed|"
                   r"Failed to initialize graphics|Timed out loading the HD atmosphere|"
                   r"Loading HD material for .* failed|^\[Error\]", re.I | re.M)


def require(ok, why):
    if not ok:
        raise RuntimeError(why)


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise urllib.error.HTTPError(req.full_url, code, "Unexpected release redirect", headers, fp)


def download(name, destination):
    opener = urllib.request.build_opener(NoRedirect)
    # The download host rejects Python's default urllib client identifier.
    opener.addheaders = [("User-Agent", "AVSLab-Vizard-ReleaseSmoke/1.0 (+https://github.com/AVSLab/vizard)")]
    with opener.open(BASE + name, timeout=60) as response, destination.open("xb") as dst:
        require(response.status == 200, f"Unexpected HTTP status {response.status}")
        while chunk := response.read(1024 * 1024):
            require(dst.tell() + len(chunk) <= MAX_DOWNLOAD, "Download exceeds 1 GiB")
            dst.write(chunk)


def extract(source, root, relative, linux):
    prefix = relative.split("/")[0] + "/"
    with zipfile.ZipFile(source) as archive:
        names = set()
        for member in archive.infolist():
            name = member.filename
            require(name.startswith(prefix) and ".." not in name.split("/")
                    and "\\" not in name and ":" not in name
                    and not stat.S_ISLNK(member.external_attr >> 16)
                    and name.casefold() not in names, f"Invalid ZIP member: {name}")
            names.add(name.casefold())
        if linux:
            require(archive.getinfo(relative).external_attr >> 16 & stat.S_IXUSR,
                    "ZIP lacks Linux execute bit")
        else:
            archive.extractall(root)
    # Python's ZipFile.extractall does not preserve Linux execute permissions.
    if linux:
        subprocess.run(["unzip", "-q", source, "-d", root], check=True, timeout=120)


def verified_archive(name, source, work, output, subdir=""):
    manifest = json.loads((HERE / "candidate.json").read_text())
    if source is None:
        source = work / name
        download(subdir + name, source)
    with source.open("rb") as f:
        digest = hashlib.file_digest(f, "sha256").hexdigest()
    with (output / "sha256.txt").open("a") as report:
        print(f"{digest}  {name}", file=report)
    require(digest == manifest["sha256"][name], f"Wrong candidate for {name}: {digest}")
    print(f"Verified {name} {digest}", flush=True)
    return source


def linux_file_browser(exe):
    """Unity 6.3 puts the Linux plug-in in AnyCPU. Earlier builds used Plugins directly."""
    plugins = exe.parent / "Vizard_Data/Plugins"
    current = plugins / "AnyCPU/libFileBrowser.so"
    return current if current.is_file() else plugins / "libFileBrowser.so"


def check_player(exe, target, version):
    """Check the extracted player against the requested platform and version."""
    _, _, library, build_target = TARGETS[target]
    data = exe.parent / "Vizard_Data"
    required = [exe, exe.parent / library, data / "Managed/Assembly-CSharp.dll",
                data / "Managed/Assembly-CSharp-firstpass.dll", data / "StreamingAssets/aa/catalog.json"]
    if target == "Linux":
        require(os.access(exe, os.X_OK), "Player cannot execute after unzip")
        required.extend([linux_file_browser(exe),
                         data / "MonoBleedingEdge/x86_64/libmonobdwgc-2.0.so"])
    else:
        required.append(exe.parent / "MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll")
    for item in required:
        require(item.is_file() and item.stat().st_size > 0, f"Missing {item.name}")
    settings = json.loads((data / "StreamingAssets/aa/settings.json").read_bytes())
    require(settings["m_buildTarget"] == build_target, "Wrong Addressables platform")
    # Unity serializes its version string with a little-endian length prefix.
    encoded = version.encode()
    require(len(encoded).to_bytes(4, "little") + encoded in (data / "globalgamemanagers").read_bytes(),
            "Wrong player version")


def unpack(target, source, work, output):
    name, relative, _, _ = TARGETS[target]
    source = verified_archive(name, source, work, output)
    manifest = json.loads((HERE / "candidate.json").read_text())
    root = work / "Vizard Release Candidate"
    extract(source, root, relative, target == "Linux")
    exe = root / relative
    check_player(exe, target, manifest["version"])
    print(f"Verified {target} {manifest['version']}", flush=True)
    return exe


def unpack_hd(source, work):
    """Check the flat catalog, hash and bundles before touching a player profile."""
    root = work / "HD"
    root.mkdir()
    with zipfile.ZipFile(source) as archive:
        for member in archive.infolist():
            name = member.filename
            require(re.fullmatch(r"vizard_hd_materials_[a-z0-9_.]+\.(json|hash|bundle)", name, re.I)
                    and not stat.S_ISLNK(member.external_attr >> 16), f"Invalid HD member: {name}")
            with archive.open(member) as src, (root / name).open("xb") as dst:
                shutil.copyfileobj(src, dst)
    catalogs = list(root.glob("*.json"))
    require(len(catalogs) == 1 and catalogs[0].with_suffix(".hash").is_file(), "Missing HD catalog or hash")
    ids = json.loads(catalogs[0].read_bytes())["m_InternalIds"]
    assets = {path.replace("\\", "/").split("/")[-1] for path in ids}
    for name in PLANETS:
        require(f"Mesh_{name}Material_HD.mat" in assets, f"Missing {name} in HD catalog")
    bundles = {name for name in assets if name.endswith(".bundle")}
    require(bundles and bundles == {p.name for p in root.glob("*.bundle")}, "HD bundle mismatch")
    return root


def models_path(target):
    home = Path.home()
    if target == "Windows":
        base = home / "AppData/LocalLow"
    else:
        base = Path(os.environ.get("XDG_CONFIG_HOME") or home / ".config") / "unity3d"
    return base / "Vizard/Vizard/Resources/CustomModels"


@contextmanager
def installed_hd(models, hd):
    """Only create new files. Leave the profile clean on failure, too."""
    models.mkdir(parents=True, exist_ok=True)
    require(not any(models.iterdir()), f"Use a clean player profile. Found files in {models}")
    with ExitStack() as cleanup:
        for source in hd.iterdir():
            dest = models / source.name
            with source.open("rb") as src, dest.open("xb") as dst:
                cleanup.callback(dest.unlink, missing_ok=True)
                shutil.copyfileobj(src, dst)
        yield


def linux_libraries(exe, output):
    for path in (exe, exe.parent / "UnityPlayer.so", linux_file_browser(exe)):
        result = subprocess.run(["ldd", path], text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                timeout=20)
        with (output / "libraries.txt").open("a") as handle:
            print(path.relative_to(exe.parent), result.stdout, file=handle)
        require(result.returncode == 0 and "not found" not in result.stdout,
                f"Unresolved Linux dependencies for {path.name}")


def check_log(text, log):
    problem = ERROR.search(text)
    if problem:
        raise RuntimeError(f"{problem.group()} in {log.name} ({log.parent.name})")


def log_text(log):
    return log.read_text(encoding="utf-8", errors="replace") if log.exists() else ""


@contextmanager
def player(exe, target, folder, *args):
    folder.mkdir()
    log = folder / "player.log"
    command = [exe, "-batchmode", "-logFile", log, "-screen-width", "800", "-screen-height",
               "600", *FLAGS[target], *args]
    with (folder / "stdout.log").open("wb") as stdout:
        child = subprocess.Popen(command, cwd=folder, stdout=stdout, stderr=subprocess.STDOUT)
        try:
            yield child, log
            require(child.poll() is None, f"Early player exit {child.returncode}")
            text = log_text(log)
            require(f"My platform is: {target}Player" in text.splitlines(), "Missing platform marker")
            check_log(text, log)
        finally:
            if child.poll() is None:
                child.terminate()
                try:
                    child.wait(timeout=8)
                except subprocess.TimeoutExpired:
                    child.kill()
                    child.wait()


def column(data):
    with Image.open(BytesIO(data)) as image:
        require(image.format == "PNG" and image.size == (256, 256), "Invalid color capture")
        rgb = image.convert("RGB")
        pixels = rgb.load()
        xs = [x for y in range(256) for x in range(256) if max(pixels[x, y]) > 30]
        require(100 < len(xs) < 20000, "Missing or implausibly large target")
        return sum(xs) / len(xs)


def length_prefix(n):
    return bytes([n]) if n < 128 else bytes([(n & 127) | 128]) + length_prefix(n >> 7)


def scheduled_image(exe, target, out, frames, planet=None):
    label = f"{planet}-playback" if planet else "playback"
    recording = out / (f"{planet} test.bin" if planet else "Two cubes test.bin")
    recording.write_bytes(b"".join(length_prefix(len(f)) + f for f in frames))
    expected = "InstrumentCamera1_256x256_1000000000.png"
    with player(exe, target, out / label, "-loadFile", recording) as (child, log):
        end = time.monotonic() + TIMEOUT
        while True:
            text = log_text(log)
            check_log(text, log)
            shots = re.findall(r"^Took screenshot to: (.+)\n", text, re.M)
            if shots:
                break
            require(child.poll() is None and time.monotonic() < end,
                    f"No scheduled playback image. Inspect {label}/player.log")
            time.sleep(0.2)  # [s]
        require(f"Playing back message file: {recording}" in text.splitlines(), "Wrong input file")
        shot = Path(shots[0])
        require(shot.name == expected and shot.is_file() and shot.parent.name == "Screenshots",
                "Wrong camera, timestamp or output path")
        data = shot.read_bytes()
        (out / f"{label}.png").write_bytes(data)
        if planet:
            check_material(text.partition("Took screenshot to: ")[0], planet, True)
        time.sleep(0.5)  # [s]
        require(log_text(log).count("Took screenshot to: ") == 1, "Repeated paused exposure")
        return data


def playback(exe, target, out, frames):
    x = column(scheduled_image(exe, target, out, frames))
    require(abs(x - 67) < 6, f"Playback target in wrong column {x}")
    print(f"Playback: one PNG at 1 s, target column {x:.1f}", flush=True)


def check_live_images(first, depth, last):
    center, moved = column(first), column(last)
    with Image.open(BytesIO(depth)) as image:
        require(image.format == "PNG" and image.size == (320, 192), "Bad depth format")
        r, g, b = image.convert("RGB").getpixel((160, 96))
        distance = 100 * (r / 255 + g / 255**2 + b / 255**3)  # [m]
    print(f"DirectComm: columns {center:.1f} -> {moved:.1f}, depth {distance:.3f} m", flush=True)
    require(abs(center - 127.5) < 3 and abs(moved - 188) < 5, "Wrong pose or stale image")
    # The target face is 24 m away less a 2 m half-width and 0.4 m camera offset.
    require(abs(distance - 21.6) < 0.1, "Wrong depth")


@contextmanager
def session(exe, target, folder):
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        address = f"tcp://127.0.0.1:{sock.getsockname()[1]}"
    with zmq.Context() as ctx, ctx.socket(zmq.REQ) as peer:
        peer.linger = 0
        peer.sndtimeo = 10000  # [ms]
        peer.connect(address)
        with player(exe, target, folder, "-directComm", address) as (child, log):
            def request(*parts):
                peer.send_multipart(list(parts))
                end = time.monotonic() + TIMEOUT
                while not peer.poll(250):  # [ms]
                    check_log(log_text(log), log)
                    require(time.monotonic() < end and child.poll() is None,
                            f"No response to {parts[0]!r}. Inspect {folder.name}/player.log")
                return peer.recv_multipart()

            def capture(number, name):
                reply = request(f"REQUEST_IMAGE_{number}".encode())
                require(len(reply) == 2, f"Unexpected image reply for {name}")
                size, payload = reply
                require(int.from_bytes(size, "big") == len(payload), "Bad image length")
                (folder.parent / (name + ".png")).write_bytes(payload)
                return payload

            def update(frame):
                require(request(b"SIM_UPDATE", b"", b"", frame) == [b"OK"], "Update rejected")

            require(request(b"PING") == [b"PONG"], "Missing PONG")
            yield update, capture, log


def live(exe, target, out, frames):
    with session(exe, target, out / "live") as (update, capture, _):
        require(len(frames) == 3, "Expected three live frames")
        update(frames[0])
        update(frames[1])
        first = capture(1, "center")
        depth = capture(2, "depth")
        update(frames[2])
        check_live_images(first, depth, capture(1, "moved"))


def check_material(text, planet, hd):
    loaded = f"Mesh_{planet}Material_HD(Clone)" in text.splitlines()
    require(loaded == hd, f"{planet} HD material expected={hd}, loaded={loaded} at first exposure")


def planet_live(exe, target, out, frames, planet, hd):
    label = f"{planet}-hd" if hd else f"{planet}-standard"
    with session(exe, target, out / label) as (update, capture, log):
        update(frames[0])
        update(frames[1])
        first = capture(1, label)
        check_material(log_text(log), planet, hd)
        if not hd:
            return first
        time.sleep(1)  # [s] Allow settling only after the immediate exposure.
        update(frames[2])
        return first, capture(1, f"{planet}-settled")


def compare_atmosphere(planet, standard, first, settled, scheduled):
    # Same geometry and thresholds as Tests/Acceptance/live.py. At four radii
    # with a 50 degree vertical field of view the limb is 71 pixels from center.
    radii = [(x - 127.5)**2 + (y - 127.5)**2 for y in range(256) for x in range(256)]

    def mask(inner, outer):
        low, high = inner**2, outer**2
        return Image.frombytes("L", (256, 256), bytes(255 * (low < r < high) for r in radii))

    disk, sky, limb = mask(0, 50), mask(85, 256), mask(62, 74)

    def mean(image, mask):
        return sum(ImageStat.Stat(image, mask).mean) / 3

    def decode(data, label):
        with Image.open(BytesIO(data)) as image:
            require(image.format == "PNG" and image.size == (256, 256), f"Invalid {planet} image")
            rgb = image.convert("RGB")
        brightness = mean(rgb, disk) - mean(rgb, sky)
        require(brightness >= 20, f"Missing centered {planet} in {label}. Disk minus sky: {brightness:.2f}")
        # Unity's magenta shader error can also produce a bright, stable disk.
        surface = ImageStat.Stat(rgb, disk)
        r, g, b = surface.mean
        require(not (min(r, b) > 200 and g < 30), f"Magenta shader error on {planet}")
        require(max(surface.stddev) >= 2 and min(surface.median) < 250,
                f"Missing {planet} surface detail in {label}")
        return rgb

    reference = decode(settled, "settled HD")

    def difference(data, label):
        return mean(ImageChops.difference(decode(data, label), reference), limb)

    contrast = difference(standard, "standard")
    drift = difference(first, "first live")
    playback_drift = difference(scheduled, "first playback")
    metrics = (f"{planet} limb vs settled HD: standard {contrast:.2f}, "
               f"first live {drift:.2f}, first playback {playback_drift:.2f}")
    print(metrics, flush=True)
    require(contrast >= 8 and max(drift, playback_drift) <= 2, f"Missing or delayed HD atmosphere: {metrics}")


def decode_frames(scene, key):
    return [base64.b64decode(f, validate=True) for f in scene[key]]


def exercise(exe, target, out, models, hd):
    scene = json.loads((HERE / "scene.json").read_text())
    require(not models.exists() or not any(models.iterdir()), f"Use an empty CustomModels folder: {models}")
    playback(exe, target, out, decode_frames(scene, "playback"))
    live(exe, target, out, decode_frames(scene, "live"))
    planets = scene["planets"]
    controls = {}
    failures = []
    for name in PLANETS:
        try:
            frames = decode_frames(planets[name], "live")
            controls[name] = planet_live(exe, target, out, frames, name, False)
        except Exception as error:
            error.add_note(f"{name} standard control")
            failures.append(error)
    with installed_hd(models, hd):
        for name, standard in controls.items():
            try:
                scheduled = scheduled_image(exe, target, out, decode_frames(planets[name], "playback"), name)
                frames = decode_frames(planets[name], "live")
                first, settled = planet_live(exe, target, out, frames, name, True)
                compare_atmosphere(name, standard, first, settled, scheduled)
            except Exception as error:
                error.add_note(f"{name} HD atmosphere")
                failures.append(error)
    if failures:
        raise ExceptionGroup("Atmosphere checks failed", failures)


def compare_linux_graphics(exe, out, models, hd):
    """Keep each run independent and report all failures on the same runner."""
    failures = []
    original = FLAGS["Linux"]
    try:
        for label, flags in (("OpenGL", original), ("Automatic", []), ("Vulkan", ["-force-vulkan"])):
            print(f"Checking Linux graphics: {label}", flush=True)
            folder = out / label
            folder.mkdir()
            FLAGS["Linux"] = flags
            try:
                exercise(exe, "Linux", folder, models, hd)
                print(f"PASS: Linux {label}", flush=True)
            except Exception as error:
                error.add_note(f"Linux graphics: {label}")
                failures.append(error)
    finally:
        FLAGS["Linux"] = original
    if failures:
        raise ExceptionGroup("Linux graphics checks failed", failures)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--target", choices=TARGETS, required=True)
    parser.add_argument("--archive", type=Path, help="Use a local ZIP with the same trusted hash")
    parser.add_argument("--hd-archive", type=Path, help="Use a local copy of the pinned HD materials ZIP")
    parser.add_argument("--compare-linux-graphics", action="store_true",
                        help="Also run Linux with automatic graphics selection and forced Vulkan")
    parser.add_argument("--check-only", action="store_true", help="Check packaging without launching")
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.compare_linux_graphics and args.target != "Linux":
        parser.error("--compare-linux-graphics requires --target Linux")
    out = args.output.resolve()
    out.mkdir(parents=True)
    print(platform.platform(), platform.machine(), FLAGS[args.target], flush=True)
    with tempfile.TemporaryDirectory() as work:
        exe = unpack(args.target, args.archive, Path(work), out)
        hd_name = f"Vizard_HD_Materials_{args.target}.zip"
        hd_zip = verified_archive(hd_name, args.hd_archive, Path(work), out, "Assets/")
        hd = unpack_hd(hd_zip, Path(work))
        if not args.check_only:
            require(sys.platform == {"Windows": "win32", "Linux": "linux"}[args.target],
                    "Use the native runner for this platform")
            if args.target == "Linux":
                linux_libraries(exe, out)
            if args.compare_linux_graphics:
                compare_linux_graphics(exe, out, models_path(args.target), hd)
            else:
                exercise(exe, args.target, out, models_path(args.target), hd)
            print("PASS: archives, scheduled playback, live color and depth, Earth/Mars/Venus HD atmospheres")


if __name__ == "__main__":
    main()
