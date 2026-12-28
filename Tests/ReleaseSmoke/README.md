# Windows and Linux release candidate checks

Run [Vizard release candidates](../../.github/workflows/vizard-release-smoke.yml)
before replacing the public downloads. Two independent GitHub-hosted jobs exercise
the packaged players with synthetic scenes and the public HD materials for
each platform. They need no Unity Editor, Basilisk build or private test data.

## Release procedure

1. Build the desktop players. Copy the two distribution ZIPs under the RC names
   below without recompressing them. Set the version and SHA-256 values in
   [candidate.json](candidate.json) from the **local build** and commit the
   manifest on the revision you will test. Refresh it after every rebuild.
   Both jobs also fetch the corresponding published HD archive from
   `https://hanspeterschaub.info/bskFiles/Assets/` using the names
   `Vizard_HD_Materials_Windows.zip` and `Vizard_HD_Materials_Linux.zip`.
   Keep the HD checksums pinned unless the approved materials change.
   The script rejects redirects and mismatched downloads before extraction.
2. Upload only the two candidate files to the following URLs. Keep the existing
   release files and download links in place. These URLs are publicly accessible.

   - `https://hanspeterschaub.info/bskFiles/Vizard_Windows64-rc.zip`
   - `https://hanspeterschaub.info/bskFiles/Vizard_Linux-rc.zip`

3. In GitHub, open **Actions → Vizard release candidates → Run workflow**.
   Select the reviewed branch with the correct manifest. GitHub requires
   [the workflow file on the default branch](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow)
   to offer manual runs. The workflow has read-only repository access and no
   publishing step. For Linux graphics diagnostics, select **Also test
   automatic graphics selection and Vulkan on Linux**. This reuses the same
   downloads on the same runner, adding two runs to the OpenGL check.
   Inspect the graphics device in each run's player logs. Any failed run
   fails the job, even if the other backends pass.
4. Require both jobs to pass. Open the per-platform artifacts for the PNGs,
   player logs, both checksums and Linux library report. Check the logged
   graphics device. Save the run link with the release results. Artifacts are
   requested for 14 days, including available diagnostics on failure.
   A graphics initialization failure or timeout leaves rendering unverified.
5. After these checks and the [macOS suite](../Acceptance/README.md) pass, publish
   the same ZIPs without recompressing them. For a public beta, replace
   `-rc.zip` with `-beta.zip` and leave the official downloads in place.
   For an official release, replace `-rc.zip` with `.zip`. Verify the public
   downloads against the local hashes and keep the earlier release for rollback.

## Coverage

- Both jobs check the archive layout, Mono runtime, embedded version of the
  application, and Addressables build target. Windows Server 2025 requests
  [Direct3D 11 WARP](https://docs.unity3d.com/6000.0/Documentation/Manual/PlayerCommandLineArguments.html).
  Ubuntu 24.04 checks execute permission and shared libraries, then runs OpenGL
  with [Xvfb](https://manpages.ubuntu.com/manpages/noble/man1/xvfb-run.1.html)
  and [Mesa llvmpipe](https://docs.mesa3d.org/drivers/llvmpipe.html).
- Playback opens a path with spaces. The first camera must write one 256 × 256
  PNG at 1 s. The target should appear near column 67 and the paused image
  must not repeat during the observation window.
- A loopback DirectComm client exchanges PING/PONG and sends three updates.
  The color target moves from column 127.5 to about 188. A second camera
  returns a 320 × 192 depth image with center depth 21.6 ± 0.1 m.
- For Earth, Mars and Venus, a fixed camera looks toward the planet from four
  radii. Each job captures a standard image before installing any HD assets.
  With the catalog installed, separate player launches exercise the first
  scheduled image at 1 s and the first DirectComm image. The relevant
  material must be logged before the scheduled write and by the first live
  reply. After the live capture, the harness waits one second and sends a
  third update for a settled reference.
- For each planet, inspect `*-standard.png`, `*-playback.png`, `*-hd.png`
  (first live) and `*-settled.png`. Each must show a centered disk against
  a dark sky. Across the limb (62–74 pixels from center), the mean absolute
  RGB difference from the settled image must be at most 2 levels for both
  first captures and at least 8 for the standard image, on a 0–255 scale.
  Comparing on the same runner avoids relying on identical graphics drivers.
  Inside a 50-pixel radius, at least one color channel must have a standard
  deviation of 2 levels or more and at least one channel must have a median
  below 250. This rejects white disks even if the rim or a foreground object
  adds contrast.
  A failed planet check leaves the other planets enabled for diagnosis.
- The harness checks for crashes, missing replies and selected shader and
  plug-in errors. It stops only the player it launched. The jobs use
  `-batchmode` with graphics enabled and time out after 15 minutes.

These checks do not cover user-initiated shutdown, interactive file dialogs,
other custom assets, hardware drivers, performance or VR. Linux uses Vizard's
built-in playback chooser. The archive and dependency checks still verify
`libFileBrowser.so` in `Vizard_Data/Plugins/AnyCPU` (Unity 6.3) or
`Vizard_Data/Plugins` (Vizard 2.4.1).

## Local verification

Use Python 3.12 with the Pillow and pyzmq versions pinned in the workflow.
From the repository root, run the harness tests without a network or player.

```sh
python -B -m unittest discover -s Tests/ReleaseSmoke -v
```

For a native run, use a disposable user profile and a new output folder.
The player writes settings and screenshots under the current account.
The harness requires an empty or absent `CustomModels` directory and removes
its own HD files on exit. Use the same system packages as the workflow.
Omit `--archive` or `--hd-archive` to download that ZIP. Add `--check-only`
to verify both packages on macOS without launching a player, modifying a
profile or running Linux dependency checks. Linux archives require `unzip`.
For `--compare-linux-graphics`, also install `libvulkan1` and
`mesa-vulkan-drivers` on Ubuntu.

```powershell
python Tests/ReleaseSmoke/check_rc.py --target Windows --archive Vizard_Windows64-rc.zip --hd-archive Vizard_HD_Materials_Windows.zip --output windows-results
```

```sh
LIBGL_ALWAYS_SOFTWARE=1 GALLIUM_DRIVER=llvmpipe xvfb-run -a \
    python Tests/ReleaseSmoke/check_rc.py --target Linux --archive Vizard_Linux-rc.zip --hd-archive Vizard_HD_Materials_Linux.zip --output linux-results
```

[scene.json](scene.json) contains three synthetic VizMessage frames for each
scene and mode, encoded in base64. To regenerate them, use the [acceptance test
environment](../Acceptance/README.md) with a matching Basilisk build next to
the Vizard checkout and run `python -B Tests/ReleaseSmoke/make_fixture.py`.
The jobs read the checked-in fixture directly.
