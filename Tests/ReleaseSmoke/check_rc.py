# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Exercise the exact desktop RC ZIP on an ephemeral runner. No Unity editor needed."""
import argparse
import base64
from contextlib import contextmanager
import hashlib
from io import BytesIO
import json
import os
import platform
from pathlib import Path
import re
import socket
import stat
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
import zipfile

from PIL import Image
import zmq

HERE = Path(__file__).resolve().parent
BASE = "https://hanspeterschaub.info/bskFiles/"
TARGETS = {
    "Windows": ("Vizard_Windows64-rc.zip", "Vizard/Vizard.exe", "UnityPlayer.dll", "StandaloneWindows64"),
    "Linux": ("Vizard_Linux-rc.zip", "Vizard_Linux/Vizard.x86_64", "UnityPlayer.so", "StandaloneLinux64"),
}
FLAGS = {"Windows": ["-force-d3d11", "-force-driver-type-warp"],
         "Linux": ["-force-glcore"], "OSX": []}
MAX_DOWNLOAD = 1024**3  # [bytes] Current compressed players are below 200 MiB.
TIMEOUT = 90  # [s]
ERROR = re.compile(r"\b\w*Exception:|Native Crash Reporting|Missing Script|Shader error|"
                   r"DllNotFound|EntryPointNotFound|unsupported shader|Parsing failed|"
                   r"Failed to initialize graphics|Timed out loading the HD atmosphere|^\[Error\]", re.I | re.M)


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


def unpack(target, source, work, output):
    name, relative, library, build_target = TARGETS[target]
    manifest = json.loads((HERE / "candidate.json").read_text())
    if source is None:
        source = work / name
        download(name, source)
    with source.open("rb") as f:
        digest = hashlib.file_digest(f, "sha256").hexdigest()
    (output / "sha256.txt").write_text(f"{digest}  {name}\n")
    require(digest == manifest["sha256"][name], f"Wrong candidate for {target}: {digest}")
    root = work / "Vizard Release Candidate"
    extract(source, root, relative, target == "Linux")
    exe = root / relative
    data = exe.parent / "Vizard_Data"
    required = [exe, exe.parent / library, data / "Managed/Assembly-CSharp.dll",
                data / "Managed/Assembly-CSharp-firstpass.dll", data / "StreamingAssets/aa/catalog.json"]
    if target == "Linux":
        require(os.access(exe, os.X_OK), "Player cannot execute after unzip")
        required.extend([data / "Plugins/libFileBrowser.so",
                         data / "MonoBleedingEdge/x86_64/libmonobdwgc-2.0.so"])
    else:
        required.append(exe.parent / "MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll")
    for item in required:
        require(item.is_file() and item.stat().st_size > 0, f"Missing {item.name}")
    settings = json.loads((data / "StreamingAssets/aa/settings.json").read_bytes())
    require(settings["m_buildTarget"] == build_target, "Wrong Addressables platform")
    # Unity serializes its version string with a little-endian length prefix.
    version = manifest["version"].encode()
    require(len(version).to_bytes(4, "little") + version in (data / "globalgamemanagers").read_bytes(),
            "Wrong player version")
    print(f"Verified {target} {manifest['version']} {digest}", flush=True)
    return exe


def linux_libraries(exe, output):
    for path in (exe, exe.parent / "UnityPlayer.so", exe.parent / "Vizard_Data/Plugins/libFileBrowser.so"):
        result = subprocess.run(["ldd", path], text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                timeout=20)
        with (output / "libraries.txt").open("a") as handle:
            print(path.name, result.stdout, file=handle)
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


def playback(exe, target, out, frames):
    recording = out / "Two cubes test.bin"
    recording.write_bytes(b"".join(length_prefix(len(f)) + f for f in frames))
    expected = "InstrumentCamera1_256x256_1000000000.png"
    with player(exe, target, out / "playback", "-loadFile", recording) as (child, log):
        end = time.monotonic() + TIMEOUT
        while True:
            text = log_text(log)
            check_log(text, log)
            shots = re.findall(r"^Took screenshot to: (.+)\n", text, re.M)
            if shots:
                break
            require(child.poll() is None and time.monotonic() < end,
                    "No scheduled playback image. Inspect playback/player.log")
            time.sleep(0.2)  # [s]
        require(f"Playing back message file: {recording}" in text.splitlines(), "Wrong input file")
        shot = Path(shots[0])
        require(shot.name == expected and shot.is_file() and shot.parent.name == "Screenshots",
                "Wrong camera, timestamp or output path")
        data = shot.read_bytes()
        (out / "playback.png").write_bytes(data)
        x = column(data)
        require(abs(x - 67) < 6, f"Playback target in wrong column {x}")
        time.sleep(0.5)  # [s]
        require(log_text(log).count("Took screenshot to: ") == 1, "Repeated paused exposure")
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


def live(exe, target, out, frames):
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        address = f"tcp://127.0.0.1:{sock.getsockname()[1]}"
    with zmq.Context() as ctx, ctx.socket(zmq.REQ) as peer:
        peer.linger = 0
        peer.sndtimeo = 10000  # [ms]
        peer.connect(address)
        with player(exe, target, out / "live", "-directComm", address) as (child, log):
            def request(*parts):
                peer.send_multipart(list(parts))
                end = time.monotonic() + TIMEOUT
                while not peer.poll(250):  # [ms]
                    check_log(log_text(log), log)
                    require(time.monotonic() < end and child.poll() is None,
                            f"No response to {parts[0]!r}. Inspect live/player.log")
                return peer.recv_multipart()

            def capture(number, name):
                reply = request(f"REQUEST_IMAGE_{number}".encode())
                require(len(reply) == 2, f"Unexpected image reply for {name}")
                size, payload = reply
                require(int.from_bytes(size, "big") == len(payload), "Bad image length")
                (out / (name + ".png")).write_bytes(payload)
                return payload

            require(request(b"PING") == [b"PONG"], "Missing PONG")
            require(len(frames) == 3, "Expected three live frames")
            for frame in frames[:2]:
                require(request(b"SIM_UPDATE", b"", b"", frame) == [b"OK"], "Update rejected")
            first = capture(1, "center")
            depth = capture(2, "depth")
            require(request(b"SIM_UPDATE", b"", b"", frames[2]) == [b"OK"], "Motion update rejected")
            check_live_images(first, depth, capture(1, "moved"))


def exercise(exe, target, out):
    scene = json.loads((HERE / "scene.json").read_text())
    for key, test in (("playback", playback), ("live", live)):
        test(exe, target, out, [base64.b64decode(f, validate=True) for f in scene[key]])


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--target", choices=TARGETS, required=True)
    parser.add_argument("--archive", type=Path, help="Use a local ZIP with the same trusted hash")
    parser.add_argument("--check-only", action="store_true", help="Check packaging without launching")
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    out = args.output.resolve()
    out.mkdir(parents=True)
    print(platform.platform(), platform.machine(), FLAGS[args.target], flush=True)
    with tempfile.TemporaryDirectory() as work:
        exe = unpack(args.target, args.archive, Path(work), out)
        if not args.check_only:
            require(sys.platform == {"Windows": "win32", "Linux": "linux"}[args.target],
                    "Use the native runner for this platform")
            if args.target == "Linux":
                linux_libraries(exe, out)
            exercise(exe, args.target, out)
            print("PASS: archive, scheduled playback, live color and depth")


if __name__ == "__main__":
    main()
