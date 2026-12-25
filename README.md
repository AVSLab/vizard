Vizard Overview:
===================================
Vizard is the companion visualization application for the Basilisk spacecraft simulation framework. The purpose of Vizard is to provide an intuitive way to view the results of a simulation scenario. Vizard creates only the objects (spacecraft and celestial bodies), actuators, and instruments included in the scenario while providing some visual tools (orbit lines, pointing vectors, keep out/in cones, etc) to allow the user to evaluate the current results displayed. 


This repository contains the open source Unity Vizard project and documentation and supports building Vizard applications for MacOS, Windows, and Linux platforms. 

VizardUnityProject
-----------------------------------------------------------
Vizard's Unity project.

Cloning Vizard
---------------------------------
1. **Install the Unity Hub.** If not installed on your machine, in your web browser visit:
   
   https://cloud.unity.com/home/organizations/20066127084220/onboarding/post-download?locale=en&code=-FhAVEDtYJJ3vkdQlLptMQ012f&locale=en&session_state=37b2476116825f76831f9c6ebdad70ce7aad257405100dd0b5febc21cabe2f37.714TivAMP2dGdXHX_L5osA004f

   and follow their instructions to install the Unity Hub for your platform on your machine.
2. **Install the Unity6000.0.68f1 LTS editor on your machine.** Vizard is currently based on this Unity Editor version.
   1. In the Unity Hub, click "Installs" on the left side of the panel to see the Installs tab.
   2. Click the "Install Editor" button on the top right.
   3. Click the "Archive" tab at the top of the panel. Click the "download archive link" to go to the Unity Archive website.
   4. On the Unity download archive, make sure Unity 6 is selected and then select "LTS" from the row of options below.
   5. Scroll down to the 6000.0.68f1 (released Feb 18, 2026) and click Install to the right. 
   6. A dialog box will ask to "Open Unity Hub?", click the "Open Unity Hub" button.
   7. Select the desired Unity Editor for your platform. 
   8. A panel will open with "Install Unity 6.0 (6000.0.68f1)" at the top. There will be a list of additional installation options. Select any of the additional downloads shown that are desired. Items to consider:
      - Visual Studio Code
      - Linux Build Support (Mono)
      - Mac Build Support (IL2CPP)
      - Windows Build Support (Mono)
    9. Click Install to have Unity Hub install the Editor and all additional download options. 
    
3. **Check-out the master branch and clone the Vizard repository.** Note that Vizard uses git lfs for texture and model files (see the .gitattributes file for specifics) and cloning will pull down the necessary git lfs files. 
      
6. **Open the Vizard Unity Project.**
   1. Start the Unity Hub.
   2. In the Unity Hub panel, click the "Add" dropdown (top right) and select "Add Project From Disk".
   3. Navigate to inside the Vizard>VizardUnityProject directory and click the "Open" button on the file browser.
   4. In the Unity Hub project list, click on the newly added project to open it.
      (Note: If your installation Unity6000.0 does not match the repository's last used version, the Unity Editor will ask you to confirm opening the project in a non-matching editor, click Yes)
7. **Load the VizardStartupScene in the Unity Editor.** Once the VizardUnityProject has finished importing, type "VizardStartupScene" in the Editor Project search bar (bottom center). Double-click on the VizardStartupScene Unity asset shown in the results to open the scene in the Hierarchy (top left).
8. **Install TMP Essentials Unity Package.** After completing starting the project, click inside the hierarchy and open the StartUpCanvas>Panel>VersionText. This will help force the Unity Editor to pop up the "TMP Importer" panel. Click the "Import TMP Essentials" button to add TextMeshPro UI asset support to the project. After the TMP Essentials have installed, you can close the panel (TMP Examples & Extras and not necessary and can be skipped).
9. **Test local installation.** Press the Play button at the top center of the Unity Editor and in the Game screen, use the "Select" button to navigate to a Basilisk scenario .bin file to confirm successful installation.
10. **Optional: Install C# IDE.** A C# IDE is recommended for script editing. Both Visual Studio and JetBrains Rider have optional packages to support Unity Development. 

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

Starting a live simulation
---------------------------------
When launched with `-directComm` or `-opNavMode` (also `-opNav` or `-noDisplay`), Vizard keeps
the socket open until the first simulation frame arrives or you quit. You can start Vizard
before Basilisk. A connection started from the GUI waits ten seconds for the first frame,
including when **No Display** is selected. If it times out, you can retry from the startup screen.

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
- `GroundTrackOsculatingTests` checks live startup and ground tracks on rotating and stationary bodies.
- `LiveSimulationStartupTests` checks delayed command-line startup, GUI timeouts and retries, broadcast settings, and file playback.
- `LiveSceneCompatibilityTests` checks live scene reuse, rejected updates, console warnings and broadcast recovery.
- `LiveSocketTests` checks idle waits, delivery after a timeout, reply retries and DirectComm shutdown.
- `SubSocketTests` uses a local NetMQ publisher to check message delivery and verify that broadcast
  retries preserve custom topics and register each required topic once.
- `BroadcastEventDialogTests` checks receive-only dialogs, late trainer settings, and repeated replies.
- `MainCameraViewTests` checks camera tracking, view transitions and reflection controls, shared coverage and quad map exclusion.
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
1. If platform-native file browser support is desired, purchase the crosstales File Browser PRO asset from the Unity Asset store:
https://assetstore.unity.com/packages/tools/utilities/file-browser-pro-98713?_ga=2.91810076.784070175.1623179805-396823333.1600266143&_gl=1*1dgp1sa*_ga*Mzk2ODIzMzMzLjE2MDAyNjYxNDM.*_ga_1S78EFL1W5*MTYyMzI2NzQ0Ny44LjAuMTYyMzI2NzQ0Ny42MA..&utm_source=partnerize&clickref=1110l35YyIPA&utm_medium=affiliate&utm_campaign=unity_affiliate
2. In the Unity Editor, open the Package Manager (Window>PackageManager). Make sure the Editor is not in Play-mode.
3. In the PackageManager panel, click on "My Assets" in the list on the left side.
4. Click on "File Browser PRO"
5. In the right panel, click "Import 2024.1.1 to project" (or newer version, if available and desired)
6. In the "Import Unity Package" panel that opens, click the "Import" button (bottom right). Note: It is recommended you import the entire File Browser PRO package unless you are familiar with its contents.
7. The "FB PRO" panel will pop up. Close the FB PRO panel.
8. Open the Unity Player Settings by navigating to Edit>Project Settings. Click on "Player" in the left-hand list.
9. Scroll down to the Scripting Define Symbols in the Player Settings. Click the + button and type "USE_NATIVE_FILE_BROWSER" into the newly added space. Click "Apply".
10. Press Play in the UnityEditor and then "Select" to test the newly added platform native file browser.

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
2. **Install XR Packages** 
    1. Open the Unity Package Manager panel (Window>Package Manager).
    2. Select "Unity Registry" from left-hand list.
    3. In the list of available packages, select "XR Interaction Toolkit".
    4. In the information panel (right) showing the XR Interaction Toolkit package details, click "Install". 
    4. Next, in the list of available Unity Registry packages, select "XR Plug-In Management".
    5. In the information panel (right) showing the XR Plug-In Management package details, click "Install". 
    6. Close the Unity Package Manager.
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
