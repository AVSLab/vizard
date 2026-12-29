# Vizard pre-release checks for macOS

Run this suite against a built macOS player before distributing a candidate.
It complements the [Unity Play Mode tests](../../README.md#running-vizard-tests).
The tests use local recordings, GPU rendering and optional live Basilisk scenarios.

## Check the schema

Before loading the Python bindings, both `prepare.py` and `run.py` check that
Vizard's `vizMessage.proto` matches the Basilisk source, including comments.
The check reports a diff on failure. To run it alone on any platform with
Python 3, use the following command from the Vizard repository root.

```sh
python3 Tests/Acceptance/check_schema.py --basilisk ../basilisk
```

The default path is the sibling `basilisk` checkout. No Unity installation,
compiled bindings or recordings are required for this check. See
[updating the bindings](../../README.md#updating-the-protobuf-bindings) to sync changes.

## Run the suite

From the repository root, set `originals` to the **unpacked directory** containing
`postProcessingTest1.bin`. For a Finder alias, use **Show Original** to get the
real path. Set `editor` to your Unity installation. Keep paths with spaces quoted.

```sh
originals="/path/to/PreReleaseTestSuite"
editor="/Applications/Unity/Hub/Editor/6000.3.31f1/Unity.app/Contents/MacOS/Unity"
results="$(mktemp -d /private/tmp/vizard-acceptance.XXXXXXXX)"
py="../basilisk/.venv/bin/python"
"$py" -B Tests/Acceptance/prepare.py \
    --suite "$originals" --output "$results/prepared" &&
"$py" -B Tests/Acceptance/run.py \
    --suite "$results/prepared" --output "$results/release" --unity "$editor" --scenes --opnav &&
"$py" -B Tests/Acceptance/run.py \
    --suite "$originals" --output "$results/negative" --negative
```

With the 34 listed recordings and an existing profile, expect 117 release checks
in `release/Summary.md` and seven separate regression checks in `negative/Summary.md`.
Use the same candidate for both runs. If needed, pass `--app` to both invocations
of `run.py` and `--basilisk` to all three commands.

Use a new output directory for each run. The runner prints its location and returns a
nonzero status for any findings. Read `Summary.md` before interpreting the exit status.

| Option | Behavior |
| --- | --- |
| `--suite` | Required. Unpacked external recordings, associated models, textures and reference images. |
| `--output` | Required. New directory outside both checkouts, the app, the suite and Vizard's profile. |
| `--app` | Defaults to `../vizardBuilds/Vizard.app` relative to the Vizard checkout. |
| `--basilisk` | Defaults to the sibling `../basilisk` checkout. Use its Python environment. |
| `--scenes` | Build a temporary test player and drive 30 scenes, including four reference captures. |
| `--unity` | Full path to the Editor executable, e.g. `/Applications/Unity/Hub/Editor/6000.3.31f1/Unity.app/Contents/MacOS/Unity`. Defaults to the project's version in Unity Hub. |
| `--opnav` | Exercise DirectComm on a private loopback port and run nine live Basilisk OpNav scenarios serially on local TCP port 5556. |
| `--negative` | Test only the original findings. Run separately from `--scenes` and `--opnav`. |

In the release run, omit `--scenes` and `--opnav` for the recording scan, profile startups, playback
checks and scheduled Earth image only. No Unity Editor is needed for those checks.

### Inputs

- Use a Mac with Metal and a local, non-VR Mono build of Vizard. Install the HD
  materials and the model catalogs used by the suite, including the asteroid,
  EMM and MAX assets. Each player gets a private home and copies of installed
  catalogs and bundles. The fresh-profile case starts without them. The existing
  profile case runs only if `VizardPersistentSettings.bin` is present, using a copy.
- Use Python 3.10 or newer with NumPy, Pillow and the protobuf runtime supported by
  your Basilisk build. The runner uses the generated `src/utilities/vizProtobuffer/vizMessage_pb2.py`.
  Build Basilisk with `vizInterface` enabled. Live tests additionally require
  `opNav`, the Basilisk test dependencies and the version of `test_bskTestOpNav.py`
  that validates live camera exposures. Use normal Python assertions. The live
  process reuses the Basilisk support data cache and may fetch missing kernels.
  Both `--scenes` and `--opnav` need `pyzmq`. To keep Basilisk
  untouched, use `"$py" -m pip install --target "$results/packages" pyzmq`
  and `export PYTHONPATH="$results/packages${PYTHONPATH:+:$PYTHONPATH}"`
  before running the suite.
- Keep the relative paths in [recordings.txt](recordings.txt) and the directories
  `testRelPath`, `TestImages_postProcessingTest1` and
  `TestImages_twoInstCams_DepthRenderRateOn2nd10ns`. The scanner includes additional
  unpacked `.bin` files. It reports any missing required file. ZIP archives are ignored.
  Keep the external suite, commercial assets and run outputs outside this repository.
  The approved gold BSKSat depth reference is tracked separately in Git LFS.
- For `--scenes`, use a licensed Unity Editor matching the project's major and
  minor version, Git LFS assets and several GB of free space. Build the candidate
  from the same project revision. The diagnostic build checks the version string
  and locked package versions. Record the actual build commit separately if the
  checkout has moved. The runner also expects these local Basilisk recordings.

```text
examples/_VizFiles/scenarioBasicOrbit_UnityViz.bin
examples/_VizFiles/scenarioAsteroidArrival_UnityViz.bin
examples/mujoco/_VizFiles/scenarioAsteroidLanding_UnityViz.bin
examples/mujoco/_VizFiles/scenarioSimpleDocking_UnityViz.bin
```

The full Bennu recording in Basilisk and the older Ryugu recording in the suite
share a filename. Keep both in their original directories.

### Preparing the historical recordings

Keep the originals unchanged. Allow several GB for a separate suite. The
[preparation script](prepare.py) copies the recordings, reference images and
relative model assets into a new directory. It changes five copies only.

| Recording | Change in the positive copy | Expected behavior on the original |
| --- | --- | --- |
| `planetOBJCustomColor.bin` and `planetOBJReq0WeirdScale4.bin` | Substitute Basilisk's local Itokawa OBJ, material and texture for the unavailable HIFI model. | Report both the missing OBJ and the failed import for each recorded path. |
| `scenarioAsteroidArrival_UnityViz.bin` (Ryugu) | Keep all 18,321 complete messages and omit the incomplete final payload. | Detect the exact short payload and log the parse error and recovery. |
| `scenarioDeployingSolarArrays_UnityViz.bin` | Keep all 2,118 complete messages and use Basilisk's local triangular panel OBJ. | Detect the short payload and log the parse error and recovery. Also report the missing panel if the original absolute path is absent. |
| `quadrupleMOIMST.bin` | Use four synthetic unit axes from Basilisk's `scenarioMomentumDumping.py` and zero mount positions. Preserve the recorded wheel speeds and torques. | Identify all four invalid wheel mounts by index and skip them. |

Use the synthetic mounts for playback testing only. The original physical
geometry is unknown. The substitute Itokawa model tests import and scaling
without reproducing the exact appearance of the HIFI mesh.

[fixtures.json](fixtures.json) pins the five original and prepared files and
the four model assets by SHA-256. Preparation checks message counts and the
two partial payload lengths before publishing the directory. If a hash changes,
review the input and the resulting data before updating the manifest.

The negative run checks two scanner results and five player logs against the
originals. Missing or unexpected diagnostics, a crash or a timeout fail the
run. Passing the originals to the regular release run still reports the
historical findings.

## Interpreting results

| Exit after a completed run | Meaning |
| --- | --- |
| 0 | All requested checks passed. |
| 1 | A check failed, timed out or could not run. See `failures.log`. |
| 2 | At least one check needs review and no check failed. |

A usage error can also exit with 2. A completed run writes `Summary.md` and
`results.json`, including the checkout revisions, app assembly digest and enabled
stages. `results.csv` is updated after every check. Each stage counts its own
checks. A truncated recording can appear in both the scan and playback findings.
The live stage counts as one check and lists individual scenarios in `live/opnav.log`.
Inspect the individual logs and PNGs in the results directory. They may contain
local paths and scenario data.

### What is covered

- **Recording and playback.** Decode every length-delimited message and check
  for a timestamp. Launch the supplied app in batch mode for each recording.
  Check Metal and file acknowledgement, observe the next three seconds and
  report selected diagnostics. For the paired color and depth recording, allow
  up to 15 additional seconds for HD loading. Require both images at the first
  100 ms sample and check that Earth's HD material loaded before the color
  image. Check camera IDs, unique timestamps and schedule divisibility in the
  two render-rate recordings. Their sampled times are multiples of both
  periods, so they cannot demonstrate the rate ratio.
  Startup success alone says nothing about later playback.
- **Imported materials.** After checking the deployed solar panels, the player
  renders a test surface under uniform ambient light. Both glTF material
  workflows must respond to occlusion strength and retain their surface tint,
  texture and opacity when brightening spacecraft shadows. Self-lit OBJ materials
  at 50% opacity must produce half-intensity red in both the metallic and
  specular workflows. The specular test also loads a normal map.
  These checks catch shader variants stripped from standalone builds.
- **Camera cadence.** The diagnostic player selects ten samples of a temporary
  copy at 100 ms intervals and returns to sample 5. It waits for the first color
  image before seeking to avoid canceling an exposure during HD loading.
  The first camera must write on every visit and the second only at 5, 10 and
  the return to 5. The checker
  counts individual write events during each pause, including overwritten files.
  With `--scenes`, the diagnostic build overlaps the scans and ordinary
  startup checks. Scheduled and live camera checks run after the build finishes
  so the shader compiler does not compete with HD material loading.
- **Scheduled Earth capture.** In a temporary copy of `postProcessingTest1.bin`,
  set the recording interval to 85.4 s. Compare the app's first scheduled image
  against the original reference. The scene states and timestamps are preserved.
- **Diagnostic scenes.** While the installed player checks run, Unity builds a
  disposable copy containing [AcceptanceProbe.cs](AcceptanceProbe.cs) and the
  depth-test scene. The editor settings and dependency pins apply to that copy
  only. If the optional native file browser prefab is installed, the copy enables
  the browser. The probe exercises controllers and reads Unity state. The driver
  requires matching case completion, successful exit and a minimum assertion count.
  Prepared suites add five checks. They verify both Itokawa meshes and dimensions,
  the yellow material, the 20 attached solar panel meshes, the final intact Ryugu
  and array samples, and the synthetic wheel displays and thrusters. The Ryugu
  and Bennu cases have distinct IDs and output directories despite sharing a filename.
  Never distribute the diagnostic build.
- **Station links.** Use a generated Earth relay and a 0.25 m antenna offset.
  At the 500 km limit, a half-turn reverses which side of the cutoff the antenna
  occupies. Check the displayed endpoints, line and material colors, labels,
  hiding and rewind across a zoom transition. A 4 m cube halfway along the
  400 km station link must block the far receiver in both views. Move it 5 m
  sideways, require both links and rewind to confirm the obstruction returns.
  Also check an obstruction 50 m away and an unrelated antenna trigger.
- **Broadcast.** Launch a receive-only viewer through its startup controls.
  A private loopback XPUB socket waits for both subscriptions before sending
  sparse telemetry, a setup and one numbered event. Check a single delivery
  and panel without a trainer. Change choices during pause, close the panel,
  then restart with a locked panel and check that stale controls disappear.
- **Docking.** At approach, contact and separation, focus and zoom on each
  hub, pick it with the production raycast and compare renders with and without
  its mesh. Repeat picking with an overlapping inertial-axis collider.
  For a separate controlled shadow check, use opaque materials,
  a directional light and four Unity units per meter. Compare the target with
  and without shadows cast by the other hub and check shadow range restoration.
- **Formation and tracks.** Compare the deputy and its actual history endpoints
  with recorded inertial offsets when changing chief and back. Check the
  osculating epoch and endpoint and change each line's reference independently.
  Seek both ways through the LEO and GEO transitions with dense and sparse
  colors. Check the hyperbolic track against the initial Earth-relative direction.
- **History.** Build a 160-sample, two-run sequence using the quad map
  and station recordings. Seek through a bounded file buffer, export 91 samples
  across the restart and reopen the subset and a paused still. Replay the
  sequence over DirectComm, compress while paused and verify the retained
  selection, last camera sample, restart boundaries, overlays and trajectory strips.
- **Orbit visibility.** At Bennu message 748, the probe isolates near and far
  sections of the existing actual and osculating lines in both spacecraft and
  planet views. Render each section with and without Bennu to count occluded
  pixels. The center of the disk must hide the far arc and show the near arc.
  Repeat for both ground tracks and check that the markers coincide about
  264.1 m from Bennu's center. Ground-track vertices include extra samples
  over rough terrain, so the test selects the near and far arcs by direction.
  At message 6114, zoom in and out while paused in spacecraft view. As the
  camera crosses 1 km from Bennu, both strokes must stay at 1% of the
  displayed radius.
  A separate 6U circular orbit checks 201 points along the first two degrees
  against an analytic projection with a half-pixel tolerance. With playback paused,
  the camera then pans at a range of 1,800 m. The point where the past and
  future arcs meet must stay within half a pixel of the spacecraft center
  throughout the pan.
- **Image comparisons.** The probe waits for the Earth HD material before taking
  its explicit captures. These assess settled rendering. Rapid cold seeks remain
  a separate test. For `twoInstCams_DepthRenderRateOn2nd10ns`, camera 2 at
  message 12007 (1200.7 s) uses the [gold BSKSat depth reference](references/BSKSat-gold-depth-12007.png)
  captured in Vizard 2.5.0b3 on macOS with Metal. The new geometry changes the
  silhouette and the distance to the visible surfaces. The shared suite retains
  the original reference for 2.4 and supplies all color references.
  Compare mean absolute RGB differences on a 0–255 scale and
  decoded depth on a 0–1 scale. Initial review limits are 2.0 RGB levels and
  0.001 normalized depth, based on the reference Mac. The runner also flags a flat
  output for a nonflat reference and a color mismatch worse than an all-black
  image. Inspect outliers on the same GPU with matching assets before accepting
  any reference changes.
- **Occupied DirectComm port.** Reserve a private loopback port and start Vizard on it.
  Check that Vizard reports the bind failure and can quit without a forced shutdown.
- **DirectComm recovery.** Wait twelve seconds after the initial handshake to verify
  that the command-line listener stays open past the GUI's ten-second deadline.
  Submit a two-spacecraft scene, then an incompatible one-spacecraft setup.
  Check the mismatch reason and blocked input, image and sparse update requests.
  Send a valid restart on the same connection and verify input resumes and the
  rendered target moves to the opposite side of the frame.
- **First live images.** Both DirectComm and headless OpNav capture color,
  depth and color from two camera resolutions. A moving target checks frame
  selection, the 21.6 m surface distance and the restored color camera.
  Separate sessions use Earth, Mars and Venus data from the solar-system
  recording. Compare the first planet limb with a settled exposure and a
  separate run without catalogs. The initial limits are at most 2 RGB levels
  of drift and at least 8 levels of HD-to-standard contrast on the reference Mac.
  Inside a 50-pixel radius, at least one color channel must have a standard
  deviation of 2 levels or more and at least one channel must have a median
  below 250. This rejects white disks even if the rim or a foreground object
  adds contrast.
- **Live OpNav.** Use Basilisk's own stop-time, camera ID, timestamp and PNG checks
  against the supplied player. Two cameras at ten exposures in each of nine
  scenarios give 180 images. This checks valid delivery and decoding. It does
  not compare each navigation image with a reference.

### Follow-up from the 2.4 checklist

| Test group | Automated evidence | Still check manually |
| --- | --- | --- |
| Startup and file selection | Fresh and copied profile startup, reload and subset reopen | Native picker, cancel, keyboard focus and upgrade from an actual older profile |
| Cameras and trajectories | Earth target, chief changes and relative endpoints, unnamed craft, landing targets, docking selection and shadows, actual and osculating toggles, planet-to-spacecraft angle | Occlusion from additional angles, relative path shape, dashed arcs, reflections, shadows, scale and smooth camera motion |
| Ground tracks and markers | LEO and GEO Earth–Moon transitions, sparse colors, open hyperbolic arcs, arc lengths, rewind, station links and label visibility | Other inclinations, trajectory history colors, fading and visible near-side pixels |
| Sensors, panels and maps | Sensor readings, HUD counts, label changes, hidden states, rejected map IDs, subset persistence | Panel controls, alert tray, labels and visual alignment on effectors |
| Large files | Seek forward and back through 522,388 messages and switch files twice | Extended memory use, Saturn's rings and panel responsiveness |
| Models and cameras | Import diagnostics, scheduled writes, pixel depth test and five image comparisons | Material appearance, cold loading, visible DirectComm and multi-client broadcast |

The three BackwardSlashTest recordings must register the relative teddy bear OBJ
and report a successful import under the original Windows-style path.

## Maintaining the checks

Run the runner's unit tests independently, without Unity or the recordings.

```sh
../basilisk/.venv/bin/python -B -m unittest discover -s Tests/Acceptance -v
```

For a new required recording, add its path to the manifest. For a behavioral
case, update the dispatch in `AcceptanceProbe.cs` and the matching entry in
`scenes.py`. Verify the actual message numbers, the assertion count and a
failure case. Go To is one-based and saved subset indices are zero-based.
Keep the probe outside `VizardUnityProject/Assets` so production players never
include the test driver.

Runtime imports can use combinations of material properties absent from every
scene in the project. Unity 6.3 can strip these combinations even when the
shaders are in **Always Included Shaders**. Three shader variant collections
in `Assets/Resources/Materials/Spacecraft` retain the forward lighting and
shadow passes used by the Built-In Render Pipeline.

- `GltfPbr` covers both glTFast PBR workflows, including occlusion, texture
  transforms, emission, normal maps, surface maps and the four alpha modes.
- `ObjMetallic` and `ObjSpecular` cover the two Standard shaders with opacity,
  emission, normal maps and the corresponding metallic or specular maps.

When adding a new material keyword, update the combinations for each affected
pass and the corresponding cases in `ImportedMaterialTests.RuntimeMaterialVariantsArePreserved`.
Keep the keywords in each entry sorted alphabetically so Unity can find the
variant. Check the rendered result in the standalone player.
