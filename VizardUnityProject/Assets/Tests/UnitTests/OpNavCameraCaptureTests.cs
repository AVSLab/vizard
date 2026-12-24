/*
 ISC License

 Copyright (c) 2026, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

 Permission to use, copy, modify, and/or distribute this software for any
 purpose with or without fee is hereby granted, provided that the above
 copyright notice and this permission notice appear in all copies.

 THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
 WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
 MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
 ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
 WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
 ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
 OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

 */
#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using TMPro;
using UnityEngine.Rendering.PostProcessing;
using UnityEngine;
using VizProtobufferMessage;

/// <summary>Check the simulation state and actual pixels used on the first no-display request.</summary>
public class OpNavCameraCaptureTests : PlaybackTestFixture
{
    private sealed class CaptureScene : ScenarioSceneManager
    {
        public VizMessage Captured;
        internal override void CaptureOpNavImage(AtomicImageBuffer request) => Captured = MessageList.CurrentMessage;
    }

    private GameObject root;
    private Camera camera;
    private OpNavMainCameraController controller;
    private RenderTexture previousTarget;
    private (bool noDisplay, bool save, bool mostRecent) previousStream;
    private bool previousAtmosphere;
    private double previousCameraRange;

    [SetUp]
    public void SetUpCapture()
    {
        previousStream = (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit, DataManager.DisplayMostRecentMessage);
        DataManager.InNoDisplayMode = true;
        DataManager.SaveMsgFileOnQuit = false;
        previousAtmosphere = VizardGUISettings.UseAtmosphereShaderIfAvailable;
        previousTarget = RenderTexture.active;
        previousCameraRange = MainCameraUtilities.TrueCameraDistanceToTargetMeters;
        root = new GameObject("OpNav test");
        root.SetActive(false); // Drive capture explicitly without loading the startup scene.
    }

    [TearDown]
    public void TearDownCapture()
    {
        RenderTexture.active = previousTarget;
        MainCameraUtilities.TrueCameraDistanceToTargetMeters = previousCameraRange;
        if (camera) Object.DestroyImmediate(camera.transform.parent.gameObject);
        Object.DestroyImmediate(root);
        (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit, DataManager.DisplayMostRecentMessage) = previousStream;
        VizardGUISettings.UseAtmosphereShaderIfAvailable = previousAtmosphere;
    }

    [TestCase(12)] // The first OpNav request in the Basilisk examples.
    [TestCase(25)] // Frame zero has already left the no-display buffer.
    public void FirstRequestUsesLatestLiveFrameAfterStartupRewindsPlayback(int frameCount)
    {
        VizardGUISettings.UseAtmosphereShaderIfAvailable = false;
        var scene = root.AddComponent<CaptureScene>();
        for (int i = 1; i < frameCount; i++)
        {
            MessageList.AddLiveMessage(new VizMessage
            {
                CurrentTime = new VizMessage.Types.TimeStamp { SimTimeElapsed = i * 0.5e9 } // [ns]
            });
        }
        var requested = new VizMessage
        {
            CurrentTime = new VizMessage.Types.TimeStamp { SimTimeElapsed = 60e9 } // [ns]
        };
        MessageList.AddLiveMessage(requested);
        MessageList.PlaybackPaused = true;
        MessageList.CurrentIndex = 0; // Scene initialization rewinds a pending REQUEST_IMAGE.

        scene.TryCaptureOpNavImage(0);

        Assert.That(scene.Captured, Is.SameAs(requested));
    }

    private static VizMessage.Types.CameraConfig Instrument(int id, int width, int height)
    {
        return new VizMessage.Types.CameraConfig
        {
            CameraID = id,
            FieldOfView = 55, // [deg]
            Resolution = { width, height }, // [pixels]
            CameraPosB = { 0, 0.2, 2.2 }, // [m]
            CameraDirB = { 0, 0, 0 }
        };
    }

    private void CreateCamera()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
        {
            Assert.Ignore("Camera readback requires a graphics device.");
        }

        MessageList.AddLiveMessage(new VizMessage
        {
            Cameras = { Instrument(1, 32, 24), Instrument(3, 16, 12) } // [pixels]
        });
        camera = new GameObject("OpNav camera").AddComponent<Camera>();
        camera.enabled = false;
        camera.cullingMask = 0;
        camera.clearFlags = CameraClearFlags.SolidColor;
        controller = camera.gameObject.AddComponent<OpNavMainCameraController>();
        controller.SetWorldCenterObject_NoDisplayMode();
        controller.skyboxSetter = root.AddComponent<SkyboxDropdown>();
        var dropdown = new GameObject("Background", typeof(RectTransform));
        dropdown.transform.SetParent(root.transform);
        var selection = controller.skyboxSetter.skyboxDropdown = dropdown.AddComponent<TMP_Dropdown>();
        selection.AddOptions(new System.Collections.Generic.List<string> { "Skybox", "NASA", "ESO", "Black" });
        selection.SetValueWithoutNotify(1);
        var title = new GameObject("Skybox title", typeof(RectTransform));
        title.transform.SetParent(root.transform);
        controller.skyboxSetter.dropdownTitle = title.AddComponent<TextMeshProUGUI>();
    }

    private void AssertImage(int id, Color color, int width, int height)
    {
        camera.backgroundColor = color;
        controller.ConfigureMainCameraToInstrumentCamera(id);
        var image = new Texture2D(2, 2);
        try
        {
            Assert.That(image.LoadImage(controller.RenderImage()), Is.True);
            Assert.That(image.width, Is.EqualTo(width));
            Assert.That(image.height, Is.EqualTo(height));
            Assert.That(image.GetPixel(width / 2, height / 2), Is.EqualTo(color));
        }
        finally
        {
            Object.DestroyImmediate(image);
        }
    }

    [Test]
    public void ScaledCameraUsesMetersForMountAndProjectsDistantBodies()
    {
        CreateCamera();
        double scale = CelestialBodyStateUtilities.SpacecraftLocalViewScale;
        double wall = MainCameraUtilities.DistanceToProjectionWallUnityUnits;
        try
        {
            CelestialBodyStateUtilities.SpacecraftLocalViewScale = 2000; // [Unity units/m]
            MainCameraUtilities.DistanceToProjectionWallUnityUnits = 2000000; // [Unity units]
            controller.ConfigureMainCameraToInstrumentCamera(1);
            Assert.AreEqual(new Vector3(400, 4400, 0), camera.transform.localPosition);
            Assert.Greater(camera.farClipPlane, 2100000);
            Assert.AreEqual(new Vector3(0.2f, 2.2f, 0).magnitude, MainCameraUtilities.TrueCameraDistanceToTargetMeters,
                1e-5, "World projection must use the camera mount offset in meters.");
        }
        finally
        {
            CelestialBodyStateUtilities.SpacecraftLocalViewScale = scale;
            MainCameraUtilities.DistanceToProjectionWallUnityUnits = wall;
        }
    }

    [TestCase(0, -1)]
    [TestCase(0, 0)]
    [TestCase(1, -1)]
    [TestCase(1, 0)]
    public void OpNavHudMaskFollowsEachInstrument(int renderMode, int off)
    {
        CreateCamera();
        var instruments = MessageList.CurrentMessage.Cameras;
        instruments[0].RenderMode = renderMode;
        instruments[0].ShowHUDElementsInImage = off;
        instruments[1].RenderMode = 1 - renderMode;
        instruments[1].ShowHUDElementsInImage = 1;
        int physical = LayerMask.GetMask("Default", "SpacecraftUnlit", "Gravity", "Spacecraft", "QuadMap");
        int overlays = LayerMask.GetMask("Antenna", "HeadsUpDisplays", "HUDshells");
        camera.cullingMask = physical | overlays;
        foreach (int id in new[] { 1, 3, 1 })
        {
            Assert.IsTrue(controller.ConfigureMainCameraToInstrumentCamera(id));
            Assert.AreEqual(id == 1 ? physical : physical | overlays, camera.cullingMask);
        }
    }

    [Test]
    public void OpNavHudPixelsFollowChangesOnTheSameInstrument()
    {
        CreateCamera();
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var material = new Material(Shader.Find("Unlit/Color")) { color = Color.red };
        var image = new Texture2D(2, 2);
        try
        {
            cube.layer = LayerMask.NameToLayer("HUDshells");
            cube.GetComponent<Renderer>().sharedMaterial = material;
            cube.transform.SetParent(camera.transform, false);
            cube.transform.localPosition = Vector3.forward * 5; // [Unity units]
            camera.backgroundColor = Color.black;
            camera.cullingMask = ~0;
            foreach (int flag in new[] { -1, 1, -1 })
            {
                MessageList.CurrentMessage.Cameras[0].ShowHUDElementsInImage = flag;
                Assert.IsTrue(controller.ConfigureMainCameraToInstrumentCamera(1));
                Assert.IsTrue(image.LoadImage(controller.RenderImage()));
                Assert.AreEqual(flag == 1 ? Color.red : Color.black, image.GetPixel(16, 12));
            }
        }
        finally
        {
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(cube);
            Object.DestroyImmediate(material);
        }
    }

    [TestCase(1, true)]
    [TestCase(1, false)]
    [TestCase(-1, true)]
    public void OpNavExposureUsesTheSelectedHudFrame(int hudFlag, bool visible)
    {
        CreateCamera();
        var old = (MainCameraUtilities.CameraTarget, MainCameraUtilities.CameraTargetIndex,
            CelestialBodyStateUtilities.ViewIsLocal, CelestialBodyStateUtilities.ViewIsSpacecraftLocal,
            CelestialBodyStateUtilities.CelestialBodiesList, SpacecraftStateUtilities.SpacecraftList,
            VizardGUISettings.AssetLoadingComplete);
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var material = new Material(Shader.Find("Unlit/Color")) { color = Color.red };
        var image = new Texture2D(2, 2);
        System.Threading.Tasks.Task<byte[]> reply = null;
        try
        {
            var scene = root.AddComponent<ScenarioSceneManager>();
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            void Bind(string name, object value) => typeof(ScenarioSceneManager).GetField(name, flags).SetValue(scene, value);
            Bind("opNavCameraController", controller);
            Bind("celestialBodyFactory", root.AddComponent<CelestialBodyFactory>());
            Bind("spacecraftFactory", root.AddComponent<SpacecraftFactory>());
            CelestialBodyStateUtilities.CelestialBodiesList = new System.Collections.Generic.List<GameObject>();
            SpacecraftStateUtilities.SpacecraftList = new System.Collections.Generic.List<GameObject>();
            MainCameraUtilities.CameraTarget = root;
            MainCameraUtilities.CameraTargetIndex = 0;
            VizardGUISettings.AssetLoadingComplete = true;
            VizardGUISettings.UseAtmosphereShaderIfAvailable = false;
            var frame = new VizMessage();
            frame.Spacecraft.Add(new VizMessage.Types.Spacecraft { Rotation = { 0, 0, 0 } });
            var setup = Instrument(1, 32, 24);
            setup.ParentName = root.name;
            setup.ShowHUDElementsInImage = hudFlag;
            frame.Cameras.Add(setup);
            MessageList.AddLiveMessage(frame);
            MessageList.CurrentIndex = 0;
            cube.layer = LayerMask.NameToLayer("HUDshells");
            cube.GetComponent<Renderer>().sharedMaterial = material;
            cube.transform.SetParent(camera.transform, false);
            cube.transform.localPosition = Vector3.forward * 5; // [Unity units]
            cube.SetActive(!visible);
            camera.backgroundColor = Color.black;
            reply = System.Threading.Tasks.Task.Run(() =>
                AtomicImageBuffer.RequestScreenshot(1, System.Threading.CancellationToken.None, 5000)); // [ms]
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => AtomicImageBuffer.IsRequestPending, 2000)); // [ms]

            scene.TryCaptureOpNavImage(0);
            Assert.AreSame(frame, MessageList.CurrentMessage);
            if (hudFlag == 1)
            {
                Assert.IsTrue(AtomicImageBuffer.IsRequestPending, "Rendered before HUD callbacks ran");
                // A render frame can have no physics tick. Simulate the next full
                // cycle, with the HUD updating after the scene manager's Update.
                void Tick(string name) => typeof(ScenarioSceneManager).GetMethod(name, flags).Invoke(scene, null);
                Tick("LateUpdate");
                Assert.IsTrue(AtomicImageBuffer.IsRequestPending);
                Tick("FixedUpdate");
                scene.Update();
                cube.SetActive(visible);
                Tick("LateUpdate");
            }
            Assert.IsTrue(reply.Wait(1000)); // [ms]
            Assert.IsTrue(image.LoadImage(reply.Result));
            Assert.AreEqual(hudFlag == 1 && visible ? Color.red : Color.black, image.GetPixel(16, 12));
        }
        finally
        {
            AtomicImageBuffer.Pending?.Complete(null);
            reply?.Wait(1000); // [ms]
            (MainCameraUtilities.CameraTarget, MainCameraUtilities.CameraTargetIndex,
                CelestialBodyStateUtilities.ViewIsLocal, CelestialBodyStateUtilities.ViewIsSpacecraftLocal,
                CelestialBodyStateUtilities.CelestialBodiesList, SpacecraftStateUtilities.SpacecraftList,
                VizardGUISettings.AssetLoadingComplete) = old;
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(cube);
            Object.DestroyImmediate(material);
        }
    }

    [Test]
    public void FirstImageContainsPixelsFromRequestedCamera()
    {
        CreateCamera();
        Assert.That(camera.targetTexture, Is.Null);
        AssertImage(1, Color.red, 32, 24);
    }

    [Test]
    public void SwitchingInstrumentsResizesTheRenderTargetAndReplacesPixels()
    {
        CreateCamera();
        AssertImage(1, Color.red, 32, 24);
        AssertImage(3, Color.green, 16, 12);
        Assert.That(camera.targetTexture.width, Is.EqualTo(16));
        Assert.That(camera.targetTexture.height, Is.EqualTo(12));
    }

    [Test]
    public void ReadbackRestoresThePreviouslyActiveRenderTexture()
    {
        CreateCamera();
        var other = RenderTexture.GetTemporary(8, 8);
        try
        {
            RenderTexture.active = other;
            AssertImage(1, Color.red, 32, 24);
            Assert.That(RenderTexture.active, Is.SameAs(other));
        }
        finally
        {
            RenderTexture.active = previousTarget;
        MainCameraUtilities.TrueCameraDistanceToTargetMeters = previousCameraRange;
            RenderTexture.ReleaseTemporary(other);
        }
    }

    [TestCase(40f)]
    [TestCase(100f)]
    public void HeadlessDepthEncodesPhysicalRangeAndRestoresColor(float farMeters)
    {
        CreateCamera();
        var config = MessageList.CurrentMessage.Cameras[0];
        config.RenderMode = 1;
        config.DepthMapClippingPlanes.Add(new[] { 0.1, (double)farMeters }); // [m]
        controller.ConfigureMainCameraToInstrumentCamera(1);
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var image = new Texture2D(2, 2);
        try
        {
            float scale = (float)CelestialBodyStateUtilities.SpacecraftLocalViewScale;
            cube.transform.SetParent(camera.transform, false);
            cube.transform.localPosition = Vector3.forward * (11 * scale); // [Unity units]
            cube.transform.localScale = Vector3.one * (2 * scale);
            cube.layer = 30;
            camera.cullingMask = 1 << cube.layer;
            Assert.IsTrue(image.LoadImage(controller.RenderImage()));
            Color32 pixel = image.GetPixel(16, 12);
            double distance = farMeters * (pixel.r / 255.0 + pixel.g / 65025.0 + pixel.b / 16581375.0);
            Assert.AreEqual(10, distance, 0.002); // [m] Front face of cube.
            camera.cullingMask = 0;
            AssertImage(3, Color.green, 16, 12);
        }
        finally
        {
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(cube);
        }
    }

    [Test]
    public void SwitchingToUnprocessedCameraDisablesPreviousVolume()
    {
        CreateCamera();
        var volume = root.AddComponent<UnityEngine.Rendering.PostProcessing.PostProcessVolume>();
        typeof(OpNavMainCameraController).GetField("postProcessVolume",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(controller, volume);
        MessageList.CurrentMessage.Cameras[1].PostProcessingOn = -1;
        controller.ConfigureMainCameraToInstrumentCamera(3);
        Assert.IsFalse(volume.enabled);
    }

    [TestCase(false, false, 1f, 990)]
    [TestCase(false, false, 1f, 1010)]
    [TestCase(false, true, 4f, 2050)]
    [TestCase(true, true, 2f, 2050)]
    [TestCase(true, false, 1f, 1010)]
    public void DepthUsesPhysicalGeometryAcrossProjectionWall(bool mounted, bool sprite, float scale, int range)
    {
        CreateCamera();
        var oldFleet = SpacecraftStateUtilities.SpacecraftList;
        var oldBodies = CelestialBodyStateUtilities.CelestialBodiesList;
        var oldTarget = MainCameraUtilities.CameraTarget;
        var oldScale = CelestialBodyStateUtilities.SpacecraftLocalViewScale;
        var origin = new GameObject("Sensor host");
        var target = new GameObject("Projected target");
        var image = new Texture2D(2, 2);
        var mount = camera.transform.parent;
        try
        {
            SpacecraftStateUtilities.SpacecraftList = new System.Collections.Generic.List<GameObject> { origin, target };
            CelestialBodyStateUtilities.CelestialBodiesList = new System.Collections.Generic.List<GameObject>();
            CelestialBodyStateUtilities.SpacecraftLocalViewScale = scale;
            MainCameraUtilities.CameraTarget = origin;
            origin.AddComponent<SpacecraftController>().spacecraftIndex = 0;
            var other = target.AddComponent<SpacecraftController>();
            other.spacecraftIndex = 1;
            var box = other.spacecraftModel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.transform.SetParent(target.transform, false);
            box.transform.localScale = new Vector3(20, 20, 4); // [m]
            box.SetActive(!sprite);
            other.spacecraftSprite = new GameObject("Sprite");
            other.spacecraftSprite.transform.SetParent(target.transform);
            other.spacecraftSprite.SetActive(sprite);
            box.layer = LayerMask.NameToLayer("Spacecraft");
            const double center = 1.5e11; // [m]
            var frame = MessageList.CurrentMessage;
            frame.Spacecraft.Add(new VizMessage.Types.Spacecraft { Position = { center, 0, 0 } });
            frame.Spacecraft.Add(new VizMessage.Types.Spacecraft { Position = { center - range, 0, 0 } });
            var config = frame.Cameras[0];
            config.Resolution[0] = config.Resolution[1] = 257;
            config.CameraPosB[0] = -0.4; // [m]
            config.CameraPosB[1] = config.CameraPosB[2] = 0;
            config.RenderMode = 1;
            config.DepthMapClippingPlanes.Add(new[] { 10.0, 50000.0 }); // [m]
            controller.ConfigureMainCameraToInstrumentCamera(1);
            if (mounted)
            {
                camera.transform.SetParent(origin.transform, false);
                camera.transform.localPosition = Vector3.forward * 0.4f; // [m]
                origin.transform.position = Vector3.right * 80;
                origin.transform.localScale = Vector3.one * 5;
            }
            float displayed = (float)MainCameraUtilities.ProjectedDistanceMeters(range, 1000);
            target.transform.position = Vector3.forward * (displayed * scale);
            target.transform.localScale = Vector3.one * (scale * displayed / range);
            var position = target.transform.position;
            var size = target.transform.localScale;
            Assert.IsTrue(image.LoadImage(controller.RenderImage()));
            Color32 pixel = image.GetPixel(128, 128);
            double meters = 50000 * (pixel.r / 255.0 + pixel.g / 65025.0 + pixel.b / 16581375.0);
            Assert.AreEqual(range - 2.4, meters, 0.1);
            Assert.AreEqual(position, target.transform.position);
            Assert.AreEqual(size, target.transform.localScale);
            Assert.AreEqual(sprite, other.spacecraftSprite.activeSelf);
            Assert.AreEqual(!sprite, box.activeSelf);
            Assert.AreEqual(mounted ? Vector3.right * 80 : Vector3.zero, origin.transform.position);
        }
        finally
        {
            camera.transform.SetParent(mount);
            MainCameraUtilities.CameraTarget = oldTarget;
            CelestialBodyStateUtilities.SpacecraftLocalViewScale = oldScale;
            CelestialBodyStateUtilities.CelestialBodiesList = oldBodies;
            SpacecraftStateUtilities.SpacecraftList = oldFleet;
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(origin);
        }
    }

    [TestCase(20)]
    [TestCase(21)]
    [TestCase(62)]
    [TestCase(149)]
    public void HeadlessHistoryReportsTheRetainedWindowToFrameConsumers(int count)
    {
        for (int i = 1; i <= count; i++)
            MessageList.AddLiveMessage(new VizMessage { CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = i } });
        MessageList.SetNextIndex(0);
        Assert.AreEqual(count - 20, MessageList.FirstMessageIndexOfPlottedMessages);
        Assert.AreEqual(count - 1, MessageList.LastMessageIndexOfPlottedMessages);
        for (int i = count - 20; i < count; i++)
            Assert.AreEqual(i + 1, MessageList.GetMessageAtIndex(i).CurrentTime.FrameNumber);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StartupBurstKeepsInitializationAndSelectedFramesReadable(bool record)
    {
        DataManager.SaveMsgFileOnQuit = record;
        VizardGUISettings.UseAtmosphereShaderIfAvailable = false;
        var scene = root.AddComponent<CaptureScene>();
        void Send(int first, int last)
        {
            for (int i = first; i <= last; i++)
                MessageList.AddLiveMessage(new VizMessage
                {
                    CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = i }
                });
        }

        Send(1, 62);
        Assert.AreEqual(1, MessageList.CurrentMessage.CurrentTime.FrameNumber);
        MessageList.SetNextIndex(0);
        Assert.AreEqual(-1, MessageList.DesiredNextIndex, "Live startup must not load a playback file.");
        scene.TryCaptureOpNavImage(0);
        Assert.AreEqual(62, scene.Captured.CurrentTime.FrameNumber);
        Send(63, 149);
        Assert.AreSame(scene.Captured, MessageList.CurrentMessage);
        Assert.AreEqual(record ? 149 : 20, MessageList.LoadedMessagesCount);
        MessageList.SetNextIndex(0);
        Assert.AreEqual(1, MessageList.CurrentMessage.CurrentTime.FrameNumber);
        scene.TryCaptureOpNavImage(1);
        Assert.AreEqual(149, scene.Captured.CurrentTime.FrameNumber);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SparseOpNavTelemetryRetainsTheLastCameraSetupPerIdUntilRestart(bool explicitUpdate)
    {
        CreateCamera();
        var setup = Instrument(1, 80, 40);
        setup.UpdateCameraParameters = explicitUpdate;
        setup.RenderMode = 1;
        setup.DepthMapClippingPlanes.Add(new[] { 2.0, 250.0 }); // [m]
        MessageList.AddLiveMessage(new VizMessage { Cameras = { setup } });
        MessageList.CurrentIndex = 1;
        controller.ConfigureMainCameraToInstrumentCamera(1);
        Assert.AreEqual(80, camera.targetTexture.width);
        MessageList.AddLiveMessage(new VizMessage { Cameras = { Instrument(3, 16, 12) } });
        MessageList.CurrentIndex = 2;
        controller.ConfigureMainCameraToInstrumentCamera(1);
        Assert.AreEqual(80, camera.targetTexture.width);
        Assert.AreEqual(40, camera.targetTexture.height);
        Assert.IsTrue(camera.GetComponent<EnableDepthLayer>().enabled);
        Assert.AreEqual(250 * CelestialBodyStateUtilities.SpacecraftLocalViewScale, camera.farClipPlane, 1e-4);

        MessageList.AddLiveMessage(new VizMessage
        {
            Settings = new VizMessage.Types.VizSettingsPb(),
            Cameras = { Instrument(1, 64, 32), Instrument(3, 16, 12) }
        });
        MessageList.AddLiveMessage(new VizMessage());
        MessageList.CurrentIndex = 4;
        AssertImage(1, Color.green, 64, 32);
        AssertImage(3, Color.red, 16, 12);
    }

    [TestCase("")]
    [TestCase("NASA_SVS")]
    public void OpNavRestoresDefaultBackgroundAfterAnotherInstrumentRequestsBlack(string stars)
    {
        CreateCamera();
        var configs = MessageList.CurrentMessage.Cameras;
        configs[0].Skybox = stars;
        configs[1].Skybox = "black";
        var selection = controller.skyboxSetter.skyboxDropdown;
        controller.ConfigureMainCameraToInstrumentCamera(1);
        Assert.AreEqual(1, selection.value);
        controller.ConfigureMainCameraToInstrumentCamera(3);
        Assert.AreEqual(3, selection.value);
        controller.ConfigureMainCameraToInstrumentCamera(1);
        Assert.AreEqual(1, selection.value);
    }

    [Test]
    public void OpNavDefersExposureUntilTheSelectedSkyboxIsApplied()
    {
        CreateCamera();
        MessageList.CurrentMessage.Cameras[0].Skybox = "ESO";
        var setter = controller.skyboxSetter;
        setter.skyboxDropdown.SetValueWithoutNotify(2);
        var material = Resources.Load<Material>("Materials/Skyboxes/NASA_SVS_StarMap");
        var handle = UnityEngine.AddressableAssets.Addressables.ResourceManager
            .CreateCompletedOperation(material, null);
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        typeof(SkyboxDropdown).GetField("skyboxHandle", flags).SetValue(setter, handle);
        camera.fieldOfView = 70; // [deg]
        controller.ConfigureMainCameraToInstrumentCamera(1);
        Assert.AreEqual(70, camera.fieldOfView, "The previous background is still active.");
        typeof(SkyboxDropdown).GetMethod("SkyboxHandleLoaded", flags).Invoke(setter, new object[] { handle });
        controller.ConfigureMainCameraToInstrumentCamera(1);
        Assert.AreEqual(55, camera.fieldOfView);
    }

    [Test]
    public void MissingCustomMapDoesNotReuseThePreviousCameraBackground()
    {
        CreateCamera();
        camera.enabled = true;
        var sky = camera.gameObject.AddComponent<Skybox>();
        var old = (VizardGUISettings.CurrentSkybox, VizardGUISettings.SkyboxIsTexture);
        try
        {
            var config = MessageList.CurrentMessage.Cameras[0];
            config.Skybox = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.Guid.NewGuid() + ".png");
            camera.clearFlags = CameraClearFlags.SolidColor;
            Assert.IsTrue(controller.ConfigureMainCameraToInstrumentCamera(1));
            Assert.AreEqual(CameraClearFlags.Skybox, camera.clearFlags);
            Assert.AreSame(Resources.Load<Material>("Materials/Skyboxes/NASA_SVS_StarMap"), sky.material);
        }
        finally { (VizardGUISettings.CurrentSkybox, VizardGUISettings.SkyboxIsTexture) = old; }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RetainedRecordingStartsWithItsOwnEffectiveSetup(bool saveAll)
    {
        DataManager.SaveMsgFileOnQuit = saveAll;
        for (int i = 0; i < 40; i++)
        {
            var frame = new VizMessage { CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = i + 1 } };
            if (i == 0 || i == 5 || i == 30)
            {
                frame.Settings = new VizMessage.Types.VizSettingsPb { KeyboardLiveInput = i.ToString() };
                frame.Epoch = new VizMessage.Types.EpochDateTime { Year = 2020 + i };
                frame.Cameras.Add(Instrument(1, 32 + i, 24));
            }
            MessageList.AddLiveMessage(frame);
        }
        int start = MessageList.FirstMessageIndexOfPlottedMessages;
        Assert.AreEqual(saveAll ? 0 : 20, start);
        var first = MessageList.MessageForRecording(start, 0);
        int setup = saveAll ? 0 : 5;
        Assert.AreEqual(setup.ToString(), first.Settings?.KeyboardLiveInput);
        Assert.AreEqual(2020 + setup, first.Epoch?.Year);
        Assert.AreEqual(32 + setup, first.Cameras[0].Resolution[0]);
        Assert.IsNull(MessageList.GetMessageAtIndex(start + 1).Settings);
        Assert.AreEqual(1, MessageList.FirstMessage.CurrentTime.FrameNumber);
    }

    [Test]
    public void UnchangedCustomBackgroundReusesItsTexture()
    {
        CreateCamera();
        camera.enabled = true;
        var sky = camera.gameObject.AddComponent<Skybox>();
        string file = System.IO.Path.GetTempFileName();
        var texture = new Texture2D(4, 4, TextureFormat.RGB24, false);
        root.SetActive(true); // Exercise OnDestroy on the dropdown during teardown.
        var old = (VizardGUISettings.CurrentSkybox, VizardGUISettings.SkyboxIsTexture);
        try
        {
            System.IO.File.WriteAllBytes(file, texture.EncodeToPNG());
            MessageList.CurrentMessage.Cameras[0].Skybox = file;
            Assert.IsTrue(controller.ConfigureMainCameraToInstrumentCamera(1));
            var first = sky.material;
            Assert.IsNotNull(first);
            Assert.IsTrue(controller.ConfigureMainCameraToInstrumentCamera(1));
            var second = sky.material;
            Assert.AreSame(first, second);
            Assert.AreSame(first.mainTexture, second.mainTexture, "same path and unchanged image");
        }
        finally
        {
            (VizardGUISettings.CurrentSkybox, VizardGUISettings.SkyboxIsTexture) = old;
            sky.material = null;
            UnityEngine.Object.DestroyImmediate(texture);
            System.IO.File.Delete(file);
        }
    }

    [Test]
    public void ChangingFileOrSwitchingBackgroundInvalidatesImport()
    {
        CreateCamera();
        root.SetActive(true);
        camera.enabled = true;
        var sky = camera.gameObject.AddComponent<Skybox>();
        string file = System.IO.Path.GetTempFileName();
        var texture = new Texture2D(4, 4, TextureFormat.RGB24, false);
        var old = (VizardGUISettings.CurrentSkybox, VizardGUISettings.SkyboxIsTexture, VizardGUISettings.SkyboxColor);
        try
        {
            System.IO.File.WriteAllBytes(file, texture.EncodeToPNG());
            var setter = controller.skyboxSetter;
            setter.ApplyUserSkyboxSettings(file);
            var first = sky.material;
            var original = first.mainTexture;
            System.IO.File.SetLastWriteTimeUtc(file, System.IO.File.GetLastWriteTimeUtc(file).AddMinutes(-1));
            setter.ApplyUserSkyboxSettings(file);
            var second = sky.material;
            var replacement = second.mainTexture;
            Assert.AreNotSame(original, replacement);
            setter.SetSkyboxToBlack();
            Assert.AreEqual(CameraClearFlags.SolidColor, camera.clearFlags);
            setter.ApplyUserSkyboxSettings(file);
            Assert.AreEqual(CameraClearFlags.Skybox, camera.clearFlags);
            Assert.AreNotSame(second, sky.material);
            Assert.AreNotSame(replacement, sky.material.mainTexture);
        }
        finally
        {
            (VizardGUISettings.CurrentSkybox, VizardGUISettings.SkyboxIsTexture, VizardGUISettings.SkyboxColor) = old;
            sky.material = null;
            Object.DestroyImmediate(texture);
            System.IO.File.Delete(file);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SpacecraftOnlyCaptureIgnoresTheOriginMarker(bool defaultTarget)
    {
        var bodies = CelestialBodyStateUtilities.CelestialBodiesList;
        var marker = new GameObject("OriginCameraTarget") { tag = "OriginTarget" };
        try
        {
            CelestialBodyStateUtilities.CelestialBodiesList = new System.Collections.Generic.List<GameObject>();
            if (defaultTarget) CelestialBodyStateUtilities.CelestialBodiesList.Add(marker);
            var factory = root.AddComponent<CelestialBodyFactory>();
            Assert.DoesNotThrow(factory.UpdateCelestialBodies);
        }
        finally
        {
            CelestialBodyStateUtilities.CelestialBodiesList = bodies;
            Object.DestroyImmediate(marker);
        }
    }

    [TestCase(20, 1)]
    [TestCase(21, 1)]
    [TestCase(50, 7)]
    public void DelayedOpNavStartupAppliesMapCommandsOnce(int count, int command)
    {
        // Pre-register a mesh so the real manager can dispatch the command without a HUD scene.
        var manager = root.AddComponent<QuadMapManager>();
        var map = root.AddComponent<QuadMapMethods>();
        map.meshObject = new GameObject("Solar cell");
        map.meshObject.transform.SetParent(root.transform);
        var field = typeof(QuadMapManager).GetField("allQuadMaps",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var maps = (System.Collections.Generic.Dictionary<int, QuadMapMethods>)field.GetValue(manager);
        maps.Add(3, map);
        for (int i = 1; i <= count; i++)
        {
            var frame = new VizMessage { CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = i } };
            if (i == command) frame.QuadMaps.Add(new VizMessage.Types.QuadMap { ID = 3, IsHidden = true });
            MessageList.AddLiveMessage(frame);
        }
        MessageList.CurrentIndex = count - 1;
        var tick = typeof(QuadMapManager).GetMethod("FixedUpdate",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        tick.Invoke(manager, null);
        Assert.IsFalse(map.meshObject.activeSelf, "Lost map update before first exposure");
        map.meshObject.SetActive(true);
        MessageList.AddLiveMessage(new VizMessage { CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = count + 1 } });
        MessageList.CurrentIndex = count;
        tick.Invoke(manager, null);
        Assert.IsTrue(map.meshObject.activeSelf, "Repeated a consumed command");
        Assert.AreEqual(20, MessageList.LoadedMessagesCount);
    }

    [Test]
    public void OpNavAppliesMapBeforeImmediateCapture()
    {
        VizardGUISettings.UseAtmosphereShaderIfAvailable = false;
        var scene = root.AddComponent<CaptureScene>();
        var manager = root.AddComponent<QuadMapManager>();
        var map = root.AddComponent<QuadMapMethods>();
        map.meshObject = new GameObject("Map");
        map.meshObject.transform.SetParent(root.transform);
        var field = typeof(QuadMapManager).GetField("allQuadMaps",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var maps = (System.Collections.Generic.Dictionary<int, QuadMapMethods>)field.GetValue(manager);
        maps.Add(3, map);
        MessageList.AddLiveMessage(new VizMessage());
        foreach (bool hide in new[] { true, false, true })
        {
            MessageList.AddLiveMessage(new VizMessage
            {
                QuadMaps = { new VizMessage.Types.QuadMap { ID = 3, IsHidden = hide } }
            });
            scene.TryCaptureOpNavImage(0);
            Assert.AreEqual(!hide, map.meshObject.activeSelf);
            scene.TryCaptureOpNavImage(0);
            Assert.AreEqual(!hide, map.meshObject.activeSelf);
        }
    }

    [TestCase("black", "", 3)]
    [TestCase("black", "NASA_SVS", 1)]
    [TestCase("NASA_SVS", "", 1)]
    [TestCase("NASA_SVS", "black", 3)]
    public void OpNavUsesActiveRunBackgroundUnlessCameraOverridesIt(string background, string skybox, int expected)
    {
        CreateCamera();
        MessageList.AddLiveMessage(new VizMessage
        {
            CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = 20 },
            Settings = new VizMessage.Types.VizSettingsPb { Skybox = background == "black" ? "NASA_SVS" : "black" }
        });
        var frame = new VizMessage
        {
            CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = 1 },
            Settings = new VizMessage.Types.VizSettingsPb { Skybox = background },
            Cameras = { Instrument(1, 32, 24) }
        };
        frame.Cameras[0].Skybox = skybox;
        MessageList.AddLiveMessage(frame);
        MessageList.AddLiveMessage(new VizMessage());
        MessageList.SetNextIndex(3);
        controller.ConfigureMainCameraToInstrumentCamera(1);
        Assert.AreEqual(expected, controller.skyboxSetter.skyboxDropdown.value);
    }

    [Test]
    public void CameraScalePreservesPhysicalFocusAndBlur()
    {
        CreateCamera();
        var scaleBefore = CelestialBodyStateUtilities.SpacecraftLocalViewScale;
        var lens = ScriptableObject.CreateInstance<DepthOfField>();
        try
        {
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            void Assign(string field, Object value) =>
                typeof(OpNavMainCameraController).GetField(field, flags).SetValue(controller, value);
            Assign("postProcessVolume", root.AddComponent<PostProcessVolume>());
            Assign("postProcessLayer", root.AddComponent<PostProcessLayer>());
            Assign("depthOfField", lens);
            var config = MessageList.CurrentMessage.Cameras[0];
            config.PostProcessingOn = 1;
            config.PpFocusDistance = 19; // [m]
            config.PpFocalLength = 200; // [mm]
            config.PpAperture = 1;
            foreach (float scale in new[] { 1f, 4f, 100f, 1f }) // [Unity units/m]
            {
                CelestialBodyStateUtilities.SpacecraftLocalViewScale = scale;
                Assert.IsTrue(controller.ConfigureMainCameraToInstrumentCamera(1));
                Assert.AreEqual(19f * scale, lens.focusDistance.value);
                float f = lens.focalLength.value / 1000f; // [Unity units]
                float blur = f * f / (lens.aperture.value * (lens.focusDistance.value - f));
                Assert.AreEqual(0.2f * 0.2f / 18.8f, blur, 1e-6f);
            }
        }
        finally
        {
            CelestialBodyStateUtilities.SpacecraftLocalViewScale = scaleBefore;
            Object.DestroyImmediate(lens);
        }
    }
}
#endif
