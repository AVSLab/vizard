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
using UnityEngine;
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
    private bool previousLive;
    private Random.State previousRandom;
    private PlanetController planet;
    private SpacecraftController target, deputy, panel;
    private System.Action updatePanel;

    private static void ResetScene()
    {
        Cameras.ResetMainCameraUtilities();
        Craft.ResetSpacecraftStateUtilities();
        Bodies.ResetCelestialBodyStateUtilities();
        Settings.ResetVizardGUISettings();
    }

    [SetUp]
    public void SetUpScene()
    {
        previousCamera = Cameras.MainCamera;
        previousLive = DataManager.IsLiveSim;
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
        Object.DestroyImmediate(root);
        ResetScene();
        Cameras.MainCamera = previousCamera;
        DataManager.IsLiveSim = previousLive;
        Random.state = previousRandom;
    }

    private static void AimCamera(float range)
    {
        Cameras.TrueCameraDistanceToTargetMeters = range;
        Cameras.MainCamera.transform.position = Vector3.back * (Mathf.Min(range, Wall) * Scale);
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
}
#endif
