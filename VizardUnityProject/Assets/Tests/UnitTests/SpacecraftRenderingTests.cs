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
    public void SunDirectionsAreParallelAcrossOneModelAndIndependentAcrossTheFleet()
    {
        var ray = new Unity.Mathematics.double3(3e11, 4e11, 0); // [m]
        Vector3 light = HeliocentricSunlight.Direction(ray);
        Assert.That(Vector3.Distance(new Vector3(.8f, 0, -.6f), light), Is.LessThan(1e-6f));
        Assert.That(Vector3.Distance(light, HeliocentricSunlight.Direction(ray * 5)), Is.LessThan(1e-6f));
        Assert.AreEqual(-light, HeliocentricSunlight.Direction(-ray));
        Assert.AreEqual(Vector3.zero, HeliocentricSunlight.Direction(default));
    }

    [Test]
    public void EclipseRequiresPhysicalIntersectionBetweenSpacecraftAndSun()
    {
        var ray = new Unity.Mathematics.double3(1.5e11, 0, 0); // [m]
        var planet = new Unity.Mathematics.double3(7e6, 0, 0); // [m]
        const double radius = 6.4e6; // [m]
        Assert.IsTrue(HeliocentricSunlight.Obstructed(ray, planet, radius));
        Assert.IsFalse(HeliocentricSunlight.Obstructed(ray, -planet, radius));
        Assert.IsFalse(HeliocentricSunlight.Obstructed(ray, planet + ray, radius));
        planet.y = radius + 1; // [m]
        Assert.IsFalse(HeliocentricSunlight.Obstructed(ray, planet, radius));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ShadowTilesStayDisjointAndWithinTheAtlas(bool tracked)
    {
        foreach (int count in PersistentUserSettings.SolarShadowLimits)
        {
            int grid = Mathf.CeilToInt(Mathf.Sqrt(count + (tracked ? 3 : 0)));
            var previous = new List<RectInt>();
            for (int i = 0; i < count; ++i)
            {
                var tile = HeliocentricSunlight.TileRect(i, grid, tracked);
                int width = Mathf.RoundToInt(2 * tile.z * grid);
                Assert.AreEqual(tracked && i == 0 ? 2 : 1, width);
                var rect = new RectInt(Mathf.RoundToInt((tile.x - tile.z) * grid),
                    Mathf.RoundToInt((tile.y - tile.z) * grid), width, width);
                Assert.GreaterOrEqual(rect.xMin, 0);
                Assert.GreaterOrEqual(rect.yMin, 0);
                Assert.LessOrEqual(rect.xMax, grid);
                Assert.LessOrEqual(rect.yMax, grid);
                foreach (var other in previous) Assert.IsFalse(rect.Overlaps(other));
                previous.Add(rect);
            }
        }
    }

    [Test]
    public void SeparatedSpacecraftKeepIndependentSunlightWhenShadowLimitOrTargetChanges()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("Testing the solar atlas requires a graphics device.");
        var old = (Bodies.SunMsgAvailable, Bodies.SunTransform, PersistentUserSettings.SolarShadowLimit,
            QualitySettings.shadows, Cameras.MainCamera);
        var settings = PersistentUserSettings.persistentSettingsFromLastSave;
        var light = new HeliocentricSunlight();
        var previous = new MaterialPropertyBlock();
        previous.SetFloat("_Original", 7);
        try
        {
            PersistentUserSettings.persistentSettingsFromLastSave = new VizMessage.Types.VizSettingsPb
                { SunIntensity = 1, AttenuateSunLightWithDistance = -1 };
            Bodies.ViewIsLocal = Bodies.ViewIsSpacecraftLocal = false;
            Bodies.SunMsgAvailable = true;
            var source = new GameObject("Sun").AddComponent<SunBuilder>();
            source.enabled = false;
            source.transform.SetParent(root.transform);
            Bodies.SunTransform = source.transform;
            source.sunPointLight = source.gameObject.AddComponent<Light>();
            source.sunPointLight.shadows = LightShadows.Hard;
            QualitySettings.shadows = ShadowQuality.All;
            var camera = new GameObject("Viewer").AddComponent<Camera>();
            camera.transform.SetParent(root.transform);
            camera.transform.position = Vector3.back * 24; // [Unity units]
            camera.enabled = false;
            camera.targetTexture = output = RenderTexture.GetTemporary(320, 240, 24);
            Cameras.MainCamera = camera;

            var other = Body("Other", Vector3.one);
            var hidden = Body("Sprite", Vector3.one);
            var message = new VizMessage
            {
                CelestialBodies = { new VizMessage.Types.CelestialBody { Position = { 0, 0, 0 } } }
            };
            foreach (var ship in new[] { chaser, other, hidden })
            {
                ship.spacecraftModel = Object.Instantiate(Resources.Load<GameObject>("Models/BSKSAT_model"),
                    ship.transform);
                ship.transform.position = Vector3.right * (ship.spacecraftIndex * 8 - 4); // [Unity units]
                message.Spacecraft.Add(new VizMessage.Types.Spacecraft
                {
                    Position = { ship == chaser ? 1.5e11 : -1.5e11, 0, 0 } // [m]
                });
            }
            MessageList.AddLiveMessage(message);
            hidden.spacecraftModel.SetActive(false);
            other.transform.localScale = 1.5f * Vector3.one;
            var first = chaser.ModelRenderers[0];
            var second = other.ModelRenderers[0];
            var original = first.sharedMaterial;
            first.SetPropertyBlock(previous);
            var slot = new MaterialPropertyBlock();
            slot.SetColor("_Color", Color.cyan);
            first.SetPropertyBlock(slot, 0);
            var block = new MaterialPropertyBlock();

            PersistentUserSettings.SolarShadowLimit = 1;
            light.BeginView(camera);
            Assert.AreEqual("Vizard/Heliocentric Sunlight", first.sharedMaterial.shader.name);
            first.GetPropertyBlock(block);
            Assert.AreEqual(7, block.GetFloat("_Original"), "Preserve the renderer override during the draw");
            first.GetPropertyBlock(block, 0);
            Assert.AreEqual(Color.cyan, block.GetColor("_Color"));
            Assert.AreEqual(Vector3.forward, (Vector3)block.GetVector("_VehicleSun"));
            Assert.AreEqual(1f / 1024, block.GetVector("_VehicleTile").w);
            foreach (var mesh in chaser.ModelRenderers)
            {
                mesh.GetPropertyBlock(block);
                Assert.AreEqual(Vector3.forward, (Vector3)block.GetVector("_VehicleSun"));
                Assert.AreEqual(1f / 1024, block.GetVector("_VehicleTile").w);
            }
            var atlas = (RenderTexture)block.GetTexture("_VehicleDepth");
            Assert.IsTrue(atlas && atlas.IsCreated());
            var sample = new Texture2D(8, 8, TextureFormat.RFloat, false);
            try
            {
                RenderTexture.active = atlas;
                sample.ReadPixels(new Rect(atlas.width / 2 - 4, atlas.height / 2 - 4, 8, 8), 0, 0);
                Assert.That(sample.GetPixel(4, 4).r, Is.InRange(.01f, .99f), "Missing depth draw");
            }
            finally
            {
                RenderTexture.active = previousActive;
                Object.DestroyImmediate(sample);
            }
            second.GetPropertyBlock(block);
            Assert.AreEqual(Vector3.back, (Vector3)block.GetVector("_VehicleSun"));
            Assert.AreEqual(Vector4.zero, block.GetVector("_VehicleTile"));
            Assert.IsFalse(hidden.ModelRenderers[0].HasPropertyBlock());
            light.EndView();
            Assert.AreSame(original, first.sharedMaterial);
            first.GetPropertyBlock(block);
            Assert.AreEqual(7, block.GetFloat("_Original"));
            Assert.AreEqual(Vector4.zero, block.GetVector("_VehicleSun"));
            first.GetPropertyBlock(block, 0);
            Assert.AreEqual(Color.cyan, block.GetColor("_Color"));
            Assert.AreEqual(Vector4.zero, block.GetVector("_VehicleSun"));
            first.SetPropertyBlock(null, 0);
            first.SetPropertyBlock(null);
            Assert.IsFalse(second.HasPropertyBlock());

            Cameras.CameraTarget = source.gameObject;
            Cameras.CameraTargetIsSpacecraftOrEffector = false;
            light.BeginView(camera);
            second.GetPropertyBlock(block);
            Assert.AreEqual(1f / 512, block.GetVector("_VehicleTile").w, "Larger visible model wins");
            light.EndView();
            Assert.IsFalse(first.HasPropertyBlock(), "A reused binding must not restore a stale override");
            Assert.IsFalse(second.HasPropertyBlock());
            PersistentUserSettings.SolarShadowLimit = 0;
            light.BeginView(camera);
            second.GetPropertyBlock(block);
            Assert.AreEqual(Vector3.back, (Vector3)block.GetVector("_VehicleSun"));
            Assert.AreEqual(Vector4.zero, block.GetVector("_VehicleTile"));
            light.EndView();
            Bodies.SunMsgAvailable = false;
            light.BeginView(camera);
            Assert.AreSame(original, first.sharedMaterial);
        }
        finally
        {
            light.Release();
            PersistentUserSettings.persistentSettingsFromLastSave = settings;
            (Bodies.SunMsgAvailable, Bodies.SunTransform, PersistentUserSettings.SolarShadowLimit,
                QualitySettings.shadows, Cameras.MainCamera) = old;
        }
    }

    [TestCase(1f, false)]
    [TestCase(2000f, false)]
    [TestCase(1f, true)]
    public void CloseShadowSplitsFollowAssemblyAtLocalScale(float scale, bool formation)
    {
        float near = .1f * scale; // [Unity units]
        float range = 150 * scale; // [Unity units]
        float focus = SpacecraftCameraShadows.LocalShadowFocus(near, 6 * scale, 3 * scale,
            formation, ref range, out var splits);
        Assert.AreEqual(1f, focus);
        if (formation) Assert.AreEqual(150 * scale, range, "Keep distant formation members in shadow range");
        else Assert.Less(range, 40 * scale, "A single assembly can use a shorter range");

        var ends = (Vector3.one * near + splits * (range - near)) / scale; // [m]
        Assert.That(ends.x, Is.InRange(.1f, 6f));
        Assert.Greater(ends.y, 6f);
        Assert.Greater(ends.z, ends.y);
        Assert.Greater(ends.z, 9f, "The farthest attached part still receives detailed shadows");
        Assert.Less(splits.z, 1f);
    }

    [Test]
    public void LocalShadowFocusFadesBeforeTheProjectionLimit()
    {
        float range = 40; // [Unity units] Limited by a projected planet.
        float Focus(float depth) => SpacecraftCameraShadows.LocalShadowFocus(1, depth, 2, false,
            ref range, out _);
        Assert.AreEqual(0f, Focus(.5f), "Target is behind the near plane");
        Assert.AreEqual(1f, Focus(16));
        Assert.That(Focus(24), Is.InRange(.4f, .6f));
        Assert.AreEqual(0f, Focus(30));
        Assert.AreEqual(40, range);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OnlyTheLocalViewerChangesSunShadowsAndRestoresThem(bool recordedSun)
    {
        var oldView = (Cameras.MainCamera, DataManager.InNoDisplayMode, PersistentUserSettings.PlanetshineMultiplier);
        var oldSun = (Bodies.SunMsgAvailable, Bodies.SunTransform, VizardGUISettings.MainLight);
        var oldQuality = (QualitySettings.shadows, QualitySettings.shadowCascades, QualitySettings.shadowCascade4Split);
        var oldFleet = (Craft.ParentSpacecraftList, Craft.ParentAndEffectorDictionary);
        var camera = new GameObject("Viewer").AddComponent<Camera>();
        camera.transform.SetParent(root.transform);
        camera.enabled = false;
        camera.transform.position = 6 * Vector3.back; // [Unity units]
        var shadows = camera.gameObject.AddComponent<SpacecraftCameraShadows>();
        var source = new GameObject("Sun");
        source.transform.SetParent(root.transform);
        var sun = source.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.shadows = LightShadows.Hard;
        sun.shadowNormalBias = .18f;
        var bus = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bus.transform.SetParent(chaser.transform);

        try
        {
            chaser.spacecraftName = chaser.name;
            Craft.ParentSpacecraftList = new List<GameObject> { chaser.gameObject };
            Craft.ParentAndEffectorDictionary = new Dictionary<string, List<int>>();
            Bodies.SunMsgAvailable = recordedSun;
            VizardGUISettings.MainLight = source;
            if (recordedSun)
            {
                var star = source.AddComponent<SunBuilder>();
                star.enabled = false;
                star.sunDirectionalLight = sun;
                Bodies.SunTransform = source.transform;
            }
            Cameras.MainCamera = camera;
            PersistentUserSettings.PlanetshineMultiplier = 0;
            Bodies.SpacecraftLocalViewScale = 1; // [Unity units/m]
            Cameras.DistanceToProjectionWallUnityUnits = 1000; // [Unity units]
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowCascades = 4;
            QualitySettings.shadowDistance = 150; // [Unity units]
            var original = QualitySettings.shadowCascade4Split = new Vector3(.07f, .2f, .47f);
            Bodies.ViewIsLocal = Bodies.ViewIsSpacecraftLocal = true;

            void AssertRestored()
            {
                Assert.AreEqual(original, QualitySettings.shadowCascade4Split);
                Assert.AreEqual(150f, QualitySettings.shadowDistance);
                Assert.AreEqual(.18f, sun.shadowNormalBias, 1e-5f);
            }

            DataManager.InNoDisplayMode = true;
            shadows.SendMessage("OnPreCull");
            AssertRestored();
            shadows.SendMessage("OnPostRender");

            DataManager.InNoDisplayMode = false;
            Bodies.ViewIsSpacecraftLocal = false;
            shadows.SendMessage("OnPreCull");
            AssertRestored();
            shadows.SendMessage("OnPostRender");

            Bodies.ViewIsSpacecraftLocal = true;
            QualitySettings.shadowCascades = 2;
            shadows.SendMessage("OnPreCull");
            AssertRestored();
            shadows.SendMessage("OnPostRender");

            QualitySettings.shadowCascades = 4;
            shadows.SendMessage("OnPreCull");
            float busRange = QualitySettings.shadowDistance; // [Unity units]
            Assert.Less(busRange, 150f);
            Assert.AreNotEqual(original, QualitySettings.shadowCascade4Split);
            Assert.AreEqual(.1f, sun.shadowNormalBias, 1e-5f);
            Assert.AreEqual(LightShadows.Hard, sun.shadows);
            shadows.SendMessage("OnPostRender");
            AssertRestored();

            // The panel has a separate BSK state but belongs to the same spacecraft.
            var panel = Body("Panel", Vector3.one);
            panel.isEffector = true;
            GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(panel.transform);
            panel.transform.position = 4 * Vector3.forward; // [Unity units]
            Craft.ParentAndEffectorDictionary[chaser.name] = new List<int> { panel.spacecraftIndex };
            shadows.SendMessage("OnPreCull");
            Assert.Greater(QualitySettings.shadowDistance, busRange, "Include the extended panel");
            Assert.Less(QualitySettings.shadowDistance, 150f, "An attached panel is not a second vehicle");
            shadows.SendMessage("OnPostRender");
            AssertRestored();

            Craft.ParentSpacecraftList.Add(Body("Target", Vector3.one).gameObject);
            shadows.SendMessage("OnPreCull");
            Assert.AreEqual(150f, QualitySettings.shadowDistance, "Preserve formation range");
            Assert.AreNotEqual(original, QualitySettings.shadowCascade4Split);
            shadows.enabled = false;
            AssertRestored();
        }
        finally
        {
            shadows.enabled = false;
            (Craft.ParentSpacecraftList, Craft.ParentAndEffectorDictionary) = oldFleet;
            (QualitySettings.shadows, QualitySettings.shadowCascades, QualitySettings.shadowCascade4Split) = oldQuality;
            (Bodies.SunMsgAvailable, Bodies.SunTransform, VizardGUISettings.MainLight) = oldSun;
            (Cameras.MainCamera, DataManager.InNoDisplayMode, PersistentUserSettings.PlanetshineMultiplier) = oldView;
        }
    }

    [TestCase(1f)]
    [TestCase(2000f)]
    public void NoDisplayMainCameraKeepsInstrumentDepthRangeDuringCulling(float scale)
    {
        var previous = (Cameras.MainCamera, DataManager.InNoDisplayMode);
        var camera = root.AddComponent<Camera>();
        camera.enabled = false;
        var shadows = root.AddComponent<SpacecraftCameraShadows>();
        try
        {
            DataManager.InNoDisplayMode = true;
            Cameras.MainCamera = camera;
            Bodies.ViewIsLocal = Bodies.ViewIsSpacecraftLocal = true;
            Bodies.SpacecraftLocalViewScale = scale; // [Unity units/m]
            Cameras.DistanceToProjectionWallUnityUnits = 1000; // [Unity units]
            CameraMessageUtilities.SetDepthClippingPlanes(camera, .1f, 100f); // [m]
            shadows.SendMessage("OnPreCull");
            Assert.AreEqual(.1f * scale, camera.nearClipPlane);
            Assert.AreEqual(100f * scale, camera.farClipPlane);
        }
        finally
        {
            shadows.SendMessage("OnPostRender");
            (Cameras.MainCamera, DataManager.InNoDisplayMode) = previous;
        }
    }

    [Test]
    public void ViewerClipFollowsTargetAndCoversDistantBodies()
    {
        const float wide = 1e8f; // [Unity units]
        Bodies.ViewIsSpacecraftLocal = true;
        Cameras.DistanceToProjectionWallUnityUnits = 1000; // [Unity units]
        float close = SpacecraftCameraShadows.ViewerFarPlane(Vector3.zero, wide);
        Assert.Less(close, 200000);
        Assert.Greater(close, 150000);
        var disk = new GameObject("Projected body");
        disk.transform.SetParent(root.transform);
        Bodies.CelestialBodiesList.Add(disk);
        disk.transform.position = Vector3.forward * 180000; // [Unity units]
        disk.transform.localScale = Vector3.one * 80000; // [Unity units]
        Assert.Greater(SpacecraftCameraShadows.ViewerFarPlane(Vector3.zero, wide), 260000);
        Bodies.ViewIsSpacecraftLocal = false;
        disk.transform.position = Vector3.forward * 2400000; // [Unity units]
        Assert.Greater(SpacecraftCameraShadows.ViewerFarPlane(Vector3.zero, wide), 2480000);
        Assert.AreEqual(.6f, SpacecraftCameraShadows.ViewerNearPlane(10, 6, close), 1e-6f);
        Assert.AreEqual(.1f, SpacecraftCameraShadows.ViewerNearPlane(.1f, 6, close));
        Assert.AreEqual(10, SpacecraftCameraShadows.ViewerNearPlane(10, 350, 1e6f));
        Assert.AreEqual(7, SpacecraftCameraShadows.ViewerNearPlane(.1f, 33, 14e6f));
        Assert.AreEqual(9, SpacecraftCameraShadows.ViewerNearPlane(10, 30, 28e6f), 1e-5f);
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

    [TestCase(8193L)]
    [TestCase(long.MaxValue)]
    public void LegacyCameraWarnsWhenClampingResolution(long width)
    {
        var instrument = Instrument(1).GetComponent<InstrumentCameraMethods>();
        var config = Reconfigure(32, 32);
        config.Resolution[0] = width; // [pixels]
        string previous = VizardGUISettings.ConsoleMsgText;
        try
        {
            VizardGUISettings.ConsoleMsgText = "";
            instrument.ConfigureInstrumentCamera(config);
            Assert.AreEqual(8192, instrument.reqWidth);
            Assert.AreEqual(32, instrument.reqHeight);
            StringAssert.Contains("Camera 1", VizardGUISettings.ConsoleMsgText);
            StringAssert.Contains("8192 x 32", VizardGUISettings.ConsoleMsgText);
            Assert.AreEqual(width, config.Resolution[0], "Preserve the recorded request.");
        }
        finally { VizardGUISettings.ConsoleMsgText = previous; }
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

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void SeekingAcrossCameraChangesRestoresSetup(int seek)
    {
        var old = (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage);
        try
        {
            DataManager.IsLiveSim = true;
            var instrument = Instrument(2).GetComponent<InstrumentCameraMethods>();
            var first = Reconfigure(32, 32);
            var second = Reconfigure(80, 60);
            second.RenderMode = 1;
            var update = Reconfigure(40, 40);
            update.UpdateCameraParameters = true;
            MessageList.AddLiveMessage(new VizMessage { Settings = new VizMessage.Types.VizSettingsPb(), Cameras = { first } });
            MessageList.AddLiveMessage(new VizMessage { Cameras = { first.Clone() } });
            MessageList.AddLiveMessage(new VizMessage { Settings = new VizMessage.Types.VizSettingsPb(), Cameras = { second } });
            MessageList.AddLiveMessage(new VizMessage { Cameras = { second.Clone() } });
            MessageList.AddLiveMessage(new VizMessage { Cameras = { update } });
            MessageList.AddLiveMessage(new VizMessage());
            void Check(int index, int width, bool depth)
            {
                MessageList.CurrentIndex = index;
                instrument.SendMessage("Update");
                Assert.AreEqual(width, instrument.reqWidth, $"Frame {index}");
                Assert.AreEqual(depth, instrument.GetComponent<EnableDepthLayer>().enabled);
            }
            Check(5, 40, false);
            DataManager.DisplayMostRecentMessage = false;
            Check(seek, seek < 2 ? 32 : 80, seek >= 2);
            Check(5, 40, false);
            MessageList.CompressLiveMessages(1, 3); // Retain frame 3, dropping setup 2.
            Check(0, 32, false);
            Check(1, 80, true);
        }
        finally { (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage) = old; }
    }

    [Test]
    public void SeekingAcrossCameraChangesInBufferedRecordingUsesSkippedSetup()
    {
        var path = System.IO.Path.GetTempFileName();
        var old = DataManager.IsLiveSim;
        try
        {
            DataManager.IsLiveSim = false;
            var instrument = Instrument(2).GetComponent<InstrumentCameraMethods>();
            using (var stream = System.IO.File.Create(path))
            {
                for (int i = 0; i < 80; i++)
                {
                    var frame = new VizMessage { CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = i } };
                    if (i == 0 || i == 40)
                    {
                        frame.Settings = new VizMessage.Types.VizSettingsPb();
                        frame.Cameras.Add(i == 0 ? Reconfigure(32, 32) : Reconfigure(80, 60));
                    }
                    else frame.Cameras.Add(Reconfigure(24, 24)); // Telemetry without an update flag.
                    Google.Protobuf.MessageExtensions.WriteDelimitedTo(frame, stream);
                }
            }
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path, 1));
            Assert.Less(MessageList.NumberOfMessagesInBuffer(), 40);
            foreach (int i in new[] { 60, 5 })
            {
                MessageList.SetNextIndex(i);
                MessageList.SetNextIndex(i);
                instrument.SendMessage("Update");
                Assert.AreEqual(i == 60 ? 80 : 32, instrument.reqWidth);
            }
        }
        finally
        {
            System.IO.File.Delete(path);
            DataManager.IsLiveSim = old;
        }
    }

    [Test]
    public void CompressedCameraChangesSurviveRecordingAndReload()
    {
        var path = System.IO.Path.GetTempFileName();
        var old = (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage);
        try
        {
            DataManager.IsLiveSim = true;
            var instrument = Instrument(2).GetComponent<InstrumentCameraMethods>();
            var setup = Reconfigure(80, 60);
            setup.RenderMode = 1;
            for (int i = 0; i < 3; i++)
            {
                var frame = new VizMessage { CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = i } };
                if (i != 2) frame.Settings = new VizMessage.Types.VizSettingsPb();
                frame.Cameras.Add(i == 0 ? Reconfigure(32, 32) : setup.Clone());
                MessageList.AddLiveMessage(frame);
            }
            MessageList.CompressLiveMessages(1, 2);
            using (var stream = System.IO.File.Create(path))
                for (int i = 0; i < MessageList.TimestepsTotal; i++)
                    Google.Protobuf.MessageExtensions.WriteDelimitedTo(MessageList.MessageForRecording(i, 0), stream);
            Assert.IsFalse(MessageList.GetMessageAtIndex(1).Cameras[0].UpdateCameraParameters);
            DataManager.IsLiveSim = false;
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path));
            MessageList.SetNextIndex(1);
            instrument.SendMessage("Update");
            Assert.AreEqual(80, instrument.reqWidth);
            Assert.IsTrue(instrument.GetComponent<EnableDepthLayer>().enabled);
        }
        finally
        {
            System.IO.File.Delete(path);
            (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage) = old;
        }
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void InstrumentLightFollowsHostAndRestoresDisplay(bool local, bool eclipsed)
    {
        var camera = Instrument(1);
        Bodies.ViewIsLocal = Bodies.ViewIsSpacecraftLocal = local;
        var sun = new GameObject("Sun").AddComponent<SunBuilder>();
        sun.transform.SetParent(root.transform);
        sun.sunPointLight = new GameObject("Point").AddComponent<Light>();
        sun.sunDirectionalLight = new GameObject("Directional").AddComponent<Light>();
        var light = sun.sunDirectionalLight;
        light.type = LightType.Directional;
        light.transform.SetParent(sun.transform);
        sun.sunPointLight.transform.SetParent(sun.transform);
        light.gameObject.SetActive(local);
        sun.sunPointLight.gameObject.SetActive(!local);
        light.intensity = 3;
        Bodies.CelestialBodiesList.Add(sun.gameObject);
        double distance = 2e3 * Bodies.GetAveDistanceToSun("earth"); // [m]
        var frame = new VizMessage
        {
            Spacecraft = { new VizMessage.Types.Spacecraft { Position = { 0, 0, 0 } } },
            CelestialBodies = { new VizMessage.Types.CelestialBody { Position = { 0, distance, 0 } } }
        };
        if (eclipsed)
        {
            var planet = new GameObject("Planet").AddComponent<PlanetController>();
            planet.transform.SetParent(root.transform);
            planet.planetIndex = 1;
            planet.planetRadius = 1000; // [m]
            Bodies.CelestialBodiesList.Add(planet.gameObject);
            frame.CelestialBodies.Add(new VizMessage.Types.CelestialBody { Position = { 0, 10000, 0 } });
        }
        MessageList.AddLiveMessage(frame);
        chaser.gameObject.layer = eclipsed ? 11 : 7;
        var settings = PersistentUserSettings.persistentSettingsFromLastSave;
        var projection = new InstrumentSceneProjection();
        try
        {
            PersistentUserSettings.persistentSettingsFromLastSave = new VizMessage.Types.VizSettingsPb
                { AttenuateSunLightWithDistance = 1, SunIntensity = 2 };
            projection.Apply(camera.transform, false);
            Assert.IsTrue(light.gameObject.activeSelf);
            Assert.IsFalse(sun.sunPointLight.gameObject.activeSelf);
            Assert.Less(Vector3.Angle(Vector3.left, light.transform.forward), 0.01f);
            Assert.AreEqual(0.5f, light.intensity, 1e-5f);
            Assert.AreEqual(eclipsed ? 7 : 11, chaser.gameObject.layer);
        }
        finally
        {
            projection.RestoreDisplay();
            PersistentUserSettings.persistentSettingsFromLastSave = settings;
        }
        Assert.AreEqual(local, light.gameObject.activeSelf);
        Assert.AreEqual(!local, sun.sunPointLight.gameObject.activeSelf);
        Assert.AreEqual(Vector3.forward, light.transform.forward);
        Assert.AreEqual(3, light.intensity);
        Assert.AreEqual(eclipsed ? 11 : 7, chaser.gameObject.layer);
    }

    [TestCase("NASA_SVS")]
    [TestCase("black")]
    public void ChangingTheDisplaySkyPreservesExplicitInstrumentSettings(string background)
    {
        var camera = Instrument(1);
        var instrument = camera.GetComponent<InstrumentCameraMethods>();
        var config = Reconfigure(32, 32);
        config.Skybox = background;
        instrument.ConfigureInstrumentCamera(config);
        camera.enabled = true;
        Assert.IsTrue(instrument.usingCustomSkyboxForCamera);
        var expected = camera.clearFlags;
        var dropdown = root.AddComponent<SkyboxDropdown>();
        var old = (VizardGUISettings.SkyboxIsTexture, VizardGUISettings.SkyboxColor, VizardGUISettings.CurrentSkybox);
        try
        {
            if (background == "black")
                dropdown.SendMessage("UseResourcesSkyboxTexture", "Materials/Skyboxes/NASA_SVS_StarMap");
            else
                dropdown.SetSkyboxToBlack();
            instrument.ConfigureInstrumentCamera(config.Clone());
            Assert.AreEqual(expected, camera.clearFlags);
        }
        finally { (VizardGUISettings.SkyboxIsTexture, VizardGUISettings.SkyboxColor, VizardGUISettings.CurrentSkybox) = old; }
    }

    [TestCase(4, 800, true)]
    [TestCase(4, 995, true)]
    [TestCase(1, 1200, true)]
    [TestCase(4, 15000, true)]
    [TestCase(1, 14000000, false)]
    public void InstrumentOrdersTargetAgainstNearSurface(float scale, double range, bool inFront)
    {
        var camera = Instrument(scale);
        camera.transform.localPosition = Vector3.forward * 1.5f; // [m]
        var target = Body("Target", Vector3.one);
        var planet = new GameObject("Earth").AddComponent<PlanetController>();
        planet.transform.SetParent(root.transform);
        planet.planetRadius = 6378137; // [m]
        Bodies.CelestialBodiesList.Add(planet.gameObject);
        const double radius = 6700000; // [m]
        MessageList.AddLiveMessage(new VizMessage
        {
            Spacecraft =
            {
                new VizMessage.Types.Spacecraft { Position = { radius, 0, 0 } },
                new VizMessage.Types.Spacecraft { Position = { radius - range, 0, 0 } }
            },
            CelestialBodies = { new VizMessage.Types.CelestialBody { Position = { 0, 0, 0 } } }
        });
        var projection = new InstrumentSceneProjection();
        try
        {
            projection.Apply(camera.transform, false);
            float surface = planet.transform.position.z - planet.transform.localScale.z;
            Assert.Greater(surface, camera.transform.position.z);
            Assert.AreEqual(inFront, target.transform.position.z < surface);
        }
        finally { projection.RestoreDisplay(); }
    }

    // Exercise conventional depth even on the Metal test host. The camera looks
    // down -X in Basilisk, which is +Z after conversion to Unity coordinates.
    private Camera PlanetCamera(float scale, double distance)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("Camera rendering requires a graphics device.");

        Bodies.SpacecraftLocalViewScale = scale;
        var camera = new GameObject("Color instrument").AddComponent<Camera>();
        camera.enabled = false;
        camera.transform.SetParent(chaser.transform, false);
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.fieldOfView = 50; // [deg]
        camera.cullingMask = 1 << 30;
        output = RenderTexture.GetTemporary(64, 64, 24);
        camera.targetTexture = output;
        CameraMessageUtilities.SetLocalColorClippingPlanes(camera);
        var planet = new GameObject("Earth").AddComponent<PlanetController>();
        planet.transform.SetParent(root.transform);
        planet.planetRadius = 6378137; // [m]
        planet.planetModel = GameObject.CreatePrimitive(PrimitiveType.Quad);
        planet.planetModel.layer = 30;
        planet.planetModel.transform.SetParent(planet.transform, false);
        planet.planetModel.transform.localScale = Vector3.one * 2;
        Bodies.CelestialBodiesList.Add(planet.gameObject);
        MessageList.AddLiveMessage(new VizMessage
        {
            Spacecraft = { new VizMessage.Types.Spacecraft { Position = { 0, 0, 0 } } },
            CelestialBodies = { new VizMessage.Types.CelestialBody { Position = { -distance, 0, 0 } } }
        });
        return camera;
    }

    [TestCase(1f, 6378137f)]
    [TestCase(4f, 3396190f)]
    [TestCase(2000f, 6051800f)]
    public void ColorDepthSeparatesPlanetAndRearAtmosphere(float scale, float radius)
    {
        var camera = PlanetCamera(scale, 4.0 * radius);
        Bodies.CelestialBodiesList[0].GetComponent<PlanetController>().planetRadius = radius;
        float originalNear = camera.nearClipPlane;
        var projection = new InstrumentSceneProjection();
        try
        {
            projection.Apply(camera.transform, depth: false, reversedZ: false);
            // Count depth codes between the sub-camera surface and the far
            // atmosphere. The old 1 mm plane collapses both to the last code.
            double separation = camera.nearClipPlane / scale * (1.0 / (3 * radius) - 1.0 / (5.015 * radius));
            Assert.Greater(separation * 16777215, 8);
            Assert.Less(camera.nearClipPlane, 3 * radius * scale);
            Assert.Greater(camera.farClipPlane, 5.015 * radius * scale);
            Assert.AreEqual(CameraClearFlags.SolidColor, camera.clearFlags);
        }
        finally { projection.RestoreDisplay(); }
        Assert.AreEqual(originalNear, camera.nearClipPlane);
    }

    [TestCase(90f)]
    [TestCase(180f)]
    public void OffAxisPlanetLeavesLocalRangeAlone(float angle)
    {
        var camera = PlanetCamera(1, 25512548); // [m]
        camera.transform.localRotation = Quaternion.Euler(0, angle, 0);
        float near = camera.nearClipPlane;
        var projection = new InstrumentSceneProjection();
        try
        {
            projection.Apply(camera.transform, depth: false, reversedZ: false);
            Assert.AreEqual(near, camera.nearClipPlane);
            Assert.AreEqual(CameraClearFlags.SolidColor, camera.clearFlags);
        }
        finally { projection.RestoreDisplay(); }
    }

    [Test]
    public void BackgroundPlanetDoesNotMoveNearSurfaceIntoLowPrecisionPass()
    {
        var camera = PlanetCamera(1, 6700000); // [m]
        var other = new GameObject("Mars").AddComponent<PlanetController>();
        other.transform.SetParent(root.transform);
        other.planetRadius = 3396190; // [m]
        other.planetIndex = 1;
        other.planetModel = new GameObject("Mars model");
        other.planetModel.transform.SetParent(other.transform, false);
        Bodies.CelestialBodiesList.Add(other.gameObject);
        MessageList.CurrentMessage.CelestialBodies.Add(
            new VizMessage.Types.CelestialBody { Position = { -2e11, 0, 0 } }); // [m]
        var projection = new InstrumentSceneProjection();
        try
        {
            projection.Apply(camera.transform, depth: false, reversedZ: false);
            Assert.Greater(camera.nearClipPlane, 100f); // [m]
            Assert.Less(camera.nearClipPlane, 6700000 - 6378137); // [m]
            Assert.Greater(camera.farClipPlane, 2e11); // [m]
        }
        finally { projection.RestoreDisplay(); projection.Dispose(); }
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public void ReversedColorAndMetricDepthKeepTheirNearPlane(bool reversed, bool depth)
    {
        var camera = PlanetCamera(4, 25512548); // [m]
        if (depth) CameraMessageUtilities.SetDepthClippingPlanes(camera, 0.01f, 50f);
        float near = camera.nearClipPlane, far = camera.farClipPlane;
        var projection = new InstrumentSceneProjection();
        try
        {
            projection.Apply(camera.transform, depth, reversed);
            Assert.AreEqual(near, camera.nearClipPlane);
            if (depth) Assert.AreEqual(far, camera.farClipPlane);
            Assert.AreEqual(CameraClearFlags.SolidColor, camera.clearFlags);
        }
        finally { projection.RestoreDisplay(); }
    }

    [TestCase(0.01f, 1f)]
    [TestCase(24f, 4f)]
    public void SplitColorPreservesDistantAndNearbyPixels(float meters, float scale)
    {
        var camera = PlanetCamera(scale, 25512548); // [m]
        var planet = Bodies.CelestialBodiesList[0].GetComponent<PlanetController>();
        var target = GameObject.CreatePrimitive(PrimitiveType.Quad);
        target.layer = 30;
        target.transform.SetParent(chaser.transform, false);
        target.transform.localPosition = Vector3.forward * meters;
        target.transform.localScale = Vector3.one * (0.1f * meters);
        var surface = new Material(Shader.Find("Unlit/Color")) { color = Color.red };
        var nearby = new Material(Shader.Find("Unlit/Color")) { color = Color.green };
        var image = new Texture2D(64, 64);
        var projection = new InstrumentSceneProjection();
        try
        {
            planet.planetModel.GetComponent<Renderer>().sharedMaterial = surface;
            target.GetComponent<Renderer>().sharedMaterial = nearby;
            projection.Apply(camera.transform, depth: false, reversedZ: false);
            Assert.Greater(camera.farClipPlane, meters * scale);
            Assert.Less(camera.farClipPlane, 3 * planet.planetRadius * scale);
            Assert.Less(camera.nearClipPlane, meters * scale);
            camera.Render();
            RenderTexture.active = output;
            image.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
            Assert.Greater(image.GetPixel(32, 32).g, 0.9f, "Near target clipped");
            Assert.Greater(image.GetPixel(42, 32).r, 0.9f, "Distant color lost");
            Assert.Less(image.GetPixel(2, 2).maxColorComponent, 0.1f, "Background changed");
            projection.RestoreDisplay();
            Assert.AreEqual(CameraClearFlags.SolidColor, camera.clearFlags);
            Assert.AreSame(output, camera.targetTexture);

            // A target behind the camera must not force the second pass.
            target.transform.localPosition = Vector3.back * meters;
            projection.Apply(camera.transform, depth: false, reversedZ: false);
            Assert.Greater(camera.farClipPlane, 5 * planet.planetRadius * scale);
            Assert.Greater(camera.nearClipPlane, meters * scale);
        }
        finally
        {
            projection.RestoreDisplay();
            projection.Dispose();
            Object.DestroyImmediate(surface);
            Object.DestroyImmediate(nearby);
            Object.DestroyImmediate(image);
        }
    }


    [TestCase(1f)]
    [TestCase(4f)]
    [TestCase(2000f)]
    public void InstrumentColorNearPlaneUsesPhysicalDistance(float scale)
    {
        var camera = Instrument(scale);
        CameraMessageUtilities.SetLocalColorClippingPlanes(camera);
        Assert.AreEqual(0.001f, camera.nearClipPlane / scale, 1e-7f); // [m]
    }
}
#endif
