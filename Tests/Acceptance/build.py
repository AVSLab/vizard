# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Build the test-only macOS player in a disposable project, outside the checkout."""

import json
import os
from pathlib import Path
import plistlib
import re
import shutil
import subprocess

TOOLS = Path(__file__).resolve().parent
REPO = TOOLS.parents[1]
PROJECT = REPO / "VizardUnityProject"
# A clean import also reports unused legacy and SRP shaders from packages.
# Only check shaders used by Vizard's built-in rendering pipeline here.
UNSUPPORTED_MATERIAL = r"Shader Unsupported: '(?:Vizard/|glTF/Pbr)[^']+'"


def default_editor():
    version = (PROJECT / "ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[1]
    return Path("/Applications/Unity/Hub/Editor") / version / "Unity.app/Contents/MacOS/Unity"


def prepare(project, unity):
    """Use the selected patch editor and keep locked dependencies in the copy."""
    for folder in ("Assets", "Packages", "ProjectSettings"):
        shutil.copytree(PROJECT / folder, project / folder)

    info = plistlib.loads((unity.parents[1] / "Info.plist").read_bytes())
    version = info["CFBundleVersion"]
    version_file = project / "ProjectSettings/ProjectVersion.txt"
    expected = version_file.read_text().splitlines()[0].split()[1]
    if version.rsplit(".", 1)[0] != expected.rsplit(".", 1)[0]:
        raise ValueError(f"Use a Unity patch compatible with {expected}, got {version}")
    version_file.write_text(
        f"m_EditorVersion: {version}\n"
        f"m_EditorVersionWithRevision: {version} ({info['UnityBuildNumber']})\n"
    )

    # Patch editors can otherwise upgrade indirect registry dependencies on import.
    packages = project / "Packages"
    locked = json.loads((packages / "packages-lock.json").read_text())["dependencies"]
    manifest = packages / "manifest.json"
    config = json.loads(manifest.read_text())
    for name, entry in locked.items():
        if entry["source"] == "registry":
            config["dependencies"].setdefault(name, entry["version"])
    manifest.write_text(json.dumps(config, indent=2) + "\n")

    assets = project / "Assets"
    prefab = assets / "Plugins/crosstales/FileBrowser/Resources/Prefabs/FileBrowser.prefab"
    if prefab.is_file():
        settings = project / "ProjectSettings/ProjectSettings.asset"
        text = settings.read_text()
        section = text.split("  scriptingDefineSymbols:\n", 1)[1]
        line = re.search(r"^    Standalone: .*", section, re.MULTILINE).group()
        if "USE_NATIVE_FILE_BROWSER" not in line.partition(":")[2].strip().split(";"):
            settings.write_text(text.replace(line, line + ";USE_NATIVE_FILE_BROWSER"))

    (assets / "Editor").mkdir(exist_ok=True)
    shutil.copy2(TOOLS / "AcceptanceBuild.cs", assets / "Editor")
    shutil.copy2(TOOLS / "AcceptanceProbe.cs", assets)
    for checks in TOOLS.glob("*Checks.cs"):
        shutil.copy2(checks, assets)
    return {key: value["version"] for key, value in locked.items()}


def build(work, unity, log, version):
    """Return the new diagnostic player. Never sign or overwrite the supplied release."""
    if not unity.is_file():
        raise FileNotFoundError(f"Supply --unity with an installed Editor executable. Missing {unity}")
    project = work / "project"
    project.mkdir()
    locked = prepare(project, unity)
    app = work / "Vizard.app"
    subprocess.run(
        [unity, "-batchmode", "-projectPath", project, "-logFile", log, "-quit",
         "-executeMethod", "AcceptanceBuild.Run"],
        env=dict(os.environ, VIZARD_TEST_BUILD=str(app)), cwd=work, check=True, timeout=1800,
    )
    actual = json.loads((project / "Packages/packages-lock.json").read_text())["dependencies"]
    if {k: v["version"] for k, v in actual.items()} != locked:
        raise RuntimeError("Unity changed locked package versions")
    success = f"Acceptance build succeeded for {version}"
    output = log.read_text(errors="replace")
    unsupported = re.search(UNSUPPORTED_MATERIAL, output, re.I)
    if unsupported:
        raise RuntimeError(f"{unsupported.group()}. See {log}")
    if not app.is_dir() or success not in output.splitlines():
        raise RuntimeError(f"Diagnostic build incomplete. See {log}")

    # Unity can leave the copied native plug-ins unsigned on Apple Silicon.
    verify = ["codesign", "--verify", "--deep", "--strict", app]
    if subprocess.run(verify, capture_output=True).returncode:
        for name in ("draco_unity.bundle", "ProcessStart.bundle"):
            bundle = app / "Contents/PlugIns" / name
            if bundle.exists():
                subprocess.run(["codesign", "--force", "--sign", "-", "--timestamp=none", bundle], check=True)
        subprocess.run(["codesign", "--force", "--sign", "-", "--timestamp=none", app], check=True)
        subprocess.run(verify, check=True)
    return app
