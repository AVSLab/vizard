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
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using VizProtobufferMessage;
using Bodies = CelestialBodyStateUtilities;
using Cameras = MainCameraUtilities;
using Craft = SpacecraftStateUtilities;
using Settings = VizardGUISettings;

/// <summary>Check spacecraft and articulated parts at a large inertial offset.</summary>
public class SpacecraftTransformTests : PlaybackTestFixture
{
    private const double Center = 1.5e11; // [m]
    private const double TargetX = Center + 7e6; // [m]
    private const float Scale = 2.5f; // [Unity units/m]
    private const float Wall = 1000; // [m]
    private GameObject root;
    private Camera previousCamera;
    private Transform previousSun;
    private bool previousLive;
    private bool previousAutoSync;
    private Random.State previousRandom;
    private PlanetController planet;
    private SpacecraftFactory factory;
    private SpacecraftController target, deputy, panel;
    private System.Action updatePanel;
    private GameObject previousCanvas, previousLabelHolder;
    private List<GameObject> previousLabelGroups;
    private readonly List<ObjectLabel> labels = new List<ObjectLabel>();

    // The picker and immediate capture must work in both legacy and manual sync projects.
    // SyncTransforms() updates colliders once, but cannot switch the project's sync mode.
    private static bool LegacyAutoSyncTransforms
    {
#pragma warning disable CS0618
        get => Physics.autoSyncTransforms;
        set => Physics.autoSyncTransforms = value;
#pragma warning restore CS0618
    }

    private static void ResetScene()
    {
        DynamicLabel.Reset();
        Cameras.ResetMainCameraUtilities();
        Craft.ResetSpacecraftStateUtilities();
        Bodies.ResetCelestialBodyStateUtilities();
        Settings.ResetVizardGUISettings();
    }

    [SetUp]
    public void SetUpScene()
    {
        previousCamera = Cameras.MainCamera;
        previousCanvas = Settings.GUICanvas;
        previousLabelHolder = LabelMaker.allLabelsHolder;
        previousLabelGroups = LabelMaker.labelHolders;
        previousSun = Bodies.SunTransform;
        previousLive = DataManager.IsLiveSim;
        previousAutoSync = LegacyAutoSyncTransforms;
        previousRandom = Random.state;
        ResetScene();
        DataManager.IsLiveSim = true;
        MessageList.AddLiveMessage(new VizMessage
        {
            CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = 1 },
            CelestialBodies =
            {
                new VizMessage.Types.CelestialBody
                {
                    BodyName = "earth", Position = { Center, 0, 0 }, Velocity = { 1, 2, 3 }, // [m], [m/s]
                    Rotation = { 1, 0, 0, 0, 1, 0, 0, 0, 1 }
                }
            },
            Spacecraft =
            {
                new VizMessage.Types.Spacecraft
                {
                    SpacecraftName = "chief", Position = { TargetX, 0, 0 }, Velocity = { 4, 6, 3 }, // [m], [m/s]
                    Rotation = { 0, 0, 0 }
                },
                new VizMessage.Types.Spacecraft
                {
                    SpacecraftName = "deputy", Position = { TargetX + 0.125, 2, -3 }, // [m]
                    Velocity = { 4, 6, 3 }, Rotation = { 0.5, -0.25, 0.125 } // [m/s], [-]
                },
                new VizMessage.Types.Spacecraft
                {
                    SpacecraftName = "panel", ParentSpacecraftName = "deputy",
                    Position = { TargetX + 0.375, 3, -1 }, Velocity = { 4, 6, 3 }, // [m], [m/s]
                    Rotation = { 0, 1, 0 }
                }
            }
        });
        MessageList.SetNextIndex(0);
        root = new GameObject("Transform test");
        factory = root.AddComponent<SpacecraftFactory>();
        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.transform.SetParent(root.transform);
        camera.tag = "MainCamera";
        Cameras.MainCamera = camera;
        Bodies.SunIndex = -1;
        var body = Resources.Load<GameObject>("Prefabs/CelestialBodyTemplate");
        planet = Object.Instantiate(body, root.transform).GetComponent<PlanetController>();
        planet.gameObject.SetActive(false);
        planet.InitializeCelestialBody(0, "earth", isCustom: false, inTestMode: true);

        var template = Resources.Load<GameObject>("Prefabs/basiliskSpacecraftTemplate");
        target = CreateCraft(0);
        deputy = CreateCraft(1);
        panel = CreateCraft(2);
        updatePanel = (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), panel, "UpdateEffector");
        Bodies.ViewIsLocal = Bodies.ViewIsSpacecraftLocal = true;
        Bodies.SpacecraftLocalViewScale = Scale;
        Cameras.CameraTarget = target.gameObject;
        Cameras.CameraTargetName = target.name;
        Cameras.CameraTargetIsSpacecraftOrEffector = true;
        Cameras.DistanceToProjectionWallUnityUnits = Wall * Scale;
        Cameras.ProjectionWallStackingConstantUnityUnits = 125 * Scale; // [Unity units]
        AimCamera(20); // [m]

        SpacecraftController CreateCraft(int index)
        {
            var craft = Object.Instantiate(template, root.transform).GetComponent<SpacecraftController>();
            craft.name = MessageList.CurrentMessage.Spacecraft[index].SpacecraftName;
            craft.InitializeSpacecraft(index, inTestMode: true);
            Craft.SpacecraftList.Add(craft.gameObject);
            return craft;
        }
    }

    [TearDown]
    public void TearDownScene()
    {
        LegacyAutoSyncTransforms = previousAutoSync;
        Object.DestroyImmediate(root);
        ResetScene();
        labels.Clear();
        Settings.GUICanvas = previousCanvas;
        LabelMaker.allLabelsHolder = previousLabelHolder;
        LabelMaker.labelHolders = previousLabelGroups;
        Cameras.MainCamera = previousCamera;
        Bodies.SunTransform = previousSun;
        DataManager.IsLiveSim = previousLive;
        Random.state = previousRandom;
    }

    private static void AimCamera(float range)
    {
        Cameras.TrueCameraDistanceToTargetMeters = range;
        Cameras.MainCamera.transform.position = Vector3.back * (Mathf.Min(range, Wall) * Scale);
    }

    [TestCase(.5f, 1f, 2f)]
    [TestCase(1f, 2f, .5f)]
    [TestCase(2f, .5f, 1f)]
    public void ModelSizesApplyOnceInTheirOwnView(float local, float solar, float body)
    {
        float closeCraft = target.GetDesiredSpacecraftScale();
        float closeBody = planet.GetDesiredScale(true, true, target.gameObject);
        float localBody = planet.GetDesiredScale(true, false, planet.gameObject);
        var settings = new VizMessage.Types.VizSettingsPb
        {
            SpacecraftSizeMultiplier = 5 * local,
            SpacecraftHelioViewSizeMultiplier = 5 * solar,
            CelestialBodyHelioViewSizeMultiplier = 10 * body
        };
        UserGUISettings.ApplyDefaultScaleSettings(settings);
        UserGUISettings.ApplyDefaultScaleSettings(settings);
        Assert.AreEqual(closeCraft, target.GetDesiredSpacecraftScale());
        Assert.AreEqual(closeBody, planet.GetDesiredScale(true, true, target.gameObject));
        Bodies.ViewIsSpacecraftLocal = false;
        Assert.AreEqual(5 * local, target.GetDesiredSpacecraftScale());
        Assert.AreEqual(localBody, planet.GetDesiredScale(true, false, planet.gameObject));
        Bodies.ViewIsLocal = false;
        Assert.AreEqual(5 * solar, target.GetDesiredSpacecraftScale());
        Assert.AreEqual(10 * body, planet.GetDesiredScale(false, false, null));
    }

    [TestCase(1f, 14f)]
    [TestCase(1.5f, 21f)]
    [TestCase(2f, 28f)]
    public void CenterMarkerUsesDisplayPoints(float displayScale, float diameterPixels)
    {
        Assert.AreEqual(diameterPixels, 16f * CenterOfMassMarker.PixelsPerUnit(displayScale));
    }

    [Test]
    public void MarkerScaleSurvivesFocusLossAndChangesOnAnotherDisplay()
    {
        float scale = DesktopDisplay.Resolve(2f, 0f);
        scale = DesktopDisplay.Resolve(0f, scale); // No active window.
        Assert.AreEqual(28f, 16f * CenterOfMassMarker.PixelsPerUnit(scale));
        scale = DesktopDisplay.Resolve(1f, scale);
        Assert.AreEqual(14f, 16f * CenterOfMassMarker.PixelsPerUnit(scale));
        Assert.AreEqual(1f, DesktopDisplay.Resolve(0f, 0f));
    }

    [TestCase(20f)]
    [TestCase(2000f)]
    public void TrackingCenterPreservesProjectionAndArticulation(float range)
    {
        AimCamera(range);
        Cameras.CameraTarget = deputy.gameObject;
        Cameras.CameraTargetIndex = 1;
        Cameras.CameraTargetName = deputy.name;
        var sample = MessageList.CurrentMessage.Spacecraft[1];
        sample.CenterOfMassB = new VizMessage.Types.Spacecraft.Types.CenterOfMassOffset
            { X = 0.3, Y = -0.5, Z = 1.25 }; // [m]
        var cameraPosition = Cameras.MainCamera.transform.position;
        deputy.UpdateSpacecraft();
        updatePanel();
        var arm = panel.transform.position - deputy.transform.position;
        var rotation = deputy.transform.rotation;
        float scale = deputy.GetDesiredSpacecraftScale();
        Assert.AreEqual(Vector3.zero, deputy.transform.position);
        Assert.IsTrue(Cameras.TryGetCenterOfMass(out var c));
        Assert.Less(Vector3.Distance(rotation * new Vector3(-0.5f, 1.25f, -0.3f), c), 1e-6f); // [m]

        Settings.TrackCenterOfMass = true;
        deputy.UpdateSpacecraft();
        updatePanel();
        Assert.Less((deputy.transform.position + scale * c).magnitude, 1e-5f);
        Assert.Less((panel.transform.position - deputy.transform.position - arm).magnitude, 1e-5f);
        Assert.AreEqual(rotation, deputy.transform.rotation);
        Assert.AreEqual(scale, deputy.GetDesiredSpacecraftScale());
        Assert.AreEqual(cameraPosition, Cameras.MainCamera.transform.position);
        Assert.AreEqual(range, Cameras.TrueCameraDistanceToTargetMeters);
        Assert.AreEqual(TargetX + 0.125, Cameras.CameraTargetPositionBSK().x);
        Assert.AreEqual(Vector3.zero, Cameras.ViewCenter);
        Assert.AreEqual(TargetX + 0.125 - c.z, Cameras.ViewOriginPositionBSK().x, 1e-5); // [m]
    }

    [Test]
    public void CenterFollowsLiveFramesAndSeeksWithoutReusingMissingOffsets()
    {
        Settings.TrackCenterOfMass = true;
        var frame = MessageList.CurrentMessage;
        target.UpdateSpacecraft();
        Assert.IsFalse(Cameras.TryGetCenterOfMass(out _));
        Assert.AreEqual(Vector3.zero, target.transform.position);
        frame.Spacecraft[0].CenterOfMassB = new VizMessage.Types.Spacecraft.Types.CenterOfMassOffset();
        Assert.IsTrue(Cameras.TryGetCenterOfMass(out var zero));
        Assert.AreEqual(Vector3.zero, zero);
        var next = frame.Clone();
        next.CurrentTime.FrameNumber = 2;
        next.Spacecraft[0].CenterOfMassB.Z = 1.25; // [m]
        MessageList.AddLiveMessage(next);
        MessageList.SetNextIndex(1);
        target.UpdateSpacecraft();
        deputy.UpdateSpacecraft();
        Assert.AreEqual(Vector3.down * 1.25f * Scale, target.transform.position);
        Assert.AreEqual(new Vector3(2, -4.25f, -0.125f) * Scale, deputy.transform.position);
        Assert.AreEqual(1.25, Cameras.GetCameraTargetAbsolutePositionBSK()[2]);
        Assert.AreEqual(0, Cameras.CameraTargetPositionBSK().z);

        MessageList.SetNextIndex(0);
        target.UpdateSpacecraft();
        Assert.AreEqual(Vector3.zero, target.transform.position);
        MessageList.SetNextIndex(1);
        target.UpdateSpacecraft();
        Assert.AreEqual(Vector3.down * 1.25f * Scale, target.transform.position);
        MessageList.CurrentMessage.Spacecraft[0].CenterOfMassB = null;
        target.UpdateSpacecraft();
        Assert.IsFalse(Cameras.TryGetCenterOfMass(out _));
        Assert.AreEqual(Vector3.zero, target.transform.position);
        Assert.IsTrue(Settings.TrackCenterOfMass);
    }

    [Test]
    public void CenterIsRestrictedToTheFocusedSpacecraftInLocalView()
    {
        Settings.TrackCenterOfMass = true;
        var sample = MessageList.CurrentMessage.Spacecraft[0];
        sample.CenterOfMassB = new VizMessage.Types.Spacecraft.Types.CenterOfMassOffset { Z = 2 }; // [m]
        Assert.IsTrue(Cameras.TryGetCenterOfMass(out _));
        Bodies.ViewIsSpacecraftLocal = false;
        Assert.IsFalse(Cameras.TryGetCenterOfMass(out _));
        Assert.AreEqual(Cameras.CameraTargetPositionBSK(), Cameras.ViewOriginPositionBSK());
        Bodies.ViewIsLocal = false;
        Assert.IsFalse(Cameras.TryGetCenterOfMass(out _));
        Bodies.ViewIsLocal = Bodies.ViewIsSpacecraftLocal = true;
        Cameras.CameraTargetIsSpacecraftOrEffector = false;
        Assert.IsFalse(Cameras.TryGetCenterOfMass(out _));
        Cameras.CameraTargetIsSpacecraftOrEffector = true;
        Cameras.CameraTargetIndex = 2;
        MessageList.CurrentMessage.Spacecraft[2].CenterOfMassB = sample.CenterOfMassB;
        Assert.IsFalse(Cameras.TryGetCenterOfMass(out _));
        Cameras.CameraTargetIndex = 0;
        sample.CenterOfMassB.Z = double.NaN;
        Assert.IsFalse(Cameras.TryGetCenterOfMass(out _));
    }

    [Test]
    public void TrackingLaunchSettingsRespectUserOverridesAndDoNotLeakIntoPreferences()
    {
        var saved = PersistentUserSettings.currentSessionUserAppliedSettings;
        var preferences = PersistentUserSettings.MarkerPreferences;
        PersistentUserSettings.MarkerPreferences = (false, true);
        try
        {
            PersistentUserSettings.currentSessionUserAppliedSettings = new VizMessage.Types.VizSettingsPb();
            PersistentUserSettings.ApplyScenarioCameraSettings(null);
            Assert.IsFalse(Settings.TrackCenterOfMass || Settings.ShowCenterOfMass);
            PersistentUserSettings.SelectTrackingPoint(true);
            PersistentUserSettings.SetCenterOfMassVisible(true);
            PersistentUserSettings.ApplyScenarioCameraSettings(new VizMessage.Types.VizSettingsPb
                { MainCameraTrackingPoint = "B", ShowCenterOfMass = -1 });
            Assert.IsFalse(Settings.TrackCenterOfMass || Settings.ShowCenterOfMass);
            PersistentUserSettings.ApplyScenarioCameraSettings(null);
            Assert.IsTrue(Settings.TrackCenterOfMass && Settings.ShowCenterOfMass);
            PersistentUserSettings.ApplyScenarioCameraSettings(new VizMessage.Types.VizSettingsPb
                { MainCameraTrackingPoint = "C", ShowCenterOfMass = 1 });
            PersistentUserSettings.SelectTrackingPoint(false);
            Assert.IsFalse(Settings.TrackCenterOfMass);
            Assert.IsFalse(Settings.ShowCenterOfMass, "B starts without the marker");
            PersistentUserSettings.SelectTrackingPoint(true);
            Assert.IsTrue(Settings.ShowCenterOfMass);
            PersistentUserSettings.SetCenterOfMassVisible(false);
            PersistentUserSettings.SelectTrackingPoint(false);
            PersistentUserSettings.SetCenterOfMassVisible(true);
            PersistentUserSettings.SelectTrackingPoint(true);
            Assert.IsFalse(Settings.ShowCenterOfMass, "Turning off the marker at C survives a round trip to B");
            PersistentUserSettings.ApplyScenarioCameraSettings(new VizMessage.Types.VizSettingsPb
                { MainCameraTrackingPoint = "B", ShowCenterOfMass = -1 });
            Assert.IsFalse(Settings.ShowCenterOfMass);
            PersistentUserSettings.SelectTrackingPoint(true);
            Assert.IsFalse(Settings.ShowCenterOfMass);
            PersistentUserSettings.ApplyScenarioCameraSettings(null);
            PersistentUserSettings.SelectTrackingPoint(false);
            Assert.IsTrue(Settings.ShowCenterOfMass, "Scripted hiding at B leaves the B preference intact");
        }
        finally
        {
            PersistentUserSettings.currentSessionUserAppliedSettings = saved;
            PersistentUserSettings.MarkerPreferences = preferences;
        }
    }

    [Test]
    public void LocalPosePreservesSubMeterOffsetsAndAttitudeHandedness()
    {
        deputy.UpdateSpacecraft();
        Assert.AreEqual(new Vector3(2, -3, -0.125f) * Scale, deputy.transform.position);
        Assert.AreEqual(0, deputy.spacecraftParentBodyIndex);
        Assert.AreEqual(-1, deputy.spacecraftNearbySmallBodyIndex);
        // MRP (1/2, -1/4, 1/8) has squared norm 21/64.
        var expected = new Quaternion(32f / 85, -16f / 85, 64f / 85, 43f / 85);
        Assert.AreEqual(expected, Craft.GetSpacecraftOrientationUnityCS(1));
        Assert.Less(Quaternion.Angle(expected, deputy.transform.rotation), 0.01f); // [deg]

        var state = MessageList.CurrentMessage.Spacecraft[1];
        state.Position[0] -= 0.25; // [m]
        state.Rotation[0] = state.Rotation[1] = state.Rotation[2] = 0;
        deputy.UpdateSpacecraft();
        Assert.AreEqual(new Vector3(2, -3, 0.125f) * Scale, deputy.transform.position);
        Assert.AreEqual(Quaternion.identity, deputy.transform.rotation);

        state.Position[0] = Center + 100; // [m]
        deputy.UpdateSpacecraft();
        Assert.AreEqual(0, deputy.spacecraftNearbySmallBodyIndex);
    }

    [TestCase(20, -980, 1000)]    // [m] exactly on the wall
    [TestCase(20, -1080, 1250)]   // [m] 100 m past the wall adds two stacking intervals
    [TestCase(2000, 500, 1000)]   // [m] closer than the target with the camera clamped
    public void CameraProjectionPreservesRangeAndScale(float range, float offset, float displayedRange)
    {
        AimCamera(range);
        var position = MessageList.CurrentMessage.Spacecraft[1].Position;
        position[0] = TargetX + offset;
        position[1] = position[2] = 0;
        target.UpdateSpacecraft();
        deputy.UpdateSpacecraft();
        Assert.AreEqual(Vector3.zero, target.transform.position);
        Assert.AreEqual(Mathf.Min(range, Wall) / range, target.GetRatioProjectionToTrueDistanceFromCam());
        double ratio = (double)displayedRange / (range - offset);
        Assert.AreEqual(ratio, deputy.GetRatioProjectionToTrueDistanceFromCam(), 1e-12);
        Assert.AreEqual(Vector3.one * (float)(Scale * ratio), deputy.transform.localScale);
        var expected = Cameras.MainCamera.transform.position + Vector3.forward * (displayedRange * Scale);
        Assert.AreEqual(expected, deputy.transform.position);
    }

    [Test]
    public void PlanetAndSolarViewsUseDifferentOriginsAndScales()
    {
        Bodies.ViewIsSpacecraftLocal = false;
        Cameras.CameraTarget = planet.gameObject;
        Cameras.CameraTargetIsSpacecraftOrEffector = false;
        deputy.UpdateSpacecraft();
        Assert.AreEqual(new Vector3(2e-5f, -3e-5f, -70), deputy.transform.position);
        Bodies.ViewIsLocal = false;
        deputy.UpdateSpacecraft();
        Assert.AreEqual(new Vector3(2e-9f, -3e-9f, (float)(-(TargetX + 0.125) / 1e9)), deputy.transform.position);
    }

    [Test]
    public void EffectorUsesProjectedParentScaleAndItsOwnInertialRotation()
    {
        AimCamera(2000); // [m]
        deputy.UpdateSpacecraft();
        updatePanel();
        float scale = deputy.transform.localScale.x;
        Assert.Less(scale, Scale);
        Assert.AreEqual(deputy.transform.localScale, panel.transform.localScale);
        // The offset uses the parent's projection ratio rounded to float before scaling.
        var expected = deputy.transform.position + new Vector3(1, 2, -0.25f) * scale;
        Assert.Less(Vector3.Distance(expected, panel.transform.position), 1e-6f); // [Unity units]
        Assert.AreEqual(Vector3.down, panel.transform.up);
    }

    [Test]
    public void HillAndVelocityAxesUseParentRelativeState()
    {
        Settings.ShowHillFrame = Settings.ShowVelocityFrame = true;
        target.UpdateSpacecraft();
        // Relative position is along +X and velocity is (3, 4, 0) m/s in Basilisk.
        CollectionAssert.AreEqual(new[] { Vector3.back, Vector3.right, Vector3.up }, target.hillFrameAxes);
        var display = target.velocityFrameCoordinateAxes.GetComponent<DrawAxes>();
        Assert.Less(Vector3.Distance(new Vector3(-0.6f, 0, -0.8f), display.axis1.normalized), 1e-6f);
        Assert.Less(Vector3.Distance(new Vector3(0.8f, 0, -0.6f), display.axis2.normalized), 1e-6f);
        Assert.AreEqual(Vector3.up, display.axis3.normalized);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OrbitalAxesUseCenterMotionRegardlessOfTrackingPoint(bool trackCenter)
    {
        Settings.TrackCenterOfMass = trackCenter;
        Settings.ShowHillFrame = Settings.ShowVelocityFrame = true;
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        craft.CenterOfMassB = new VizMessage.Types.Spacecraft.Types.CenterOfMassOffset { X = 1 }; // [m]
        // Relative to the moving parent, C travels along +Z while B moves in the XY plane.
        craft.CenterOfMassVelocity.Add(new[] { 1d, 2d, 7d }); // [m/s]
        target.UpdateSpacecraft();
        Assert.Less(Vector3.Distance(Vector3.up, target.hillFrameAxes[1]), 1e-6f);
        var display = target.velocityFrameCoordinateAxes.GetComponent<DrawAxes>();
        Assert.Less(Vector3.Distance(Vector3.up, display.axis2.normalized), 1e-6f);
    }

    [Test]
    public void InvalidPositionInSpacecraftOnlyViewFallsBackToOrigin()
    {
        MessageList.CurrentMessage.CelestialBodies.Clear();
        Craft.SpacecraftMsgOnly = true;
        deputy.UpdateSpacecraft();
        Assert.AreNotEqual(Vector3.zero, deputy.transform.position);
        MessageList.CurrentMessage.Spacecraft[1].Position[0] = double.NaN;
        deputy.UpdateSpacecraft();
        Assert.AreEqual(Vector3.zero, deputy.transform.position);
    }

    // Keep the same BSK origin and camera scaling as the projection tests above.
    private static void Place(SpacecraftController craft, Vector3 position)
    {
        var state = MessageList.CurrentMessage.Spacecraft[craft.spacecraftIndex];
        state.Position[0] = TargetX - position.z / Scale;
        state.Position[1] = position.x / Scale;
        state.Position[2] = position.y / Scale;
        state.Rotation[0] = state.Rotation[1] = state.Rotation[2] = 0;
    }

    private Transform CreateBlocker(Vector3 position)
    {
        var body = new GameObject("Occluding body");
        body.transform.SetParent(root.transform);
        var surface = new GameObject("Surface") { layer = 9 };
        surface.transform.SetParent(body.transform);
        surface.AddComponent<SphereCollider>().radius = 2; // [Unity units]
        body.transform.position = position;
        return body.transform;
    }

    private void DisplayStep()
    {
        // Drive one deterministic physics tick, then the render frame. A second tick
        // before the assertions would hide a one-step lag.
        foreach (GameObject craft in Craft.SpacecraftList) craft.SendMessage("FixedUpdate");
        Physics.SyncTransforms();
        foreach (GameObject craft in Craft.SpacecraftList) craft.SendMessage("Update", SendMessageOptions.DontRequireReceiver);
        foreach (var label in labels)
        {
            if (label.isActiveAndEnabled) label.SendMessage("Update");
        }
    }

    [Test]
    public void EclipseUsesCurrentPoseAndClearsOnExit()
    {
        // Without a Sun message, the light is along Unity +X.
        CreateBlocker(new Vector3(20, 15, 0)); // [Unity units]
        Place(deputy, Vector3.up * 15); // [Unity units]
        DisplayStep();
        Assert.AreEqual(7, deputy.spacecraftModel.layer, "Enter shadow on the first tick.");
        Assert.AreEqual(11, target.spacecraftModel.layer);
        Place(deputy, Vector3.down * 15); // [Unity units]
        DisplayStep();
        Assert.AreEqual(11, deputy.spacecraftModel.layer, "Restore lighting on the first clear tick.");
    }

    [Test]
    public void DisplayChecksEclipseAfterTheLastPoseWriteOnly()
    {
        var blocker = CreateBlocker(Vector3.up * 30); // [Unity units]
        Bodies.SunMsgAvailable = true;
        Bodies.SunTransform = blocker;
        blocker.tag = "Sun";
        DisplayStep();
        Assert.AreEqual(11, target.spacecraftModel.layer, "The Sun does not eclipse itself.");

        target.SendMessage("FixedUpdate");
        CreateBlocker(Vector3.up * 15); // [Unity units]
        Physics.SyncTransforms();
        target.SendMessage("Update", SendMessageOptions.DontRequireReceiver);
        Assert.AreEqual(7, target.spacecraftModel.layer, "Use the body added later in the same physics tick.");
        blocker.position = Vector3.right * 30; // [Unity units]
        target.SendMessage("Update", SendMessageOptions.DontRequireReceiver);
        Assert.AreEqual(7, target.spacecraftModel.layer, "Do not repeat checks without a physics tick.");
        DisplayStep();
        Assert.AreEqual(11, target.spacecraftModel.layer);
    }

#if !VIZARD_OPENXR
    private const string VisibilityMarker = "Vizard.SpacecraftLabelVisibility";

    private TMPro.TextMeshProUGUI AddLabel(SpacecraftController craft)
    {
        // Use the production name and axis prefabs, including their actual enable/disable lifecycle.
        var canvas = new GameObject("Label canvas", typeof(RectTransform));
        canvas.transform.SetParent(root.transform, false);
        Settings.GUICanvas = LabelMaker.allLabelsHolder = canvas;
        LabelMaker.labelHolders = new List<GameObject>();
        Settings.ShowSpacecraftLabels = Settings.ShowEffectorLabels = Settings.SomeSpacecraftLabelsAreOn = true;
        craft.SendMessage("CreateLabels");
        return StartLabel(LabelMaker.labelHolders[0].transform.GetChild(0));
    }

    private TMPro.TextMeshProUGUI StartLabel(Transform instance)
    {
        instance.gameObject.SetActive(true);
        var label = instance.GetComponent<ObjectLabel>();
        label.SendMessage("Start");
        labels.Add(label);
        return instance.GetComponent<TMPro.TextMeshProUGUI>();
    }

    private static void UseSphereColliders()
    {
        // Use simple colliders for a predictable line of sight independent of model details.
        foreach (GameObject craft in Craft.SpacecraftList)
        {
            foreach (var collider in craft.GetComponentsInChildren<Collider>()) collider.enabled = false;
            var surface = new GameObject("Model") { layer = 11 };
            surface.transform.SetParent(craft.transform, false);
            surface.AddComponent<SphereCollider>().radius = 1; // [model units]
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LabelSeesBlockerThatMovesAfterTarget(bool useEffector)
    {
        var text = AddLabel(target);
        UseSphereColliders();
        Place(deputy, Vector3.left * 25); // [Unity units]
        Place(panel, Vector3.right * 25); // [Unity units]
        // Establish the initial collider positions before testing a single moving blocker.
        DisplayStep();
        DisplayStep();
        Assert.IsTrue(text.enabled);
        var blocker = useEffector ? panel : deputy;
        Place(blocker, Vector3.back * 25); // [Unity units]
        DisplayStep();
        Assert.IsFalse(text.enabled, "The new position blocks the label immediately.");
        target.NameLabel.Display("Observer", "Updated telemetry");
        Assert.IsFalse(text.enabled, "Telemetry changes must not undo occlusion.");
        Place(blocker, Vector3.up * 25); // [Unity units]
        DisplayStep();
        Assert.IsTrue(text.enabled, "The previous position no longer blocks the label.");
    }

    [Test]
    public void EffectorLabelTracksOcclusionAfterTheParentMoves()
    {
        var text = AddLabel(panel);
        UseSphereColliders();
        Place(deputy, Vector3.left * 25); // [Unity units]
        Place(panel, Vector3.right * 25); // [Unity units]
        DisplayStep();
        Assert.IsTrue(text.enabled);
        Place(deputy, new Vector3(12.5f, 0, -25)); // [Unity units] halfway to the panel
        DisplayStep();
        Assert.IsFalse(text.enabled);
        Place(deputy, Vector3.left * 25); // [Unity units]
        DisplayStep();
        Assert.IsTrue(text.enabled);
    }

    [Test]
    public void NestedModelColliderDoesNotObscureItsOwnName()
    {
        UseSphereColliders();
        var text = AddLabel(target);
        var surface = target.transform.Find("Model");
        var assembly = new GameObject("Assembly");
        assembly.transform.SetParent(target.transform, false);
        surface.SetParent(assembly.transform, false);
        Place(deputy, Vector3.left * 25); // [Unity units]
        Place(panel, Vector3.right * 25); // [Unity units]
        DisplayStep();
        Assert.IsTrue(text.enabled);
        CreateBlocker(Vector3.back * 20); // [Unity units]
        DisplayStep();
        Assert.IsFalse(text.enabled);
    }

    [Test]
    public void OnlyActiveLabelsRequestVisibilityAndShareOneCheckPerSpacecraft()
    {
        UseSphereColliders();
        var name = AddLabel(target);
        var axis = StartLabel(LabelMaker.labelHolders[1].transform.GetChild(0));
        labels[1].targetTransform = target.transform;
        DisplayStep();
        AssertProfilerSamples(VisibilityMarker, 1, DisplayStep);
        name.gameObject.SetActive(false);
        AssertProfilerSamples(VisibilityMarker, 1, DisplayStep);
        axis.gameObject.SetActive(false);
        AssertProfilerSamples(VisibilityMarker, 0, DisplayStep);
        CreateBlocker(Vector3.right * 15); // [Unity units]
        DisplayStep();
        Assert.AreEqual(7, target.spacecraftModel.layer, "Hidden labels must not skip eclipse checks.");
    }

    [Test]
    public void EffectorLabelResumesAfterGroupReactivationWithoutSpacecraftNames()
    {
        UseSphereColliders();
        var text = AddLabel(panel);
        Settings.ShowSpacecraftLabels = Settings.SomeSpacecraftLabelsAreOn = false;
        Place(deputy, Vector3.left * 25); // [Unity units]
        Place(panel, Vector3.right * 25); // [Unity units]
        CreateBlocker(new Vector3(12.5f, 0, -25)); // [Unity units]
        DisplayStep();
        Assert.IsFalse(text.enabled);
        var group = text.transform.parent.gameObject;
        group.SetActive(false);
        Place(panel, Vector3.up * 20); // [Unity units]
        DisplayStep();
        group.SetActive(true);
        DisplayStep();
        Assert.IsTrue(text.enabled);
    }

    [Test]
    public void OffscreenAndBehindCameraNamesSkipRaycastsAndReappear()
    {
        var text = AddLabel(deputy);
        UseSphereColliders();
        Place(panel, Vector3.left * 25); // [Unity units]
        Place(deputy, Vector3.right * 200); // [Unity units]
        DisplayStep();
        Assert.IsFalse(text.enabled);
        AssertProfilerSamples(VisibilityMarker, 0, DisplayStep);
        Place(deputy, Vector3.back * 100); // [Unity units]
        AssertProfilerSamples(VisibilityMarker, 0, DisplayStep);
        Assert.IsFalse(text.enabled);
        Place(deputy, Vector3.right * 20); // [Unity units]
        AssertProfilerSamples(VisibilityMarker, 1, DisplayStep);
        Assert.IsTrue(text.enabled);
    }

    [Test]
    public void ScreenEdgeUsesTextSizeAndOffsetForEachLabel()
    {
        UseSphereColliders();
        var name = AddLabel(target);
        var axis = StartLabel(LabelMaker.labelHolders[1].transform.GetChild(0));
        labels[1].targetTransform = target.transform;
        float halfWidth = Cameras.MainCamera.pixelWidth * 0.5f; // [pixels]
        labels[0].screenOffset = Vector2.left * (halfWidth + 1000); // [pixels]
        labels[1].screenOffset = Vector2.left * (halfWidth + 1); // [pixels]
        DisplayStep();
        Assert.IsFalse(name.enabled);
        Assert.IsTrue(axis.enabled, "Text crossing the viewport edge is still visible.");
        labels[0].screenOffset = Vector2.zero;
        DisplayStep();
        Assert.IsTrue(name.enabled);
    }

    [Test]
    public void UnchangedLabelsSkipWritesButFollowCameraAndCanvasChanges()
    {
        var text = AddLabel(target);
        UseSphereColliders();
        DisplayStep();
        var first = text.rectTransform.anchoredPosition;
        AssertProfilerSamples("Vizard.MoveLabel", 0, DisplayStep);
        AssertProfilerSamples("Vizard.SetLabelVisibility", 0, DisplayStep);
        Cameras.MainCamera.transform.rotation = Quaternion.Euler(0, 5, 0); // [deg]
        AssertProfilerSamples("Vizard.MoveLabel", 1, DisplayStep);
        var moved = text.rectTransform.anchoredPosition;
        Assert.AreNotEqual(first, moved);
        Settings.GUICanvas.transform.localScale = 2 * Vector3.one;
        DisplayStep();
        Assert.AreEqual(0.5f * moved, text.rectTransform.anchoredPosition);
        CreateBlocker(Vector3.back * 20); // [Unity units]
        AssertProfilerSamples("Vizard.SetLabelVisibility", 1, DisplayStep);
        AssertProfilerSamples("Vizard.SetLabelVisibility", 0, DisplayStep);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ModelNameClearsRotatedBoundsAndStaysOnScreen(bool planetView)
    {
        var text = AddLabel(target);
        deputy.gameObject.SetActive(false);
        panel.gameObject.SetActive(false);
        Bodies.ViewIsLocal = planetView;
        Bodies.ViewIsSpacecraftLocal = false;
        var camera = Cameras.MainCamera;
        camera.pixelRect = new Rect(0, 0, 1200, 900); // [px]
        camera.fieldOfView = 60; // [deg]
        camera.transform.position = Vector3.back * 180; // [Unity units]
        target.transform.rotation = Quaternion.Euler(10, 25, 42); // [deg]
        var bounds = target.spacecraftModel.GetComponent<ModelBounds>();
        foreach (float scale in new[] { 2.5f, 5f, 10f })
        {
            target.transform.localScale = Vector3.one * scale;
            target.transform.position = Vector3.zero;
            CheckName(false);
            target.transform.position = Vector3.down * 100; // [Unity units]
            CheckName(true);
        }

        void CheckName(bool above)
        {
            Physics.SyncTransforms();
            labels[0].SendMessage("Update");
            Assert.IsTrue(text.enabled);
            float y = text.rectTransform.anchoredPosition.y;
            Assert.That(y, Is.InRange(0f, 900f));
            foreach (int xSign in new[] { -1, 1 })
            foreach (int ySign in new[] { -1, 1 })
            foreach (int zSign in new[] { -1, 1 })
            {
                var corner = bounds.unitModelCenter +
                    Vector3.Scale(bounds.unitModelExtents, new Vector3(xSign, ySign, zSign));
                float edge = camera.WorldToScreenPoint(target.transform.TransformPoint(corner)).y;
                Assert.Greater(above ? y - edge : edge - y, 10f); // [px]
            }
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SpriteNamesIgnoreNearbyMarkersButRespectBodiesWhenOrbiting(bool planetView)
    {
        // Use both production sprites and their original colliders. The chief is 110
        // units ahead of the eye. The nearer deputy is well clear of its sight line.
        var text = AddLabel(target);
        Settings.ShowSpritesForSpacecraft = true;
        Bodies.ViewIsLocal = planetView;
        Bodies.ViewIsSpacecraftLocal = false;
        Cameras.CameraTarget = planet.gameObject;
        Cameras.CameraTargetIsSpacecraftOrEffector = false;
        var camera = Cameras.MainCamera;
        camera.pixelRect = new Rect(0, 0, 1200, 900); // [px]
        camera.fieldOfView = 60; // [deg]
        double units = planetView ? Bodies.LocalPlanetViewScale : Bodies.HelioCenteredViewScale;
        double origin = planetView ? Center : 0; // [m]
        var chief = MessageList.CurrentMessage.Spacecraft[0];
        chief.Position[0] = origin + 70 * units; // [m]
        var nearer = MessageList.CurrentMessage.Spacecraft[1];
        nearer.Position[0] = origin + 100 * units; // [m]
        nearer.Position[1] = 11 * units; // [m]
        nearer.Position[2] = 0;
        target.OverrideSprite(Settings.GetSprite("CIRCLE"), Color.white, null);
        deputy.OverrideSprite(Settings.GetSprite("CIRCLE"), Color.blue, null);
        camera.transform.position = Vector3.back * 180; // [Unity units]
        target.ManualSpriteSize = deputy.ManualSpriteSize = 1;
        DisplayStep();
        Assert.IsTrue(target.spacecraftSprite.activeSelf && deputy.spacecraftSprite.activeSelf);
        Assert.IsTrue(text.enabled);
        float nameY = text.rectTransform.anchoredPosition.y;
        Craft.DefaultLocalViewSpacecraftScale = Craft.DefaultHelioViewSpacecraftScale = 10;
        DisplayStep();
        Assert.AreEqual(nameY, text.rectTransform.anchoredPosition.y, "A model factor must not move a sprite's name.");
        deputy.ManualSpriteSize = 10;
        DisplayStep();
        Assert.IsTrue(text.enabled, "Enlarging a nearby screen marker must not block the chief's name.");

        CreateBlocker(Vector3.back * 125); // [Unity units]
        DisplayStep();
        Assert.IsFalse(text.enabled, "The body between the camera and the chief must hide the name.");
        camera.transform.position += Vector3.left * 40; // [Unity units]
        camera.transform.LookAt(target.transform);
        DisplayStep();
        Assert.IsTrue(text.enabled, "The chief is visible again past the body's limb.");
    }

    [Test]
    public void MovingCameraBetweenPhysicsTicksRechecksOcclusion()
    {
        var text = AddLabel(target);
        UseSphereColliders();
        CreateBlocker(Vector3.back * 25); // [Unity units]
        DisplayStep();
        Assert.IsFalse(text.enabled);
        Cameras.MainCamera.transform.position += Vector3.right * 10; // [Unity units]
        labels[0].SendMessage("Update");
        Assert.IsTrue(text.enabled);
    }

    [Test]
    public void UnownedLabelsKeepTheirOwnVisibilityAndTrackTheirTarget()
    {
        AddLabel(target);
        var other = LabelMaker.CreateLabel("Other", "Label", target.gameObject, Vector2.zero, "Locations");
        var text = StartLabel(other.transform);
        text.enabled = false;
        DisplayStep();
        Assert.IsFalse(text.enabled);
        Vector3 screen = Cameras.MainCamera.WorldToScreenPoint(target.transform.position);
        Assert.AreEqual(new Vector2(screen.x, screen.y), text.rectTransform.anchoredPosition);
        text.enabled = true;
        Cameras.MainCamera.transform.rotation = Quaternion.Euler(0, 180, 0); // [deg]
        DisplayStep();
        Assert.IsTrue(text.enabled);
        var canvas = Settings.GUICanvas.GetComponent<RectTransform>();
        Assert.AreEqual(canvas.rect.position + new Vector2(100, 100), text.rectTransform.anchoredPosition);
    }

    [Test]
    public void LabelTitleAndColorUpdateWithoutChangingIdentityOrLeakingOnReuse()
    {
        UseSphereColliders();
        var text = AddLabel(target);
        Settings.GUICanvas.AddComponent<Canvas>();
        var sc = MessageList.CurrentMessage.Spacecraft[target.spacecraftIndex];
        string key = sc.SpacecraftName;
        sc.StatusText = "<b>RW friction</b>";
        sc.DisplayLabel = "Observer";
        sc.StatusColor = Google.Protobuf.ByteString.CopyFrom(255, 170, 0, 255);
        DisplayStep();
        Assert.AreEqual("Observer\n<b>RW friction</b>", text.text);
        Assert.IsFalse(text.richText);
        Assert.IsFalse(text.raycastTarget);
        Assert.AreEqual(key, sc.SpacecraftName);
        text.ForceMeshUpdate(true);
        Assert.Greater(text.textInfo.characterCount, 9);
        Assert.AreEqual(new Color32(255, 170, 0, 255), text.textInfo.meshInfo[0].colors32[32]);
        sc.StatusColor = Google.Protobuf.ByteString.CopyFrom(0, 255, 0, 255);
        DisplayStep();
        text.ForceMeshUpdate(true);
        Assert.Greater(text.textInfo.characterCount, 9);
        Assert.AreEqual(new Color32(0, 255, 0, 255), text.textInfo.meshInfo[0].colors32[32]);
        sc.ShowLabel = -1;
        DisplayStep();
        Assert.IsFalse(text.gameObject.activeSelf);
        sc.DisplayLabel = sc.StatusText = "";
        sc.ShowLabel = 1;
        Settings.ShowSpacecraftLabels = false;
        DisplayStep();
        Assert.IsTrue(text.gameObject.activeSelf);
        Assert.AreEqual(target.spacecraftName, text.text);
        Assert.AreEqual(1, LabelMaker.labelHolders[0].transform.childCount);
    }

    [Test]
    public void DesktopPickingUsesTheWindowMousePosition()
    {
        var previous = Mouse.current;
        var mouse = InputSystem.AddDevice<Mouse>();
        try
        {
            var expected = new Vector2(918, 473); // [px] Position inside the player window.
            InputSystem.QueueStateEvent(mouse, new MouseState { position = expected });
            InputSystem.Update();
            Assert.AreSame(mouse, Mouse.current);
            Assert.AreEqual(expected, MainCameraMovementController.DesktopPointer);
        }
        finally
        {
            InputSystem.RemoveDevice(mouse);
            previous?.MakeCurrent();
        }
    }

    [Test]
    public void ControlClickOnlyOpensOnceAndBlocksCameraDragUntilRelease()
    {
        var picker = Cameras.MainCamera.gameObject.AddComponent<Picker>();
        Assert.IsTrue(picker.RouteDesktopPress(primary: true, primaryDown: true, secondaryDown: false, control: true));
        Assert.IsFalse(picker.CameraPressAllowed);
        Assert.IsFalse(picker.RouteDesktopPress(primary: true, primaryDown: false, secondaryDown: false, control: false));
        Assert.IsFalse(picker.CameraPressAllowed, "Releasing Control first must not start a camera drag.");
        Assert.IsFalse(picker.RouteDesktopPress(false, false, false, false));
        Assert.IsTrue(picker.CameraPressAllowed);
        Assert.IsTrue(picker.RouteDesktopPress(false, false, true, false), "A regular right-click still works.");
        Assert.IsFalse(picker.RouteDesktopPress(true, true, false, false));
        Assert.IsTrue(picker.CameraPressAllowed);
    }

    [Test]
    public void SmallSpritePreviewNamesTheMenuTargetWithoutShowingHiddenLabelText()
    {
        var labelText = AddLabel(deputy);
        var canvas = Settings.GUICanvas.GetComponent<RectTransform>();
        canvas.sizeDelta = new Vector2(900, 600); // [px]
        var sample = MessageList.CurrentMessage.Spacecraft[1];
        sample.ShowLabel = -1;
        sample.DisplayLabel = "Hidden caption";
        sample.StatusText = "Hidden status";
        var camera = Cameras.MainCamera;
        camera.pixelRect = new Rect(0, 0, 1200, 900); // [px]
        camera.farClipPlane = 10000; // [Unity units]
        var picker = camera.gameObject.AddComponent<Picker>();
        Craft.ParentSpacecraftList.Add(deputy.gameObject);
        Settings.ShowSpritesForSpacecraft = true;
        deputy.ManualSpriteSize = 1;
        deputy.OverrideSprite(Settings.GetSprite("CIRCLE"), Color.gray, null);
        var position = new Vector3(5000000, 0, 20000000); // [Unity units]
        Place(deputy, position);
        Place(panel, position + Vector3.up * 3); // [Unity units]
        DisplayStep();
        Vector2 center = camera.WorldToScreenPoint(deputy.transform.position);
        Vector2 pointer = center + Vector2.right * (5 * SpriteSizing.DisplayScale); // [px] Outside the small dot.
        var label = LabelContextMenu.Pick(picker, pointer);
        Assert.AreSame(deputy.NameLabel, label);
        Assert.AreSame(deputy.gameObject, picker.FindDesktopTarget(pointer));
        Assert.IsNull(picker.FindDesktopTarget(center + Vector2.right * (6.1f * SpriteSizing.DisplayScale)));
        var menu = new LabelContextMenu();
        menu.Preview(label, pointer);
        var hint = canvas.Find("Sprite hover");
        var name = hint.GetComponentInChildren<TMPro.TextMeshProUGUI>();
        Assert.AreEqual(deputy.spacecraftName, name.text);
        Assert.IsFalse(hint.GetComponent<UnityEngine.UI.Image>().raycastTarget || name.raycastTarget);
        Assert.IsFalse(labelText.gameObject.activeSelf);
        Assert.IsFalse(label.Hovered);
        menu.Preview(null, Vector2.zero);
        Assert.IsFalse(hint.gameObject.activeSelf);
        menu.Preview(label, pointer);
        Assert.IsTrue(hint.gameObject.activeSelf, "Reuse the same tooltip.");
        menu.Open(LabelContextMenu.Pick(picker, pointer), pointer);
        Assert.IsFalse(hint.gameObject.activeSelf);
        var heading = canvas.GetChild(canvas.childCount - 1).GetChild(0);
        StringAssert.Contains(name.text, heading.GetComponentInChildren<TMPro.TextMeshProUGUI>().text);
        menu.Dispose();

        // An unobstructed pointer just beyond a planet's limb cannot select a hidden sprite.
        var middle = camera.ScreenToWorldPoint(new Vector3(center.x, center.y, 80)); // [Unity units]
        var side = camera.ScreenToWorldPoint(new Vector3(pointer.x, pointer.y, 80)); // [Unity units]
        var body = CreateBlocker(middle);
        body.GetComponentInChildren<SphereCollider>().radius = Vector3.Distance(side, middle) * 0.5f;
        DisplayStep();
        Assert.IsNull(picker.FindDesktopTarget(pointer));
    }

    [Test]
    public void ContextMenuKeepsTextOpaqueOverTranslucentRows()
    {
        AddLabel(target);
        var menu = new LabelContextMenu();
        menu.Open(target.NameLabel, Vector2.zero);
        var canvas = Settings.GUICanvas.transform;
        var panel = canvas.GetChild(canvas.childCount - 1);
        float backdrop = panel.GetComponent<UnityEngine.UI.Image>().color.a;
        foreach (Transform row in panel)
        {
            var colors = row.GetComponent<UnityEngine.UI.Button>().colors;
            float opacity = backdrop + (1 - backdrop) * colors.normalColor.a;
            Assert.That(opacity, Is.InRange(0.75f, 0.9f));
            Assert.Greater(colors.highlightedColor.a, colors.normalColor.a);
            Assert.AreEqual(1f, row.GetComponentInChildren<TMPro.TextMeshProUGUI>().color.a);
        }
        menu.Dispose();
    }

    [Test]
    public void OrbitMenuKeepsFourIndependentChoicesAndRestoresScript()
    {
        AddLabel(target);
        var template = Resources.Load<GameObject>("Prefabs/OrbitLineTemplate");
        target.orbitLine = Object.Instantiate(template, root.transform);
        var selection = target.orbitLine.GetComponent<OsculatingOrbitLine>().Visibility;
        var menu = new LabelContextMenu();
        void Choose(int section, int option)
        {
            menu.Open(target.NameLabel, Vector2.zero);
            var canvas = Settings.GUICanvas.transform;
            var panel = canvas.GetChild(canvas.childCount - 1);
            panel.GetChild(section).GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            panel.GetChild(option).GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        }
        Choose(1, 2); // Label, Always show.
        Assert.AreEqual(DynamicLabel.Rule.Show, target.NameLabel.ViewerRule);
        for (int i = 0; i < 4; i++)
        {
            Choose(i + 2, 3); // Hide this line.
            Assert.AreEqual(OrbitLineVisibility.Rule.Hide, selection[(OrbitLineVisibility.Kind)i]);
        }
        Choose(2, 1);
        Choose(3, 2);
        Choose(4, 4);
        Assert.AreEqual(OrbitLineVisibility.Rule.Script, selection[OrbitLineVisibility.Kind.Orbit]);
        Assert.AreEqual(OrbitLineVisibility.Rule.Show, selection[OrbitLineVisibility.Kind.Trajectory]);
        Assert.AreEqual(OrbitLineVisibility.Rule.Fleet, selection[OrbitLineVisibility.Kind.OrbitTrack]);
        Assert.AreEqual(OrbitLineVisibility.Rule.Hide, selection[OrbitLineVisibility.Kind.TrajectoryTrack]);
        Assert.AreEqual(DynamicLabel.Rule.Show, target.NameLabel.ViewerRule);
    }

    [Test]
    public void ViewerCanSelectOneTrajectoryOrTurnOnTheWholeFleetInAnOlderRecording()
    {
        var frame = MessageList.CurrentMessage;
        var target = frame.Spacecraft[0];
        var other = frame.Spacecraft[1];
        const OrbitLineVisibility.Kind kind = OrbitLineVisibility.Kind.Trajectory;
        Settings.TruePathLinesVisible = false;
        OrbitLineVisibility.BeginScenario(frame);
        var imager = new OrbitLineVisibility();
        var peer = new OrbitLineVisibility();
        Assert.IsFalse(imager.Visible(kind, target));
        Assert.IsFalse(OrbitLineVisibility.ShowRequiresView(kind));
        imager[kind] = OrbitLineVisibility.Rule.Show;
        Assert.IsTrue(imager.Visible(kind, target));
        Assert.IsFalse(peer.Visible(kind, other));
        Settings.TruePathLinesVisible = false;
        Assert.IsTrue(OrbitLineVisibility.ShowRequiresView(kind));
        var next = frame.Clone();
        next.CurrentTime.FrameNumber++;
        MessageList.AddLiveMessage(next);
        MessageList.SetNextIndex(1, sliderMoved: true);
        Assert.AreEqual(1, MessageList.CurrentIndex);
        Assert.IsFalse(imager.Visible(kind, MessageList.CurrentMessage.Spacecraft[0]));
        Settings.TruePathLinesVisible = true;
        Assert.IsTrue(imager.Visible(kind, MessageList.CurrentMessage.Spacecraft[0]));
        Assert.IsFalse(peer.Visible(kind, MessageList.CurrentMessage.Spacecraft[1]));
        MessageList.SetNextIndex(0, sliderMoved: true);
        Assert.AreEqual(0, MessageList.CurrentIndex);
        Assert.IsTrue(imager.Visible(kind, MessageList.CurrentMessage.Spacecraft[0]));
        peer[kind] = OrbitLineVisibility.Rule.Show;
        peer[kind] = OrbitLineVisibility.Rule.Show;
        imager[kind] = OrbitLineVisibility.Rule.Script;
        Assert.IsFalse(imager.Visible(kind, target));
        Assert.IsTrue(peer.Visible(kind, other));
        peer[kind] = OrbitLineVisibility.Rule.Script;
        Assert.IsFalse(Settings.TruePathLinesVisible);

        Settings.TruePathLinesVisible = true;
        Assert.IsTrue(imager.Visible(kind, target));
        Assert.IsTrue(peer.Visible(kind, other));
    }

    [Test]
    public void LateScriptSelectionRespectsAViewerWhoAlreadyHidTheCategory()
    {
        var frame = MessageList.CurrentMessage;
        var imager = new OrbitLineVisibility();
        var peer = new OrbitLineVisibility();
        const OrbitLineVisibility.Kind kind = OrbitLineVisibility.Kind.TrajectoryTrack;
        Settings.TruePathGroundTrackOn = false;
        OrbitLineVisibility.BeginScenario(frame);
        imager[kind] = OrbitLineVisibility.Rule.Show;
        Settings.TruePathGroundTrackOn = false;
        frame.Spacecraft[1].ShowTrueTrajectoryGroundTrack = 1;
        Assert.IsFalse(peer.Visible(kind, frame.Spacecraft[1]));
        imager[kind] = OrbitLineVisibility.Rule.Script;
        Settings.TruePathGroundTrackOn = true;
        Assert.IsTrue(peer.Visible(kind, frame.Spacecraft[1]));
        Assert.IsFalse(imager.Visible(kind, frame.Spacecraft[0]));
    }

    [Test]
    public void SelectiveLinesRespectMasterSwitchesAndLateScriptChanges()
    {
        Settings.OsculatingOrbitLinesVisible = false;
        Settings.TruePathLinesVisible = false;
        Settings.OsculatingGroundTrackOn = true;
        Settings.TruePathGroundTrackOn = false;
        var frame = MessageList.CurrentMessage;
        var imager = frame.Spacecraft[0];
        var other = frame.Spacecraft[1];
        imager.ShowOsculatingOrbitLine = 1;
        imager.ShowOsculatingGroundTrack = -1;
        imager.ShowTrueTrajectoryGroundTrack = 1;
        OrbitLineVisibility.BeginScenario(frame);
        var selection = new OrbitLineVisibility();
        const OrbitLineVisibility.Kind orbit = OrbitLineVisibility.Kind.Orbit;
        Assert.IsTrue(Settings.OsculatingOrbitLinesVisible);
        Assert.IsTrue(selection.Visible(orbit, imager));
        Assert.IsFalse(selection.Visible(orbit, other));
        Assert.IsFalse(OrbitLineVisibility.Orbit.ShowInherited);
        Assert.IsFalse(selection.Visible(OrbitLineVisibility.Kind.OrbitTrack, imager));
        Assert.IsTrue(selection.Visible(OrbitLineVisibility.Kind.OrbitTrack, other));
        Assert.IsTrue(selection.Visible(OrbitLineVisibility.Kind.TrajectoryTrack, imager));
        Assert.IsFalse(selection.Visible(OrbitLineVisibility.Kind.TrajectoryTrack, other));
        Assert.IsFalse(Settings.TruePathLinesVisible);
        other.ShowTrueTrajectoryLine = 1;
        Assert.IsTrue(selection.Visible(OrbitLineVisibility.Kind.Trajectory, other));
        Assert.IsFalse(selection.Visible(OrbitLineVisibility.Kind.Trajectory, imager));
        Settings.OsculatingOrbitLinesVisible = false;
        Assert.IsFalse(selection.Visible(orbit, imager));
        Settings.OsculatingOrbitLinesVisible = true;
        Assert.IsTrue(selection.Visible(orbit, imager));
        Assert.IsFalse(selection.Visible(orbit, other));
        selection[orbit] = OrbitLineVisibility.Rule.Fleet;
        Assert.IsFalse(selection.Visible(orbit, imager));
        selection[orbit] = OrbitLineVisibility.Rule.Show;
        Assert.IsTrue(selection.Visible(orbit, other));
        selection[orbit] = OrbitLineVisibility.Rule.Script;
        Assert.IsFalse(selection.Visible(orbit, other));
        OrbitLineVisibility.BeginScenario(frame);
        Assert.IsTrue(selection.Visible(orbit, other), "A fresh fleet can inherit an enabled switch.");
    }

    [Test]
    public void ContextMenuPinSurvivesScrubbingAndCanReturnToScript()
    {
        var text = AddLabel(target);
        var label = target.NameLabel;
        var menu = new LabelContextMenu();
        Settings.ShowSpacecraftLabels = false;
        void Choose(int index)
        {
            menu.Open(label, Vector2.zero);
            var canvas = Settings.GUICanvas.transform;
            var panel = canvas.GetChild(canvas.childCount - 1);
            panel.GetChild(index).GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            DisplayStep();
        }
        Choose(2); // Always show.
        Assert.IsTrue(text.gameObject.activeSelf);
        var frame = MessageList.CurrentMessage.Clone();
        frame.CurrentTime.FrameNumber = 2;
        frame.Spacecraft[target.spacecraftIndex].ShowLabel = -1;
        MessageList.AddLiveMessage(frame);
        MessageList.SetNextIndex(1);
        DisplayStep();
        Assert.IsTrue(text.gameObject.activeSelf);
        MessageList.SetNextIndex(0);
        DisplayStep();
        Assert.IsTrue(text.gameObject.activeSelf);
        Choose(1); // Use script.
        Assert.IsFalse(text.gameObject.activeSelf);
    }

    [TestCase(0, false, false)]
    [TestCase(0, true, true)]
    [TestCase(-1, true, false)]
    [TestCase(1, false, true)]
    public void ViewerChoicesOverrideScriptUntilReset(int script, bool group, bool visible)
    {
        Assert.AreEqual(visible, DynamicLabel.Visible(DynamicLabel.Rule.Script, script, group, false));
        Assert.AreEqual(group, DynamicLabel.Visible(DynamicLabel.Rule.Group, script, group, false));
        Assert.IsTrue(DynamicLabel.Visible(DynamicLabel.Rule.Show, script, group, false));
        Assert.IsFalse(DynamicLabel.Visible(DynamicLabel.Rule.Hide, script, group, true));
        Assert.AreEqual(script != -1, DynamicLabel.Visible(DynamicLabel.Rule.Script, script, group, true));
    }

    [Test]
    public void SensorLabelUpdatesClearAndRespectDeviceVisibility()
    {
        SetUpOverlayCanvas();
        Settings.UseShellLighting = true;
        var sc = MessageList.CurrentMessage.Spacecraft[0];
        var sensor = new VizMessage.Types.GenericSensor
        {
            Label = "Initial", ShowLabel = 1, Position = { 0, 0, 1 }, // [m]
            NormalVector = { 0, 1, 0 }, FieldOfView = { 15 } // [deg]
        };
        sc.GenericSensors.Add(sensor);
        var setup = MessageList.FirstMessage.Spacecraft[0];
        if (setup.GenericSensors.Count == 0) setup.GenericSensors.Add(sensor.Clone());
        var unit = Object.Instantiate(Resources.Load<GenericSensorHUDMethods>(
            "Prefabs/SpacecraftHUD/GenericSensorHUD"), target.transform);
        var label = unit.InitializeGenericSensorHUDUnit(0, 0, 1, false);
        Assert.NotNull(label);
        void Step() => unit.SendMessage("FixedUpdate");
        Step();
        var text = LabelMaker.EnsureGroup("GenericSensors").transform.GetChild(0).GetComponent<TMPro.TextMeshProUGUI>();
        Assert.AreEqual("Initial", text.text);
        sensor.Label = "Taking data";
        Step();
        Assert.AreEqual("Taking data", text.text);
        sensor.IsHidden = true;
        Step();
        Assert.IsFalse(text.gameObject.activeSelf);
        sensor.IsHidden = false;
        sensor.Label = "";
        Step();
        Assert.AreEqual("chief GS 0", text.text);
        unit.ConfigureHUDForSpriteMode(true);
        Step();
        Assert.IsFalse(text.gameObject.activeSelf);
        unit.ConfigureHUDForSpriteMode(false);
        sensor.ClearLabel();
        Step();
        Assert.AreEqual("Initial", text.text);
        var restart = MessageList.FirstMessage.Clone();
        restart.CurrentTime.FrameNumber = 0;
        restart.Settings = new VizMessage.Types.VizSettingsPb();
        restart.Spacecraft[0].GenericSensors[0].Label = "New run";
        MessageList.AddLiveMessage(restart);
        var sample = restart.Clone();
        sample.Settings = null;
        sample.CurrentTime.FrameNumber = 1;
        sample.Spacecraft[0].GenericSensors[0].ClearLabel();
        MessageList.AddLiveMessage(sample);
        MessageList.SetNextIndex(2);
        Step();
        Assert.AreEqual("New run", text.text);
        MessageList.SetNextIndex(0);
        Step();
        Assert.AreEqual("Initial", text.text);
        sensor.ShowLabel = 0;
        Step();
        Assert.IsFalse(text.gameObject.activeSelf);
        unit.labelSettingOnForThisSC = true;
        Step();
        Assert.IsTrue(text.gameObject.activeSelf);
        label.ViewerRule = DynamicLabel.Rule.Group;
        Step();
        Assert.IsFalse(text.gameObject.activeSelf);
    }

    [Test]
    public void HiddenLocationsDoNotAllocateTextAndReusedViewsRetarget()
    {
        SetUpOverlayCanvas();
        var station = new DynamicLabel("A", target.gameObject, "Locations", Vector2.zero);
        var next = new DynamicLabel("B", deputy.gameObject, "Locations", Vector2.zero);
        var holder = LabelMaker.EnsureGroup("Locations").transform;
        Assert.Zero(holder.childCount);
        station.Display("First");
        var instance = holder.GetChild(0);
        station.Release();
        Assert.IsFalse(instance.gameObject.activeSelf);
        next.Display("Second");
        Assert.AreEqual(1, holder.childCount);
        Assert.AreSame(deputy.transform, instance.GetComponent<ObjectLabel>().targetTransform);
        var text = instance.GetComponent<TMPro.TextMeshProUGUI>();
        Assert.AreEqual("Second", text.text);
        Assert.IsFalse(text.enabled, "Reusing a label must not flash it at its old position.");
        StartLabel(instance);
        instance.GetComponent<ObjectLabel>().SendMessage("Update");
        Assert.IsTrue(text.enabled);
        next.Release();
    }

    [Test]
    public void WarmedNameProjectionAndVisibilityAllocateNothing()
    {
        AddLabel(target);
        UseSphereColliders();
        DisplayStep();
        var update = (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), labels[0], "Update");
        AllocationAssert.NoManagedAllocations(() =>
        {
            target.UpdateSpacecraft();
            update();
        });
    }
#endif

    [TestCase(6, 900)]
    [TestCase(20, 1800)]
    public void CloseUpCanPickDistantSpriteThroughItsOuterStroke(int size, int height)
    {
        var camera = Cameras.MainCamera;
        camera.pixelRect = new Rect(0, 0, height * 1.5f, height); // [px]
        camera.farClipPlane = 10000; // [Unity units]
        var picker = camera.gameObject.AddComponent<Picker>();
        Craft.ParentSpacecraftList.Add(target.gameObject);
        Craft.ParentSpacecraftList.Add(deputy.gameObject);
        Settings.ShowSpritesForSpacecraft = true;
        deputy.ManualSpriteSize = size;
        const float edge = 3.5f; // [display px]
        deputy.OverrideSprite(Settings.GetSprite("CIRCLE"), Color.blue,
            SpriteAppearance.Create(Color.blue, Color.green, edge, 0, 0));
        var position = new Vector3(5000000, 0, 20000000); // [Unity units]
        Place(deputy, position);
        Place(panel, position + Vector3.up * 3); // [Unity units]
        DisplayStep();
        Assert.IsTrue(target.spacecraftModel.activeInHierarchy);
        Assert.IsTrue(deputy.spacecraftSprite.activeInHierarchy);
        Vector2 center = camera.WorldToScreenPoint(deputy.transform.position);
        float radius = (size * SpriteSizing.PointsPerStep / 2 + edge) * SpriteSizing.DisplayScale;
        Vector2 stroke = center + Vector2.right * (radius - 1); // [px]
        Assert.IsNull(picker.Pick(camera.ScreenToWorldPoint(new Vector3(stroke.x, stroke.y, 10))),
            "The distant spacecraft's physical collider misses the marker edge.");
        Assert.AreSame(deputy.gameObject, picker.FindDesktopTarget(stroke));
        Assert.AreSame(deputy.gameObject, picker.FindDesktopTarget(center));
        Assert.IsNull(picker.FindDesktopTarget(center + Vector2.right * (radius + 2)));
        Assert.IsNull(picker.FindDesktopTarget(center + Vector2.one * (radius - 1)));
        camera.farClipPlane = 100; // [Unity units]
        Assert.IsNull(picker.FindDesktopTarget(center));
        camera.farClipPlane = 10000; // [Unity units]
        CreateBlocker(camera.ScreenToWorldPoint(new Vector3(center.x, center.y, 80))); // [Unity units]
        DisplayStep();
        Assert.IsNull(picker.FindDesktopTarget(center), "A body hides both the sprite and its model collider.");
    }

    [Test]
    public void PartiallyOccludedSpritePicksOnlyTheExposedSide()
    {
        var camera = Cameras.MainCamera;
        camera.pixelRect = new Rect(0, 0, 1200, 900); // [px]
        camera.fieldOfView = 60; // [deg]
        camera.farClipPlane = 10000; // [Unity units]
        var picker = camera.gameObject.AddComponent<Picker>();
        Craft.ParentSpacecraftList.Add(deputy.gameObject);
        Settings.ShowSpritesForSpacecraft = true;
        deputy.ManualSpriteSize = 20;
        deputy.OverrideSprite(Settings.GetSprite("CIRCLE"), Color.blue, null);
        var position = new Vector3(5000000, 0, 20000000); // [Unity units]
        Place(deputy, position);
        Place(panel, position + Vector3.up * 3); // [Unity units]
        DisplayStep();
        Vector2 center = camera.WorldToScreenPoint(deputy.transform.position);
        // Derive the blocker radius from the actual viewport, including a scaled editor view.
        var middle = camera.ScreenToWorldPoint(new Vector3(center.x, center.y, 80)); // [Unity units]
        var side = camera.ScreenToWorldPoint(new Vector3(center.x + 16, center.y, 80)); // [Unity units]
        var body = CreateBlocker(side);
        body.GetComponentInChildren<SphereCollider>().radius = Vector3.Distance(side, middle) * 0.5f;
        DisplayStep();
        Assert.AreSame(deputy.gameObject, picker.FindDesktopTarget(center));
        Assert.IsNull(picker.FindDesktopTarget(center + Vector2.right * 16));
        body.position = middle;
        DisplayStep();
        Assert.IsNull(picker.FindDesktopTarget(center));
        Assert.AreSame(deputy.gameObject, picker.FindDesktopTarget(center + Vector2.left * 16));
    }

    [Test]
    public void ViewRulesSwitchModelsAndOutlinesWithoutChangingTheRecording()
    {
        var settings = new VizMessage.Types.VizSettingsPb
        {
            SpacecraftView = new() { ShowSpacecraftAsSprites = 1, ShowModelOutlines = -1 },
            PlanetView = new() { ShowSpacecraftAsSprites = -1, ShowModelOutlines = 1 }
        };
        Settings.ConfigureSpacecraftDisplay(settings, true);
        var position = new Vector3(5000000, 0, 20000000); // [Unity units]
        Place(deputy, position);
        Place(panel, position + Vector3.up * 3); // [Unity units]
        deputy.OverrideSprite(Settings.GetSprite("CIRCLE"), Color.blue, null);
        DisplayStep();
        Assert.IsTrue(target.spacecraftModel.activeInHierarchy);
        Assert.IsTrue(deputy.spacecraftSprite.activeInHierarchy);
        Assert.IsFalse(panel.spacecraftModel.activeSelf);
        Assert.IsFalse(Settings.ShowModelOutlines);

        Bodies.ViewIsSpacecraftLocal = false;
        DisplayStep();
        Assert.IsTrue(deputy.spacecraftModel.activeInHierarchy);
        Assert.IsTrue(panel.spacecraftModel.activeInHierarchy);
        Assert.IsTrue(Settings.ShowModelOutlines);
        Settings.ShowSpritesForSpacecraft = true;
        Settings.ShowModelOutlines = false;
        Bodies.ViewIsLocal = false;
        Assert.IsTrue(Settings.ShowSpritesForSpacecraft, "Solar System View inherits the fleet rule.");
        Assert.IsTrue(Settings.ShowModelOutlines);
        Bodies.ViewIsLocal = true;
        Assert.IsTrue(Settings.ShowSpritesForSpacecraft);
        Assert.IsFalse(Settings.ShowModelOutlines);
        Assert.AreEqual(-1, settings.PlanetView.ShowSpacecraftAsSprites);

        Settings.ConfigureSpacecraftDisplay(null, false);
        Assert.IsFalse(Settings.ShowSpritesForSpacecraft);
        Assert.IsTrue(Settings.ShowModelOutlines);
        Settings.ShowSpritesForSpacecraft = true;
        Bodies.ViewIsSpacecraftLocal = true;
        Assert.IsTrue(Settings.ShowSpritesForSpacecraft, "Older recordings have one fleet switch.");
    }

    [Test]
    public void ViewOverridesScopeOnlyTheSwitchConfiguredByTheScript()
    {
        var settings = new VizMessage.Types.VizSettingsPb
        {
            PlanetView = new() { ShowModelOutlines = -1 }
        };
        Settings.ConfigureSpacecraftDisplay(settings, true);
        Bodies.ViewIsLocal = true;
        Bodies.ViewIsSpacecraftLocal = true;
        Assert.IsTrue(Settings.ShowModelOutlines);
        Settings.ShowModelOutlines = false;
        Settings.ShowSpritesForSpacecraft = false;

        Bodies.ViewIsSpacecraftLocal = false;
        Assert.IsFalse(Settings.ShowSpritesForSpacecraft, "The sprite switch is shared across views.");
        Assert.IsFalse(Settings.ShowModelOutlines);
        Settings.ShowModelOutlines = true;

        Bodies.ViewIsSpacecraftLocal = true;
        Assert.IsFalse(Settings.ShowModelOutlines, "The close-up remembers the user's choice.");
        Bodies.ViewIsSpacecraftLocal = false;
        Assert.IsTrue(Settings.ShowModelOutlines, "The user can override the scripted planet view.");
        Settings.ConfigureSpacecraftDisplay(settings, true);
        Assert.IsFalse(Settings.ShowModelOutlines, "A new launch restores the scripted rule.");
        Assert.IsTrue(Settings.ShowSpritesForSpacecraft);
    }

    [Test]
    public void SolarViewOverridesAreIndependentOfTheFleetAndForcedSprites()
    {
        var settings = new VizMessage.Types.VizSettingsPb
        {
            HelioView = new() { ShowSpacecraftAsSprites = -1, ShowModelOutlines = -1 }
        };
        Settings.ConfigureSpacecraftDisplay(settings, true);
        Bodies.ViewIsSpacecraftLocal = Bodies.ViewIsLocal = false;
        Assert.IsFalse(Settings.ShowModelOutlines);
        Assert.IsFalse(Settings.ShowSpritesForSpacecraft);
        MessageList.CurrentMessage.Spacecraft[1].AlwaysShowAsSprite = true;
        DisplayStep();
        Assert.IsTrue(deputy.spacecraftSprite.activeSelf);
        Assert.IsFalse(panel.spacecraftModel.activeSelf);
        Bodies.ViewIsLocal = true;
        Assert.IsTrue(Settings.ShowModelOutlines);
        Assert.IsTrue(Settings.ShowSpritesForSpacecraft);
    }

    [Test]
    public void AutomaticSpritesStillHideSmallPartsOfAVisibleModel()
    {
        Settings.ShowSpritesForSpacecraft = true;
        deputy.meshDimension = 1f; // [m]
        panel.meshDimension = 0.001f; // [m]
        DisplayStep();
        Assert.IsTrue(deputy.spacecraftModel.activeInHierarchy);
        Assert.IsFalse(panel.spacecraftModel.activeSelf);
        Assert.IsFalse(panel.spacecraftSprite.activeSelf);
        Settings.ShowSpritesForSpacecraft = false;
        DisplayStep();
        Assert.IsTrue(panel.spacecraftModel.activeInHierarchy);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ForcedSpriteFollowsCurrentSampleAndKeepsAttachedPartsHidden(bool fleetSprites)
    {
        Settings.ShowSpritesForSpacecraft = fleetSprites;
        deputy.meshDimension = panel.meshDimension = 1f; // [m] Both large enough for the close-up.
        deputy.OverrideSprite(Settings.GetSprite("CIRCLE"), Color.gray, null);
        var next = MessageList.CurrentMessage.Clone();
        next.CurrentTime.FrameNumber = 2;
        next.Spacecraft[1].AlwaysShowAsSprite = true;
        MessageList.AddLiveMessage(next);
        MessageList.SetNextIndex(1);
        // Unity can run the panel's FixedUpdate before the parent's.
        updatePanel();
        Assert.IsFalse(panel.spacecraftModel.activeSelf);
        DisplayStep();
        Assert.IsTrue(target.spacecraftModel.activeInHierarchy);
        Assert.IsTrue(deputy.spacecraftSprite.activeInHierarchy);
        Assert.IsFalse(deputy.spacecraftModel.activeSelf);
        Assert.IsFalse(panel.spacecraftModel.activeSelf);
        Assert.IsFalse(panel.spacecraftSprite.activeSelf);

        MessageList.SetNextIndex(0, sliderMoved: true);
        updatePanel();
        Assert.IsTrue(panel.spacecraftModel.activeSelf);
        DisplayStep();
        Assert.IsFalse(deputy.spacecraftSprite.activeSelf);
        Assert.IsTrue(deputy.spacecraftModel.activeInHierarchy);
        Assert.IsTrue(panel.spacecraftModel.activeInHierarchy);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ForcedSpriteRemainsSelectableWhenTheCameraClosesIn(bool fleetSprites)
    {
        Settings.ShowSpritesForSpacecraft = fleetSprites;
        MessageList.CurrentMessage.Spacecraft[0].AlwaysShowAsSprite = true;
        target.OverrideSprite(Settings.GetSprite("CIRCLE"), Color.gray, null);
        Craft.ParentSpacecraftList.Add(target.gameObject);
        var camera = Cameras.MainCamera;
        camera.pixelRect = new Rect(0, 0, 1200, 900); // [px]
        var picker = camera.gameObject.AddComponent<Picker>();
        AimCamera(5); // [m]
        DisplayStep();
        Assert.IsTrue(target.spacecraftSprite.activeInHierarchy);
        Assert.IsFalse(target.spacecraftModel.activeSelf);
        Assert.AreSame(target.gameObject, picker.FindDesktopTarget(camera.pixelRect.center));
        MessageList.CurrentMessage.Spacecraft[0].AlwaysShowAsSprite = false;
        DisplayStep();
        Assert.IsTrue(target.spacecraftModel.activeInHierarchy);
    }

    [Test]
    public void ModelReplacementWhileShowingSpriteWaitsForCloseUp()
    {
        Settings.ShowSpritesForSpacecraft = true;
        var position = new Vector3(5000000, 0, 20000000); // [Unity units]
        Place(deputy, position);
        Place(panel, position + Vector3.up * 3); // [Unity units]
        DisplayStep();
        var original = deputy.ModelRenderers;
        var replacement = Object.Instantiate(deputy.spacecraftModel);
        replacement.SetActive(true);
        deputy.ReplaceSpacecraftModelAndUpdate(replacement);
        DisplayStep();
        Assert.IsTrue(deputy.spacecraftSprite.activeInHierarchy);
        Assert.IsFalse(replacement.activeInHierarchy);
        Assert.AreNotSame(original, deputy.ModelRenderers);
        Settings.ShowSpritesForSpacecraft = false;
        DisplayStep();
        Assert.IsTrue(replacement.activeInHierarchy);
        Assert.IsFalse(deputy.spacecraftSprite.activeInHierarchy);
    }

    private Picker SetUpOverlappingSprites()
    {
        var camera = Cameras.MainCamera;
        camera.pixelRect = new Rect(0, 0, 1200, 900); // [px]
        var picker = camera.gameObject.AddComponent<Picker>();
        Settings.ShowSpritesForSpacecraft = true;
        Bodies.ViewIsSpacecraftLocal = false;
        Cameras.CameraTarget = planet.gameObject;
        Cameras.CameraTargetIsSpacecraftOrEffector = false;
        camera.transform.position = Vector3.back * 180; // [Unity units]
        foreach (var craft in new[] { target, deputy })
        {
            Craft.ParentSpacecraftList.Add(craft.gameObject);
            craft.ManualSpriteSize = 10;
            craft.OverrideSprite(Settings.GetSprite("SQUARE"), Color.blue, null);
            var position = MessageList.CurrentMessage.Spacecraft[craft.spacecraftIndex].Position;
            position[0] = Center + (craft == target ? 50 : 80) * Bodies.LocalPlanetViewScale; // [m]
            position[1] = position[2] = 0;
        }
        DisplayStep();
        return picker;
    }

    [Test]
    public void DirectHitWinsBeforeNearestSmallSpriteRegardlessOfFleetOrder()
    {
        var picker = SetUpOverlappingSprites();
        var camera = Cameras.MainCamera;
        Vector2 center = camera.pixelRect.center;
        float scale = SpriteSizing.DisplayScale;
        float depth = camera.WorldToScreenPoint(deputy.transform.position).z;
        var offset = camera.ScreenToWorldPoint(new Vector3(center.x + 8 * scale, center.y, depth)); // [Unity units]
        MessageList.CurrentMessage.Spacecraft[1].Position[1] = offset.x * Bodies.LocalPlanetViewScale; // [m]
        deputy.ManualSpriteSize = 1;
        DisplayStep();
        Vector2 pointer = center + Vector2.right * (5 * scale); // [px]
        Assert.AreSame(target.gameObject, picker.FindDesktopTarget(pointer));
        Craft.ParentSpacecraftList.Reverse();
        Assert.AreSame(target.gameObject, picker.FindDesktopTarget(pointer));
        target.ManualSpriteSize = 1;
        DisplayStep();
        Assert.AreSame(deputy.gameObject, picker.FindDesktopTarget(pointer));
        Assert.AreSame(target.gameObject, picker.FindDesktopTarget(center + Vector2.right * (3 * scale)));
    }

    [Test]
    public void OverlappingSpritesPreferClosestCenterThenFrontMarker()
    {
        var picker = SetUpOverlappingSprites();
        var camera = Cameras.MainCamera;
        var center = camera.pixelRect.center;
        Assert.AreSame(deputy.gameObject, picker.FindDesktopTarget(center));
        MessageList.CurrentMessage.Spacecraft[1].Position[1] = Bodies.LocalPlanetViewScale; // [m]
        DisplayStep();
        Assert.AreSame(target.gameObject, picker.FindDesktopTarget(center));
        Assert.AreSame(deputy.gameObject, picker.FindDesktopTarget(camera.WorldToScreenPoint(deputy.transform.position)));
        Assert.IsNull(picker.FindDesktopTarget(center + Vector2.left * 45),
            "A hidden, oversized model collider must not extend the sprite's clickable area.");
        deputy.OverrideSprite(Settings.GetSprite("CIRCLE"), Color.clear,
            SpriteAppearance.Create(Color.clear, Color.clear, 0, 0, 0));
        Assert.AreSame(target.gameObject, picker.FindDesktopTarget(camera.WorldToScreenPoint(deputy.transform.position)),
            "A fully transparent marker must not steal a click.");
    }

    private sealed class Picker : MainCameraMovementController
    {
        public GameObject Pick(Vector3 point)
        {
            var eye = transform.position;
            return FindCameraTarget(new Ray(eye, point - eye), 1 << 1);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SelectionFollowsMovingClickableCollider(bool autoSync)
    {
        LegacyAutoSyncTransforms = autoSync;
        var picker = Cameras.MainCamera.gameObject.AddComponent<Picker>();
        Vector3 left = Vector3.left * 25; // [Unity units]
        Vector3 right = Vector3.right * 25; // [Unity units]
        Place(panel, Vector3.up * 25); // [Unity units]
        Place(deputy, left);
        DisplayStep();
        Assert.AreSame(deputy.gameObject, picker.Pick(left));
        Assert.IsNull(picker.Pick(right));

        Place(deputy, right);
        DisplayStep();
        Assert.IsNull(picker.Pick(left));
        Assert.AreSame(deputy.gameObject, picker.Pick(right));
        Assert.AreEqual(autoSync, LegacyAutoSyncTransforms);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ImmediateCaptureSeesMovingBodyWithoutWaitingForPhysics(bool autoSync)
    {
        LegacyAutoSyncTransforms = autoSync;
        var body = CreateBlocker(Vector3.right * 20); // [Unity units]
        Place(deputy, Vector3.up * 15); // [Unity units]
        Physics.SyncTransforms();
        factory.UpdateAllSpacecraft();
        Assert.AreEqual(7, target.spacecraftModel.layer);
        Assert.AreEqual(11, deputy.spacecraftModel.layer);
        body.position += Vector3.up * 15; // [Unity units]
        factory.UpdateAllSpacecraft();
        Assert.AreEqual(11, target.spacecraftModel.layer);
        Assert.AreEqual(7, deputy.spacecraftModel.layer);
        Assert.AreEqual(autoSync, LegacyAutoSyncTransforms);
    }

    [Test]
    public void WarmedProjectedSpacecraftAllocatesNothing()
    {
        AimCamera(2000); // [m]
        deputy.UpdateSpacecraft();
        AllocationAssert.NoManagedAllocations(deputy.UpdateSpacecraft);
    }

    [Test]
    public void WarmedEffectorAllocatesNothing()
    {
        AimCamera(2000); // [m]
        deputy.UpdateSpacecraft();
        updatePanel();
        AllocationAssert.NoManagedAllocations(updatePanel);
    }

    [Test]
    public void WarmedTargetWithBothFramesAllocatesNothing()
    {
        Settings.ShowHillFrame = Settings.ShowVelocityFrame = true;
        target.UpdateSpacecraft();
        AllocationAssert.NoManagedAllocations(target.UpdateSpacecraft);
    }

    [TestCase(1f)]
    [TestCase(8f)]
    [TestCase(0.25f)]
    public void ProjectionRemainsInFrontAndOrderedAcrossWall(float scale)
    {
        Bodies.SpacecraftLocalViewScale = scale;
        Cameras.DistanceToProjectionWallUnityUnits = Wall * scale;
        Cameras.ProjectionWallStackingConstantUnityUnits = 10000; // [Unity units]
        Cameras.TrueCameraDistanceToTargetMeters = 20; // [m]
        Cameras.MainCamera.transform.position = Vector3.back * (20 * scale);
        var position = MessageList.CurrentMessage.Spacecraft[1].Position;
        position[1] = position[2] = 0;
        target.UpdateSpacecraft();

        double previous = 0; // [Unity units]
        foreach (double beyond in new[] { -0.5, 0, 0.01, 0.5, 1, 2.71, 2.72, 100 }) // [m]
        {
            position[0] = TargetX - (Wall - 20) - beyond;
            deputy.UpdateSpacecraft();
            double depth = deputy.transform.position.z - Cameras.MainCamera.transform.position.z;
            Assert.Greater(depth, previous, $"Projection reversed at {beyond} m beyond wall");
            if (beyond <= 0) Assert.AreEqual((Wall + beyond) * scale, depth, 0.001);
            Assert.Greater(deputy.GetRatioProjectionToTrueDistanceFromCam(), 0);
            previous = depth;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AxesUseTheNewPrimaryOnTheFirstPoseAfterASeek(bool effector)
    {
        Settings.ShowHillFrame = Settings.ShowVelocityFrame = true;
        var controller = effector ? panel : target;
        Cameras.CameraTarget = controller.gameObject;
        Cameras.CameraTargetName = controller.name;
        Cameras.CameraTargetIndex = controller.spacecraftIndex;
        void UpdatePose()
        {
            if (effector) updatePanel();
            else target.UpdateSpacecraftPose();
        }
        UpdatePose();
        var moon = new GameObject("moon");
        moon.transform.SetParent(root.transform);
        moon.AddComponent<PlanetController>().mu = Bodies.GetMu("moon");
        Bodies.CelestialBodiesList.Add(moon);
        var msg = MessageList.CurrentMessage;
        var body = msg.CelestialBodies[0].Clone();
        body.BodyName = moon.name;
        body.Position[0] = Center + 384400000; // [m]
        body.Velocity[1] += 1000; // [m/s]
        msg.CelestialBodies.Add(body);
        var craft = msg.Spacecraft[controller.spacecraftIndex];
        var original = craft.Clone();
        craft.Position[0] = body.Position[0];
        craft.Position[1] = 2000000; // [m]
        craft.Position[2] = 0;
        craft.Velocity[0] = body.Velocity[0] - 1500; // [m/s]
        craft.Velocity[1] = body.Velocity[1];
        craft.Velocity[2] = body.Velocity[2];
        UpdatePose();
        Assert.AreEqual(1, controller.spacecraftParentBodyIndex);
        Assert.AreEqual(Vector3.right, controller.hillFrameAxes[0]);
        var axes = controller.velocityFrameCoordinateAxes.GetComponent<DrawAxes>();
        Assert.AreEqual(Vector3.forward, axes.axis2.normalized);
        msg.Spacecraft[controller.spacecraftIndex] = original;
        UpdatePose();
        Assert.Zero(controller.spacecraftParentBodyIndex);
        var radial = controller.hillFrameAxes[0];
        var velocity = axes.axis2;
        UpdatePose();
        Assert.AreEqual(controller.hillFrameAxes[0], radial);
        Assert.AreEqual(axes.axis2, velocity);
    }

    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    public void HeadlessInstrumentIgnoresDisplaySprites(bool headless, bool forced)
    {
        bool previous = DataManager.InNoDisplayMode;
        try
        {
            DataManager.InNoDisplayMode = headless;
            Settings.ShowSpritesForSpacecraft = !forced;
            MessageList.CurrentMessage.Spacecraft[1].AlwaysShowAsSprite = forced;
            MessageList.CurrentMessage.Spacecraft[1].Position[1] = 5000; // [m]
            deputy.UpdateSpacecraftPose();
            Assert.AreEqual(!headless, deputy.GetSpriteOnLastFrame());
            Assert.AreEqual(headless, deputy.spacecraftModel.activeSelf);
        }
        finally { DataManager.InNoDisplayMode = previous; }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void NewRunClearsOldMapEvenWhenSetupIsSkipped(bool skipSetup)
    {
        var manager = root.AddComponent<QuadMapManager>();
        var map = new GameObject("Old map").AddComponent<QuadMapMethods>();
        map.transform.SetParent(root.transform);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var field = typeof(QuadMapManager).GetField("allQuadMaps", flags);
        var maps = (System.Collections.Generic.Dictionary<int, QuadMapMethods>)field.GetValue(manager);
        maps.Add(7, map);
        var tick = typeof(QuadMapManager).GetMethod("FixedUpdate", flags);
        tick.Invoke(manager, null);
        var frame = MessageList.CurrentMessage.Clone();
        frame.CurrentTime.FrameNumber = 30;
        MessageList.AddLiveMessage(frame);
        MessageList.SetNextIndex(1);
        tick.Invoke(manager, null);
        Assert.IsTrue(map.gameObject.activeSelf);
        frame = frame.Clone();
        frame.CurrentTime.FrameNumber = 1;
        frame.Settings = new VizMessage.Types.VizSettingsPb();
        MessageList.AddLiveMessage(frame);
        MessageList.AddLiveMessage(new VizMessage());
        MessageList.SetNextIndex(skipSetup ? 3 : 2);
        tick.Invoke(manager, null);
        Assert.IsFalse(map.gameObject.activeSelf);
        Assert.IsFalse(maps.ContainsKey(7));
    }

    [Test]
    public void RunChangeClearsSimulatorStationButKeepsViewerStation()
    {
        var canvas = new GameObject("Canvas", typeof(RectTransform));
        canvas.transform.SetParent(root.transform, false);
        Settings.GUICanvas = LabelMaker.allLabelsHolder = canvas;
        LabelMaker.labelHolders = new List<GameObject>();
        var settings = new VizMessage.Types.VizSettingsPb { UseSimpleLocationMarkers = 1 };
        MessageList.FirstMessage.Settings = settings;
        MessageList.CurrentMessage.Settings = settings;
        var manager = root.AddComponent<LocationManager>();
        var station = new VizMessage.Types.Location
        {
            StationName = "Viewer", ParentBodyName = "chief", RGPP = { 1, 2, 3 }, // [m]
            GHatP = { 1, 0, 0 }, FieldOfView = 50 // [deg]
        };
        var viewer = manager.AddLocation(station, 0, false);
        var frame = MessageList.CurrentMessage.Clone();
        frame.CurrentTime.FrameNumber = 20;
        frame.Settings = new VizMessage.Types.VizSettingsPb { UseSimpleLocationMarkers = 1 };
        station.StationName = "Simulator";
        frame.Locations.Add(station);
        MessageList.AddLiveMessage(frame);
        MessageList.SetNextIndex(1);
        var tick = typeof(LocationManager).GetMethod("FixedUpdate",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        tick.Invoke(manager, null);
        tick.Invoke(manager, null);
        Assert.IsTrue(Bodies.LocationsDictionary.ContainsKey("Simulator"));
        var restart = frame.Clone();
        restart.CurrentTime.FrameNumber = 1;
        restart.Locations.Clear();
        MessageList.AddLiveMessage(restart);
        MessageList.SetNextIndex(2);
        tick.Invoke(manager, null);
        Assert.IsFalse(Bodies.LocationsDictionary.ContainsKey("Simulator"));
        Assert.AreSame(viewer, Bodies.LocationsDictionary["Viewer"].gameObject);
    }

    [TestCase("control")]
    [TestCase("rewind")]
    [TestCase("sprite")]
    public void StationVisibilityFollowsHistoryAndSpriteMode(string action)
    {
        var canvas = new GameObject("Canvas", typeof(RectTransform));
        canvas.transform.SetParent(root.transform, false);
        Settings.GUICanvas = LabelMaker.allLabelsHolder = canvas;
        LabelMaker.labelHolders = new List<GameObject>();
        var frame = MessageList.CurrentMessage.Clone();
        frame.CurrentTime.FrameNumber = 2;
        var station = new VizMessage.Types.Location {
            StationName = "A", ParentBodyName = "chief", RGPP = { 1, 2, 3 },           GHatP = { 1, 0, 0 },
            FieldOfView = 50,  MarkerScale = 1,          IsHidden = action == "sprite"
        };
        frame.Locations.Add(station);
        MessageList.AddLiveMessage(frame);
        MessageList.SetNextIndex(1);
        var location = root.AddComponent<LocationManager>();
        var obj = location.AddLocation(station, 1, false);
        var marker = obj.transform.GetChild(0).gameObject;
        var draw = obj.GetComponent<DrawLocationMarker>();
        Assert.AreEqual(!station.IsHidden, marker.activeSelf, "Initial state");
        if (action == "rewind")
        {
            MessageList.SetNextIndex(0);
            draw.SendMessage("FixedUpdate");
            Assert.IsFalse(marker.activeSelf);
            MessageList.SetNextIndex(1);
            draw.ProcessLocationMessage(station, 1);
        }
        if (action == "sprite")
        {
            obj.SendMessage("ConfigureHUDForSpriteMode", true);
            obj.SendMessage("ConfigureHUDForSpriteMode", false);
        }
        draw.SendMessage("FixedUpdate");
        Assert.AreEqual(!station.IsHidden, marker.activeSelf, "After transition");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HiddenMapSurvivesSpriteTransitions(bool sprite)
    {
        var canvas = new GameObject("Canvas", typeof(RectTransform));
        canvas.transform.SetParent(root.transform, false);
        Settings.GUICanvas = LabelMaker.allLabelsHolder = canvas;
        LabelMaker.labelHolders = new List<GameObject>();
        var map = new VizMessage.Types.QuadMap { ID = 7, ParentBodyName = "chief",
                                                 Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 },
                                                 Color = { 255, 0, 0, 255 }, IsHidden = true };
        var obj = Object.Instantiate(Resources.Load<GameObject>("Prefabs/QuadMap"), root.transform);
        var draw = obj.GetComponent<QuadMapMethods>();
        Assert.IsTrue(draw.InitializeQuadMap(map, 0));
        Assert.IsFalse(draw.meshObject.activeSelf);
        if (sprite)
        {
            obj.SendMessage("ConfigureHUDForSpriteMode", true);
            obj.SendMessage("ConfigureHUDForSpriteMode", false);
        }
        draw.SendMessage("FixedUpdate");
        Assert.IsFalse(draw.meshObject.activeSelf);
    }

    [TestCase("label")]
    [TestCase("color")]
    [TestCase("scale")]
    public void ReplayingStationCreationCannotImportLaterValues(string field)
    {
        SetUpOverlayCanvas();
        MessageList.FirstMessage.Settings = new VizMessage.Types.VizSettingsPb { UseSimpleLocationMarkers = 1 };
        var manager = root.AddComponent<LocationManager>();
        var creation = MessageList.CurrentMessage.Clone();
        creation.CurrentTime.FrameNumber = 2;
        creation.Locations.Add(new VizMessage.Types.Location
        {
            StationName = "Site", ParentBodyName = "chief", RGPP = { 20, 0, 0 }, // [m]
            GHatP = { 1, 0, 0 }
        });
        MessageList.AddLiveMessage(creation);
        var changed = MessageList.CurrentMessage.Clone();
        changed.CurrentTime.FrameNumber = 3;
        changed.Locations.Add(new VizMessage.Types.Location
        {
            StationName = "Site", Label = "Later", Color = { 255, 0, 0 }, MarkerScale = 2,
            RGPP = { 50, 0, 0 } // [m]
        });
        MessageList.AddLiveMessage(changed);

        void Seek(int index)
        {
            MessageList.SetNextIndex(index, true);
            manager.ApplyThroughCurrentFrame();
            Bodies.LocationsDictionary["Site"].SendMessage("FixedUpdate");
        }
        Seek(1);
        var site = Bodies.LocationsDictionary["Site"];
        var original = site.GetCurrentLocationSettings().Clone();
        Seek(2);
        Assert.AreEqual("Later", site.GetCurrentLocationSettings().Label);
        Seek(0);
        Seek(1);
        var replayed = site.GetCurrentLocationSettings();
        if (field == "label") Assert.AreEqual(original.Label, replayed.Label);
        if (field == "color") CollectionAssert.AreEqual(original.Color, replayed.Color);
        if (field == "scale") Assert.AreEqual(original.MarkerScale, replayed.MarkerScale);
        Seek(2);
        Assert.AreEqual("Later", site.GetCurrentLocationSettings().Label);
    }

    [Test]
    public void SparseStationUpdatePreservesGeometryAndAngleInTheScene()
    {
        var canvas = new GameObject("Canvas", typeof(RectTransform));
        canvas.transform.SetParent(root.transform, false);
        Settings.GUICanvas = LabelMaker.allLabelsHolder = canvas;
        LabelMaker.labelHolders = new List<GameObject>();
        var manager = root.AddComponent<LocationManager>();
        var station = new VizMessage.Types.Location
        {
            StationName = "Station", ParentBodyName = "chief", RGPP = { 1, 2, 3 }, // [m]
            GHatP = { 1, 0, 0 }, FieldOfView = 75 // [deg]
        };
        var marker = manager.AddLocation(station, 0, false).GetComponent<DrawLocationMarker>();
        marker.ProcessLocationMessage(new VizMessage.Types.Location { StationName = "Station", IsHidden = true }, 1);
        var update = new VizMessage.Types.Location { StationName = "Station", Label = "New name" };
        marker.ProcessLocationMessage(update, 2);
        var current = marker.GetCurrentLocationSettings();
        Assert.AreEqual(75, current.FieldOfView);
        Assert.AreEqual(station.RGPP, current.RGPP);
        Assert.AreEqual("New name", current.Label);
        Assert.IsEmpty(update.RGPP);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SwitchingEllipsoidFrameComputesHiddenHillAxes(bool startInBodyFrame)
    {
        Settings.ShowHillFrame = false;
        var ellipsoid = new VizMessage.Types.Ellipsoid { UseBodyFrame = startInBodyFrame ? 1 : -1, IsOn = 1,
                                                         SemiMajorAxes = { 1, 2, 3 } };
        MessageList.FirstMessage.Spacecraft[0].Ellipsoids.Add(ellipsoid);
        Object.Instantiate(Resources.Load<GameObject>("Prefabs/NoSunMsgLight"), root.transform);
        target.SendMessage("AddEllipsoids");
        var current = MessageList.CurrentMessage.Clone();
        current.Spacecraft[0].Ellipsoids.Clear();
        ellipsoid = ellipsoid.Clone();
        ellipsoid.UseBodyFrame = -1;
        current.Spacecraft[0].Ellipsoids.Add(ellipsoid);
        MessageList.AddLiveMessage(current);
        MessageList.SetNextIndex(1);
        target.UpdateSpacecraft();
        Assert.AreEqual(3, target.hillFrameAxes.Count);
    }

    [TestCase("reaction wheel", "AddActuators")]
    [TestCase("thruster", "AddActuators")]
    [TestCase("sun sensor", "AddInstruments")]
    [TestCase("transceiver", "AddInstruments")]
    [TestCase("light", "AddLights")]
    public void IncompleteRecordedMountSkipsOnlyTheInvalidHud(string kind, string method)
    {
        var sc = MessageList.FirstMessage.Spacecraft[0];
        switch (kind)
        {
            case "reaction wheel":
                sc.ReactionWheels.Add(new VizMessage.Types.ReactionWheel { SpinAxisVector = { 1, 0 } });
                break;
            case "thruster":
                sc.Thrusters.Add(new VizMessage.Types.Thruster { Position = { 1, 0 }, ThrustVector = { 0, 1, 0 } });
                break;
            case "sun sensor":
                sc.CSS.Add(new VizMessage.Types.CoarseSunSensor { Position = { 1, 0 }, NormalVector = { 0, 1, 0 } });
                break;
            case "transceiver":
                sc.Transceivers.Add(new VizMessage.Types.Transceiver { Position = { 1, 0, 0 }, NormalVector = { 0, 1 } });
                break;
            case "light":
                sc.Lights.Add(new VizMessage.Types.Light { Position = { 1, 0 }, NormalVector = { 0, 1, 0 } });
                break;
        }
        var previous = Settings.ConsoleMsgText;
        var previousPanel = Settings.PanelViewMgr;
        try
        {
            if (kind == "light")
            {
                var holder = new GameObject("Lights");
                holder.transform.SetParent(root.transform);
                holder.SetActive(false);
                Settings.PanelViewMgr = holder.AddComponent<PanelViewManager>();
                Settings.PanelViewMgr.lightPanel = holder.AddComponent<LightPanelMethods>().gameObject;
            }
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(SpacecraftController).GetMethod(method, flags).Invoke(target, null);
            StringAssert.Contains(kind, Settings.ConsoleMsgText);
            Assert.AreEqual(0, target.GetComponentsInChildren<CSSHUDMethods>(true).Length);
            Assert.AreEqual(0, target.GetComponentsInChildren<ReactionWheelHUDMethods>(true).Length);
            Assert.AreEqual(0, target.GetComponentsInChildren<ThrusterHUDMethods>(true).Length);
            Assert.AreEqual(0, target.GetComponentsInChildren<TransceiverHUDMethods>(true).Length);
            Assert.AreEqual(0, target.GetComponentsInChildren<LightHUDMethods>(true).Length);
        }
        finally
        {
            Settings.ConsoleMsgText = previous;
            Settings.PanelViewMgr = previousPanel;
        }
    }

    private EllipsoidHUDMethods CreateGridTestHud(int grid)
    {
        MessageList.CurrentMessage.Spacecraft[0].Ellipsoids.Add(new VizMessage.Types.Ellipsoid
        {
            UseBodyFrame = 1, IsOn = 1, ShowGridLines = grid,
            SemiMajorAxes = { 1, 2, 3 }, Color = { 255, 0, 0 }
        });
        var hud = Object.Instantiate(Resources.Load<EllipsoidHUDMethods>(
            "Prefabs/SpacecraftHUD/EllipsoidHUD"), target.transform);
        hud.InitializeEllipsoid(0, target.gameObject, 0, grid);
        hud.SendMessage("Update");
        return hud;
    }

    private static void CheckEllipsoidSurfaces(EllipsoidHUDMethods hud, bool grid, Color tint)
    {
        var expected = Resources.Load<Material>("Materials/Spacecraft_HUD/" +
            (grid ? "EllipsoidMatWithGrid" : "EllipsoidMat"));
        var properties = new MaterialPropertyBlock();
        foreach (var face in new[] { hud.myEllipsoid, hud.myEllipsoidInner })
        {
            var surface = face.GetComponent<Renderer>();
            Assert.AreSame(expected.GetTexture("_BumpMap"), surface.sharedMaterial.GetTexture("_BumpMap"),
                face.name);
            surface.GetPropertyBlock(properties);
            Assert.AreEqual(tint, properties.isEmpty ? surface.sharedMaterial.color : properties.GetColor("_Color"),
                face.name);
        }
    }

    [TestCase(-1, 1)]
    [TestCase(1, -1)]
    [TestCase(1, 0)]
    public void EllipsoidGridFollowsFramesAndRewind(int initial, int updated)
    {
        var hud = CreateGridTestHud(initial);
        var original = hud.myEllipsoid.GetComponent<Renderer>().sharedMaterial;
        var next = MessageList.CurrentMessage.Clone();
        var shape = next.Spacecraft[0].Ellipsoids[0];
        shape.ShowGridLines = updated;
        shape.Color.Clear();
        shape.Color.Add(new[] { 0, 255, 0, 51 });
        MessageList.AddLiveMessage(next);
        foreach (int frame in new[] { 1, 0, 1, 0 })
        {
            MessageList.CurrentIndex = frame;
            hud.SendMessage("Update");
            CheckEllipsoidSurfaces(hud, (frame == 0 ? initial : updated) == 1,
                frame == 0 ? new Color(1, 0, 0, 0.6f) : new Color(0, 1, 0, 0.2f));
            if (frame == 0) Assert.AreSame(original, hud.myEllipsoid.GetComponent<Renderer>().sharedMaterial);
        }
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void UnlitEllipsoidBlendsOnceAndShowsGridInDarkness(bool inside, bool orthographic)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("Ellipsoid rendering requires a graphics device.");

        var hud = CreateGridTestHud(0);
        var shape = MessageList.CurrentMessage.Spacecraft[0].Ellipsoids[0];
        shape.Unlit = true;
        shape.Color.Add(89); // 35% opacity
        hud.transform.SetParent(root.transform, false);
        hud.transform.localPosition = Vector3.zero;
        const int layer = 31;
        hud.myEllipsoid.layer = hud.myEllipsoidInner.layer = layer;
        var camera = new GameObject("Ellipsoid test").AddComponent<Camera>();
        const int size = 128; // [px]
        var previous = RenderTexture.active;
        var targetTexture = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32,
            RenderTextureReadWrite.Linear);
        var capture = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
        try
        {
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = 1 << layer;
            camera.transform.position = hud.transform.position + Vector3.back * (inside ? 0 : 5); // [m]
            camera.orthographic = orthographic;
            camera.orthographicSize = 2.5f; // [m]
            camera.nearClipPlane = .01f; // [m]
            camera.targetTexture = targetTexture;
            int PeakRed(int grid, int alpha)
            {
                shape.ShowGridLines = grid;
                shape.Color[3] = alpha;
                hud.SendMessage("Update");
                camera.Render();
                RenderTexture.active = targetTexture;
                capture.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                var pixels = capture.GetPixels32();
                // Check the whole central patch so a single bright pixel cannot mask missing fill.
                int minimum = 255, peak = 0;
                for (int y = size / 4; y < 3 * size / 4; ++y)
                    for (int x = size / 4; x < 3 * size / 4; ++x)
                    {
                        int red = pixels[y * size + x].r;
                        minimum = Mathf.Min(minimum, red);
                        peak = Mathf.Max(peak, red);
                    }
                Assert.That(minimum, Is.EqualTo(alpha).Within(2), "Unlit fill opacity");
                return peak;
            }

            Assert.That(PeakRed(0, 89), Is.EqualTo(89).Within(2));
            Assert.Greater(PeakRed(1, 89), 120);
            Assert.AreEqual(0, PeakRed(1, 0));
            Assert.That(PeakRed(0, 255), Is.EqualTo(255).Within(2));
        }
        finally
        {
            RenderTexture.active = previous;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(targetTexture);
            Object.DestroyImmediate(capture);
            Object.DestroyImmediate(camera.gameObject);
        }
    }

    [TestCase(0)]
    [TestCase(1)]
    public void EllipsoidLightingAndOpacityFollowFramesAndRewind(int grid)
    {
        var hud = CreateGridTestHud(grid);
        var outer = hud.myEllipsoid.GetComponent<Renderer>();
        var inner = hud.myEllipsoidInner.GetComponent<Renderer>();
        var lit = outer.sharedMaterial;
        var next = MessageList.CurrentMessage.Clone();
        var shape = next.Spacecraft[0].Ellipsoids[0];
        shape.Unlit = true;
        shape.Color.Clear();
        shape.Color.Add(new[] { 213, 0, 50, 89 });
        MessageList.AddLiveMessage(next);
        var block = new MaterialPropertyBlock();
        var unlit = Resources.Load<Material>("Materials/Spacecraft_HUD/EllipsoidMatUnlit");
        Assert.IsNotNull(unlit);
        Assert.AreEqual("Vizard/HUD/Unlit Ellipsoid", unlit.shader.name);
        Assert.AreEqual(1, unlit.passCount);
        foreach (int frame in new[] { 1, 0, 1, 0 })
        {
            MessageList.CurrentIndex = frame;
            hud.SendMessage("Update");
            Assert.AreEqual(frame == 0, inner.enabled);
            Assert.AreSame(frame == 1 ? unlit : lit, outer.sharedMaterial);
            outer.GetPropertyBlock(block);
            if (frame == 1)
            {
                Assert.AreEqual(grid, block.GetFloat("_ShowGrid"));
                Assert.AreEqual(new Color(213f / 255, 0, 50f / 255, 89f / 255), block.GetColor("_Color"));
            }
            else CheckEllipsoidSurfaces(hud, grid == 1, new Color(1, 0, 0, .6f));
        }
    }

    [Test]
    public void UnlitEllipsoidsShareOneMaterialWithIndependentGridAndTint()
    {
        var first = CreateGridTestHud(0);
        var shapes = MessageList.CurrentMessage.Spacecraft[0].Ellipsoids;
        shapes[0].Unlit = true;
        first.SendMessage("Update");
        var second = Object.Instantiate(Resources.Load<EllipsoidHUDMethods>(
            "Prefabs/SpacecraftHUD/EllipsoidHUD"), target.transform);
        shapes.Add(new VizMessage.Types.Ellipsoid
        {
            IsOn = 1, Unlit = true, ShowGridLines = 1, UseBodyFrame = 1,
            SemiMajorAxes = { 2, 3, 4 }, Position = { 5, 6, 7 }, Color = { 0, 255, 0, 0 }
        });
        second.InitializeEllipsoid(1, target.gameObject, 0, 1, true);
        Assert.IsFalse(second.myEllipsoidInner.GetComponent<Renderer>().enabled);
        second.SendMessage("Update");
        var a = first.myEllipsoid.GetComponent<Renderer>();
        var b = second.myEllipsoid.GetComponent<Renderer>();
        Assert.AreSame(a.sharedMaterial, b.sharedMaterial);
        Assert.AreEqual(new Vector3(6, 7, -5), b.transform.localPosition);
        Assert.AreEqual(new Vector3(6, 8, 4), b.transform.localScale);
        var block = new MaterialPropertyBlock();
        a.GetPropertyBlock(block);
        Assert.AreEqual(0, block.GetFloat("_ShowGrid"));
        Assert.AreEqual(new Color(1, 0, 0, .6f), block.GetColor("_Color"));
        b.GetPropertyBlock(block);
        Assert.AreEqual(1, block.GetFloat("_ShowGrid"));
        Assert.AreEqual(new Color(0, 1, 0, 0), block.GetColor("_Color"));
        second.ConfigureHUDForSpriteMode(true);
        second.SendMessage("Update");
        Assert.IsFalse(b.gameObject.activeSelf);
        shapes[1].ShowGridLines = 0;
        shapes[1].Color.Clear();
        second.ConfigureHUDForSpriteMode(false);
        second.SendMessage("Update");
        Assert.IsTrue(b.gameObject.activeSelf);
        b.GetPropertyBlock(block);
        Assert.AreEqual(0, block.GetFloat("_ShowGrid"));
        Assert.AreEqual(new Color(0, 1, 0, 0), block.GetColor("_Color"));
    }

    [Test]
    public void EllipsoidGridRefreshesAfterSpriteModeWithoutLosingTint()
    {
        var hud = CreateGridTestHud(0);
        hud.ConfigureHUDForSpriteMode(true);
        var shape = MessageList.CurrentMessage.Spacecraft[0].Ellipsoids[0];
        shape.ShowGridLines = 1;
        shape.Color.Clear();
        hud.SendMessage("Update");
        Assert.IsFalse(hud.myEllipsoid.activeSelf);
        hud.ConfigureHUDForSpriteMode(false);
        hud.SendMessage("Update");
        Assert.IsTrue(hud.myEllipsoid.activeSelf);
        CheckEllipsoidSurfaces(hud, true, new Color(1, 0, 0, 0.6f));
    }

    private void SetUpOverlayCanvas()
    {
        var canvas = new GameObject("Canvas", typeof(RectTransform));
        canvas.transform.SetParent(root.transform, false);
        Settings.GUICanvas = LabelMaker.allLabelsHolder = canvas;
        LabelMaker.labelHolders = new List<GameObject>();
    }

    [TestCase(150, 1f)]
    [TestCase(150, Scale)]
    [TestCase(-1, 1f)]
    [TestCase(-1, Scale)]
    public void StationTriggerFollowsMovingReceiver(int range, float scale)
    {
        WithStation((site, full) =>
        {
            Settings.ShowStationCommunicationLines = false;
            Bodies.SpacecraftLocalViewScale = scale; // [Unity units/m]
            target.gameObject.SetActive(true);
            target.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            target.transform.localScale = scale * Vector3.one;
            deputy.gameObject.SetActive(true);
            deputy.transform.localScale = scale * Vector3.one;
            var cone = full.invisibleCone.GetComponent<Collider>();
            var antenna = deputy.antennaCollider.transform;
            antenna.localPosition = Vector3.zero;
            var receiver = antenna.GetComponent<SphereCollider>();
            receiver.radius = 0.1f; // [m]
            receiver.enabled = cone.enabled = true;
            site.ProcessLocationMessage(new VizMessage.Types.Location { StationName = "Site", Range = range }, 1);
            foreach (int distance in new[] { 4, 100, 4 }) // [m]
            {
                var next = MessageList.CurrentMessage.Clone();
                next.CurrentTime.FrameNumber = MessageList.TimestepsTotal + 1;
                var craft = next.Spacecraft[1];
                craft.Position[0] = TargetX + 20 + distance; // [m]
                craft.Position[1] = craft.Position[2] = 0;
                MessageList.AddLiveMessage(next);
                MessageList.CurrentIndex = MessageList.TimestepsTotal - 1;
                deputy.transform.position = site.transform.position + site.transform.forward * (scale * distance);
                full.SendMessage("FixedUpdate");
                Physics.SyncTransforms();
                Assert.IsTrue(Physics.ComputePenetration(cone, cone.transform.position, cone.transform.rotation,
                    receiver, antenna.position, antenna.rotation, out _, out _), $"Receiver at {distance} m");
            }
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public void StationRangeUsesSceneScaleInsteadOfExaggeratedModelSize(bool local)
    {
        WithStation((site, full) =>
        {
            Settings.ShowStationCommunicationLines = false;
            Bodies.ViewIsLocal = local;
            Bodies.ViewIsSpacecraftLocal = false;
            Bodies.LocalPlanetViewScale = 100; // [m/Unity unit]
            Bodies.HelioCenteredViewScale = 1000; // [m/Unity unit]
            site.ProcessLocationMessage(new VizMessage.Types.Location { StationName = "Site", Range = 150 }, 1); // [m]
            foreach (float factor in new[] { 0.01f, 5f })
            {
                target.transform.localScale = Vector3.one * factor;
                full.SendMessage("FixedUpdate");
                float reach = full.invisibleCone.transform.lossyScale.z;
                Assert.AreEqual(150 / Bodies.GetCurrentScale(), reach, 1e-5); // [Unity units]
            }
        });
    }

    [Test]
    public void UnlimitedStationTriggerIncludesOtherStationAntennas()
    {
        WithStation((site, full) =>
        {
            Settings.ShowStationCommunicationLines = false;
            target.transform.localScale = Vector3.one;
            site.ProcessLocationMessage(new VizMessage.Types.Location { StationName = "Site", Range = -1 }, 1);
            var far = root.GetComponent<LocationManager>().AddLocation(new VizMessage.Types.Location
            {
                StationName = "Far", ParentBodyName = "chief", RGPP = { 520, 0, 0 }, // [m]
                GHatP = { -1, 0, 0 }
            }, 0, false);
            full.SendMessage("FixedUpdate");
            Assert.GreaterOrEqual(full.invisibleCone.transform.lossyScale.z,
                Vector3.Distance(site.transform.position, far.transform.position));
        });
    }

    [Test]
    public void StationTriggerReachesProjectedAntennaOffsetsBeyondTheWall()
    {
        WithStation((site, full) =>
        {
            Settings.ShowStationCommunicationLines = false;
            var eye = Cameras.MainCamera.transform.position;
            var axis = site.transform.forward;
            target.transform.position += eye + axis * ((Wall - 50) * Scale) - site.transform.position; // [Unity units]
            var receiver = deputy.antennaCollider.transform;
            deputy.transform.SetPositionAndRotation(eye + axis * Wall * Scale, Quaternion.identity);
            deputy.transform.localScale = Vector3.one;
            receiver.localPosition = axis * 500; // [Unity units] displayed antenna offset
            site.ProcessLocationMessage(new VizMessage.Types.Location { StationName = "Site", Range = 150 }, 1); // [m]
            full.SendMessage("FixedUpdate");
            Assert.GreaterOrEqual(full.invisibleCone.transform.lossyScale.z,
                Vector3.Distance(site.transform.position, receiver.position));
        });
    }

    [Test]
    public void UnlimitedStationsShareOneReceiverScanPerStep()
    {
        WithStation((site, full) =>
        {
            Settings.ShowStationCommunicationLines = false;
            site.ProcessLocationMessage(new VizMessage.Types.Location { StationName = "Site", Range = -1 }, 1);
            var other = root.GetComponent<LocationManager>().AddLocation(new VizMessage.Types.Location
            {
                StationName = "Other", ParentBodyName = "chief", RGPP = { 0, 50, 0 }, // [m]
                GHatP = { 0, 1, 0 }
            }, 0, true).GetComponentInChildren<FullLocationMethods>(true);
            void Tick()
            {
                full.SendMessage("FixedUpdate");
                other.SendMessage("FixedUpdate");
            }
            Tick();
            float separation = Vector3.Distance(site.transform.position, other.transform.position);
            Assert.GreaterOrEqual(full.invisibleCone.transform.lossyScale.z, separation);
            Assert.GreaterOrEqual(other.invisibleCone.transform.lossyScale.z, separation);
            MessageList.AddLiveMessage(MessageList.CurrentMessage.Clone());
            MessageList.CurrentIndex = 1;
            AssertProfilerSamples("Vizard.StationReceiverBounds", 1, Tick);
        });
    }

    [Test]
    public void StationTriggerKeepsWorldSizeAcrossPlanetProjection()
    {
        SetUpOverlayCanvas();
        var old = PersistentUserSettings.persistentSettingsFromLastSave;
        Settings.UseShellLighting = true;
        Settings.ShowStationCommunicationLines = false;
        PersistentUserSettings.persistentSettingsFromLastSave =
            new VizMessage.Types.VizSettingsPb { SpacecraftOrbitLineWidth = 1, LinesAndFramesLineWidth = 1 };
        try
        {
            planet.transform.localScale = Vector3.one * 30; // [Unity units] startup radius
            var station = new VizMessage.Types.Location { StationName = "Site", ParentBodyName = planet.name,
                                                          RGPP = { 6378000, 0, 0 }, GHatP = { 1, 0, 0 },
                                                          FieldOfView = 160 }; // [m], [deg]
            var obj = root.AddComponent<LocationManager>().AddLocation(station, 0, true);
            var full = obj.GetComponentInChildren<FullLocationMethods>(true);
            var tick = typeof(FullLocationMethods)
                           .GetMethod("FixedUpdate", System.Reflection.BindingFlags.Instance |
                                                         System.Reflection.BindingFlags.NonPublic);
            tick.Invoke(full, null);
            float width = full.invisibleCone.transform.lossyScale.x;
            Assert.Greater(width, 0);
            foreach (float radius in new[] { 63050f, 900f }) // [Unity units]
            {
                planet.SetScale(radius);
                tick.Invoke(full, null);
                Assert.AreEqual(width, full.invisibleCone.transform.lossyScale.x, width * 1e-5);
            }
        }
        finally
        {
            PersistentUserSettings.persistentSettingsFromLastSave = old;
        }
    }

    [TestCase(-1, false)]
    [TestCase(1, false)]
    [TestCase(2, false)]
    [TestCase(3, false)]
    [TestCase(4, false)]
    [TestCase(5, false)]
    [TestCase(1, true)]
    public void TrainerSharesOsculatingChiefIndependentlyOfActualTrajectory(int mode, bool followCamera)
    {
        var old = (DataManager.SocketIsReceiveOnly, DataManager.FirstMessageDisplayed,
            VizInputUtilities.ForceBroadcastSyncSettings, VizInputUtilities.eventDialogManager,
            VizInputUtilities.keyboardAccumulator);
        try
        {
            DataManager.FirstMessageDisplayed = false;
            VizInputUtilities.ForceBroadcastSyncSettings = true;
            Settings.TruePathLinesVisible = mode > 0;
            Settings.TruePathLineMode = mode > 0 ? mode : 2;
            Settings.RelativeBodyIndex = 0;
            Settings.UseSpacecraftParentBodyForRelativeTraj = false;
            Settings.FixedBodyIsSpacecraft = true;
            Settings.FixedBodyIndex = 0;
            if (mode == 4)
            {
                MessageList.FirstMessage.CelestialBodies.Add(new VizMessage.Types.CelestialBody { BodyName = "moon" });
                Bodies.IndexToBodyDictionary[0] = "earth";
                Bodies.IndexToBodyDictionary[1] = "moon";
                Settings.RotatingFrameBody1Index = 1;
                Settings.RotatingFrameBody2Index = 0;
            }
            Settings.SpacecraftRelativeOsculatingOrbits = Settings.OsculatingOrbitLinesVisible = true;
            Settings.SetChiefToCamTgt = followCamera;
            Settings.ChiefSpacecraftIndex = followCamera ? 0 : 1;
            var input = root.AddComponent<VizInputAccumulator>();
            input.eventDialogManager = root.AddComponent<EventDialogManager>();
            var packet = input.GetInputResponseMessage();
            var sync = VizInput.Parser.ParseFrom(Google.Protobuf.MessageExtensions.ToByteArray(packet)).BroadcastSyncSettings;

            // The viewer starts with a different chief and actual path selection.
            Settings.ChiefSpacecraftIndex = 0;
            Settings.SetChiefToCamTgt = !followCamera;
            Settings.SpacecraftRelativeOsculatingOrbits = false;
            Settings.TruePathLinesVisible = mode <= 0;
            Settings.TruePathLineMode = 1;
            Settings.RelativeBodyIndex = Settings.FixedBodyIndex = -1;
            Settings.RotatingFrameBody1Index = Settings.RotatingFrameBody2Index = -1;
            Cameras.CameraTargetIndex = 1;
            DataManager.SocketIsReceiveOnly = true;
            MessageList.LatestBroadcastSyncSettings = sync;
            root.AddComponent<BroadcastSyncSettingsManager>().SendMessage("FixedUpdate");

            Assert.IsTrue(Settings.SpacecraftRelativeOsculatingOrbits);
            Assert.AreEqual(1, Settings.ChiefSpacecraftIndex);
            Assert.AreEqual(followCamera, Settings.SetChiefToCamTgt);
            Assert.AreEqual(mode > 0, Settings.TruePathLinesVisible);
            if (mode > 0) Assert.AreEqual(mode, Settings.TruePathLineMode);
            if (mode == 3) Assert.AreEqual(0, Settings.RelativeBodyIndex);
            if (mode == 4) Assert.AreEqual((1, 0), (Settings.RotatingFrameBody1Index, Settings.RotatingFrameBody2Index));
            if (mode == 5) Assert.AreEqual((true, 0), (Settings.FixedBodyIsSpacecraft, Settings.FixedBodyIndex));
        }
        finally
        {
            (DataManager.SocketIsReceiveOnly, DataManager.FirstMessageDisplayed,
                VizInputUtilities.ForceBroadcastSyncSettings, VizInputUtilities.eventDialogManager,
                VizInputUtilities.keyboardAccumulator) = old;
        }
    }

    [TestCase(2, 0)]
    [TestCase(3, 1)]
    [TestCase(4, 99)]
    [TestCase(4, -2)]
    public void TrainerKeepsChiefForLegacyOrInvalidFixedFramePayload(int length, int index)
    {
        var old = (DataManager.SocketIsReceiveOnly, DataManager.FirstMessageDisplayed,
            VizInputUtilities.ForceBroadcastSyncSettings);
        try
        {
            DataManager.SocketIsReceiveOnly = VizInputUtilities.ForceBroadcastSyncSettings = true;
            DataManager.FirstMessageDisplayed = false;
            Settings.ChiefSpacecraftIndex = 1;
            Settings.SetChiefToCamTgt = false;
            var sync = new VizBroadcastSyncSettings { ForceTrainerSettings = true, TrueTrajectoryLinesOn = 5,
                OrbitLinesOn = 2, TruePathBodySetting = { 1, 0 } };
            if (length > 2) sync.TruePathBodySetting.Add(1);
            if (length == 4) sync.TruePathBodySetting.Add(index);
            MessageList.LatestBroadcastSyncSettings = sync;
            root.AddComponent<BroadcastSyncSettingsManager>().SendMessage("FixedUpdate");
            Assert.AreEqual(1, Settings.ChiefSpacecraftIndex);
            Assert.IsFalse(Settings.SetChiefToCamTgt);
            Assert.AreEqual(0, Settings.FixedBodyIndex);
            Assert.AreEqual(5, Settings.TruePathLineMode);
        }
        finally
        {
            (DataManager.SocketIsReceiveOnly, DataManager.FirstMessageDisplayed,
                VizInputUtilities.ForceBroadcastSyncSettings) = old;
        }
    }

    private QuadMapMethods CreateTestMap(bool hidden = false)
    {
        SetUpOverlayCanvas();
        var map = new VizMessage.Types.QuadMap { ID = 7, ParentBodyName = "deputy", IsHidden = hidden,
                                                 Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 }, // [m]
                                                 Color = { 255, 0, 0, 255 } };
        var draw = Object.Instantiate(Resources.Load<GameObject>("Prefabs/QuadMap"), root.transform)
                       .GetComponent<QuadMapMethods>();
        Assert.IsTrue(draw.InitializeQuadMap(map, 0));
        return draw;
    }

    [TestCase(true)]
    [TestCase(false)]
    public void InstrumentIgnoresSpriteSuppressionButHonorsMapVisibility(bool hidden)
    {
        var draw = CreateTestMap(hidden);
        deputy.spacecraftSprite.SetActive(true);
        draw.SendMessage("ConfigureHUDForSpriteMode", true);
        Assert.IsFalse(draw.meshObject.activeSelf);
        var camera = new GameObject("Sensor").AddComponent<Camera>();
        camera.transform.SetParent(target.transform, false);
        var projection = new InstrumentSceneProjection();
        try
        {
            projection.Apply(camera.transform, false);
            Assert.AreEqual(!hidden, draw.meshObject.activeSelf);
        }
        finally
        {
            projection.RestoreDisplay();
        }
        Assert.IsFalse(draw.meshObject.activeSelf);
    }

    [TestCase("moved")]
    [TestCase("parent")]
    [TestCase("control")]
    public void StationRangeFollowsUpdatedParentAndOffset(string kind)
    {
        SetUpOverlayCanvas();
        var old = PersistentUserSettings.persistentSettingsFromLastSave;
        Settings.UseShellLighting = true;
        PersistentUserSettings.persistentSettingsFromLastSave =
            new VizMessage.Types.VizSettingsPb { SpacecraftOrbitLineWidth = 1, LinesAndFramesLineWidth = 1 };
        try
        {
            var station =
                new VizMessage.Types.Location { StationName = "A", ParentBodyName = "chief", RGPP = { 1, 2, 3 },
                                                GHatP = { 1, 0, 0 }, FieldOfView = 40 };
            var manager = root.AddComponent<LocationManager>();
            var obj = manager.AddLocation(station, 0, true);
            var marker = obj.GetComponent<DrawLocationMarker>();
            var full = obj.GetComponentInChildren<FullLocationMethods>(true);
            if (kind == "moved") station.RGPP[1] = 102;
            if (kind == "parent") station.ParentBodyName = "deputy";
            marker.ProcessLocationMessage(station, 1);
            var expected = OrbitVectorMath.CalculateStationOffsetJ2000_UnityCS(
                kind == "parent" ? 1 : 0, true, new[] { station.RGPP[0], station.RGPP[1], station.RGPP[2] });
            var raw = full.GetRawAntennaPosition();
            Assert.Less(OrbitVectorMath.Magnitude(OrbitVectorMath.Subtract(expected, raw)), 0.001,
                        "Station error [m]");
        }
        finally
        {
            PersistentUserSettings.persistentSettingsFromLastSave = old;
        }
    }

    [Test]
    public void StationChecksEachTargetRangeAfterMoving()
    {
        SetUpOverlayCanvas();
        var old = PersistentUserSettings.persistentSettingsFromLastSave;
        Settings.UseShellLighting = true;
        PersistentUserSettings.persistentSettingsFromLastSave =
            new VizMessage.Types.VizSettingsPb { SpacecraftOrbitLineWidth = 1, LinesAndFramesLineWidth = 1 };
        try
        {
            var manager = root.AddComponent<LocationManager>();
            GameObject Site(string name, double x, double y)
            {
                return manager.AddLocation(
                    new VizMessage.Types.Location {
                        StationName = name, ParentBodyName = "chief", RGPP = { x, y, 0 }, // [m]
                        GHatP = { 1, 0, 0 }, FieldOfView = 90, Range = 4                  // [deg], [m]
                    },
                    0, true);
            }
            var site = Site("Site", 20, 0);
            var far = Site("Far", 25, 0);
            var near = Site("Near", 20, 3);
            var full = site.GetComponentInChildren<FullLocationMethods>(true);
            // Isolate line of sight from the vehicle's own colliders.
            foreach (var c in root.GetComponentsInChildren<Collider>(true))
                c.enabled = false;
            foreach (var obj in new[] { far, near })
            {
                var hit = new GameObject("Antenna") { layer = 14 };
                hit.transform.SetParent(obj.transform, false);
                hit.AddComponent<SphereCollider>().radius = 0.1f; // [Unity units]
                full.AntennaEnteredStationRange(obj);
            }
            Physics.SyncTransforms();
            full.SendMessage("DrawLinesToAntennaInRange");
            CollectionAssert.AreEqual(new[] { near.transform.position }, full.antennasInRangeCoords);
            site.GetComponent<DrawLocationMarker>().ProcessLocationMessage(
                new VizMessage.Types.Location { StationName = "Site", RGPP = { 23, 0, 0 }, Range = 4 }, 1); // [m]
            Physics.SyncTransforms();
            full.SendMessage("DrawLinesToAntennaInRange");
            CollectionAssert.AreEqual(new[] { far.transform.position }, full.antennasInRangeCoords);
        }
        finally
        {
            PersistentUserSettings.persistentSettingsFromLastSave = old;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FixedFrameSelectionUsesTelemetryIndex(bool interleaved)
    {
        var all = Craft.SpacecraftList;
        var parents = Craft.ParentSpacecraftList;
        parents.Add(target.gameObject);
        parents.Add(deputy.gameObject);
        if (interleaved)
        {
            all[1] = panel.gameObject;
            all[2] = deputy.gameObject;
            var fleet = MessageList.CurrentMessage.Spacecraft;
            var oldDeputy = fleet[1];
            fleet[1] = fleet[2];
            fleet[1].ParentSpacecraftName = target.name;
            fleet[2] = oldDeputy;
            panel.spacecraftIndex = 1;
            deputy.spacecraftIndex = 2;
        }
        Craft.ParentAndEffectorDictionary[target.name] = new List<int> { panel.spacecraftIndex };
        var selectorObject = new GameObject("Frame");
        selectorObject.SetActive(false);
        selectorObject.transform.SetParent(root.transform);
        var selector = selectorObject.AddComponent<ChangeBodyForTruePathFrameMethods>();
        selector.bodyDropdown = new GameObject("List", typeof(RectTransform)).AddComponent<TMPro.TMP_Dropdown>();
        selector.bodyDropdown.transform.SetParent(selectorObject.transform);
        selector.frameToggle =
            new GameObject("Toggle", typeof(RectTransform)).AddComponent<UnityEngine.UI.Toggle>();
        selector.frameToggle.transform.SetParent(selectorObject.transform);
        selector.isFixedFrameCaller = true;
        selectorObject.SetActive(true);
        Assert.AreEqual(deputy.name, selector.bodyDropdown.options[2].text);
        selector.SendMessage("ChangeSelectedBody", 2);
        Assert.IsTrue(Settings.FixedBodyIsSpacecraft);
        Assert.AreEqual(deputy.name, all[Settings.FixedBodyIndex].name);
        selector.SendMessage("ChangeDropdownChoice");
        Assert.AreEqual(2, selector.bodyDropdown.value);
    }

    [TestCase(1L)]
    [TestCase(1000000L)]
    public void BufferedSeekRestoresRunStationMode(long buffer)
    {
        SetUpOverlayCanvas();
        string path = System.IO.Path.GetTempFileName();
        var old = PersistentUserSettings.persistentSettingsFromLastSave;
        Settings.UseShellLighting = true;
        PersistentUserSettings.persistentSettingsFromLastSave =
            new VizMessage.Types.VizSettingsPb { SpacecraftOrbitLineWidth = 1, LinesAndFramesLineWidth = 1 };
        try
        {
            var frame = MessageList.CurrentMessage.Clone();
            DataManager.IsLiveSim = false;
            using (var output = System.IO.File.Create(path))
            {
                for (int i = 0; i < 70; i++)
                {
                    frame.CurrentTime.FrameNumber = i < 5 ? i + 1 : i - 4;
                    frame.Settings =
                        i == 0 || i == 5
                            ? new VizMessage.Types.VizSettingsPb { UseSimpleLocationMarkers = i == 0 ? 1 : -1 }
                            : null;
                    frame.Locations.Clear();
                    if (i == 5)
                        frame.Locations.Add(new VizMessage.Types.Location { StationName = "Site",
                                                                            ParentBodyName = "chief",
                                                                            RGPP = { 1, 2, 3 }, GHatP = { 1, 0, 0 },
                                                                            FieldOfView = 50 });
                    Google.Protobuf.MessageExtensions.WriteDelimitedTo(frame, output);
                }
            }
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path, buffer));
            var manager = root.AddComponent<LocationManager>();
            manager.ApplyThroughCurrentFrame();
            MessageList.SetNextIndex(37, true);
            MessageList.SetNextIndex(37, true);
            Assert.AreEqual(5, MessageList.RunStartAt(37));
            manager.ApplyThroughCurrentFrame();
            Assert.IsTrue(Bodies.LocationsDictionary["Site"].isFullLocation,
                          "Run two explicitly requests full stations.");
        }
        finally
        {
            PersistentUserSettings.persistentSettingsFromLastSave = old;
            System.IO.File.Delete(path);
        }
    }

    private static System.Collections.IDictionary MapHistory(QuadMapMethods map)
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        return (System.Collections.IDictionary)typeof(QuadMapMethods).GetField("myMessages", flags).GetValue(map);
    }

    [Test]
    public void MapHistorySkipsRepeatedLabelCommands()
    {
        var map = CreateTestMap();
        var definition = new VizMessage.Types.QuadMap { ID = 7, Label = "Grid" };
        double[] square = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 }; // [m]
        for (int i = 0; i < 256; ++i) definition.Vertices.Add(square);
        map.UpdateQuadMapSettings(definition, 1);
        for (int i = 2; i <= 1001; ++i)
            map.UpdateQuadMapSettings(new VizMessage.Types.QuadMap { ID = 7, Label = "Grid" }, i);
        Assert.AreEqual(2, MapHistory(map).Count, "Only the initial map and its one replacement should remain.");
        var repeat = new VizMessage.Types.QuadMap { ID = 7, Label = "Grid" };
        AllocationAssert.NoManagedAllocations(() => map.UpdateQuadMapSettings(repeat, 1002));
    }

    [Test]
    public void MapHistorySeeksAcrossCompressedVisibilityUpdates()
    {
        var map = CreateTestMap();
        map.UpdateQuadMapSettings(new VizMessage.Types.QuadMap { ID = 7, IsHidden = true }, 2);
        map.UpdateQuadMapSettings(new VizMessage.Types.QuadMap { ID = 7, IsHidden = true }, 3);
        map.UpdateQuadMapSettings(new VizMessage.Types.QuadMap { ID = 7 }, 4);
        map.RemapAfterCompression(new[] { 0, 1, 1, 2, 3, 4 });
        foreach (int frame in new[] { 2, 0, 3, 1 })
        {
            MessageList.CurrentIndex = frame;
            map.SendMessage("FixedUpdate");
            Assert.AreEqual(frame == 0 || frame == 3, map.meshObject.activeSelf);
        }
    }

    [TestCase("missing")]
    [TestCase("Deputy")]
    public void UnknownQuadParentLeavesDisplayAndHistoryIntact(string parent)
    {
        var map = CreateTestMap();
        var mesh = map.meshObject.GetComponent<MeshFilter>().sharedMesh;
        var original = mesh.vertices;
        map.UpdateQuadMapSettings(new VizMessage.Types.QuadMap
        {
            ID = 7, ParentBodyName = parent, Label = "Rejected", IsHidden = true,
            Color = { 0, 255, 0 }, Vertices = { 0, 0, 0, 12, 0, 0, 12, 12, 0, 0, 12, 0 } // [m]
        }, 1);
        CollectionAssert.AreEqual(original, mesh.vertices);
        Assert.IsTrue(map.meshObject.activeSelf);
        Assert.AreSame(deputy.transform, map.transform.parent);
        Assert.AreEqual(1, MapHistory(map).Count);

        map.UpdateQuadMapSettings(new VizMessage.Types.QuadMap { ID = 7, Label = "Valid" }, 2);
        CollectionAssert.AreEqual(original, mesh.vertices);
        Assert.AreSame(deputy.transform, map.transform.parent);
        map.UpdateQuadMapSettings(new VizMessage.Types.QuadMap { ID = 7, ParentBodyName = "chief" }, 3);
        Assert.AreSame(target.transform, map.transform.parent);
        map.SendMessage("FixedUpdate"); // Playback is still at frame zero.
        Assert.AreSame(deputy.transform, map.transform.parent);
    }

    private static VizMessage.Types.QuadMap QuadStrip(int count)
    {
        var map = new VizMessage.Types.QuadMap { ID = 7, ParentBodyName = "deputy", Color = { 255, 0, 0 } };
        for (int i = 0; i < count; i++)
            map.Vertices.Add(new double[] { i, 0, 0, i + 1, 0, 0, i + 1, 1, 0, i, 1, 0 }); // [m]
        return map;
    }

    private static void CheckQuadStrip(Mesh mesh, int count)
    {
        Assert.AreEqual(4 * count, mesh.vertexCount);
        var indices = mesh.triangles;
        Assert.AreEqual(12 * count, indices.Length);
        int last = 4 * (count - 1);
        var front = new int[6];
        var back = new int[6];
        System.Array.Copy(indices, 6 * (count - 1), front, 0, 6);
        System.Array.Copy(indices, indices.Length - 6, back, 0, 6);
        CollectionAssert.AreEqual(new[] { last, last + 2, last + 1, last, last + 3, last + 2 }, front);
        CollectionAssert.AreEqual(new[] { last, last + 1, last + 2, last + 2, last + 3, last }, back);
        Assert.AreEqual(count < 16384 ? UnityEngine.Rendering.IndexFormat.UInt16 :
            UnityEngine.Rendering.IndexFormat.UInt32, mesh.indexFormat);
    }

    [TestCase(16383)]
    [TestCase(16384)]
    [TestCase(16385)]
    public void QuadMapAddressesBothFacesAtIndexBoundary(int count)
    {
        SetUpOverlayCanvas();
        var map = Object.Instantiate(Resources.Load<GameObject>("Prefabs/QuadMap"), root.transform)
            .GetComponent<QuadMapMethods>();
        Assert.IsTrue(map.InitializeQuadMap(QuadStrip(count), 0));
        CheckQuadStrip(map.mf.sharedMesh, count);
    }

    [Test]
    public void QuadMapReusesMeshAcrossIndexFormatChangesAndRewind()
    {
        var map = CreateTestMap();
        var mesh = map.mf.sharedMesh;
        map.UpdateQuadMapSettings(QuadStrip(16385), 1);
        CheckQuadStrip(mesh, 16385);
        map.UpdateQuadMapSettings(QuadStrip(2), 2);
        CheckQuadStrip(mesh, 2);
        MessageList.AddLiveMessage(MessageList.CurrentMessage.Clone());
        MessageList.CurrentIndex = 1;
        map.SendMessage("FixedUpdate");
        Assert.AreSame(mesh, map.mf.sharedMesh);
        CheckQuadStrip(mesh, 16385);
        MessageList.CurrentIndex = 0;
        map.SendMessage("FixedUpdate");
        CheckQuadStrip(mesh, 1);
    }

    [Test]
    public void MapHistorySharesGeometryAcrossMetadataChanges()
    {
        var map = CreateTestMap();
        map.UpdateQuadMapSettings(new VizMessage.Types.QuadMap { ID = 7, Label = "North" }, 1);
        map.UpdateQuadMapSettings(new VizMessage.Types.QuadMap { ID = 7, Color = { 0, 255, 0 } }, 2);
        map.UpdateQuadMapSettings(new VizMessage.Types.QuadMap { ID = 7, IsHidden = true }, 3);
        var history = MapHistory(map);
        Assert.AreEqual(4, history.Count);
        object Vertices(int index) => history[index].GetType().GetProperty("Vertices").GetValue(history[index]);
        for (int i = 1; i <= 3; ++i) Assert.AreSame(Vertices(0), Vertices(i));
    }

    [TestCase("rewind")]
    [TestCase("hidden")]
    [TestCase("direct")]
    public void SparseMapCommandsPreserveEffectiveColor(string how)
    {
        var draw = CreateTestMap();
        var material = draw.meshObject.GetComponent<MeshRenderer>().sharedMaterial;
        void Append(VizMessage.Types.QuadMap cmd, int index)
        {
            var frame = MessageList.FirstMessage.Clone();
            frame.CurrentTime.FrameNumber = index + 1;
            frame.QuadMaps.Add(cmd);
            MessageList.AddLiveMessage(frame);
            MessageList.SetNextIndex(index);
            draw.UpdateQuadMapSettings(cmd, index);
        }
        Append(new VizMessage.Types.QuadMap { ID = 7, Label = "First" }, 1);
        Append(new VizMessage.Types.QuadMap { ID = 7, Color = { 0, 255, 0, 255 }, IsHidden = how == "hidden" }, 2);
        if (how == "rewind")
        {
            MessageList.SetNextIndex(1);
            draw.SendMessage("FixedUpdate");
            Assert.AreEqual(Color.red, material.color);
        }
        else
        {
            Append(new VizMessage.Types.QuadMap { ID = 7, Label = "Next" }, 3);
            Assert.IsTrue(draw.meshObject.activeSelf);
            Assert.AreEqual(Color.green, material.color);
        }
    }

    [Test]
    public void HiddenMapGeometryAndParentSurviveShowAndRewind()
    {
        var map = CreateTestMap();
        var original = map.mf.sharedMesh.vertices;
        map.UpdateQuadMapSettings(
            new VizMessage.Types.QuadMap {
                ID = 7, ParentBodyName = "chief", Label = "New", IsHidden = true,
                Vertices = { 0, 0, 0, 2, 0, 0, 2, 2, 0, 0, 2, 0 } // [m]
            },
            1);
        Assert.IsFalse(map.meshObject.activeSelf);
        map.UpdateQuadMapSettings(new VizMessage.Types.QuadMap { ID = 7 }, 2);
        Assert.IsTrue(map.meshObject.activeSelf);
        Assert.AreEqual(target.transform, map.transform.parent);
        CollectionAssert.AreNotEqual(original, map.mf.sharedMesh.vertices);
        MessageList.SetNextIndex(0);
        map.SendMessage("FixedUpdate");
        Assert.AreEqual(deputy.transform, map.transform.parent);
        CollectionAssert.AreEqual(original, map.mf.sharedMesh.vertices);
    }

    [TestCase("label")]
    [TestCase("color")]
    [TestCase("explicit")]
    public void RewindRestoresInitialStationAppearance(string what)
    {
        SetUpOverlayCanvas();
        var manager = root.AddComponent<LocationManager>();
        var station = new VizMessage.Types.Location { StationName = "Site", ParentBodyName = "chief",
                                                      RGPP = { 1, 2, 3 }, GHatP = { 1, 0, 0 }, FieldOfView = 50 };
        if (what == "explicit")
        {
            station.Label = "Ground";
            station.Color.Add(new[] { 255, 255, 255, 255 });
        }
        var marker = manager.AddLocation(station, 0, false).GetComponent<DrawLocationMarker>();
        var color = marker.GetLocationColor();
        var original = marker.LabelText;
        var sample = MessageList.CurrentMessage.Clone();
        sample.CurrentTime.FrameNumber = 2;
        sample.Locations.Add(
            new VizMessage.Types.Location { StationName = "Site", Label = "Changed", Color = { 255, 0, 0, 255 } });
        MessageList.AddLiveMessage(sample);
        MessageList.SetNextIndex(1);
        marker.ProcessLocationMessage(sample.Locations[0], 1);
        Assert.AreEqual("Changed", marker.LabelText);
        MessageList.SetNextIndex(0);
        marker.SendMessage("FixedUpdate");
        if (what != "color") Assert.AreEqual(original, marker.LabelText);
        if (what != "label") Assert.AreEqual(color, marker.GetLocationColor());
    }

    [TestCase("map")]
    [TestCase("station")]
    public void HeadlessOverlaysKeepBoundedHistory(string type)
    {
        SetUpOverlayCanvas();
        var old = (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit);
        try
        {
            DataManager.InNoDisplayMode = true;
            DataManager.SaveMsgFileOnQuit = false;
            var first = MessageList.FirstMessage;
            first.Settings = new VizMessage.Types.VizSettingsPb { UseSimpleLocationMarkers = 1 };
            var map = new VizMessage.Types.QuadMap { ID = 1, ParentBodyName = "chief", Color = { 255, 0, 0, 255 },
                                                     Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 } };
            var station =
                new VizMessage.Types.Location { StationName = "A", ParentBodyName = "chief", RGPP = { 1, 2, 3 },
                                                GHatP = { 1, 0, 0 }, FieldOfView = 45 };
            var obj = Object.Instantiate(Resources.Load<GameObject>("Prefabs/QuadMap"), root.transform);
            var draw = obj.GetComponent<QuadMapMethods>();
            Assert.IsTrue(draw.InitializeQuadMap(map, 0));
            var marker = root.AddComponent<LocationManager>()
                             .AddLocation(station, 0, false)
                             .GetComponent<DrawLocationMarker>();
            for (int i = 1; i <= 250; i++)
            {
                var sample = first.Clone();
                sample.Settings = null;
                sample.CurrentTime.FrameNumber = i + 1;
                map.Vertices[0] = i * 0.001;
                station.RGPP[0] = i * 0.01;
                sample.QuadMaps.Add(map.Clone());
                sample.Locations.Add(station.Clone());
                MessageList.AddLiveMessage(sample);
                MessageList.SetNextIndex(i);
                draw.UpdateQuadMapSettings(sample.QuadMaps[0], i);
                marker.ProcessLocationMessage(sample.Locations[0], i);
            }
            Assert.AreEqual(20, MessageList.NumberOfMessagesInBuffer());
            object subject = type == "map" ? (object)draw : marker;
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var history = (System.Collections.IDictionary)subject.GetType()
                              .GetField(type == "map" ? "myMessages" : "myMsgs", flags)
                              .GetValue(subject);
            Assert.LessOrEqual(history.Count, 21, "Overlay snapshots retained in a 20-frame run.");
        }
        finally
        {
            (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit) = old;
        }
    }

    [Test]
    public void RemovingMapDetachesOwnedMeshAndMaterial()
    {
        var draw = CreateTestMap();
        var renderer = draw.meshObject.GetComponent<MeshRenderer>();
        var mesh = draw.mf.sharedMesh;
        var material = renderer.sharedMaterial;
        Assert.IsTrue(mesh && material);
        // Destroy is deferred until the end of the frame. Verify the owner
        // has released both assets synchronously before that point.
        draw.SendMessage("OnDestroy");
        Assert.IsNull(draw.mf.sharedMesh);
        Assert.AreNotSame(material, renderer.sharedMaterial);
    }

    [Test]
    public void RelayPulsesFollowTheSenderAndDisappearWithTheLink()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("Link rendering requires a graphics device.");

        var draw = new GameObject("Relay").AddComponent<DrawTargetLines>();
        draw.transform.SetParent(root.transform);
        var message = MessageList.CurrentMessage;
        var link = new VizMessage.Types.PointLine
        {
            FromBodyName = target.name, ToBodyName = deputy.name, LineColor = { 255, 255, 0, 255 }, ShowPulses = true
        };
        message.LiveSettings = new VizMessage.Types.LiveVizSettingsPb { TargetLines = { link } };
        MessageList.PlaybackPaused = true;
        target.transform.position = Vector3.left * .8f; // [Unity units]
        deputy.transform.position = Vector3.right * .8f; // [Unity units]
        var camera = Cameras.MainCamera;
        camera.transform.SetPositionAndRotation(Vector3.back * 5, Quaternion.identity); // [Unity units]
        camera.orthographic = true;
        camera.orthographicSize = 1; // [Unity units]
        camera.cullingMask = 0;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        const int size = 256; // [px]
        var previous = RenderTexture.active;
        var buffer = RenderTexture.GetTemporary(size, size, 24);
        var capture = new Texture2D(size, size, TextureFormat.RGB24, false);
        camera.targetTexture = buffer;
        try
        {
            float PulseCenter()
            {
                draw.SendMessage("Update");
                camera.Render();
                RenderTexture.active = buffer;
                capture.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                var pixels = capture.GetPixels32();
                int count = 0, sum = 0;
                for (int i = 0; i < pixels.Length; i++)
                {
                    // Ignore the horizontal line itself. Only the wavefronts extend above and below it.
                    if (Mathf.Abs(i / size - size / 2) < 3 || pixels[i].g < 100) continue;
                    count++;
                    sum += i % size;
                }
                return count > 0 ? (float)sum / count : -1;
            }

            float center = PulseCenter();
            Assert.That(center, Is.EqualTo(size / 2).Within(5));
            message.CurrentTime.SimTimeElapsed = 500_000_000; // [ns]
            Assert.Greater(PulseCenter(), center + 5);
            (link.FromBodyName, link.ToBodyName) = (link.ToBodyName, link.FromBodyName);
            Assert.That(PulseCenter(), Is.InRange(0f, center - 5));
            link.ShowPulses = false;
            Assert.AreEqual(-1, PulseCenter());
            var line = draw.GetComponentInChildren<LineRenderer>();
            Assert.IsTrue(line.enabled);
            message.LiveSettings = null;
            Assert.AreEqual(-1, PulseCenter());
            Assert.IsFalse(line.enabled);
        }
        finally
        {
            RenderTexture.active = previous;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(buffer);
            Object.DestroyImmediate(capture);
        }
    }

    private void WithStation(System.Action<DrawLocationMarker, FullLocationMethods> check, double fieldOfView = 90)
    {
        SetUpOverlayCanvas();
        var old = PersistentUserSettings.persistentSettingsFromLastSave;
        Settings.UseShellLighting = true;
        PersistentUserSettings.persistentSettingsFromLastSave =
            new VizMessage.Types.VizSettingsPb { SpacecraftOrbitLineWidth = 1, LinesAndFramesLineWidth = 1 };
        try
        {
            var manager = root.AddComponent<LocationManager>();
            var site = manager.AddLocation(new VizMessage.Types.Location
            {
                StationName = "Site", ParentBodyName = "chief", RGPP = { 20, 0, 0 }, // [m]
                GHatP = { 1, 0, 0 }, FieldOfView = fieldOfView, Range = 4 // [deg], [m]
            }, 0, true);
            foreach (var collider in root.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            check(site.GetComponent<DrawLocationMarker>(), site.GetComponentInChildren<FullLocationMethods>(true));
        }
        finally
        {
            PersistentUserSettings.persistentSettingsFromLastSave = old;
        }
    }

    private LineRenderer ConnectStation(DrawLocationMarker site, FullLocationMethods full)
    {
        var craft = MessageList.CurrentMessage.Spacecraft[1];
        craft.Position[0] = TargetX + 22; // [m] Two meters from the station.
        craft.Position[1] = craft.Position[2] = 0;
        deputy.gameObject.SetActive(true);
        deputy.transform.position = site.transform.position + Vector3.back * 2; // [m]
        deputy.transform.rotation = Quaternion.identity;
        deputy.transform.localScale = Vector3.one;
        var receiver = deputy.antennaCollider;
        receiver.transform.localPosition = Vector3.zero;
        var collider = receiver.GetComponent<SphereCollider>();
        collider.enabled = true;
        collider.radius = 0.1f; // [m]
        full.AntennaEnteredStationRange(deputy.gameObject);
        Physics.SyncTransforms();
        full.UpdateLineRendererSettings(true);
        Settings.ShowStationCommunicationLines = true;
        site.SetColor(Color.red);
        full.SendMessage("FixedUpdate");
        Assert.AreEqual(1, full.antennasInRangeCoords.Count);
        var line = full.GetComponentInChildren<LineRenderer>(true);
        Assert.IsTrue(line.enabled);
        CheckLinkColor(line, Color.red);
        return line;
    }

    private static void CheckLinkColor(LineRenderer line, Color expected)
    {
        // LineRenderer stores its gradient as 8-bit channels, including on rewind.
        Assert.AreEqual((Color32)expected, (Color32)line.startColor);
        Assert.AreEqual((Color32)expected, (Color32)line.endColor);
        Assert.AreEqual(expected, line.sharedMaterial.color);
    }

    [TestCase("toggle")]
    [TestCase("station")]
    public void StationLinkHidesAndReusesTheRenderer(string action)
    {
        WithStation((site, full) =>
        {
            var line = ConnectStation(site, full);
            if (action == "toggle")
            {
                Settings.ShowStationCommunicationLines = false;
                full.SendMessage("FixedUpdate");
            }
            else
            {
                full.gameObject.SetActive(false);
            }
            Assert.IsFalse(line.enabled);
            Assert.IsEmpty(full.antennasInRangeCoords);

            Settings.ShowStationCommunicationLines = true;
            full.gameObject.SetActive(true);
            full.SendMessage("FixedUpdate");
            Assert.IsTrue(line.enabled);
            Assert.AreEqual(1, full.GetComponentsInChildren<LineRenderer>(true).Length);
            Assert.AreEqual(deputy.antennaCollider.transform.position, line.GetPosition(1));
        });
    }

    [TestCase(-1, 1, false)]
    [TestCase(0, 0, true)]
    [TestCase(1, 0, true)]
    [TestCase(2, 0, false)]
    [TestCase(2, 1, true)]
    [TestCase(2, 2, true)]
    [TestCase(2, 3, true)]
    [TestCase(2, 15, false)]
    [TestCase(8, 1, false)]
    public void StationLinesRespectVehicleModeAndActivity(int mode, int state, bool visible)
    {
        WithStation((site, full) =>
        {
            var line = ConnectStation(site, full);
            var vehicle = MessageList.CurrentMessage.Spacecraft[1];
            vehicle.ShowLocationCommLines = mode;
            var link = new VizMessage.Types.LocationLink { StationName = "Site", State = state };
            vehicle.LocationLinks.Add(link);
            Assert.AreEqual(visible, full.TryLinkStyle(deputy, out _, out int pulses));
            Assert.Zero(pulses);
            link.ShowPulses = true;
            Assert.AreEqual(visible, full.TryLinkStyle(deputy, out _, out pulses));
            Assert.AreEqual(visible ? state : 0, pulses);
            full.SendMessage("FixedUpdate");
            Assert.AreEqual(visible, line.enabled);
            if (!visible) return;
            Color expected = state == 1 ? Color.green : state == 2 ? Color.cyan : state == 3 ? Color.yellow :
                mode == 1 ? new Color(.45f, 0, 0) : Color.red;
            Assert.Less(Vector4.Distance(expected, line.startColor), .005f);
            if (mode == 0) return;
            var block = new MaterialPropertyBlock();
            line.GetPropertyBlock(block);
            Assert.Less(Vector4.Distance(expected, block.GetColor("_Color")), .005f);
        });
    }

    [Test]
    public void StationActivityDoesNotBypassRangeOrRequireLineRenderers()
    {
        WithStation((site, full) =>
        {
            var line = ConnectStation(site, full);
            var craft = MessageList.CurrentMessage.Spacecraft[1];
            craft.ShowLocationCommLines = 2;
            craft.LocationLinks.Add(new VizMessage.Types.LocationLink { StationName = "Site", State = 1 });
            full.UpdateLineRendererSettings(false);
            full.SendMessage("FixedUpdate");
            Assert.IsFalse(line.enabled);
            Assert.AreEqual(1, full.antennasInRangeCoords.Count);
            craft.Position[0] = TargetX + 25; // [m] Five meters from a station with a four-meter range.
            full.SendMessage("FixedUpdate");
            Assert.IsEmpty(full.antennasInRangeCoords);
            craft.Position[0] = TargetX + 22; // [m]
            full.UpdateLineRendererSettings(true);
            full.SendMessage("FixedUpdate");
            Assert.AreEqual(Color.green, line.startColor);
            Assert.IsTrue(line.enabled);
        });
    }

    [Test]
    public void GlobalStationOptOutWithoutOverridesCanStillBeEnabledFromThePanel()
    {
        WithStation((site, full) =>
        {
            var line = ConnectStation(site, full);
            MessageList.FirstMessage.Settings = new VizMessage.Types.VizSettingsPb { ShowLocationCommLines = -1 };
            root.GetComponent<LocationManager>().SendMessage("Start");
            full.SendMessage("FixedUpdate");
            Assert.IsFalse(line.enabled);
            Settings.ShowStationCommunicationLines = true;
            full.SendMessage("FixedUpdate");
            Assert.IsTrue(line.enabled);
            CheckLinkColor(line, Color.red);
        });
    }

    [Test]
    public void ActiveLinksRespectOverlappingStationsAndReplayWithoutStaleColors()
    {
        WithStation((site, full) =>
        {
            var line = ConnectStation(site, full);
            var definition = site.GetCurrentLocationSettings().Clone();
            definition.StationName = "Other";
            var other = root.GetComponent<LocationManager>().AddLocation(definition, 0, true);
            foreach (var collider in other.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            var second = other.GetComponentInChildren<FullLocationMethods>(true);
            var otherLine = ConnectStation(other.GetComponent<DrawLocationMarker>(), second);
            var current = MessageList.CurrentMessage;
            current.Spacecraft[1].ShowLocationCommLines = 2;
            current.Spacecraft[1].LocationLinks.Add(new VizMessage.Types.LocationLink
            {
                StationName = "Site", State = 1,
                Color = Google.Protobuf.ByteString.CopyFrom(255, 0, 255, 255)
            });
            var next = current.Clone();
            next.Spacecraft[1].LocationLinks[0].StationName = "Other";
            MessageList.AddLiveMessage(next);
            foreach (int i in new[] { 0, 1, 0 })
            {
                MessageList.CurrentIndex = i;
                full.SendMessage("FixedUpdate");
                second.SendMessage("FixedUpdate");
                Assert.AreEqual(i == 0, line.enabled);
                Assert.AreEqual(i == 1, otherLine.enabled);
                Assert.AreEqual(Color.magenta, (i == 0 ? line : otherLine).startColor);
            }
            var craft = MessageList.CurrentMessage.Spacecraft[1];
            craft.ShowLocationCommLines = 0;
            craft.LocationLinks.Clear();
            full.SendMessage("FixedUpdate");
            CheckLinkColor(line, Color.red);
            Assert.IsFalse(line.HasPropertyBlock());
        });
    }

    [Test]
    public void OpenStationPanelReflectsScriptedOptInWithoutSendingUserInput()
    {
        var panelObject = new GameObject("Locations");
        panelObject.transform.SetParent(root.transform);
        panelObject.SetActive(false);
        var menu = panelObject.AddComponent<LocationInventoryPanelMethods>();
        var toggle = new GameObject("Lines", typeof(RectTransform)).AddComponent<UnityEngine.UI.Toggle>();
        toggle.transform.SetParent(panelObject.transform);
        menu.showLocationLinesToggle = toggle;
        var update = (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), menu, "Update");
        int notifications = 0;
        toggle.onValueChanged.AddListener(_ => notifications++);
        foreach (bool visible in new[] { false, true })
        {
            Settings.ShowStationCommunicationLines = visible;
            update();
            Assert.AreEqual(visible, toggle.isOn);
        }
        Assert.AreEqual(0, notifications);
    }

    [TestCase(1)]
    [TestCase(2)]
    public void StationOptInCanBeginAfterTheFirstFrame(int mode)
    {
        WithStation((site, full) =>
        {
            var line = ConnectStation(site, full);
            var manager = root.GetComponent<LocationManager>();
            MessageList.FirstMessage.Settings = new VizMessage.Types.VizSettingsPb { ShowLocationCommLines = -1 };
            manager.SendMessage("Start");
            manager.ApplyThroughCurrentFrame();
            full.SendMessage("FixedUpdate");
            Assert.IsFalse(line.enabled);

            var next = MessageList.CurrentMessage.Clone();
            next.CurrentTime.FrameNumber = 2;
            next.Spacecraft[1].ShowLocationCommLines = mode;
            next.Spacecraft[1].LocationLinks.Add(new VizMessage.Types.LocationLink { StationName = "Site", State = 2 });
            MessageList.AddLiveMessage(next);
            foreach (int index in new[] { 1, 0, 1 })
            {
                MessageList.CurrentIndex = index;
                manager.ApplyThroughCurrentFrame();
                full.SendMessage("FixedUpdate");
                Assert.AreEqual(index == 1, line.enabled);
                if (line.enabled) Assert.AreEqual(Color.cyan, line.startColor);
            }

            // Seeking forward again must not override an explicit GUI opt-out.
            Settings.ShowStationCommunicationLines = false;
            foreach (int index in new[] { 0, 1 })
            {
                MessageList.CurrentIndex = index;
                manager.ApplyThroughCurrentFrame();
                full.SendMessage("FixedUpdate");
                Assert.IsFalse(line.enabled);
            }
        });
    }

    [Test]
    public void StationMasterToggleRestoresOnlyOptedInVehicles()
    {
        WithStation((site, full) =>
        {
            var line = ConnectStation(site, full);
            var setup = MessageList.FirstMessage;
            setup.Settings = new VizMessage.Types.VizSettingsPb { ShowLocationCommLines = -1 };
            setup.Spacecraft[1].ShowLocationCommLines = 1;
            MessageList.CurrentMessage.Spacecraft[1].ShowLocationCommLines = 1;
            root.GetComponent<LocationManager>().SendMessage("Start");
            Assert.IsTrue(Settings.ShowStationCommunicationLines);
            foreach (bool enabled in new[] { true, false, true })
            {
                Settings.ShowStationCommunicationLines = enabled;
                full.SendMessage("FixedUpdate");
                Assert.AreEqual(enabled, line.enabled);
            }
            MessageList.CurrentMessage.Spacecraft[1].ShowLocationCommLines = 0;
            full.SendMessage("FixedUpdate");
            Assert.IsFalse(line.enabled);
        });
    }

    [TestCase("connected")]
    [TestCase("disconnected")]
    [TestCase("alternate renderer")]
    public void StationLinkTracksColorWhilePooled(string state)
    {
        WithStation((site, full) =>
        {
            var line = ConnectStation(site, full);
            var material = line.sharedMaterial;
            if (state == "disconnected") full.AntennaExitedStationRange(deputy.gameObject);
            if (state == "alternate renderer") full.UpdateLineRendererSettings(false);
            full.SendMessage("FixedUpdate");
            Assert.AreEqual(state == "connected", line.enabled);

            site.SetColor(new Color(0, 1, 0, 0.25f));
            if (state == "disconnected") full.AntennaEnteredStationRange(deputy.gameObject);
            if (state == "alternate renderer") full.UpdateLineRendererSettings(true);
            full.SendMessage("FixedUpdate");
            Assert.IsTrue(line.enabled);
            CheckLinkColor(line, Color.green);
            Assert.AreSame(material, line.sharedMaterial);
        });
    }

    [Test]
    public void StationLinkColorsStayLocalWhenThePoolShrinks()
    {
        WithStation((site, full) =>
        {
            var first = ConnectStation(site, full);
            var definition = site.GetCurrentLocationSettings().Clone();
            definition.StationName = "Other";
            var other = root.GetComponent<LocationManager>().AddLocation(definition, 0, true);
            foreach (var collider in other.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            var otherLine = ConnectStation(other.GetComponent<DrawLocationMarker>(),
                other.GetComponentInChildren<FullLocationMethods>(true));

            // Add a second endpoint for one draw, then return to the one real receiver.
            full.antennasInRangeCoords.Add(full.transform.position + Vector3.right);
            full.SendMessage("UpdateLineRenderers");
            var pair = full.GetComponentsInChildren<LineRenderer>(true);
            Assert.AreEqual(2, pair.Length);
            Assert.IsTrue(pair[1].enabled);
            full.SendMessage("FixedUpdate");
            Assert.IsTrue(first.enabled);
            Assert.IsFalse(pair[1].enabled);
            site.SetColor(Color.green);
            CheckLinkColor(first, Color.green);
            CheckLinkColor(pair[1], Color.green);
            CheckLinkColor(otherLine, Color.red);
        });
    }

    [Test]
    public void StationLinkReplaysStationColorsAfterSeek()
    {
        WithStation((site, full) =>
        {
            var line = ConnectStation(site, full);
            MessageList.AddLiveMessage(MessageList.CurrentMessage.Clone());
            MessageList.CurrentIndex = 1;
            site.ProcessLocationMessage(new VizMessage.Types.Location
            {
                StationName = "Site", Color = { 0, 0, 255, 64 }
            }, 1);
            foreach (int index in new[] { 1, 0, 1 })
            {
                MessageList.CurrentIndex = index;
                site.SendMessage("FixedUpdate");
                full.SendMessage("FixedUpdate");
                Assert.IsTrue(line.enabled);
                var expected = site.GetLocationColor();
                expected.a = 1;
                if (index == 1) Assert.AreEqual(Color.blue, expected);
                else Assert.AreNotEqual(Color.blue, expected);
                CheckLinkColor(line, expected);
            }
        });
    }

    // The station, blocker and receiver sit at 0, 200 and 400 km above the
    // surface. The blocker is a 4 m cube. Moving it sideways 5 m clears the ray.
    private void ConfigureStationAlignment(DrawLocationMarker site, double lateral, int offset)
    {
        planet.planetRadius = 6600000; // [m]
        planet.gameObject.SetActive(true);
        planet.UpdateCelestialBody();
        panel.gameObject.SetActive(false);
        var state = MessageList.CurrentMessage.Spacecraft[1];
        state.Position[0] = TargetX - 200000; // [m]
        state.Position[1] = lateral; // [m]
        state.Position[2] = 0;
        state.Rotation[0] = state.Rotation[2] = 0;
        state.Rotation[1] = offset == 0 ? 0 : 1; // half-turn about Y
        if (!deputy.spacecraftModel.TryGetComponent<ModelBounds>(out var bounds))
            bounds = deputy.spacecraftModel.AddComponent<ModelBounds>();
        bounds.unitModelExtents = Vector3.one * 2; // [m]
        foreach (var craft in new[] { target, deputy })
        {
            craft.gameObject.SetActive(true);
            craft.UpdateSpacecraftPose();
            var antenna = craft.antennaCollider;
            antenna.transform.localPosition = craft == deputy ? Vector3.back * offset : Vector3.zero;
            var collider = antenna.GetComponent<SphereCollider>();
            collider.enabled = true;
            collider.radius = .25f; // [m]
        }
        site.ProcessLocationMessage(new VizMessage.Types.Location
        {
            StationName = "Site", ParentBodyName = planet.name, RGPP = { planet.planetRadius, 0, 0 }, // [m]
            GHatP = { 1, 0, 0 }, FieldOfView = 90, Range = offset == 0 ? 500000 : 199990 // [deg], [m]
        }, 1);
    }

    [TestCase(true, true, 0, 0)]
    [TestCase(true, false, 0, 0)]
    [TestCase(true, false, 5, 0)]
    [TestCase(true, true, 5, 0)]
    [TestCase(false, true, 0, 0)]
    [TestCase(false, false, 0, 0)]
    [TestCase(false, false, 5, 0)]
    [TestCase(false, true, 5, 0)]
    [TestCase(true, true, 0, 30)]
    [TestCase(false, false, 0, 30)]
    public void StationAccessIgnoresDisplayScaleAndSpriteColliders(bool planetView, bool sprites,
                                                                  double lateral, int offset)
    {
        WithStation((site, full) =>
        {
            Bodies.ViewIsLocal = planetView;
            Bodies.ViewIsSpacecraftLocal = false;
            Cameras.CameraTarget = planet.gameObject;
            Cameras.CameraTargetIsSpacecraftOrEffector = false;
            Settings.ShowSpritesForSpacecraft = sprites;
            Craft.DefaultLocalViewSpacecraftScale = 5;
            Craft.DefaultHelioViewSpacecraftScale = 20;
            ConfigureStationAlignment(site, lateral, offset);
            Assert.AreEqual(sprites, deputy.GetSpriteOnLastFrame());
            // The displayed trigger misses the nearer vehicle and reports the
            // farther one. Neither condition decides physical access.
            full.AntennaEnteredStationRange(target.gameObject);
            Physics.SyncTransforms();
            full.SendMessage("DrawLinesToAntennaInRange");
            var expected = new List<Vector3> { deputy.antennaCollider.transform.position };
            if (lateral != 0) expected.Add(target.antennaCollider.transform.position);
            CollectionAssert.AreEquivalent(expected, full.antennasInRangeCoords);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DenseStationLinksHandleBlockersInsideAndAcrossDirectionCells(bool boundary)
    {
        WithStation((site, full) =>
        {
            Bodies.ViewIsLocal = true;
            Bodies.ViewIsSpacecraftLocal = false;
            Cameras.CameraTarget = planet.gameObject;
            Cameras.CameraTargetIsSpacecraftOrEffector = false;
            ConfigureStationAlignment(site, 5, 0);
            var states = MessageList.CurrentMessage.Spacecraft;
            Vector3 AddReceiver(double height, double lateral)
            {
                var obj = new GameObject("Receiver");
                obj.transform.SetParent(root.transform);
                var craft = obj.AddComponent<SpacecraftController>();
                craft.spacecraftIndex = states.Count;
                craft.spacecraftModel = obj;
                obj.AddComponent<ModelBounds>().unitModelExtents = Vector3.one * 2; // [m]
                craft.antennaCollider = new GameObject("Antenna", typeof(SphereCollider));
                craft.antennaCollider.transform.SetParent(obj.transform, false);
                obj.transform.position = new Vector3((float)lateral, 0, (float)-height); // [display units]
                states.Add(new VizMessage.Types.Spacecraft
                {
                    Position = { TargetX - 400000 + height, lateral, 0 }, Rotation = { 0, 0, 0 } // [m], [-]
                });
                Craft.SpacecraftList.Add(obj);
                return obj.transform.position;
            }

            // Enough independent visible receivers to exercise the accelerated path.
            for (int i = 0; i < 40; ++i) AddReceiver(100000, -20000 - 500 * i); // [m]
            // For the boundary case, place the blocker just below the first
            // rounding boundary and the blocked ray just above it.
            double x = boundary ? 0.5 / 32 : 0.125; // direction cosine
            double y = 200000 * x / System.Math.Sqrt(1 - x * x); // [m]
            var near = AddReceiver(200000, y - 0.5); // [m]
            var blocked = AddReceiver(400000, 2 * y + 1); // [m]
            var clear = AddReceiver(400000, 2 * y + 10); // [m]

            full.SendMessage("DrawLinesToAntennaInRange");
            Assert.Contains(near, full.antennasInRangeCoords);
            Assert.IsFalse(full.antennasInRangeCoords.Contains(blocked));
            Assert.Contains(clear, full.antennasInRangeCoords);
            Assert.AreEqual(44, full.antennasInRangeCoords.Count);
        });
    }

    [TestCase(0, false, 0, TestName = "ProjectedStationFindsTheNearerVehicleOutsideTheDisplayedCone")]
    [TestCase(0, true, 0, TestName = "ProjectedStationRechecksAnIncorrectTriggerCandidate")]
    [TestCase(5, false, 0, TestName = "ProjectedStationSeesBothVehiclesWhenTheBlockerMovesClear")]
    [TestCase(0, false, 30, TestName = "ProjectedStationKeepsTheRotatedAntennaInRange")]
    public void ProjectedStationLinks(double lateral, bool nearInTrigger, int offset)
    {
        WithStation((site, full) =>
        {
            // Keep the real camera and projection code. At this range the display
            // places a 200 km receiver beyond the surface of the scaled planet.
            ConfigureStationAlignment(site, lateral, offset);
            Assert.Greater(deputy.transform.position.z, site.transform.position.z);
            Assert.Greater(site.transform.position.z, target.transform.position.z);
            full.AntennaEnteredStationRange(target.gameObject);
            if (nearInTrigger) full.AntennaEnteredStationRange(deputy.gameObject);
            Physics.SyncTransforms();
            full.SendMessage("DrawLinesToAntennaInRange");
            var expected = new List<Vector3> { deputy.antennaCollider.transform.position };
            if (lateral != 0) expected.Add(target.antennaCollider.transform.position);
            CollectionAssert.AreEquivalent(expected, full.antennasInRangeCoords);

            // An excluded spacecraft still blocks a more distant active link.
            MessageList.CurrentMessage.Spacecraft[0].ShowLocationCommLines = 2;
            MessageList.CurrentMessage.Spacecraft[0].LocationLinks.Add(
                new VizMessage.Types.LocationLink { StationName = "Site", State = 1 });
            var state = MessageList.CurrentMessage.Spacecraft[1];
            state.ShowLocationCommLines = -1;
            full.SendMessage("DrawLinesToAntennaInRange");
            Assert.AreEqual(lateral == 0 ? 0 : 1, full.antennasInRangeCoords.Count);
            state.ShowLocationCommLines = 2;
            state.LocationLinks.Add(new VizMessage.Types.LocationLink { StationName = "Site", State = 1 });
            full.SendMessage("DrawLinesToAntennaInRange");
            CollectionAssert.AreEquivalent(expected, full.antennasInRangeCoords);
        });
    }

    [TestCase(0, false, true)]
    [TestCase(100000, true, false)]
    public void ProjectedStationChecksThePhysicalConeFromANearbyVehicle(double lateral, bool triggerHit, bool inView)
    {
        WithStation((site, full) =>
        {
            panel.gameObject.SetActive(false);
            var state = MessageList.CurrentMessage.Spacecraft[1];
            state.Position[0] = TargetX + 200000; // [m]
            state.Position[1] = lateral; // [m]
            state.Position[2] = 0;
            target.UpdateSpacecraftPose();
            deputy.UpdateSpacecraftPose();
            deputy.antennaCollider.GetComponent<SphereCollider>().enabled = true;
            site.ProcessLocationMessage(new VizMessage.Types.Location
            {
                StationName = "Site", FieldOfView = 30, Range = 500000 // [deg], [m]
            }, 1);
            if (triggerHit) full.AntennaEnteredStationRange(deputy.gameObject);
            Physics.SyncTransforms();
            full.SendMessage("DrawLinesToAntennaInRange");
            Assert.AreEqual(inView ? 1 : 0, full.antennasInRangeCoords.Count);
            if (inView) Assert.AreEqual(deputy.antennaCollider.transform.position, full.antennasInRangeCoords[0]);
        });
    }

    [Test]
    public void ProjectedStationCannotSeeThroughItsPlanet()
    {
        WithStation((site, full) =>
        {
            deputy.gameObject.SetActive(false);
            panel.gameObject.SetActive(false);
            planet.gameObject.SetActive(true);
            planet.UpdateCelestialBody();
            target.UpdateSpacecraftPose();
            target.antennaCollider.GetComponent<SphereCollider>().enabled = true;
            // Deliberately point through Earth from the far side. WithStation
            // disables the displayed colliders so only physical occlusion can help.
            site.ProcessLocationMessage(new VizMessage.Types.Location
            {
                StationName = "Site", ParentBodyName = planet.name, RGPP = { -planet.planetRadius, 0, 0 }, // [m]
                GHatP = { 1, 0, 0 }, FieldOfView = 90, Range = -1 // [deg], unlimited
            }, 1);
            full.AntennaEnteredStationRange(target.gameObject);
            Physics.SyncTransforms();
            full.SendMessage("DrawLinesToAntennaInRange");
            Assert.IsEmpty(full.antennasInRangeCoords);
        });
    }

    [Test]
    public void UnrelatedAntennasNeitherConfirmNorBlockAnotherLink()
    {
        WithStation((site, full) =>
        {
            var near = root.GetComponent<LocationManager>().AddLocation(new VizMessage.Types.Location
            {
                StationName = "Near", ParentBodyName = "chief", RGPP = { 20, 3, 0 }, // [m]
                GHatP = { 1, 0, 0 }, FieldOfView = 90 // [deg]
            }, 0, true);
            foreach (var collider in near.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            void Place(int layer, float fraction, int expected)
            {
                var go = new GameObject("Collider") { layer = layer };
                go.transform.SetParent(fraction == 1 ? near.transform : root.transform, false);
                go.transform.position = Vector3.Lerp(full.transform.position, near.transform.position, fraction);
                go.AddComponent<SphereCollider>().radius = 0.05f; // [Unity units]
                Physics.SyncTransforms();
                full.SendMessage("DrawLinesToAntennaInRange");
                Assert.AreEqual(expected, full.antennasInRangeCoords.Count);
            }
            full.AntennaEnteredStationRange(near);
            Place(14, 1f, 1);
            Place(14, 0.4f, 1);
            Place(9, 0.6f, 0);
            Place(14, 0.3f, 0);
        });
    }

    [TestCase(0, false)]
    [TestCase(1, true)]
    public void AntennaRangeIncludesTheRotatedModelOffset(int halfTurns, bool inRange)
    {
        WithStation((site, full) =>
        {
            var craft = MessageList.CurrentMessage.Spacecraft[1];
            craft.Position[0] = TargetX + 25; // [m] Station is at 20 m.
            craft.Position[1] = craft.Position[2] = 0;
            craft.Rotation[0] = craft.Rotation[2] = 0;
            craft.Rotation[1] = halfTurns; // MRP for a half-turn about body Y, or identity
            deputy.gameObject.SetActive(true);
            deputy.transform.position = site.transform.position + Vector3.back * 5; // [m]
            deputy.transform.rotation = Quaternion.AngleAxis(180 * halfTurns, Vector3.right); // [deg]
            deputy.transform.localScale = Vector3.one;
            var receiver = deputy.antennaCollider;
            receiver.transform.localPosition = Vector3.back * 2; // [m]
            var collider = receiver.GetComponent<SphereCollider>();
            collider.enabled = true;
            collider.radius = 0.1f; // [m]
            full.AntennaEnteredStationRange(deputy.gameObject);
            Physics.SyncTransforms();
            full.SendMessage("DrawLinesToAntennaInRange");
            Assert.AreEqual(inRange ? 1 : 0, full.antennasInRangeCoords.Count);
            if (inRange) Assert.AreEqual(receiver.transform.position, full.antennasInRangeCoords[0]);
        });
    }

    [TestCase(-1)]
    [TestCase(-180 / System.Math.PI)]
    [TestCase(0)]
    public void DefaultStationAngleProducesAPositiveCone(double angle)
    {
        WithStation((site, full) =>
        {
            Assert.Greater(full.visibleCone.transform.localScale.x, 0);
            Assert.AreEqual(160, site.GetCurrentLocationSettings().FieldOfView); // [deg]
            site.ProcessLocationMessage(new VizMessage.Types.Location
                { StationName = "Site", FieldOfView = 60, Range = 4 }, 1); // [deg], [m]
            site.ProcessLocationMessage(new VizMessage.Types.Location
                { StationName = "Site", FieldOfView = angle, Label = "Updated", Range = 4 }, 2);
            Assert.AreEqual(60, site.GetCurrentLocationSettings().FieldOfView); // [deg]
        }, angle);
    }

    [Test]
    public void QuadMapAnchorUsesParentCoordinatesAfterTranslation()
    {
        deputy.transform.position = new Vector3(500, 0, 0); // [Unity units]
        var map = CreateTestMap();
        var anchor = map.labelLocation.transform;
        Vector3 original = anchor.localPosition;
        deputy.transform.position += Vector3.up * 100; // [Unity units]
        map.UpdateQuadMapSettings(new VizMessage.Types.QuadMap
        {
            ID = 7, Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0.01 } // [m]
        }, 1);
        Assert.Less(Vector3.Distance(anchor.localPosition, original), 0.01f);
        var mesh = map.meshObject.GetComponent<MeshFilter>().sharedMesh;
        Assert.AreEqual(1.1f * mesh.bounds.center, anchor.localPosition);
    }

    [TestCase("parent")]
    [TestCase("position")]
    [TestCase("normal")]
    [TestCase("range")]
    public void InvalidStationUpdatePreservesLastDefinition(string invalid)
    {
        WithStation((site, full) =>
        {
            var previous = site.GetCurrentLocationSettings().Clone();
            var update = new VizMessage.Types.Location { StationName = "Site", Label = "Invalid" };
            if (invalid == "parent") update.ParentBodyName = "Missing";
            if (invalid == "position") update.RGPP.Add(new double[] { 1, 2 });
            if (invalid == "normal") update.GHatP.Add(new double[] { 0, 0, 0 });
            if (invalid == "range") update.Range = double.NaN;
            site.ProcessLocationMessage(update, 1);
            Assert.AreEqual(previous, site.GetCurrentLocationSettings());
            Assert.AreSame(target.gameObject, site.parentBody);
            site.ProcessLocationMessage(new VizMessage.Types.Location { StationName = "Site", Label = "Recovered" }, 2);
            Assert.AreEqual("Recovered", site.GetCurrentLocationSettings().Label);
        });
    }

    [TestCase(1, false)]
    [TestCase(2, false)]
    [TestCase(1, true)]
    [TestCase(2, true)]
    public void PartialStationColorCannotChangeVisibleOrSavedState(int components, bool export)
    {
        WithStation((site, full) =>
        {
            var initial = site.GetCurrentLocationSettings().Clone();
            initial.Color.Add(new[] { 0, 255, 0, 255 });
            site.ProcessLocationMessage(initial, 0);
            MessageList.CurrentMessage.Locations.Add(initial);
            var next = MessageList.CurrentMessage.Clone();
            var invalid = new VizMessage.Types.Location
            {
                StationName = "Site", Label = "Bad", IsHidden = true, Color = { 255 }
            };
            if (components == 2) invalid.Color.Add(0);
            next.Locations.Clear();
            next.Locations.Add(invalid);
            MessageList.AddLiveMessage(next);
            MessageList.CurrentIndex = 1;
            site.ProcessLocationMessage(invalid, 1);
            if (export)
                Assert.AreEqual(initial, MessageList.MessageForRecording(1, 1).Locations[0]);
            Assert.AreEqual(initial, site.GetCurrentLocationSettings());
            Assert.IsTrue(full.gameObject.activeSelf);
            var valid = new VizMessage.Types.Location { StationName = "Site", Label = "Updated" };
            site.ProcessLocationMessage(valid, 2);
            Assert.AreEqual("Updated", site.GetCurrentLocationSettings().Label);
            CollectionAssert.AreEqual(initial.Color, site.GetCurrentLocationSettings().Color);
        });
    }

    [TestCase(1)]
    [TestCase(2)]
    public void IncompleteMapColorCannotPartlyApplyAnUpdate(int components)
    {
        var draw = CreateTestMap();
        var mesh = draw.mf.sharedMesh;
        var original = mesh.vertices;
        var material = draw.meshObject.GetComponent<MeshRenderer>().sharedMaterial;
        var update = new VizMessage.Types.QuadMap
        {
            ID = 7, IsHidden = true, Label = "Hidden", Vertices = { 0, 0, 0, 2, 0, 0, 2, 2, 0, 0, 2, 0 } // [m]
        };
        update.Color.Add(new int[components]);
        draw.UpdateQuadMapSettings(update, 1);
        Assert.IsTrue(draw.meshObject.activeSelf);
        CollectionAssert.AreEqual(original, mesh.vertices);
        Assert.AreEqual(Color.red, material.color);

        // Omitted colors inherit the last complete color. A later RGB change still applies.
        update.Color.Clear();
        draw.UpdateQuadMapSettings(update, 2);
        Assert.IsFalse(draw.meshObject.activeSelf);
        CollectionAssert.AreNotEqual(original, mesh.vertices);
        Assert.AreEqual(Color.red, material.color);
        draw.UpdateQuadMapSettings(new VizMessage.Types.QuadMap { ID = 7, Color = { 0, 255, 0 } }, 3);
        Assert.IsTrue(draw.meshObject.activeSelf);
        Assert.AreEqual(Color.green, material.color);
    }

    [TestCase(4)]
    [TestCase(9)]
    [TestCase(12)]
    public void InvalidQuadCannotClearTheMeshOrPreventLaterUpdates(int coordinates)
    {
        var draw = CreateTestMap();
        var mesh = draw.meshObject.GetComponent<MeshFilter>().sharedMesh;
        var original = mesh.vertices;
        var command = new VizMessage.Types.QuadMap { ID = 7, IsHidden = true };
        command.Vertices.Add(new double[coordinates]);
        if (coordinates == 12) command.Vertices[11] = double.NaN;
        draw.UpdateQuadMapSettings(command, 1);
        CollectionAssert.AreEqual(original, mesh.vertices);
        Assert.IsTrue(draw.meshObject.activeSelf);
        command.Vertices.Clear();
        draw.UpdateQuadMapSettings(command, 2);
        Assert.IsFalse(draw.meshObject.activeSelf);
        CollectionAssert.AreEqual(original, mesh.vertices);
    }

    [Test]
    public void StationReusesItsRangeMeshAcrossLabelColorAndGeometryChanges()
    {
        WithStation((site, full) =>
        {
            var filter = full.visibleScoop.GetComponent<MeshFilter>();
            var renderer = full.visibleScoop.GetComponent<MeshRenderer>();
            var mesh = filter.sharedMesh;
            var material = renderer.sharedMaterial;
            var original = mesh.bounds.size;
            for (int i = 1; i <= 5; ++i)
                site.ProcessLocationMessage(new VizMessage.Types.Location
                {
                    StationName = "Site", Label = "Label" + i, Range = 4 // [m]
                }, i);
            Assert.AreSame(mesh, filter.sharedMesh);
            Assert.AreEqual(original, mesh.bounds.size);
            Assert.AreEqual("Label5", site.GetCurrentLocationSettings().Label);

            site.ProcessLocationMessage(new VizMessage.Types.Location
            {
                StationName = "Site", Range = 8, Color = { 0, 255, 0, 255 } // [m], RGBA
            }, 6);
            Assert.AreSame(mesh, filter.sharedMesh);
            Assert.AreSame(material, renderer.sharedMaterial);
            Assert.AreEqual(new Color(0, 1, 0, 0.2f), material.color);
            Assert.Less((mesh.bounds.size - 2 * original).magnitude, 1e-5f);
            int count = mesh.vertexCount;
            site.ProcessLocationMessage(new VizMessage.Types.Location
            {
                StationName = "Site", Range = 8, FieldOfView = 45 // [m], [deg]
            }, 7);
            Assert.AreSame(mesh, filter.sharedMesh);
            Assert.Less(mesh.vertexCount, count);
        });
    }

    [TestCase("hidden")]
    [TestCase("sprite")]
    [TestCase("before creation")]
    [TestCase("removed")]
    [TestCase("no row")]
    [TestCase("visible")]
    public void StationConeToggleReachesAllStationsWithoutChangingVisibility(string state)
    {
        WithStation((site, full) =>
        {
            var container = new GameObject("Inventory");
            container.transform.SetParent(root.transform);
            container.SetActive(false);
            var menu = container.AddComponent<LocationInventoryPanelMethods>();
            menu.inventoryContentPanel = container.transform;
            var toggle = (System.Action<bool>)System.Delegate.CreateDelegate(
                typeof(System.Action<bool>), menu, "ToggleLocationCones");
            void AddRow(GameObject obj)
            {
                var row = new GameObject("Row");
                row.transform.SetParent(container.transform);
                row.AddComponent<InventoryButton>().myGUIObject = obj;
            }

            var manager = root.GetComponent<LocationManager>();
            if (state == "removed")
            {
                var removed = new GameObject("Obsolete station");
                AddRow(removed);
                Object.DestroyImmediate(removed);
            }
            if (state == "before creation")
            {
                var future = manager.AddLocation(new VizMessage.Types.Location
                {
                    StationName = "Future", ParentBodyName = "chief", RGPP = { 0, 1, 0 }, // [m]
                    GHatP = { 0, 1, 0 }, Range = 4 // [m]
                }, 1, true);
                site = future.GetComponent<DrawLocationMarker>();
                full = future.GetComponentInChildren<FullLocationMethods>(true);
                site.SendMessage("FixedUpdate");
            }
            if (state == "hidden")
                site.ProcessLocationMessage(new VizMessage.Types.Location { StationName = "Site", IsHidden = true }, 1);
            if (state == "sprite") site.SendMessage("ConfigureHUDForSpriteMode", true);
            if (state != "no row") AddRow(site.gameObject);

            var other = manager.AddLocation(new VizMessage.Types.Location
            {
                StationName = "Unlimited", ParentBodyName = "chief", RGPP = { 0, 2, 0 }, // [m]
                GHatP = { 0, 1, 0 }
            }, 0, true);
            AddRow(other);
            var later = other.GetComponentInChildren<FullLocationMethods>(true);
            bool visible = state != "hidden" && state != "sprite" && state != "before creation";
            Assert.AreEqual(visible, full.gameObject.activeSelf);
            foreach (bool show in new[] { false, true, false })
            {
                Assert.DoesNotThrow(() => toggle(show));
                Assert.AreEqual(show, Settings.ShowStationCone);
                Assert.AreEqual(visible, full.gameObject.activeSelf);
                Assert.AreEqual(show, full.visibleCone.activeSelf);
                Assert.AreEqual(show, full.visibleScoop.activeSelf);
                Assert.AreEqual(show, later.visibleCone.activeSelf);
                Assert.IsFalse(later.visibleScoop.activeSelf);
            }

            if (state == "sprite") site.SendMessage("ConfigureHUDForSpriteMode", false);
            if (state == "hidden")
                site.ProcessLocationMessage(new VizMessage.Types.Location { StationName = "Site", Range = 4 }, 2); // [m]
            if (state == "before creation")
            {
                MessageList.AddLiveMessage(MessageList.CurrentMessage.Clone());
                MessageList.CurrentIndex = 1;
                site.SendMessage("FixedUpdate");
            }
            Assert.IsTrue(full.gameObject.activeSelf);
            Assert.IsFalse(full.visibleCone.activeSelf);
            Assert.IsFalse(full.visibleScoop.activeSelf);
        });
    }

    [Test]
    public void ReactivatedStationReadsCurrentConePreference()
    {
        WithStation((site, full) =>
        {
            site.SendMessage("ConfigureHUDForSpriteMode", true);
            Settings.ShowStationCone = false;
            site.SendMessage("ConfigureHUDForSpriteMode", false);
            Assert.IsTrue(full.gameObject.activeSelf);
            Assert.IsFalse(full.visibleCone.activeSelf);
            Assert.IsFalse(full.visibleScoop.activeSelf);
        });
    }

    [Test]
    public void StationWithoutRangeHidesItsPreviousRangeCap()
    {
        WithStation((site, full) =>
        {
            full.ToggleVisibleConeElements(true);
            Assert.IsTrue(full.visibleScoop.activeSelf);
            site.ProcessLocationMessage(new VizMessage.Types.Location { StationName = "Site" }, 1);
            full.ToggleVisibleConeElements(true);
            Assert.IsTrue(full.visibleCone.activeSelf);
            Assert.IsFalse(full.visibleScoop.activeSelf);
        });
    }
}
#endif
