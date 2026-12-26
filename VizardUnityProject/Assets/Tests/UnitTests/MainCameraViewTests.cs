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
using NUnit.Framework;
using UnityEngine;
using VizProtobufferMessage;
using Bodies = CelestialBodyStateUtilities;
using Cameras = MainCameraUtilities;
using Craft = SpacecraftStateUtilities;

/// <summary>Check main camera targeting, view transitions and tracking with and without a primary body.</summary>
public class MainCameraViewTests : PlaybackTestFixture
{
    private GameObject root;
    private GameObject spacecraft;
    private MainCameraViewManager view;
    private Transform rig;

    private Camera previousMainCamera;
    private List<GameObject> previousParents;
    private (bool planets, bool target, bool chief, int paths) previousDisplay;
    private (SettingsPanelMethods panel, ItsAboutTime playback) previousUI;
    private List<GameObject> previousBodies;
    private List<GameObject> previousCraft;
    private (bool local, bool spacecraft, bool spacecraftOnly, bool mostRecent) previousMode;
    private (double planet, double spacecraft, double wall, bool changed) previousScales;
    private (GameObject target, string name, int index, int parent, bool spacecraft, double range) previousCamera;

    [SetUp]
    public void SetUpCamera()
    {
        previousMainCamera = Cameras.MainCamera;
        previousParents = Craft.ParentSpacecraftList;
        previousDisplay = (VizardGUISettings.AllPlanetCSOn, VizardGUISettings.CameraTargetCSOn,
            VizardGUISettings.SetChiefToCamTgt, VizardGUISettings.RelativeTruePathChangeCount);
        previousUI = (VizardGUISettings.SettingsPanel, VizardGUISettings.PlaybackManager);
        previousBodies = Bodies.CelestialBodiesList;
        previousCraft = Craft.SpacecraftList;
        previousMode = (Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal, Craft.SpacecraftMsgOnly,
            DataManager.DisplayMostRecentMessage);
        previousScales = (Bodies.LocalPlanetViewScale, Bodies.SpacecraftLocalViewScale,
            Cameras.DistanceToProjectionWallUnityUnits, Cameras.SpacecraftLocalViewScaleChanged);
        previousCamera = (Cameras.CameraTarget, Cameras.CameraTargetName, Cameras.CameraTargetIndex,
            Cameras.CameraTargetParentBodyIndex, Cameras.CameraTargetIsSpacecraftOrEffector,
            Cameras.TrueCameraDistanceToTargetMeters);

        // Drive the camera updates explicitly without starting the GUI or input controllers.
        root = new GameObject("Camera test");
        root.SetActive(false);
        rig = new GameObject("Rig").transform;
        rig.SetParent(root.transform);
        view = rig.gameObject.AddComponent<MainCameraViewManager>();
        view.mainCameraMovementController = rig.gameObject.AddComponent<MainCameraMovementController>();
        view.cameraRigTransform = rig;

        var body = new GameObject("Bennu") { tag = "Planet" };
        body.transform.SetParent(root.transform);
        body.AddComponent<PlanetController>().planetRadius = 282.5f; // [m]
        Bodies.CelestialBodiesList = new List<GameObject> { body };
        Craft.SpacecraftList = new List<GameObject>();
        Craft.SpacecraftMsgOnly = false;
        Cameras.SpacecraftLocalViewScaleChanged = false;
        spacecraft = AddSpacecraft("bskSat");
        MessageList.AddLiveMessage(new VizMessage
        {
            CelestialBodies = { new VizMessage.Types.CelestialBody { Position = { 0, 0, 0 }, Velocity = { 0, 0, 0 } } },
            Spacecraft =
            {
                // A polar orbit like the Bennu recording. The orbit normal is Basilisk +Y.
                new VizMessage.Types.Spacecraft
                {
                    Position = { 1045, 0, 0 }, // [m]
                    Velocity = { 0, 0, -0.0684 } // [m/s]
                }
            }
        });
    }

    [TearDown]
    public void TearDownCamera()
    {
        Object.DestroyImmediate(root);
        Cameras.MainCamera = previousMainCamera;
        Craft.ParentSpacecraftList = previousParents;
        (VizardGUISettings.AllPlanetCSOn, VizardGUISettings.CameraTargetCSOn,
            VizardGUISettings.SetChiefToCamTgt, VizardGUISettings.RelativeTruePathChangeCount) = previousDisplay;
        (VizardGUISettings.SettingsPanel, VizardGUISettings.PlaybackManager) = previousUI;
        Bodies.CelestialBodiesList = previousBodies;
        Craft.SpacecraftList = previousCraft;
        (Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal, Craft.SpacecraftMsgOnly,
            DataManager.DisplayMostRecentMessage) = previousMode;
        (Bodies.LocalPlanetViewScale, Bodies.SpacecraftLocalViewScale,
            Cameras.DistanceToProjectionWallUnityUnits, Cameras.SpacecraftLocalViewScaleChanged) = previousScales;
        (Cameras.CameraTarget, Cameras.CameraTargetName, Cameras.CameraTargetIndex,
            Cameras.CameraTargetParentBodyIndex, Cameras.CameraTargetIsSpacecraftOrEffector,
            Cameras.TrueCameraDistanceToTargetMeters) = previousCamera;
    }

    private GameObject AddSpacecraft(string name)
    {
        var target = new GameObject(name) { tag = "Spacecraft" };
        target.transform.SetParent(root.transform);
        var controller = target.AddComponent<SpacecraftController>();
        controller.spacecraftName = name;
        controller.spacecraftIndex = Craft.SpacecraftList.Count;
        controller.meshDimension = 2.93f; // [m]
        controller.minDimension = 1; // [m]
        Craft.SpacecraftList.Add(target);
        return target;
    }

    [Test]
    public void PlanetReflectionFollowsVisibleAssemblyOnly()
    {
        var previousParts = Craft.ParentAndEffectorDictionary;
        var wing = AddSpacecraft("wing");
        Craft.ParentAndEffectorDictionary = new Dictionary<string, List<int>> { [spacecraft.name] = new List<int> { 1 } };
        Cameras.MainCamera = rig.gameObject.AddComponent<Camera>();
        Cameras.CameraTarget = spacecraft;
        Cameras.CameraTargetIsSpacecraftOrEffector = true;
        Bodies.ViewIsSpacecraftLocal = true;

        // Keep only the test geometry active. The fixture's rig and controllers stay inactive.
        var busModel = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var wingModel = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            spacecraft.GetComponent<SpacecraftController>().spacecraftModel = busModel;
            wing.GetComponent<SpacecraftController>().spacecraftModel = wingModel;
            wingModel.transform.position = 5 * Vector3.right; // [Unity units]
            busModel.SetActive(false);

            wingModel.transform.localScale = new Vector3(1, 1, 0); // Flat solar panel
            view.UpdateSpacecraftReflection(SpacecraftReflectionQuality.Off);
            Assert.IsNull(rig.GetComponentInChildren<ReflectionProbe>(true), "Realtime reflections disabled");
            view.UpdateSpacecraftReflection(SpacecraftReflectionQuality.Medium);
            var probe = rig.GetComponentInChildren<ReflectionProbe>(true);
            Assert.IsTrue(probe && probe.enabled);
            Assert.AreEqual(512, probe.resolution);
            view.UpdateSpacecraftReflection(SpacecraftReflectionQuality.Low);
            Assert.AreEqual(256, probe.resolution);
            view.UpdateSpacecraftReflection(SpacecraftReflectionQuality.High);
            Assert.AreEqual(1024, probe.resolution);
            view.UpdateSpacecraftReflection(SpacecraftReflectionQuality.Off);
            Assert.IsFalse(probe.enabled);
            view.UpdateSpacecraftReflection(SpacecraftReflectionQuality.Medium);
            Assert.IsTrue(probe.enabled);
            Assert.AreEqual(wingModel.transform.position, probe.transform.position);
            Assert.Greater(probe.size.z, 0f);
            Assert.AreEqual(LayerMask.GetMask("Gravity"), probe.cullingMask);
            Assert.AreNotEqual(0, probe.cullingMask);
            Assert.AreEqual(UnityEngine.Rendering.ReflectionProbeMode.Realtime, probe.mode);

            busModel.SetActive(true);
            wingModel.transform.position = 4 * Vector3.up; // [Unity units]
            Cameras.MainCamera.farClipPlane = 2200f; // [Unity units]
            view.UpdateSpacecraftReflection(SpacecraftReflectionQuality.Medium);
            Assert.AreEqual(1, rig.GetComponentsInChildren<ReflectionProbe>(true).Length);
            Assert.AreEqual(2 * Vector3.up, probe.transform.position); // [Unity units]
            Assert.GreaterOrEqual(probe.size.y, 5f); // [Unity units]
            Assert.AreEqual(Cameras.MainCamera.farClipPlane, probe.farClipPlane);

            Bodies.ViewIsSpacecraftLocal = false;
            view.UpdateSpacecraftReflection(SpacecraftReflectionQuality.Medium);
            Assert.IsFalse(probe.enabled);
            Bodies.ViewIsSpacecraftLocal = true;
            view.UpdateSpacecraftReflection(SpacecraftReflectionQuality.Medium);
            Assert.IsTrue(probe.enabled);
            Cameras.CameraTarget = AddSpacecraft("other");
            view.UpdateSpacecraftReflection(SpacecraftReflectionQuality.Medium);
            Assert.IsFalse(probe.enabled, "The other spacecraft has no visible model");
            Cameras.CameraTarget = spacecraft;
            view.UpdateSpacecraftReflection(SpacecraftReflectionQuality.Medium);
            Assert.IsTrue(probe.enabled);
            busModel.SetActive(false);
            wingModel.SetActive(false);
            view.UpdateSpacecraftReflection(SpacecraftReflectionQuality.Medium);
            Assert.IsFalse(probe.enabled);
        }
        finally
        {
            Craft.ParentAndEffectorDictionary = previousParts;
            Object.DestroyImmediate(busModel);
            Object.DestroyImmediate(wingModel);
        }
    }

    [Test]
    public void DefaultGoldSpacecraftKeepsItsLogoSlotsAndOneCellMesh()
    {
        var ship = Resources.Load<GameObject>("Prefabs/basiliskSpacecraftTemplate")
            .GetComponent<SpacecraftController>().spacecraftModel;
        Assert.IsTrue(ship.transform.Find("Decal_MinusZ"));
        Assert.IsTrue(ship.transform.Find("BSKLogo"));
        var renderers = ship.GetComponentsInChildren<MeshRenderer>(true);
        Assert.AreEqual(4, renderers.Length);
        int panels = 0;
        long triangles = 0;
        foreach (var mesh in renderers)
        {
            triangles += mesh.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0) / 3;
            if (mesh.CompareTag("ReflectiveSolarPanel"))
            {
                panels++;
                Assert.AreEqual(UnityEngine.Rendering.ReflectionProbeUsage.Simple, mesh.reflectionProbeUsage);
            }
        }
        Assert.AreEqual(1, panels);
        Assert.AreEqual(6704, triangles);
        var blanket = ship.GetComponent<MeshRenderer>().sharedMaterial;
        Assert.IsTrue(blanket.GetTexture("_BumpMap"));
        Assert.IsTrue(blanket.GetTexture("_MetallicGlossMap"));
        Assert.IsFalse(blanket.IsKeywordEnabled("_EMISSION"));
    }

    private void SetUpPlanetshineView()
    {
        Bodies.ViewIsLocal = true;
        Cameras.CameraTarget = spacecraft;
        Cameras.CameraTargetIndex = 0;
        Cameras.CameraTargetIsSpacecraftOrEffector = true;
        var planet = Bodies.CelestialBodiesList[0].GetComponent<PlanetController>();
        planet.planetIndex = 0;
        planet.planetRadius = 522.5f; // [m] Half the range in the camera fixture.
        planet.bodyDictionaryKey = "earth";
    }

    [Test]
    public void PlanetshineWithoutSunFollowsTheDirectionalLight()
    {
        var previous = (Bodies.SunMsgAvailable, Bodies.SunTransform, VizardGUISettings.MainLight,
            PersistentUserSettings.PlanetshineMultiplier);
        var fallback = Object.Instantiate(Resources.Load<GameObject>("Prefabs/NoSunMsgLight"));
        try
        {
            Bodies.SunMsgAvailable = false;
            Bodies.SunTransform = null;
            VizardGUISettings.MainLight = fallback;
            SetUpPlanetshineView();
            var light = fallback.GetComponent<Light>();
            light.intensity = 1.6f;
            // The spacecraft is on BSK +X (Unity -Z). Rays along +Z illuminate the near side.
            light.transform.forward = Vector3.forward;
            var glow = new Planetshine();
            foreach (float multiplier in new[] { 0f, 1f, 2f, 0f })
            {
                PersistentUserSettings.PlanetshineMultiplier = multiplier;
                glow.BeginView();
                var child = fallback.transform.Find("Planetshine");
                if (multiplier == 0)
                    Assert.IsTrue(!child || !child.GetComponent<Light>().enabled);
                else
                {
                    Assert.IsNotNull(child);
                    var fill = child.GetComponent<Light>();
                    Assert.IsTrue(fill.enabled);
                    Assert.AreEqual(1.6f * .16f * .25f * multiplier, fill.intensity, 1e-6f);
                    Assert.AreEqual(LayerMask.GetMask("Spacecraft"), fill.cullingMask);
                    Assert.Greater(Vector3.Dot(Vector3.back, fill.transform.forward), .999f);
                    var fillDirection = Shader.GetGlobalVector("_VizardPlanetshine");
                    Assert.AreEqual(1, fillDirection.w);
                    Assert.Greater(Vector3.Dot((Vector3)fillDirection, -fill.transform.forward), .999f);
                }
                glow.EndView();
                Assert.AreEqual(Vector4.zero, Shader.GetGlobalVector("_VizardPlanetshine"));
                if (child) Assert.IsFalse(child.GetComponent<Light>().enabled);
                Assert.AreEqual(1.6f, light.intensity);
            }

            // A quarter phase returns 1/pi as much light as full phase.
            PersistentUserSettings.PlanetshineMultiplier = 1f;
            light.transform.forward = Vector3.right;
            light.intensity = .8f;
            glow.BeginView();
            var bounce = fallback.transform.Find("Planetshine").GetComponent<Light>();
            Assert.IsTrue(bounce.enabled);
            Assert.AreEqual(.8f * .16f * .25f / Mathf.PI, bounce.intensity, 1e-6f);
            glow.EndView();

            light.transform.forward = Vector3.back;
            glow.BeginView();
            Assert.IsFalse(bounce.enabled);
        }
        finally
        {
            Object.DestroyImmediate(fallback);
            (Bodies.SunMsgAvailable, Bodies.SunTransform, VizardGUISettings.MainLight,
                PersistentUserSettings.PlanetshineMultiplier) = previous;
        }
    }

    [Test]
    public void PlanetshineSkipsUnavailableLightAndNonSpacecraftViews()
    {
        var previous = (Bodies.SunMsgAvailable, Bodies.SunTransform, VizardGUISettings.MainLight,
            PersistentUserSettings.PlanetshineMultiplier);
        var fallback = new GameObject("Fallback light");
        try
        {
            SetUpPlanetshineView();
            var glow = new Planetshine();
            PersistentUserSettings.PlanetshineMultiplier = 1f;
            Bodies.SunMsgAvailable = false;
            Bodies.SunTransform = null;
            VizardGUISettings.MainLight = null;
            glow.BeginView();

            VizardGUISettings.MainLight = fallback;
            var light = fallback.AddComponent<Light>();
            light.type = LightType.Directional;
            light.enabled = false;
            glow.BeginView();
            light.enabled = true;
            light.intensity = 0;
            glow.BeginView();
            light.intensity = 1;
            Bodies.ViewIsLocal = false;
            glow.BeginView();
            Bodies.ViewIsLocal = true;
            Cameras.CameraTargetIsSpacecraftOrEffector = false;
            glow.BeginView();

            // A missing Sun object during setup must not substitute the fallback.
            Cameras.CameraTargetIsSpacecraftOrEffector = true;
            Bodies.SunMsgAvailable = true;
            glow.BeginView();
            Assert.IsNull(fallback.transform.Find("Planetshine"));
        }
        finally
        {
            Object.DestroyImmediate(fallback);
            (Bodies.SunMsgAvailable, Bodies.SunTransform, VizardGUISettings.MainLight,
                PersistentUserSettings.PlanetshineMultiplier) = previous;
        }
    }

    [Test]
    public void RecordingScalesOnlyThePlanetshineLightAndZeroSkipsIt()
    {
        var previousSun = (Bodies.SunMsgAvailable, Bodies.SunTransform);
        float previous = PersistentUserSettings.PlanetshineMultiplier;
        var star = new GameObject("Sun");
        try
        {
            var source = star.AddComponent<SunBuilder>();
            source.sunDirectionalLight = star.AddComponent<Light>();
            source.sunDirectionalLight.type = LightType.Directional;
            source.sunDirectionalLight.intensity = 1.6f;
            source.msgIndex = 1;
            Bodies.SunMsgAvailable = true;
            Bodies.SunTransform = star.transform;
            SetUpPlanetshineView();
            MessageList.CurrentMessage.CelestialBodies.Add(new VizMessage.Types.CelestialBody
                { Position = { 1.5e11, 0, 0 } }); // [m] Full phase.

            var glow = new Planetshine();
            foreach (double factor in new[] { 0.0, 1.0, 0.5, 2.0, 0.0 })
            {
                var message = new VizMessage { Settings = new VizMessage.Types.VizSettingsPb
                    { PlanetshineMultiplier = factor } };
                var decoded = VizMessage.Parser.ParseFrom(Google.Protobuf.MessageExtensions.ToByteArray(message));
                PersistentUserSettings.ApplyScenarioCameraSettings(decoded.Settings);
                glow.BeginView();
                var fill = star.transform.Find("Planetshine");
                if (factor == 0)
                    Assert.IsTrue(!fill || !fill.GetComponent<Light>().enabled);
                else
                {
                    var light = fill.GetComponent<Light>();
                    Assert.IsTrue(light.enabled);
                    Assert.AreEqual(1.6 * .16 * .25 * factor, light.intensity, 1e-6);
                    Assert.AreEqual(.72f, light.color.r, 1e-6);
                }
                Assert.AreEqual(1.6f, source.sunDirectionalLight.intensity);
                glow.EndView();
            }
        }
        finally
        {
            Object.DestroyImmediate(star);
            (Bodies.SunMsgAvailable, Bodies.SunTransform) = previousSun;
            PersistentUserSettings.PlanetshineMultiplier = previous;
        }
    }

    [TestCase("0.5", .5f)]
    [TestCase("1.0", 1f)]
    [TestCase("2.0", 2f)]
    public void ModelSizeFieldsSaveOnlyTheEditedScale(string text, float factor)
    {
        var previous = PersistentUserSettings.persistentSettingsFromLastSave;
        var session = PersistentUserSettings.currentSessionUserAppliedSettings;
        var scales = (Craft.DefaultLocalViewSpacecraftScale, Craft.DefaultHelioViewSpacecraftScale,
            Bodies.DefaultHelioPlanetScale);
        try
        {
            var saved = new VizMessage.Types.VizSettingsPb
            {
                SpacecraftSizeMultiplier = 2, SpacecraftHelioViewSizeMultiplier = 3,
                CelestialBodyHelioViewSizeMultiplier = 4
            };
            PersistentUserSettings.persistentSettingsFromLastSave = saved;
            var edits = PersistentUserSettings.currentSessionUserAppliedSettings = saved.Clone();
            UserGUISettings.ApplyDefaultScaleSettings(saved);
            SettingsPanelMethods OpenPanel()
            {
                var instance = Object.Instantiate(Resources.Load<GameObject>("Prefabs/GUIPanels/SettingsPanel"), root.transform)
                    .GetComponentInChildren<SettingsPanelMethods>(true);
                instance.CreateSizeControls();
                return instance;
            }
            var panel = OpenPanel();
            Assert.AreEqual("0.4", panel.spacecraftScale.text);
            Assert.AreEqual("0.6", panel.spacecraftHelioScale.text);
            Assert.AreEqual("0.4", panel.celestialBodyHelioScale.text);
            StringAssert.Contains("scene unit", panel.currentSCPlanetScaleText.GetComponent<HoveringLabel>().labelText.text);
            foreach (var field in new[] { panel.spacecraftScale, panel.spacecraftHelioScale, panel.celestialBodyHelioScale })
            {
                foreach (var invalid in new[] { "", "-1", "0", "NaN", "Infinity", "1e38", "1e-50", "bad" })
                {
                    string before = field.text;
                    field.text = invalid;
                    field.onEndEdit.Invoke(invalid);
                    Assert.AreEqual(before, field.text);
                }
                field.onEndEdit.Invoke(text);
                Assert.AreEqual(text, field.text);
                Assert.AreEqual(edits, saved);
                Assert.AreEqual(5 * factor, edits.SpacecraftSizeMultiplier);
                Assert.AreEqual(field == panel.spacecraftScale ? 3 : 5 * factor, edits.SpacecraftHelioViewSizeMultiplier);
                Assert.AreEqual(field == panel.celestialBodyHelioScale ? 10 * factor : 4, edits.CelestialBodyHelioViewSizeMultiplier);
            }

            // Reopen the saved protobuf, then apply an explicit factory scale and two inherited scales.
            var bytes = Google.Protobuf.MessageExtensions.ToByteArray(new VizMessage { Settings = edits });
            var reopened = VizMessage.Parser.ParseFrom(bytes).Settings;
            UserGUISettings.ApplyDefaultScaleSettings(reopened);
            UserGUISettings.ApplyDefaultScaleSettings(new VizMessage.Types.VizSettingsPb
            {
                SpacecraftSizeMultiplier = 5, SpacecraftHelioViewSizeMultiplier = -1
            });
            Assert.AreEqual(5, Craft.DefaultLocalViewSpacecraftScale);
            Assert.AreEqual(5 * factor, Craft.DefaultHelioViewSpacecraftScale);
            Assert.AreEqual(10 * factor, Bodies.DefaultHelioPlanetScale);
            panel = OpenPanel();
            Assert.AreEqual("1.0", panel.spacecraftScale.text);
            panel.spacecraftScale.onEndEdit.Invoke(panel.spacecraftScale.text);
            Assert.AreEqual(reopened, edits, "Focusing an unchanged scenario override must not save it.");
            foreach (var field in new[] { panel.spacecraftScale, panel.spacecraftHelioScale, panel.celestialBodyHelioScale })
            {
                field.transform.parent.Find("ResetModelSize").GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
                Assert.AreEqual("1.0", field.text);
            }
            Assert.AreEqual(5, edits.SpacecraftSizeMultiplier);
            Assert.AreEqual(5, edits.SpacecraftHelioViewSizeMultiplier);
            Assert.AreEqual(10, edits.CelestialBodyHelioViewSizeMultiplier);
            Assert.AreEqual(edits, saved);
        }
        finally
        {
            PersistentUserSettings.persistentSettingsFromLastSave = previous;
            PersistentUserSettings.currentSessionUserAppliedSettings = session;
            (Craft.DefaultLocalViewSpacecraftScale, Craft.DefaultHelioViewSpacecraftScale,
                Bodies.DefaultHelioPlanetScale) = scales;
        }
    }

    [Test]
    public void InvalidAbsoluteScalesKeepTheCurrentSize()
    {
        foreach (double invalid in new[] { -1, 0, double.NaN, double.PositiveInfinity, 1e-50, 1e39 })
            Assert.AreEqual(7.5f, ModelSize.Resolve(invalid, 7.5f));
    }

    [Test]
    public void PlanetGlowSliderChangesOnlyTheUserChoiceAfterLaunch()
    {
        float previous = PersistentUserSettings.PlanetshineMultiplier;
        try
        {
            Assert.AreEqual(1f, PersistentUserSettings.DefaultPlanetshineMultiplier);
            PersistentUserSettings.PlanetshineMultiplier = .75f;
            var settings = new VizMessage.Types.VizSettingsPb { PlanetshineMultiplier = 0 };
            PersistentUserSettings.ApplyScenarioCameraSettings(settings);
            var panel = Object.Instantiate(Resources.Load<GameObject>("Prefabs/GUIPanels/SettingsPanel"), root.transform)
                .GetComponentInChildren<SettingsPanelMethods>(true);
            panel.CreatePlanetshineControl();
            var slider = System.Array.Find(panel.GetComponentsInChildren<UnityEngine.UI.Slider>(true),
                item => item.name == "PlanetshineSlider");
            Assert.AreEqual(0f, slider.minValue);
            Assert.AreEqual(2f, slider.maxValue);
            Assert.AreEqual(0f, slider.value);
            PersistentUserSettings.ApplyScenarioCameraSettings(new VizMessage.Types.VizSettingsPb());
            Assert.AreEqual(.75f, PersistentUserSettings.PlanetshineMultiplier);

            PersistentUserSettings.ApplyScenarioCameraSettings(settings);
            slider.value = 1.25f;
            panel.RefreshPlanetshineControl();
            Assert.AreEqual(1.25f, PersistentUserSettings.PlanetshineMultiplier);
            StringAssert.Contains(1.25f.ToString("0.00"), slider.transform.parent.GetComponent<TMPro.TextMeshProUGUI>().text);
            Assert.AreEqual(1.25f.ToString("0.00"), slider.GetComponentInChildren<TMPro.TextMeshProUGUI>(true).text);
            Assert.AreEqual(0, settings.PlanetshineMultiplier);
            PersistentUserSettings.ApplyScenarioCameraSettings(null);
            Assert.AreEqual(1.25f, PersistentUserSettings.PlanetshineMultiplier);
            foreach (double invalid in new[] { -.5, 2.1, double.NaN, double.PositiveInfinity })
            {
                settings.PlanetshineMultiplier = invalid;
                PersistentUserSettings.ApplyScenarioCameraSettings(settings);
                Assert.AreEqual(1.25f, PersistentUserSettings.PlanetshineMultiplier);
            }
        }
        finally
        {
            PersistentUserSettings.PlanetshineMultiplier = previous;
        }
    }

    [Test]
    public void PlanetshineUsesPhysicalRangeAndIlluminatedPhase()
    {
        var toward = new Unity.Mathematics.double3(2, 0, 0); // [m]
        var star = new Unity.Mathematics.double3(100, 0, 0); // [m]
        var side = new Unity.Mathematics.double3(0, 2, 0); // [m]
        Assert.AreEqual(.25, Planetshine.DiskFactor(1, toward, star), 1e-6);
        Assert.AreEqual(.0625, Planetshine.DiskFactor(1, toward * 2, star), 1e-6);
        Assert.AreEqual(.25 / Mathf.PI, Planetshine.DiskFactor(1, side, star), 1e-6);
        Assert.AreEqual(0, Planetshine.DiskFactor(1, -toward, star), 1e-6);
        Assert.AreEqual(0, Planetshine.DiskFactor(1, toward, default));
        Assert.AreEqual(0, Planetshine.DiskFactor(1, default, star));
        Assert.AreEqual(0, Planetshine.DiskFactor(1, toward * 1000, star));
        var earth = Planetshine.Reflectance("earth");
        var mars = Planetshine.Reflectance("mars");
        Assert.Greater(earth.b, earth.r);
        Assert.Greater(mars.r, mars.b);
        Assert.Greater(Planetshine.Reflectance("venus").maxColorComponent, earth.maxColorComponent);
        Assert.Less(Planetshine.Reflectance("moon").maxColorComponent, earth.maxColorComponent);
    }

    [TestCase("BSKSAT_model")]
    [TestCase("CubeSAT_3U")]
    [TestCase("CubeSAT_6U")]
    public void BuiltInModelsUseOnlyTheSharedCapture(string name)
    {
        var controller = spacecraft.GetComponent<SpacecraftController>();
        var model = Object.Instantiate(Resources.Load<GameObject>("Models/" + name), spacecraft.transform);
        controller.spacecraftModel = model;
        controller.PrepareModelForReflections();
        foreach (var probe in model.GetComponentsInChildren<ReflectionProbe>(true))
            Assert.IsFalse(probe.enabled, probe.name);
        Assert.IsNotEmpty(controller.ModelRenderers);
    }

    [Test]
    public void QuadMapMeshIsVisibleToInstrumentsAndExcludedFromReflections()
    {
        var map = Resources.Load<GameObject>("Prefabs/QuadMap");
        int layer = map.GetComponentInChildren<MeshRenderer>(true).gameObject.layer;
        Assert.AreEqual(LayerMask.NameToLayer("QuadMap"), layer);
        Assert.AreEqual(0, LayerMask.GetMask("Gravity") & (1 << layer));
        var camera = rig.gameObject.AddComponent<Camera>();
        foreach (bool hud in new[] { false, true })
        {
            VizardGUISettings.SetSecondaryCameraLayerMask(camera, hud);
            Assert.AreNotEqual(0, camera.cullingMask & (1 << layer));
        }
    }

    [Test]
    public void ReflectionControlSelectsEachQualityAndRestoresTheSessionValue()
    {
        var previous = PersistentUserSettings.ReflectionQuality;
        try
        {
            var panel = Object.Instantiate(Resources.Load<GameObject>("Prefabs/GUIPanels/SettingsPanel"), root.transform)
                .GetComponentInChildren<SettingsPanelMethods>(true);
            panel.CreateReflectionControl();
            var dropdown = panel.GetComponentInChildren<TMPro.TMP_Dropdown>(true);
            Assert.AreEqual(4, dropdown.options.Count);
            foreach (SpacecraftReflectionQuality level in System.Enum.GetValues(typeof(SpacecraftReflectionQuality)))
            {
                dropdown.value = (int)level;
                Assert.AreEqual(level, PersistentUserSettings.ReflectionQuality);
                Assert.AreEqual(level.ToString(), dropdown.options[dropdown.value].text);
            }
            PersistentUserSettings.ReflectionQuality = SpacecraftReflectionQuality.Medium;
            panel.RefreshReflectionControl();
            Assert.AreEqual(QualitySettings.realtimeReflectionProbes ? 2 : 0, dropdown.value);
        }
        finally
        {
            PersistentUserSettings.ReflectionQuality = previous;
        }
    }

    [TestCase(0, 0)]
    [TestCase(1, 256)]
    [TestCase(2, 512)]
    [TestCase(3, 1024)]
    public void RecordingOverridesReflectionResolutionOnlyForThisScenario(int quality, int resolution)
    {
        var previous = PersistentUserSettings.ReflectionQuality;
        try
        {
            Assert.AreEqual(SpacecraftReflectionQuality.Medium, PersistentUserSettings.DefaultReflectionQuality);
            var saved = quality == 1 ? SpacecraftReflectionQuality.High : SpacecraftReflectionQuality.Low;
            PersistentUserSettings.ReflectionQuality = saved;
            var message = new VizMessage { Settings = new VizMessage.Types.VizSettingsPb
                { SpacecraftReflectionQuality = quality } };
            var decoded = VizMessage.Parser.ParseFrom(Google.Protobuf.MessageExtensions.ToByteArray(message));
            PersistentUserSettings.ApplyScenarioCameraSettings(decoded.Settings);
            Assert.AreEqual((SpacecraftReflectionQuality)quality, PersistentUserSettings.ReflectionQuality);
            Assert.AreEqual(resolution, SpacecraftReflections.Resolution(PersistentUserSettings.ReflectionQuality));

            PersistentUserSettings.ApplyScenarioCameraSettings(new VizMessage.Types.VizSettingsPb());
            Assert.AreEqual(saved, PersistentUserSettings.ReflectionQuality);
            PersistentUserSettings.ApplyScenarioCameraSettings(decoded.Settings);
            PersistentUserSettings.ApplyScenarioCameraSettings(null);
            Assert.AreEqual(saved, PersistentUserSettings.ReflectionQuality);
        }
        finally
        {
            PersistentUserSettings.ReflectionQuality = previous;
        }
    }

    [Test]
    public void ReflectionDropdownOverridesRecordingAndLeavesShadowLimitAlone()
    {
        var previous = PersistentUserSettings.ReflectionQuality;
        int previousLimit = PersistentUserSettings.SolarShadowLimit;
        try
        {
            PersistentUserSettings.ReflectionQuality = SpacecraftReflectionQuality.High;
            PersistentUserSettings.SolarShadowLimit = 16;
            var settings = new VizMessage.Types.VizSettingsPb { SpacecraftReflectionQuality = 0, HeliocentricShadowLimit = 4 };
            PersistentUserSettings.ApplyScenarioCameraSettings(settings);
            var panel = Object.Instantiate(Resources.Load<GameObject>("Prefabs/GUIPanels/SettingsPanel"), root.transform)
                .GetComponentInChildren<SettingsPanelMethods>(true);
            panel.CreateReflectionControl();
            var dropdown = System.Array.Find(panel.GetComponentsInChildren<TMPro.TMP_Dropdown>(true),
                item => item.transform.parent.name == "Spacecraft Reflections");
            Assert.AreEqual("Off", dropdown.options[dropdown.value].text);
            dropdown.value = (int)SpacecraftReflectionQuality.Low;
            panel.RefreshReflectionControl();
            Assert.AreEqual(SpacecraftReflectionQuality.Low, PersistentUserSettings.ReflectionQuality);
            Assert.AreEqual(4, PersistentUserSettings.SolarShadowLimit);
            Assert.AreEqual(0, settings.SpacecraftReflectionQuality);
            PersistentUserSettings.ApplyScenarioCameraSettings(null);
            Assert.AreEqual(SpacecraftReflectionQuality.Low, PersistentUserSettings.ReflectionQuality);
            Assert.AreEqual(16, PersistentUserSettings.SolarShadowLimit);
        }
        finally
        {
            PersistentUserSettings.ReflectionQuality = previous;
            PersistentUserSettings.SolarShadowLimit = previousLimit;
        }
    }

    [Test]
    public void CombinedRecordingOptionsRemainIndependentOfEachOtherAndSavedChoices()
    {
        var previous = (PersistentUserSettings.SolarShadowLimit, PersistentUserSettings.ReflectionQuality,
            PersistentUserSettings.PlanetshineMultiplier);
        try
        {
            PersistentUserSettings.SolarShadowLimit = 16;
            PersistentUserSettings.ReflectionQuality = SpacecraftReflectionQuality.Low;
            PersistentUserSettings.PlanetshineMultiplier = .75f;
            var settings = new VizMessage.Types.VizSettingsPb
                { HeliocentricShadowLimit = 0, SpacecraftReflectionQuality = 0, PlanetshineMultiplier = 0 };
            var decoded = VizMessage.Types.VizSettingsPb.Parser.ParseFrom(Google.Protobuf.MessageExtensions.ToByteArray(settings));
            PersistentUserSettings.ApplyScenarioCameraSettings(decoded);
            Assert.AreEqual(0, PersistentUserSettings.SolarShadowLimit);
            Assert.AreEqual(SpacecraftReflectionQuality.Off, PersistentUserSettings.ReflectionQuality);
            Assert.AreEqual(0f, PersistentUserSettings.PlanetshineMultiplier);

            var panel = Object.Instantiate(Resources.Load<GameObject>("Prefabs/GUIPanels/SettingsPanel"), root.transform)
                .GetComponentInChildren<SettingsPanelMethods>(true);
            panel.CreatePlanetshineControl();
            panel.CreateReflectionControl();
            var slider = System.Array.Find(panel.GetComponentsInChildren<UnityEngine.UI.Slider>(true),
                item => item.name == "PlanetshineSlider");
            slider.value = 1.5f;
            panel.RefreshReflectionControl();
            Assert.AreEqual(0, PersistentUserSettings.SolarShadowLimit);
            Assert.AreEqual(SpacecraftReflectionQuality.Off, PersistentUserSettings.ReflectionQuality);
            Assert.AreEqual(1.5f, PersistentUserSettings.PlanetshineMultiplier);

            PersistentUserSettings.ApplyScenarioCameraSettings(new VizMessage.Types.VizSettingsPb
                { SpacecraftReflectionQuality = 3 });
            Assert.AreEqual(16, PersistentUserSettings.SolarShadowLimit);
            Assert.AreEqual(SpacecraftReflectionQuality.High, PersistentUserSettings.ReflectionQuality);
            Assert.AreEqual(1.5f, PersistentUserSettings.PlanetshineMultiplier);
            PersistentUserSettings.ApplyScenarioCameraSettings(null);
            Assert.AreEqual(SpacecraftReflectionQuality.Low, PersistentUserSettings.ReflectionQuality);
        }
        finally
        {
            (PersistentUserSettings.SolarShadowLimit, PersistentUserSettings.ReflectionQuality,
                PersistentUserSettings.PlanetshineMultiplier) = previous;
        }
    }

    [Test]
    public void HeliocentricShadowDropdownChangesLimitWithoutChangingReflections()
    {
        int previous = PersistentUserSettings.SolarShadowLimit;
        var reflections = PersistentUserSettings.ReflectionQuality;
        try
        {
            var panel = Object.Instantiate(Resources.Load<GameObject>("Prefabs/GUIPanels/SettingsPanel"), root.transform)
                .GetComponentInChildren<SettingsPanelMethods>(true);
            panel.CreateReflectionControl();
            var dropdown = System.Array.Find(panel.GetComponentsInChildren<TMPro.TMP_Dropdown>(true),
                item => item.transform.parent.name == "Heliocentric Shadow Limit");
            Assert.IsNotNull(dropdown);
            Assert.AreEqual(10, PersistentUserSettings.DefaultSolarShadowLimit);
            for (int index = 0; index < PersistentUserSettings.SolarShadowLimits.Length; index++)
            {
                dropdown.value = index;
                Assert.AreEqual(PersistentUserSettings.SolarShadowLimits[index], PersistentUserSettings.SolarShadowLimit);
                Assert.AreEqual(reflections, PersistentUserSettings.ReflectionQuality);
            }
            PersistentUserSettings.SolarShadowLimit = 4;
            panel.RefreshReflectionControl();
            Assert.AreEqual("4", dropdown.options[dropdown.value].text);
        }
        finally
        {
            PersistentUserSettings.SolarShadowLimit = previous;
        }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(4)]
    [TestCase(10)]
    [TestCase(16)]
    [TestCase(32)]
    public void RecordingShadowLimitOverridesOnlyTheCurrentScenario(int limit)
    {
        int previous = PersistentUserSettings.SolarShadowLimit;
        try
        {
            int saved = limit == 4 ? 16 : 4;
            PersistentUserSettings.SolarShadowLimit = saved;
            var message = new VizMessage { Settings = new VizMessage.Types.VizSettingsPb
                { HeliocentricShadowLimit = limit } };
            var decoded = VizMessage.Parser.ParseFrom(Google.Protobuf.MessageExtensions.ToByteArray(message));
            PersistentUserSettings.ApplyScenarioCameraSettings(decoded.Settings);
            Assert.AreEqual(limit, PersistentUserSettings.SolarShadowLimit);

            // Old recordings may have other settings, or no settings at all.
            PersistentUserSettings.ApplyScenarioCameraSettings(new VizMessage.Types.VizSettingsPb());
            Assert.AreEqual(saved, PersistentUserSettings.SolarShadowLimit);
            PersistentUserSettings.ApplyScenarioCameraSettings(null);
            Assert.AreEqual(saved, PersistentUserSettings.SolarShadowLimit);
        }
        finally
        {
            PersistentUserSettings.SolarShadowLimit = previous;
        }
    }

    [Test]
    public void ShadowDropdownOverridesTheRecordingAndSurvivesPanelRefresh()
    {
        int previous = PersistentUserSettings.SolarShadowLimit;
        try
        {
            PersistentUserSettings.SolarShadowLimit = 16;
            var scenario = new VizMessage.Types.VizSettingsPb { HeliocentricShadowLimit = 0 };
            PersistentUserSettings.ApplyScenarioCameraSettings(scenario);
            var panel = Object.Instantiate(Resources.Load<GameObject>("Prefabs/GUIPanels/SettingsPanel"), root.transform)
                .GetComponentInChildren<SettingsPanelMethods>(true);
            panel.CreateReflectionControl();
            var dropdown = System.Array.Find(panel.GetComponentsInChildren<TMPro.TMP_Dropdown>(true),
                item => item.transform.parent.name == "Heliocentric Shadow Limit");
            Assert.AreEqual("Off", dropdown.options[dropdown.value].text);
            dropdown.value = System.Array.IndexOf(PersistentUserSettings.SolarShadowLimits, 4);
            panel.RefreshReflectionControl();
            Assert.AreEqual(4, PersistentUserSettings.SolarShadowLimit);
            Assert.AreEqual(0, scenario.HeliocentricShadowLimit);
            PersistentUserSettings.ApplyScenarioCameraSettings(null);
            Assert.AreEqual(4, PersistentUserSettings.SolarShadowLimit);
        }
        finally
        {
            PersistentUserSettings.SolarShadowLimit = previous;
        }
    }

    private double EnterPlanetView()
    {
        view.ApplyMainCameraTargetChange(spacecraft, true);
        view.FixedUpdate();
        double range = Cameras.TrueCameraDistanceToTargetMeters;

        // Zoom-out keeps the current spacecraft as target and changes only the range.
        Bodies.ViewIsSpacecraftLocal = false;
        rig.position = -120 * rig.forward; // [Unity units]
        view.SetOffset();
        return range;
    }

    private void Aim(Quaternion orientation)
    {
        rig.rotation = orientation;
        rig.position = -rig.position.magnitude * rig.forward;
        view.SetOffset();
        view.SetUp();
    }

    private void CheckPose(Quaternion expected, double range)
    {
        Assert.IsTrue(Bodies.ViewIsLocal && Bodies.ViewIsSpacecraftLocal);
        Assert.AreEqual(range, Cameras.TrueCameraDistanceToTargetMeters, 1e-4, "Range in meters");
        Vector3 position = -(float)(range * Bodies.SpacecraftLocalViewScale) * (expected * Vector3.forward);
        Assert.Less(Vector3.Distance(position, rig.position), 1e-3f, "Rig offset in Unity units");
        Assert.Less(Vector3.Distance(expected * Vector3.forward, rig.forward), 1e-5f, "Look direction");
        Assert.Less(Vector3.Distance(expected * Vector3.up, rig.up), 1e-5f, "Camera up");
    }

    [Test]
    public void ReturningFromPlanetViewPreservesPolarOrbitRoll()
    {
        double range = EnterPlanetView();
        Quaternion expected = rig.rotation;
        Assert.Less(Vector3.Distance(Vector3.right, rig.up), 1e-5f, "Startup up follows the orbit normal.");
        view.ApplyMainCameraTargetChange(spacecraft, true);
        view.FixedUpdate();
        CheckPose(expected, range);
    }

    [TestCase(1f)]
    [TestCase(0.4f)]
    public void ReturningKeepsPanAndRollAtTheCloseUpRange(float minDimension)
    {
        spacecraft.GetComponent<SpacecraftController>().minDimension = minDimension; // [m]
        double range = EnterPlanetView();
        Quaternion adjusted = Quaternion.Euler(15, -35, 42); // [deg]
        Aim(adjusted);
        view.ApplyMainCameraTargetChange(spacecraft, true);
        CheckPose(adjusted, range);
        view.FixedUpdate();
        CheckPose(adjusted, range);
    }

    [Test]
    public void ReturnedViewFollowsTheMovingHillFrame()
    {
        double range = EnterPlanetView();
        Quaternion adjusted = Quaternion.Euler(-24, 37, 10); // [deg]
        Aim(adjusted);
        view.ApplyMainCameraTargetChange(spacecraft, true);

        // A quarter orbit about Basilisk +Y is a negative rotation about Unity +X.
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        craft.Position[2] = -craft.Position[0];
        craft.Position[0] = 0;
        craft.Velocity[0] = craft.Velocity[2];
        craft.Velocity[2] = 0;
        view.FixedUpdate();
        CheckPose(Quaternion.AngleAxis(-90, Vector3.right) * adjusted, range);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MotionOfBodyOriginDoesNotRotateTheCameraHillFrame(bool trackCenter)
    {
        bool previous = VizardGUISettings.TrackCenterOfMass;
        try
        {
            VizardGUISettings.TrackCenterOfMass = trackCenter;
            double range = EnterPlanetView();
            var orientation = Quaternion.Euler(-24, 37, 10); // [deg]
            Aim(orientation);
            view.ApplyMainCameraTargetChange(spacecraft, true);

            // Keep C on the same polar orbit as B moves across the orbital plane.
            var craft = MessageList.CurrentMessage.Spacecraft[0];
            craft.Rotation.Add(new[] { 0d, 0d, 0d });
            craft.CenterOfMassB = new VizMessage.Types.Spacecraft.Types.CenterOfMassOffset { Y = 1 }; // [m]
            craft.CenterOfMassVelocity.Add(craft.Velocity);
            craft.Position[1] = -1; // [m]
            craft.Velocity[1] = 0.01; // [m/s]
            view.FixedUpdate();
            CheckPose(orientation, range);
        }
        finally
        {
            VizardGUISettings.TrackCenterOfMass = previous;
        }
    }

    [Test]
    public void SelectingAnotherSpacecraftUsesDefaultView()
    {
        double range = EnterPlanetView();
        Vector3 forward = rig.forward;
        Aim(Quaternion.Euler(15, -35, 42)); // [deg]
        var other = AddSpacecraft("Other");
        MessageList.CurrentMessage.Spacecraft.Add(MessageList.CurrentMessage.Spacecraft[0].Clone());
        view.ApplyMainCameraTargetChange(other, true);
        view.FixedUpdate();
        Assert.AreSame(other, Cameras.CameraTarget);
        CheckPose(Quaternion.LookRotation(forward, Vector3.up), range);
    }

    private GameObject UseSpacecraftOnlyScene(float halfSize = 1f)
    {
        Craft.SpacecraftMsgOnly = true;
        Bodies.CelestialBodiesList.Clear();
        MessageList.CurrentMessage.CelestialBodies.Clear();
        var controller = spacecraft.GetComponent<SpacecraftController>();
        controller.spacecraftParentBodyIndex = -1;
        controller.meshDimension = halfSize;
        spacecraft.name = "hub";
        Cameras.MainCamera = rig.gameObject.AddComponent<Camera>();
        Cameras.MainCamera.nearClipPlane = 10f; // [Unity units] Main scene default
        Cameras.MainCamera.farClipPlane = 1e8f; // [Unity units]
        Cameras.DistanceToProjectionWallUnityUnits = 1000; // [Unity units]
        Cameras.SetSecondaryCameraClippingPlanes();

        // The selectable origin is a scene object, never a celestial body in the message.
        var origin = new GameObject("OriginCameraTarget") { tag = "OriginTarget" };
        origin.transform.SetParent(root.transform);
        foreach (string child in new[] { "ClickableCollider", "Dummy", "Axes" })
            new GameObject(child).transform.SetParent(origin.transform);
        Bodies.CelestialBodiesList.Add(origin);
        return origin;
    }

    private GameObject AddAsteroid()
    {
        var asteroid = AddSpacecraft("asteroid");
        var controller = asteroid.GetComponent<SpacecraftController>();
        controller.spacecraftParentBodyIndex = -1;
        controller.meshDimension = 280.835f; // [m] Itokawa model half extent
        MessageList.CurrentMessage.Spacecraft.Add(new VizMessage.Types.Spacecraft
        {
            Position = { 0, 0, -150 }, // [m]
            Velocity = { 0, 0, 0 }
        });
        return asteroid;
    }

    private void SetUpTargetSelection()
    {
        // A target change also refreshes the camera settings and line widths.
        var panel = rig.gameObject.AddComponent<SettingsPanelMethods>();
        panel.pointingVectorPanel = rig.gameObject.AddComponent<AddPointingVectorPanelMethods>();
        var label = new GameObject("Scale", typeof(RectTransform));
        label.transform.SetParent(rig);
        panel.currentSCPlanetScaleText = panel.currentSCHelioScaleText = panel.currentCBHelioScaleText =
            label.AddComponent<TMPro.TextMeshProUGUI>();
        VizardGUISettings.SettingsPanel = panel;
        VizardGUISettings.PlaybackManager = rig.gameObject.AddComponent<ItsAboutTime>();
        rig.gameObject.AddComponent<DrawTargetLines>();
        VizardGUISettings.SetChiefToCamTgt = false;
        Craft.ParentSpacecraftList = new List<GameObject>();
    }

    [Test]
    public void SelectSpacecraftAndAsteroidThenReturnToOrigin()
    {
        var origin = UseSpacecraftOnlyScene();
        var asteroid = AddAsteroid();
        SetUpTargetSelection();
        view.SetupChangeOfMainCameraTarget(origin);
        view.SetupChangeOfMainCameraTarget(spacecraft);
        Assert.AreSame(spacecraft, Cameras.CameraTarget);
        Assert.AreEqual(0, Cameras.CameraTargetIndex);
        view.SetupChangeOfMainCameraTarget(asteroid);
        Assert.AreSame(asteroid, Cameras.CameraTarget);
        Assert.AreEqual(1, Cameras.CameraTargetIndex);
        CollectionAssert.AreEqual(new double[] { 0, -150, 0 }, Cameras.GetCameraTargetAbsolutePositionUnityCS());
        view.SetupChangeOfMainCameraTarget(origin);
        Assert.AreSame(origin, Cameras.CameraTarget);
        Assert.IsFalse(Cameras.CameraTargetIsSpacecraftOrEffector);
        Assert.AreEqual(-1, Cameras.CameraTargetIndex);
        CollectionAssert.AreEqual(new double[3], Cameras.GetCameraTargetAbsolutePositionUnityCS());
    }

    [Test]
    public void NamedStartupTargetWorksWithoutPlanetsOrOrigin()
    {
        UseSpacecraftOnlyScene();
        Bodies.CelestialBodiesList.Clear();
        SetUpTargetSelection();
        view.ApplyVizMessageCameraTarget("hub");
        view.FixedUpdate();
        Assert.AreSame(spacecraft, Cameras.CameraTarget);
        Assert.IsFalse(view.mainCameraMovementController.waitUntilCamTransitionComplete);
    }

    [Test]
    public void FirstCameraUpdateNeedsNoParentPlanetForViewScale()
    {
        UseSpacecraftOnlyScene();
        view.ApplyMainCameraTargetChange(spacecraft, true);
        view.FixedUpdate();
        Assert.IsTrue(Bodies.ViewIsSpacecraftLocal);
        Assert.AreEqual(-1, Cameras.CameraTargetParentBodyIndex);
    }

    [Test]
    public void MovingTargetWithoutParentKeepsInertialPanAndRoll()
    {
        var origin = UseSpacecraftOnlyScene();
        view.ApplyMainCameraTargetChange(origin, false);
        view.FixedUpdate();
        view.ApplyMainCameraTargetChange(spacecraft, true);
        var rotation = Quaternion.Euler(-24, 37, 10); // [deg]
        Aim(rotation);
        double range = Cameras.TrueCameraDistanceToTargetMeters;
        MessageList.CurrentMessage.Spacecraft[0].Position[1] += 20; // [m]
        view.FixedUpdate();
        CheckPose(rotation, range);
        Assert.IsFalse(view.mainCameraMovementController.waitUntilCamTransitionComplete);
    }

    [Test]
    public void InertialAxesStayAtTheSceneOriginWhileTracking()
    {
        var origin = UseSpacecraftOnlyScene();
        spacecraft.GetComponent<SpacecraftController>().minDimension = 0.1f; // [m]
        view.ApplyMainCameraTargetChange(origin, false);
        view.FixedUpdate();
        var position = MessageList.CurrentMessage.Spacecraft[0].Position;
        position[0] = 1; // [m]
        position[1] = 2; // [m]
        position[2] = 3; // [m]
        view.ApplyMainCameraTargetChange(spacecraft, true);
        view.FixedUpdate();
        Assert.Less(Vector3.Distance(new Vector3(-40, -60, 20), origin.transform.position), 1e-4f,
            "Inertial origin in Unity units at 20 units per meter");
        position[2] += 1; // [m]
        view.FixedUpdate();
        Assert.AreEqual(-80, origin.transform.position.y, 1e-4f);
        view.ApplyMainCameraTargetChange(origin, false);
        view.FixedUpdate();
        Assert.AreEqual(Vector3.zero, origin.transform.position);
    }

    [Test]
    public void SwitchingFromOriginUsesTargetSizeAndCurrentOrientation()
    {
        var origin = UseSpacecraftOnlyScene();
        view.ApplyMainCameraTargetChange(origin, false);
        double range = Cameras.TrueCameraDistanceToTargetMeters;
        var rotation = Quaternion.Euler(15, -35, 42); // [deg]
        Aim(rotation);
        // This is the position in the old frame, before the spacecraft is recentered.
        spacecraft.transform.position = new Vector3(0, -150, 0); // [Unity units]
        view.ApplyMainCameraTargetChange(spacecraft, true);
        CheckPose(rotation, range);
    }

    [Test]
    public void AsteroidFocusCapsProjectedOffsetButKeepsPhysicalRange()
    {
        var origin = UseSpacecraftOnlyScene();
        spacecraft.GetComponent<SpacecraftController>().minDimension = 0.1f; // [m]
        var asteroid = AddAsteroid();
        view.ApplyMainCameraTargetChange(origin, false);
        double range = Cameras.TrueCameraDistanceToTargetMeters * asteroid.GetComponent<SpacecraftController>().meshDimension;
        asteroid.transform.position = new Vector3(0, -3000, 0); // [Unity units]
        view.ApplyMainCameraTargetChange(asteroid, true);
        Assert.AreEqual(range, Cameras.TrueCameraDistanceToTargetMeters, 1e-3, "Physical range in meters");
        Assert.AreEqual(Cameras.DistanceToProjectionWallUnityUnits, rig.position.magnitude, 0.01, "Projected range");
        Assert.Less(Vector3.Angle(rig.forward, -rig.position), 0.01f);
    }

    [Test]
    public void DockingSceneKeepsSmallTargetsOutsideTheNearClipPlane()
    {
        var origin = UseSpacecraftOnlyScene(0.5f);
        view.ApplyMainCameraTargetChange(origin, false);
        Assert.Less(Cameras.MainCamera.nearClipPlane, rig.position.magnitude);
        view.ApplyMainCameraTargetChange(spacecraft, true);
        Assert.Less(Cameras.MainCamera.nearClipPlane, rig.position.magnitude);
        Assert.Greater(rig.position.magnitude, Vector3.one.magnitude * 0.5f, "Keep the camera outside the cube");
    }

    [Test]
    public void DoubleClickPrefersNearestSpacecraftBehindOriginCollider()
    {
        var origin = UseSpacecraftOnlyScene();
        var farther = AddAsteroid();
        SetUpTargetSelection();
        view.ApplyMainCameraTargetChange(origin, false);
        var click = view.mainCameraMovementController;
        click.MainCameraViewMgr = view;
        click.cameraRigTransform = rig;

        // Use a reproducible ray even when the mouse is outside the player window.
        rig.gameObject.SetActive(false);
        root.SetActive(true);
        Vector2 pointer = Cameras.MainCamera.pixelRect.center;
        Ray ray = Cameras.MainCamera.ScreenPointToRay(pointer);
        Transform PlaceCollider(GameObject target, float distance)
        {
            var collider = new GameObject("ClickableCollider") { layer = 1 };
            collider.transform.SetParent(target.transform);
            collider.transform.position = ray.GetPoint(distance);
            collider.AddComponent<BoxCollider>();
            return collider.transform;
        }

        Transform axesCollider = PlaceCollider(origin, 2f); // [Unity units]
        PlaceCollider(spacecraft, 4f); // [Unity units]
        // Enough overlapping colliders to require more than one physics query.
        for (int i = 0; i < 10; i++) PlaceCollider(farther, 6f + i); // [Unity units]
        Physics.SyncTransforms();
        click.CheckForChangeTarget(pointer);
        Assert.AreSame(spacecraft, Cameras.CameraTarget);

        spacecraft.SetActive(false);
        farther.SetActive(false);
        ray = Cameras.MainCamera.ScreenPointToRay(pointer);
        axesCollider.position = ray.GetPoint(2f); // [Unity units]
        Physics.SyncTransforms();
        click.CheckForChangeTarget(pointer);
        Assert.AreSame(origin, Cameras.CameraTarget);
    }

    [TestCase("UpdateHillFrame")]
    [TestCase("UpdateVelocityFrame")]
    public void TargetDoesNotDisplayOrbitalAxesWithoutAPrimaryBody(string updateMethod)
    {
        UseSpacecraftOnlyScene();
        view.ApplyMainCameraTargetChange(spacecraft, true);
        var controller = spacecraft.GetComponent<SpacecraftController>();
        controller.spacecraftName = spacecraft.name;
        var axes = new GameObject("Orbital axes");
        axes.transform.SetParent(spacecraft.transform);
        controller.hillFrameCoordinateAxes = axes;
        controller.velocityFrameCoordinateAxes = axes;
        rig.gameObject.SetActive(false);
        root.SetActive(true);

        var previous = (VizardGUISettings.ShowHillFrame, VizardGUISettings.ShowVelocityFrame);
        try
        {
            VizardGUISettings.ShowHillFrame = VizardGUISettings.ShowVelocityFrame = true;
            controller.SendMessage(updateMethod, SendMessageOptions.RequireReceiver);
            Assert.IsFalse(axes.activeSelf);
        }
        finally
        {
            (VizardGUISettings.ShowHillFrame, VizardGUISettings.ShowVelocityFrame) = previous;
        }
    }
}
#endif
