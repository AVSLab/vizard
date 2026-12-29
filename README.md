Vizard Overview:
===================================
Vizard is the companion visualization application for the Basilisk spacecraft simulation framework. The purpose of Vizard is to provide an intuitive way to view the results of a simulation scenario. Vizard creates only the objects (spacecraft and celestial bodies), actuators, and instruments included in the scenario while providing some visual tools (orbit lines, pointing vectors, keep out/in cones, etc) to allow the user to evaluate the current results displayed. 


This repository contains the open source Unity Vizard project and documentation and supports building Vizard applications for MacOS, Windows, and Linux platforms. 

VizardUnityProject
-----------------------------------------------------------
Vizard's Unity project.

Cloning Vizard
---------------------------------
1. **Clone Vizard.** Install [Git LFS](https://git-lfs.com/) before cloning so Git
   downloads the textures and models. Check out the branch or tag you want to build.
2. **Match the editor to the checkout.** Use the `m_EditorVersion` in
   [ProjectVersion.txt](VizardUnityProject/ProjectSettings/ProjectVersion.txt).
   Vizard 2.5 uses **Unity 6.3 LTS (6000.3.31f1)**.
3. **Install the editor.** Install [Unity Hub](https://unity.com/download), open the
   [Unity 6000.3.31f1 release page](https://unity.com/releases/editor/whats-new/6000.3.31f1)
   and select **Install**. A local Mono build on macOS needs only the editor.
   Add the appropriate build support modules for other targets, such as Windows
   or Linux (Mono) or Mac (IL2CPP). The macOS player requires macOS 12 (Monterey) or later.
4. **Open the project.** In Unity Hub, choose **Projects > Add > Add project from disk**
   and select the `VizardUnityProject` folder. Open it with the matching editor and
   let Unity restore the packages from the manifest and lock file.
5. **Load the startup scene.** Search for `VizardStartupScene` in the Project window
   and double-click the scene.
6. **Import TextMesh Pro resources if prompted.** Select **Import TMP Essentials**.
   You can skip **TMP Examples & Extras**. If text resources are missing, select
   **StartUpCanvas > Panel > VersionText** in the Hierarchy to open the importer.
7. **Test playback.** Press **Play**. In the Game window, choose **Playback**,
   click **Browse…**, select a Basilisk `.bin` recording and click **Start visualization**.
8. **Optional C# tools.** Visual Studio and JetBrains Rider offer Unity integration.

Spacecraft reflections
---------------------------------
Choose **File > Settings > Main Camera > Spacecraft Reflections** to set the local rendering
quality. **Off** stops the capture. **Low**, **Medium** (default) and **High** use 256, 512
and 1024 pixels per cubemap face, respectively. The setting is saved locally with your
preferences. Unity quality levels that disable real-time probes also disable this control.

In a Basilisk script, set `viz.settings.spacecraftReflectionQuality` to `0` (Off),
`1` (Low), `2` (Medium) or `3` (High). Omit the setting or use `-1` to keep the
saved preference. The recording sets the initial quality without changing that
preference. Changes in the dropdown during playback take priority and are saved.

In a close-up, one probe follows the focused spacecraft and its articulated parts. It replaces
the probes embedded in individual spacecraft models and switches off in wider views. Built-in,
downloaded, GLB and OBJ models use the same capture. The shader and material determine how
much of the reflection is visible. A smooth solar cell shows a sharper horizon than a rough one.

For a metallic surface, the material's base color tints the reflection. In a GLB model,
use a neutral gray base color or texture to preserve the reflected colors. Adjust metallic
and roughness in the panel material to control its appearance. In Unity, BSKSat uses
[`Photovoltaic.mat`](VizardUnityProject/Assets/BSKSat/Photovoltaic.mat)
and the 3U and 6U CubeSats share
[`ReflectiveSolarPanel.mat`](VizardUnityProject/Assets/Resources/Materials/Spacecraft/ReflectiveSolarPanel.mat).
Both materials use neutral gray by default.

Pause on the sunlit side of a planet and orbit the camera until a panel reflects the horizon
toward you. Allow several frames for the probe to refresh after a seek. The probe captures
celestial bodies and their rings. It excludes spacecraft, orbit lines, labels, links, camera
frustums, reaction wheel graphics and quad maps. Quad maps retain their previous visibility
in the main and instrument cameras.

Brighten spacecraft shadows
---------------------------------
Use **File > Settings > General > Brighten Spacecraft Shadows** to see detail on
the dark side of a spacecraft. The default of `0` leaves the lighting unchanged.
Try `0.25` on a backlit model. The slider reveals the surface's own colors and
textures on the side facing away from the Sun, in cast shadows and during
eclipse. The effect fades as sunlight rises above the surface and reaches zero
at about 20 degrees. Directly lit surfaces and the planet keep their brightness.
Cast shadows follow the current shadow quality and heliocentric shadow limit.

The control works with lit GLB materials, OBJ models and built-in spacecraft.
Authored GLB and OBJ lights and dedicated reflective panels on built-in models
keep their original appearance.

Set `viz.settings.spacecraftShadowBrightness` from `0.0` to `1.0` in Basilisk
or use `-1` to keep the viewer's preference. You can change the slider during
playback, even while paused or viewing sprites.

Planet glow
---------------------------------
**File > Settings > General > Planet Glow** scales the sunlight reflected onto
spacecraft by nearby planets and moons. It works in local views while tracking
a spacecraft or an attached part. Vizard uses each body's color, apparent size
and illuminated phase. If the recording omits the Sun, Vizard estimates the phase
and brightness using the scene's fallback directional light. Include the Sun
for lighting based on the simulated Sun position.

To see the effect, pause near a sunlit planet and look at the spacecraft's
shaded surfaces facing the planet. The slider leaves direct sunlight, ambient
lighting and spacecraft reflection quality unchanged.

Set `viz.settings.planetshineMultiplier` in Basilisk to a value from `0.0` (off)
through `1.0` (normal, the factory default) to `2.0` (double). Fractional values
are supported. Omit the setting or use `-1.0` to keep the saved preference.
The recording applies the multiplier at launch. Moving the slider takes
priority and saves your choice.

Sunlight in heliocentric view
---------------------------------
Each visible spacecraft uses parallel rays from its own direction to the Sun. Vizard
uses the physical BSK positions for the light direction, distance attenuation and
eclipses, even when the display enlarges spacecraft or planets. The main camera
applies this lighting to opaque and cutout Standard, OBJ and glTF PBR surfaces.
Unlit, blended and other custom shaders keep their native rendering.

Choose **File > Settings > Main Camera > Heliocentric Shadow Limit** to set the
maximum number of spacecraft with detailed self-shadows. The default is **10**.
The tracked spacecraft gets a 1024 × 1024 map. Remaining slots go to the largest
visible models, with 512 × 512 maps. **Off** keeps independent solar directions.
Sprites, eclipsed vehicles and objects smaller than a pixel in radius do not use
a shadow slot. Choose mesh display to see surface lighting. Attached effectors
share their parent’s map. Separate spacecraft do not cast shadows on one another
in this view. The spacecraft and planet views retain their existing scene shadows.

Set `viz.settings.heliocentricShadowLimit` to `0` (Off), `1`, `4`, `10`, `16`
or `32` in Basilisk. Omit it or use `-1` to keep the saved preference.
The three rendering options are independent. Each supplied value applies
at launch, and manual changes during playback take priority.

Spacecraft orbit lines and ground tracks
----------------------------------------
Hover over a sprite to preview the spacecraft name. Right-click the spacecraft
or its sprite, or Control-click on macOS. Select **Osculating orbit**,
**True trajectory**, **Osculating ground track** or **True ground track**.
Select **Show**, **Hide**, **Follow fleet** or **Use script**. Each **View**
switch hides and restores its category without losing individual selections.
Viewer choices persist across seeks. **Use script** restores the current sample.

Hovering, opening the menu and double-clicking to focus all use a minimum
sprite selection diameter of 12 display points. Direct hits take priority.
In a gap, the closest visible sprite within reach wins. The temporary name
leaves the recorded labels, status text and sprite sizes unchanged.

In Basilisk, set `showOsculatingOrbitLine`, `showTrueTrajectoryLine`,
`showOsculatingGroundTrack` and `showTrueTrajectoryGroundTrack` on each
`viz.scData[i]`. Use 1 to include a line, -1 to exclude it or 0 to follow
the fleet. If a category starts off, its first explicit inclusion enables
just the selected spacecraft. The fleet settings still choose the reference
frames. In `scenarioOrbitLineVisibility.py`, seek past 15 minutes to watch
two 3D imaging satellites swap line types among 100 gray markers.

For a surface view, try Basilisk's `scenarioAsteroidArrival.py` with the
asteroid bundle installed. Pause at **04:09:20** and switch between
**View > True Trajectory Ground Tracks** and **View > Osculating Ground Tracks**.
The first shows the recorded path over Bennu. The second predicts the path
from the current orbit. Both markers follow the terrain as the body rotates.
For a close pass, go to **01:09:58:00.0** in spacecraft view and zoom in.
Both lines scale with Bennu so you can still see the terrain between passes.

Vizard uses the reference sphere until a usable shape loads. For irregular
models, the first visible track requests a single radial map shared by all
spacecraft. It uses the outermost intersection along each body-fixed ray,
so overhangs can hide recessed surfaces. The map is independent of the
camera and is replaced when you change the model. Devices without floating
point blending or asynchronous GPU readback keep the spherical projection.

Live object labels
---------------------------------
Right-click a spacecraft, sprite or ground marker. Open **Label** if the menu
also lists orbit lines. Choose **Always show**,
**Always hide**, **Follow group** or **Use script**. If a spacecraft has
generic sensors, click the heading to cycle through them. Hover over a marker
to read its name when its group is off. A label stays hidden when the object
is occluded or the script explicitly hides the label.

Basilisk can set `showLabel` on each spacecraft, location or generic sensor
(1 shows, -1 hides, 0 follows the group). Set `sc.displayLabel` for a custom
title and `sc.statusText` for live telemetry. Set either to `""` to clear it.
Viewer choices override visibility until **Use script** is selected. Seek to
45 seconds in `scenarioDynamicLabels.py` to see a fault, a battery reading
and one station among 6,000 ground targets.

Model size
---------------------------------
In **File > Settings > General > Model Size**, enter `0.5` for half the
factory size or `2.0` for twice that size. **Reset** returns one row to
`1.0`. Hover over **× default** to see the distance per scene unit.
These settings leave Spacecraft View and sprite sizes unchanged.

In Basilisk, use `viz.settings.spacecraftPlanetViewSizeFactor` for spacecraft
in Planet View. In Solar System View use `spacecraftHelioViewSizeFactor`
for spacecraft and `celestialBodyHelioViewSizeFactor` for celestial bodies.
Omit a factor or assign `None` to keep a saved preference. An explicit
`1.0` selects the factory size for that scenario. Recordings and saved
preferences still store absolute scales. For example, a legacy
`spacecraftSizeMultiplier` of `2.0` appears as `0.4` in the panel.

In `scenarioOrbitLineVisibility.py`, try changing **Spacecraft in Planet View**
from `2.0` to `1.0`. The two imagers shrink while the gray markers stay the same size.

Spacecraft sprites
---------------------------------
To keep one spacecraft as a sprite at every desktop zoom level, set
`viz.scData[i].alwaysShowAsSprite = True` in Basilisk. This works even with
`viz.settings.showSpacecraftAsSprites = -1` for a fleet of 3D models.
The default `False` follows the fleet setting. You can change the flag
during a run. Orbit lines and labels retain their own settings, and
instrument cameras still use the 3D model.

In **File > Settings > Sprites**, move the slider beside **Spacecraft sprites**
to resize the fleet (1–20, default 5). Each step adds three display-scaled pixels.
Basilisk can set `viz.settings.spacecraftSpriteSize` for the fleet, use
`setSprite(..., size=10)` for one spacecraft, or send `spriteStyle(..., size=20)`
during a run. Omitting size from a new style restores the fleet size.

Select spacecraft and choose an outline color,
width in screen pixels and independent fill and outline rates in Hz. Apply the
style to override the recording or choose **Use script** to resume its updates.
**Allow blinking** is a global preference. Playback pauses show steady colors.

Basilisk's `scenarioSpriteObservation.py` demonstrates priority and observation
age. Double-click a sprite to see its edge color and blink rate on the 3D
model. Double-click another visible marker to switch spacecraft.

The optional `SpriteStyle` message contains a complete appearance for a
geometric sprite. A missing message keeps the last sample in the current run.
The original sprite string remains available to older players.

Spacecraft outlines
---------------------------------
Use `vizSupport.modelOutline("springgreen", width=2)` in `modelOutlineList`
to highlight a 3D spacecraft without changing its materials. The width is
0–8 display-scaled pixels. Set `blinkHz` for a pulse or use
`modelOutline(useSpriteEdge=True)` to follow the current sprite edge.
For live updates, connect a `VizModelOutlineMsg` through `modelOutlineInMsgList`.
Writing `modelOutline()` clears it.

The desktop viewer draws visible, depth-writing model surfaces only. The
outline is off by default and excluded from sensor and reflection cameras.
Try `scenarioSpriteObservation.run(showModels=True)` with recording enabled
to compare bskSat and Aura at 1, 2 and 4 pixels.

Spacecraft appearance by view and mission legends
--------------------------------------------------
In **File > Settings > Sprites**, switch **Spacecraft sprites** or
**Show 3D model outlines** for the current desktop view. A recording
can set either switch separately for `spacecraftView`, `planetView`
and `helioView`. Each switch stays global unless a view overrides it.

Try the new `scenarioSatelliteMesh` recording. Double-click a spacecraft
to inspect its 3D model without an outline. Neighbors appear as sprites.
Double-click Earth to return to the outlined fleet. Blue and orange
links connect neighbors in each plane, green links connect the two planes,
and yellow pulses trace the current transfer.

The **MeshSat** legend shows alignment and the active route. Drag it to
move it, click **–** to minimize it or use the notification button to
restore it. The legend updates during playback and seeking.

Choosing a data source
---------------------------------
Vizard opens on **Playback**. Click **Browse…** or the filename field to
choose a Basilisk `.bin` recording. Hover over the name to check the full
path, then click **Start visualization**.

For a running simulation, switch to **Live**. On the same computer, use
`tcp://localhost:5556` with **Receive & reply** for two-way communication
or `tcp://localhost:5570` with **Receive only** for a broadcast. Change the
host and port if your simulation uses different settings. Select **Live
display** to see the scene or **No display** to run without drawing it.
Click **Connect**.

Switching tabs keeps your entries. Only the visible tab is used to start.
Use **Tab** and **Shift+Tab** to move between controls and **Return** to
activate the focused control. From the socket field, **Return** connects.

Desktop interface size
---------------------------------
Resize the window or move it between displays. Vizard uses the display's
scale to keep the menus at a consistent size. On Linux the scale is an
estimate based on the reported display density.

Open **File > Settings > General > Interface** and choose **Menu and panel size**.
Try **125%** for larger text. Vizard remembers the percentage for future
simulations. Use **Reset** to return to **100%**. The startup panel always
uses **100%** and follows the display's scale.
On macOS, use **Command +**, **Command −** and **Command 0** to enlarge,
reduce or reset the interface. Use **Ctrl** on Windows and Linux.
These shortcuts work in the simulation and leave the startup panel,
camera, spacecraft sprites and scene label sizes alone.

In a narrow window, open **More…** for items such as **Skybox**. Scroll
inside a long menu to reach the last commands. Submenus open beside the
selected row, on the right when space allows. If neither side has room,
the submenu replaces the menu. Playback controls can wrap to two rows.
A dialog that cannot fit shrinks until it fits. The macOS minimum window
size is 640 × 480 points.

A recording with an explicit `customGUIReferenceHeight` above 300 still
uses window-relative sizing. Choose a percentage to override it for that
session. Select **Script** to restore the recording's setting.

Starting a live simulation
---------------------------------
When launched with `-directComm` or `-opNavMode` (also `-opNav` or `-noDisplay`), Vizard keeps
the socket open until the first simulation frame arrives or you quit. You can start Vizard
before Basilisk. A connection started from the GUI waits ten seconds for the first frame,
including when **No display** is selected. If it times out, you can retry from the startup screen.

Recordings and late joins
---------------------------------
We recommend **Vizard 2.5 or later** for compact recordings and streams
from Basilisk 2.14. Vizard 2.4 may combine thruster groups or lose storage
labels after the first frame. Existing recordings need no conversion.

Open a Basilisk `.bin` file as usual. Its first frame describes the spacecraft,
celestial bodies and mounted devices. Later frames can carry just the changing
values for each device. For example, a reaction wheel keeps the same spin axis
while its speed and torque change. Vizard uses the setup when you seek or save
a shorter replay. Older files that repeat the geometry still work. When you
trim a recording in which devices appeared late, Vizard uses the setup in
effect at the start of the clip.

For a broadcast, choose **Receive only**. Basilisk repeats the setup every
two seconds of wall time by default, so you can join after the simulation
starts. If the first packet is marked `requiresSetup`, the startup panel
waits up to ten seconds for the full scene, even for a spacecraft with no
devices. If the wait times out, resume the simulation or restore the
two-second default for `viz.broadcastSettingsSendDelay`, then reconnect.
Older senders can still start after three seconds if the available data
includes all required device mounts. You can rewind or save a clip starting
at the first buffered sample. The next setup supplies missing locations,
map regions, sprite styles and outlines. Event dialogs keep their original times.

When recording and broadcasting together, Basilisk keeps these periodic
copies out of the file. **Receive & reply** gets setup when the run starts.

Reusing a live scene
---------------------------------
You can keep Vizard open between Basilisk runs with the same scene. Keep the spacecraft and celestial
bodies in the same order with the same names, model keys and parent relationships. Preserve the number
of each device and shape type on each spacecraft, along with the camera IDs and their parents.
Keep reaction wheels in the same order with the same mounting positions, spin axes, speed limits
and torque limits. On each setup, keep thruster mounts, directions, tags and maximum thrust
unchanged. Keep coarse sun sensor mounts, boresights, fields of view, group IDs and measurement
limits unchanged as well. You can change initial conditions, camera parameters and telemetry
such as wheel speeds, torques, thrust and sensor readings. Telemetry may omit cameras between setups.
Each live update must include a timestamp with finite elapsed time, three finite components for
each position and velocity, and three finite attitude components per spacecraft. A celestial body
may omit its rotation or send a nine-component finite matrix. Each supplied camera must
include a positive width and height in pixels, three position components and three orientation
components. If a camera update is rejected, the last valid camera configuration stays active.

Vizard rejects incompatible updates before adding them to playback history and shows the reason in
the console. DirectComm also sends the reason to Basilisk. A broadcast viewer waits for a compatible
update with settings before resuming. Restart Vizard to load a different scene or to clear the history
between runs.

Updating the protobuf bindings
---------------------------------
Basilisk owns `src/utilities/vizProtobuffer/vizMessage.proto`. Edit it there and rebuild
`vizInterface` to regenerate its C++ and Python bindings. Preserve field numbers and wire
types. For the three lighting settings, omission keeps the saved preference and zero
switches the feature off. Use the generated `Has…` properties in C# or `HasField` in Python.

Run these commands from the Vizard repository root with
[protoc 37.1](https://github.com/protocolbuffers/protobuf/releases/tag/v37.1).
Set `bsk` to the Basilisk checkout that matches the Vizard branch.

```sh
bsk=../basilisk
dir=VizardUnityProject/Assets/Protobufs
cp "$bsk/src/utilities/vizProtobuffer/vizMessage.proto" "$dir/"
protoc --version  # libprotoc 37.1
protoc -I "$dir" --csharp_out="$dir" vizMessage.proto
perl -pi -e 's/[ \t]+$//' "$dir/VizMessage.cs"
python3 Tests/Acceptance/check_schema.py --basilisk "$bsk"
```

The standalone check compares both source files, including comments, and ignores
platform line endings. The [acceptance suite](Tests/Acceptance/README.md) runs the same
check before loading recordings. Run PlayMode and acceptance tests after regeneration.

When upgrading the runtime, keep the C# generator and runtime on the same release.
Vizard uses `lib/netstandard2.0/Google.Protobuf.dll` from
[Google.Protobuf 3.37.1](https://www.nuget.org/packages/Google.Protobuf/3.37.1).
Replace the DLL in `VizardUnityProject/Assets/Plugins`, keep its Unity metadata and
include `Google.Protobuf.LICENSE.txt` with the player. Existing plugins supply
`System.Memory` and `System.Runtime.CompilerServices.Unsafe`.

Running Vizard tests
---------------------------------
Open **Window > General > Test Runner**, select **PlayMode**, and choose **Run All** or select a single
test or suite. No scene setup or running Basilisk process is needed.

- `TestMessageList` checks buffering, frame traversal, and seeking.
- `ProtobufCompatibilityTests` checks legacy playback, explicit zeros, unknown fields, truncated frames and live replies.
- `TestOrbitVectorMath` covers coordinate transformations, orbital calculations, and osculating orbit sampling.
- `TestTruePathTrajectory` covers all five trajectory modes, including the Hill, velocity, and inertial frames.
- `OsculatingOrbitLineTests` checks projected curvature, spacing, and the past and future arcs across views and open orbits.
- `GroundTrackOsculatingTests` and `GroundTrackTruePathTests` check rotating and stationary bodies, paused model changes, live appends and run boundaries. `GroundTrackSurfaceTests` checks GPU projection, nested transforms, face seams and missing surfaces.
- `LiveSimulationStartupTests` checks the startup scene, fixed startup size, tab selection, saved live options, file and socket retries, command-line startup and broadcast settings.
- `DesktopInterfaceTests` checks display changes, zoom, legacy recordings, the Settings prefab, Skybox selection under More, submenu placement and playback layout. For a hardware check, move the same window from a Retina display to a standard one and back. Check that text stays sharp, menus remain reachable and the selected percentage stays the same.
- `LiveSceneCompatibilityTests` checks live scene reuse, rejected updates, console warnings and broadcast recovery.
- `LiveSocketTests` checks idle waits, delivery after a timeout, reply retries and DirectComm shutdown.
- `SpriteStyleTests` covers playback history, overrides, rendering and outline thickness.
- `SubSocketTests` uses a local NetMQ publisher to check message delivery and verify that broadcast
  retries preserve custom topics and register each required topic once.
- `BroadcastEventDialogTests` checks receive-only dialogs, late trainer settings, and repeated replies.
- `MainCameraViewTests` checks camera tracking, view transitions and reflection controls, shared coverage and quad map exclusion.
- `ImportedMaterialTests` checks OBJ materials, shader variants and runtime GLB import.
  The `DracoTriangle.glb` fixture requires Draco compression and has no uncompressed fallback.
- `AtmosphereLoadingTests` uses in-memory materials and real Unity Addressables callbacks to check texture
  selection and atmosphere activation on Earth, Mars and Venus. Use the optional HD bundle for visual checks.

The playback tests use the two recordings in `VizardUnityProject/Assets/Tests/TestMessageFiles`.
With the Unity Editor executable on your path, run the full suite from the repository root.

```sh
Unity -batchmode -projectPath "$PWD/VizardUnityProject" -runTests -testPlatform PlayMode \
    -testResults "$PWD/VizardUnityProject/Logs/playmode-results.xml"
```

To run one suite, add a filter such as `-testFilter TestTruePathTrajectory`.
For the separate manual depth check, open `ScriptsAndDepthMapTestScene`, press Play, and click **Run Depth Map Test**.

For macOS release candidates, see the [automated acceptance tests](Tests/Acceptance/README.md).
They run the standalone player against the external PreReleaseTestSuite recordings and
can also check live Basilisk OpNav and scene behavior in an isolated diagnostic build.

For Windows and Linux, run the manual [release candidate checks](Tests/ReleaseSmoke/README.md)
in GitHub Actions. They verify the two staged ZIPs and exercise file playback,
DirectComm, color and depth capture on the target operating systems.

Building a Vizard Application with the Unity Editor
---------------------------------
1. In the Unity Editor, open the Build panel (File>Build Profiles)
2. Select the desired target platform from the left-hand list. Note: If the platform you wish to build for is not listed, return to the Unity Hub and install support for the desired platform.
3. Confirm that the VizardStartupScene and the VizardMainScene are checked in the Scene List (right panel). If not:
   1. Select "Scene List" from the left-hand panel.
   2. In the Scene tab, enable both scenes by checking their boxes.  
5. Click "Build" or "Build And Run" to build the app at the location you select. (Note that the first build for each target platform will take a long time as Unity compiles shaders for the platform. Subsequent builds will be much faster. Rebasing the project on a newer release of the Unity Editor will incur the long shader compiles as well.)
6. Note: Users of the Vizard Application will have to install any desired optional Vizard Addressables bundles locally on their machine. They will not be included in the built application.

Optional: Install Crosstales File Browser PRO
---------------------------------
Vizard includes a basic file browser. For native file dialogs, install
[Crosstales File Browser PRO](https://assetstore.unity.com/packages/tools/utilities/file-browser-pro-98713)
from the Unity Asset Store.

1. Exit Play mode and choose **Window > Package Management > Package Manager**.
2. Select **My Assets > File Browser PRO** and import the whole package.
   Close the **FB PRO** panel when it opens.
3. Under **Edit > Project Settings > Player**, add `USE_NATIVE_FILE_BROWSER`
   to **Scripting Define Symbols** and select **Apply**.
4. Press **Play** and then **Select** to test the native dialog.

Some versions of `FileBrowserEditor.cs` use the deprecated `EditorUtility.InstanceIDToObject`
to draw a Hierarchy icon. This warning only affects the editor extension.

Optional: Install HD Materials and other optional Vizard Addressables bundles assets
---------------------------------
The atmosphere shader materials available for Earth, Mars, and Venus are available as part of the Vizard_HD_Materials bundle at:

   https://avslab.github.io/basilisk/Vizard/VizardDownload.html
   
1. Download any optional Vizard Addressables asset bundles from the above webpage. Important: They are platform-specific, so take care to download the correct version for your machine.
2. Unzip the downloaded archive and install the four files contained in the bundle into the  ~/Vizard/Resources/Custom Models/ directory on your machine. Note that the files must be installed at the root level of that directory to be found by Vizard.
   
   **Windows path:**
   
   `C:/Users/user_name/AppData/LocalLow/Vizard/Vizard/Resources/CustomModels`

   **Linux path:**
   
   `/home/user_name/.config/Unity3d/Vizard/Vizard/Resources/CustomModels`

   **MacOS path:**
   
   `/Users/user_name/Library/Application Support/Vizard/Vizard/Resources/CustomModels`

4. Repeat for any additional Vizard Addressable bundles desired.

Optional: Configure Vizard for Virtual Reality (Windows Only)
---------------------------------
Vizard has been configured to run with the Unity Open XR packages and is currently in use with Meta Quest 2 and Quest 3 headsets. The Meta Horizon Link application must be installed on your Windows machine and your Quest headset must have developer mode enabled. 

To enable the Virtual Reality implementation of Vizard in the Vizard Unity Project:
1. Open VizardUnityProject in the Unity Editor.
2. **Check the XR packages.** Choose **Window > Package Management > Package Manager** and select **In Project**.
   Unity restores XR Interaction Toolkit, XR Plugin Management and OpenXR Plugin from the project manifest.
3. **Enable OpenXR in XR Management Plugin**
    1. Open the Project Settings panel (Edit>Project Settings)
    2. Select "XR Plug-In Management" in the left-hand list.
    3. Check the "OpenXR" option in the list of Plug-in providers.
    4. Confirm that "Initialize XR on Startup" is enabled above the list of Plug-in providers.
4. **Add the VIZARD_OPENXR compile argument**
    1. Select the "Player" settings in the left-hand list of the Project Settings panel.
    2. Scroll down to the Scripting Define Symbols in the Player Settings. Click the + button and type "VIZARD_OPENXR" into the newly added space. Click "Apply".
5. **Add VizardVR_MainScene to Scene List**
    1. Open the Build Profiles panel (File>Build Profiles).
    2. Select "Scene List" from the left-hand list.
    3. In the Scene List tab, check the "Scenes/VizardVR_MainScene" checkbox. Optional: Disable the 2D main scene by unchecking "Scenes/VizardMainScene".
6. **Connect Quest headset**
    1. Open the Meta Horizon Link app.
    2. Connect your Quest headset to your machine via physical cable (preferred) or Bluetooth and enable the Link. The headset should display a white waiting room.
    3. Press Play on the Unity Editor on your desktop. You will need to navigate selecting a playback file or connecting a live Basilisk simulation from the Editor window on your desktop. File selection is not currently available inside the Quest headset in Vizard. 
