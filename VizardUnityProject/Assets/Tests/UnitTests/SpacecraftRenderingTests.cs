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
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VizProtobufferMessage;
using Bodies = CelestialBodyStateUtilities;
using Cameras = MainCameraUtilities;
using Craft = SpacecraftStateUtilities;

/// <summary>Local camera rendering with separately modeled docking hardware (Vizard #1).</summary>
public class SpacecraftRenderingTests : PlaybackTestFixture
{
    private GameObject root;
    private SpacecraftController chaser;
    private List<GameObject> previousCraft;
    private List<Camera> previousSecondary;
    private List<GameObject> previousBodies;
    private (GameObject target, bool spacecraft, bool local, bool close) previousView;
    private (double scale, double wall, bool changed, float shadows) previousSettings;
    private RenderTexture previousActive;
    private RenderTexture output;

    [SetUp]
    public void SetUp()
    {
        previousCraft = Craft.SpacecraftList;
        previousSecondary = Cameras.SecondaryCameras;
        previousBodies = Bodies.CelestialBodiesList;
        Bodies.CelestialBodiesList = new List<GameObject>();
        previousView = (Cameras.CameraTarget, Cameras.CameraTargetIsSpacecraftOrEffector,
            Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal);
        previousSettings = (Bodies.SpacecraftLocalViewScale, Cameras.DistanceToProjectionWallUnityUnits,
            Cameras.SpacecraftLocalViewScaleChanged, QualitySettings.shadowDistance);
        previousActive = RenderTexture.active;
        root = new GameObject("Docking");
        Craft.SpacecraftList = new List<GameObject>();
        Cameras.SecondaryCameras = new List<Camera>();
        chaser = Body("Chaser", Vector3.one * 0.5f); // [m]
        Cameras.CameraTarget = chaser.gameObject;
        Cameras.CameraTargetIsSpacecraftOrEffector = true;
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(root);
        RenderTexture.active = previousActive;
        if (output) RenderTexture.ReleaseTemporary(output);
        Craft.SpacecraftList = previousCraft;
        Cameras.SecondaryCameras = previousSecondary;
        Bodies.CelestialBodiesList = previousBodies;
        (Cameras.CameraTarget, Cameras.CameraTargetIsSpacecraftOrEffector,
            Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal) = previousView;
        (Bodies.SpacecraftLocalViewScale, Cameras.DistanceToProjectionWallUnityUnits,
            Cameras.SpacecraftLocalViewScaleChanged, QualitySettings.shadowDistance) = previousSettings;
    }

    private SpacecraftController Body(string name, Vector3 dimensions)
    {
        var body = new GameObject(name) { tag = "Spacecraft" };
        body.transform.SetParent(root.transform);
        var controller = body.AddComponent<SpacecraftController>();
        controller.enabled = false;
        controller.spacecraftModel = body;
        body.AddComponent<ModelBounds>().unitModelExtents = dimensions * 0.5f;
        controller.minDimension = Mathf.Min(dimensions.x, dimensions.y, dimensions.z);
        controller.meshDimension = Mathf.Max(dimensions.x, dimensions.y, dimensions.z) * 0.5f;
        controller.spacecraftIndex = Craft.SpacecraftList.Count;
        Craft.SpacecraftList.Add(body);
        return controller;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SeparatePadDoesNotRescaleChaserOrTarget(bool effector)
    {
        var target = Body("Target", new Vector3(3, 17, 6)); // [m]
        Cameras.SpacecraftLocalViewRequested();
        var pad = Body("Pad", new Vector3(0.001f, 0.1f, 0.1f)); // [m]
        pad.isEffector = effector;
        Cameras.SpacecraftLocalViewRequested();

        Assert.AreEqual(4, Bodies.SpacecraftLocalViewScale, 1e-5, "Unity units per meter");
        Assert.AreEqual(4000, Cameras.DistanceToProjectionWallUnityUnits, 1e-3);
        foreach (var item in new[] { chaser, target, pad })
            Assert.AreEqual(Vector3.one * 4, item.transform.localScale);
    }

    [Test]
    public void SelectingAThinPartUsesItsFaceSizeAndPreservesItsThickness()
    {
        var pad = Body("Pad", new Vector3(0.1f, 0.001f, 0.1f)); // [m]
        Cameras.CameraTarget = pad.gameObject;
        Cameras.SpacecraftLocalViewRequested();
        Assert.AreEqual(20, Bodies.SpacecraftLocalViewScale, 1e-4);
        Assert.AreEqual(0.001f, pad.minDimension, "Keep the physical collider thickness.");
        Assert.AreEqual(0.5f, pad.GetMeshOffsetForMainCamera(), 1e-5f);
    }

    [Test]
    public void SelectingCubeSatThenLargeVehicleRestoresUnitScaleAndWall()
    {
        var satellite = Body("3U", new Vector3(0.1f, 0.1f, 0.3f)); // [m]
        var target = Body("Target", new Vector3(3, 17, 6)); // [m]
        Cameras.CameraTarget = satellite.gameObject;
        Cameras.SpacecraftLocalViewRequested();
        Assert.AreEqual(20, Bodies.SpacecraftLocalViewScale, 1e-4);
        Cameras.SpacecraftLocalViewScaleChanged = false;
        Cameras.CameraTarget = target.gameObject;
        Cameras.SpacecraftLocalViewRequested();
        Assert.AreEqual(1, Bodies.SpacecraftLocalViewScale);
        Assert.AreEqual(1000, Cameras.DistanceToProjectionWallUnityUnits);
        Assert.IsTrue(Cameras.SpacecraftLocalViewScaleChanged);
        Assert.AreEqual(Vector3.one, satellite.transform.localScale);
    }

    [Test]
    public void InertialOriginUsesFirstVehicleEvenWithASeparatePad()
    {
        Body("Pad", new Vector3(0.001f, 0.1f, 0.1f)); // [m]
        Cameras.CameraTarget = root;
        Cameras.CameraTargetIsSpacecraftOrEffector = false;
        Cameras.SpacecraftLocalViewRequested();
        Assert.AreEqual(4, Bodies.SpacecraftLocalViewScale, 1e-5);
    }

    private Camera Instrument(float scale, bool depth = false)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("Camera rendering requires a graphics device.");

        Bodies.ViewIsLocal = Bodies.ViewIsSpacecraftLocal = true;
        Bodies.SpacecraftLocalViewScale = scale; // [Unity units/m]
        Cameras.DistanceToProjectionWallUnityUnits = 1000 * scale; // [Unity units]
        var go = Object.Instantiate(Resources.Load<GameObject>("Prefabs/SpacecraftHUD/InstrumentCamera"), root.transform);
        var instrument = go.GetComponent<InstrumentCameraMethods>();
        // Reconfigure the real prefab without creating a GUI panel in the test scene.
        typeof(InstrumentCameraMethods).GetField("updateConfig", BindingFlags.NonPublic | BindingFlags.Instance)
            .SetValue(instrument, true);
        instrument.ConfigureInstrumentCamera(new VizMessage.Types.CameraConfig
        {
            CameraID = 1, ParentName = chaser.name, FieldOfView = 50, // [deg]
            CameraPosB = { 0, 0, 0 }, CameraDirB = { 0, 0, 0 }, Resolution = { 32, 32 },
            RenderMode = depth ? 1 : 0, DepthMapClippingPlanes = { 0.02, 12 } // [m]
        });
        var camera = instrument.myCamera;
        camera.enabled = false;
        output = RenderTexture.GetTemporary(32, 32, 24);
        camera.targetTexture = output;
        camera.cullingMask = 0;
        return camera;
    }

    [TestCase(600000f)] // [Unity units] Near the limb of projected Earth.
    [TestCase(2100000f)] // [Unity units] Beyond the original far plane.
    public void DistantBodyRemainsInFrontOfSkyboxAtHighScale(float distance)
    {
        var camera = Instrument(2000);
        var body = GameObject.CreatePrimitive(PrimitiveType.Quad);
        body.transform.SetParent(root.transform);
        body.layer = 30;
        camera.cullingMask = 1 << body.layer;
        body.transform.position = camera.transform.forward * distance; // [Unity units]
        body.transform.localScale = Vector3.one * 500000; // [Unity units]
        var material = new Material(Shader.Find("Unlit/Color")) { color = Color.magenta };
        var image = new Texture2D(1, 1);
        try
        {
            body.GetComponent<Renderer>().sharedMaterial = material;
            camera.Render();
            RenderTexture.active = output;
            image.ReadPixels(new Rect(16, 16, 1, 1), 0, 0);
            var pixel = image.GetPixel(0, 0);
            Assert.IsTrue(pixel.r > 0.9f && pixel.b > 0.9f && pixel.g < 0.1f, pixel.ToString());
            Assert.LessOrEqual(camera.nearClipPlane / 2000, 0.01f, "Keep nearby geometry visible within 1 cm.");
        }
        finally
        {
            Object.DestroyImmediate(material);
            Object.DestroyImmediate(image);
        }
    }

    [Test]
    public void MainCameraZoomDoesNotClipTheDockingTarget()
    {
        var camera = Instrument(4);
        camera.nearClipPlane = 100; // [Unity units] Main camera zoomed out beyond the target.
        camera.farClipPlane = 1e9f; // [Unity units]
        camera.Render();
        Assert.LessOrEqual(camera.nearClipPlane, 0.1f);
        Assert.Greater(camera.farClipPlane, 72000); // [Unity units] Projected Earth.
    }

    [Test]
    public void DepthCapturePreservesExplicitPhysicalRangeOnFirstRender()
    {
        var camera = Instrument(20, true);
        camera.Render();
        Assert.AreEqual(0.4f, camera.nearClipPlane, 1e-5f);
        Assert.AreEqual(240, camera.farClipPlane, 1e-4f);
    }

    [TestCase(20f, false)]
    [TestCase(2000f, false)]
    [TestCase(2000f, true)]
    public void LocalShadowsReachTargetAndStopBeforeProjectedEarth(float scale, bool projected)
    {
        var camera = Instrument(scale);
        if (projected)
        {
            // A planet beyond the 1 km wall can appear only 45 m from the camera
            // after radial projection. It must not receive the spacecraft's shadow.
            var earth = new GameObject("Earth");
            earth.transform.SetParent(root.transform);
            var planet = earth.AddComponent<PlanetController>();
            planet.enabled = false;
            typeof(PlanetController).GetField("ratioProjectionToTrueDistanceFromCam",
                BindingFlags.Instance | BindingFlags.NonPublic).SetValue(planet, 0.00015);
            earth.transform.position = new Vector3(0, 0, 2059000); // [Unity units]
            earth.transform.localScale = Vector3.one * 1969000; // [Unity units]
            Bodies.CelestialBodiesList.Add(earth);
        }
        QualitySettings.shadowDistance = 150; // [Unity units]
        float range = 0;
        void Measure(Camera rendering)
        {
            if (rendering == camera) range = QualitySettings.shadowDistance / scale; // [m]
        }
        Camera.onPreRender += Measure;
        try
        {
            camera.Render();
            Assert.Greater(range, 24, "Target 24 m from the chaser must receive shadows.");
            if (projected) Assert.Less(range, 45, "Projected Earth is outside the local shadow map.");
            Assert.AreEqual(150, QualitySettings.shadowDistance);
            Bodies.ViewIsSpacecraftLocal = false;
            camera.Render();
            Assert.AreEqual(150, range * scale, 1e-4f, "Planet view keeps its original shadow distance.");
        }
        finally
        {
            Camera.onPreRender -= Measure;
        }
    }

    [Test]
    public void OmittedDepthRangeRestoresDefaultsAfterAnExplicitRange()
    {
        var camera = Instrument(4, true);
        camera.GetComponent<InstrumentCameraMethods>().ConfigureInstrumentCamera(new VizMessage.Types.CameraConfig
        {
            CameraID = 1, ParentName = chaser.name, FieldOfView = 50,
            CameraPosB = { 0, 0, 0 }, CameraDirB = { 0, 0, 0 }, Resolution = { 32, 32 }, RenderMode = 1
        });
        camera.Render();
        Assert.AreEqual(0.4f, camera.nearClipPlane, 1e-5f);
        Assert.AreEqual(400, camera.farClipPlane, 1e-4f);
    }

    private VizMessage.Types.CameraConfig Reconfigure(int width, int height)
    {
        return new VizMessage.Types.CameraConfig
        {
            CameraID = 1, ParentName = chaser.name, FieldOfView = 50, PostProcessingOn = -1,
            CameraPosB = { 0, 0, 0 }, CameraDirB = { 0, 0, 0 }, Resolution = { width, height }
        };
    }

    [Test]
    public void ConfigurationResizesOutputAndPreservesPreview()
    {
        var camera = Instrument(4);
        var instrument = camera.GetComponent<InstrumentCameraMethods>();
        var image = new GameObject("Output", typeof(RectTransform), typeof(UnityEngine.UI.RawImage));
        image.transform.SetParent(root.transform);
        instrument.myOutputTexture = image;
        var view = image.AddComponent<CameraViewImageMethods>();
        view.InitializeCameraViewImage(camera, false, 32, 32);
        camera.targetTexture = output;
        try
        {
            instrument.ConfigureInstrumentCamera(Reconfigure(48, 24));
            Assert.AreEqual(48, view.GetTargetTexture().width);
            Assert.AreEqual(24, view.GetTargetTexture().height);
            Assert.AreSame(output, camera.targetTexture);
            var current = view.GetTargetTexture();
            instrument.ConfigureInstrumentCamera(Reconfigure(48, 24));
            Assert.AreSame(current, view.GetTargetTexture());
        }
        finally { Object.DestroyImmediate(view.GetTargetTexture()); }
    }

    [Test]
    public void ExplicitOffDisablesInstrumentPostProcessing()
    {
        var instrument = Instrument(4).GetComponent<InstrumentCameraMethods>();
        instrument.postProcessVolume = root.AddComponent<UnityEngine.Rendering.PostProcessing.PostProcessVolume>();
        instrument.ConfigureInstrumentCamera(Reconfigure(32, 32));
        Assert.IsFalse(instrument.postProcessVolume.enabled);
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void ReusedInstrumentAppliesRestartSettingsEvenWhenFirstFrameWasSkipped(bool initialDepth, bool omit)
    {
        var old = (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage);
        try
        {
            DataManager.IsLiveSim = true;
            var camera = Instrument(2, initialDepth);
            var instrument = camera.GetComponent<InstrumentCameraMethods>();
            var initial = Reconfigure(32, 32);
            initial.RenderMode = initialDepth ? 1 : 0;
            MessageList.AddLiveMessage(new VizMessage { Settings = new VizMessage.Types.VizSettingsPb(), Cameras = { initial } });
            var changed = Reconfigure(80, 60);
            changed.RenderMode = initialDepth ? 0 : 1;
            MessageList.AddLiveMessage(new VizMessage { Cameras = { changed } });
            MessageList.CurrentIndex = 1;
            instrument.SendMessage("Update");
            Assert.AreEqual(32, instrument.reqWidth, "Ordinary telemetry must respect the update flag.");

            MessageList.AddLiveMessage(new VizMessage { Settings = new VizMessage.Types.VizSettingsPb(), Cameras = { changed } });
            var next = new VizMessage();
            if (!omit) next.Cameras.Add(changed.Clone());
            MessageList.AddLiveMessage(next);
            MessageList.CurrentIndex = 3;
            instrument.SendMessage("Update");
            Assert.AreEqual(!initialDepth, camera.GetComponent<EnableDepthLayer>().enabled);
            Assert.AreEqual(80, instrument.reqWidth);
            Assert.AreEqual(60, instrument.reqHeight);

            var update = Reconfigure(40, 40);
            update.UpdateCameraParameters = true;
            MessageList.AddLiveMessage(new VizMessage { Cameras = { update } });
            MessageList.CurrentIndex = 4;
            instrument.SendMessage("Update");
            Assert.AreEqual(40, instrument.reqWidth);
        }
        finally
        {
            (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage) = old;
        }
    }

    [TestCase("NASA_SVS")]
    [TestCase("")]
    public void InstrumentRestoresStarFieldAfterBlackAndReusesIt(string setting)
    {
        var camera = Instrument(1);
        var instrument = camera.GetComponent<InstrumentCameraMethods>();
        var config = Reconfigure(32, 32);
        config.Skybox = "black";
        instrument.ConfigureInstrumentCamera(config);
        Assert.AreEqual(CameraClearFlags.SolidColor, camera.clearFlags);
        config.Skybox = setting;
        instrument.ConfigureInstrumentCamera(config);
        Assert.AreEqual(CameraClearFlags.Skybox, camera.clearFlags);
        var sky = camera.GetComponent<Skybox>();
        var stars = sky.material;
        Assert.IsNotNull(stars);
        StringAssert.Contains("NASA_SVS", stars.name);
        instrument.ConfigureInstrumentCamera(config.Clone());
        Assert.AreSame(stars, sky.material);
        config.Skybox = "black";
        instrument.ConfigureInstrumentCamera(config);
        Assert.AreEqual(CameraClearFlags.SolidColor, camera.clearFlags);
    }

    [TestCase(2147483648L)]
    [TestCase(long.MaxValue)]
    public void InstrumentPreservesTheFullCameraId(long id)
    {
        var camera = Instrument(1).GetComponent<InstrumentCameraMethods>();
        var config = Reconfigure(32, 32);
        config.CameraID = id;
        camera.ConfigureInstrumentCamera(config);
        Assert.AreEqual(id, camera.cameraID);
        Assert.AreEqual($"InstrumentCamera{id}", camera.name);
    }

    [TestCase(0f, false)]
    [TestCase(50f, false)]
    [TestCase(50f, true)]
    public void InstrumentColorProjectsFromMountAndRestoresViewer(float offset, bool planetView)
    {
        const float scale = 4; // [Unity units/m]
        const double center = 1.5e11; // [m]
        var camera = Instrument(scale);
        camera.transform.localPosition = new Vector3(offset, 0, 0.4f); // [m]
        var target = Body("Target", Vector3.one);
        Cameras.CameraTarget = target.gameObject;
        Bodies.ViewIsSpacecraftLocal = !planetView;
        chaser.transform.position = new Vector3(20, 50, 100);
        chaser.transform.localScale = Vector3.one * 5;
        target.transform.position = Vector3.right * 800;
        MessageList.AddLiveMessage(new VizMessage
        {
            Spacecraft =
            {
                new VizMessage.Types.Spacecraft { Position = { center, 0, 0 } },
                new VizMessage.Types.Spacecraft { Position = { center - 1200, offset, 0 } }
            }
        });
        var observed = Vector3.zero;
        void Measure(Camera rendering)
        {
            if (rendering == camera) observed = camera.WorldToViewportPoint(target.transform.position);
        }

        Camera.onPreRender += Measure;
        try { camera.Render(); }
        finally { Camera.onPreRender -= Measure; }

        Assert.AreEqual(0.5f, observed.x, 1e-5f);
        Assert.AreEqual(0.5f, observed.y, 1e-5f);
        Assert.Greater(observed.z, camera.nearClipPlane);
        Assert.Less(observed.z, camera.farClipPlane);
        Assert.AreEqual(Vector3.right * 800, target.transform.position);
        Assert.AreEqual(new Vector3(20, 50, 100), chaser.transform.position);
        Assert.AreEqual(Vector3.one * 5, chaser.transform.localScale);
    }

    [Test]
    public void InstrumentColorUsesMeshAndRestoresDisplaySprite()
    {
        var camera = Instrument(1);
        var target = Body("Target", Vector3.one);
        target.spacecraftModel = new GameObject("Model");
        target.spacecraftModel.transform.SetParent(target.transform);
        target.spacecraftModel.SetActive(false);
        target.spacecraftSprite = new GameObject("Sprite");
        target.spacecraftSprite.transform.SetParent(target.transform);
        MessageList.AddLiveMessage(new VizMessage
        {
            Spacecraft =
            {
                new VizMessage.Types.Spacecraft { Position = { 0, 0, 0 } },
                new VizMessage.Types.Spacecraft { Position = { -1200, 0, 0 } } // [m]
            }
        });
        bool meshOnly = false;
        void Measure(Camera rendering)
        {
            if (rendering == camera)
                meshOnly = target.spacecraftModel.activeSelf && !target.spacecraftSprite.activeSelf;
        }
        Camera.onPreRender += Measure;
        try { camera.Render(); }
        finally { Camera.onPreRender -= Measure; }

        Assert.IsTrue(meshOnly);
        Assert.IsFalse(target.spacecraftModel.activeSelf);
        Assert.IsTrue(target.spacecraftSprite.activeSelf);
    }
}
#endif
