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

/// <summary>Exercise actual trajectories across the spacecraft camera's projection wall.</summary>
public class TruePathProjectionTests : PlaybackTestFixture
{
    private const double Center = 1.5e11; // [m]
    private const float Radius = 1045; // [m] spacecraft orbit about a Bennu-sized body
    private const float Wall = 1000; // [m]
    private GameObject root;
    private Camera previousCamera;
    private bool previousLive;
    private Random.State previousRandom;
    private PlanetController planet;
    private TruePathOrbitLine line;

    private sealed class ZoomController : MainCameraMovementController
    {
        public void PlaceCamera(float range)
        {
            cameraRigTransform = transform;
            Cameras.TrueCameraDistanceToTargetMeters = 0;
            CalculateCameraPositionForSpacecraftLocal(range, transform.forward);
        }
    }

    private static void ResetScene()
    {
        Cameras.ResetMainCameraUtilities();
        Craft.ResetSpacecraftStateUtilities();
        Bodies.ResetCelestialBodyStateUtilities();
        Settings.ResetVizardGUISettings();
    }

    private static void AddFrame(double x, double y)
    {
        MessageList.AddLiveMessage(new VizMessage
        {
            CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = MessageList.TimestepsTotal + 1 },
            CelestialBodies =
            {
                new VizMessage.Types.CelestialBody
                {
                    BodyName = "earth", Position = { Center, 0, 0 }, Velocity = { 0, 0, 0 },
                    Rotation = { 1, 0, 0, 0, 1, 0, 0, 0, 1 }
                }
            },
            Spacecraft =
            {
                new VizMessage.Types.Spacecraft { Position = { Center + x, y, 0 }, Velocity = { 0, 0.05, 0 } },
                new VizMessage.Types.Spacecraft { Position = { Center + 2000, 0, 0 }, Velocity = { 0, 0.05, 0 } }
            }
        });
    }

    [SetUp]
    public void SetUpTrajectory()
    {
        previousCamera = Cameras.MainCamera;
        previousLive = DataManager.IsLiveSim;
        previousRandom = Random.state;
        ResetScene();
        DataManager.IsLiveSim = true;
        AddFrame(-Radius, 0);
        AddFrame(Radius, 30); // [m]
        AddFrame(Radius, 0);
        MessageList.SetNextIndex(2);

        root = new GameObject("Actual orbit test");
        var camera = root.AddComponent<Camera>();
        camera.tag = "MainCamera";
        Cameras.MainCamera = camera;
        Cameras.CameraInUnitTestMode = false;
        Bodies.SunIndex = -1;
        var template = Resources.Load<GameObject>("Prefabs/CelestialBodyTemplate");
        planet = Object.Instantiate(template, root.transform).GetComponent<PlanetController>();
        planet.gameObject.SetActive(false);
        planet.InitializeCelestialBody(0, "earth", isCustom: false, inTestMode: true);
        planet.planetRadius = 282.5f; // [m]
        Bodies.IndexToBodyDictionary[0] = planet.name;
        camera.enabled = false;

        for (int i = 0; i < 2; i++)
        {
            var craft = new GameObject($"Spacecraft {i}");
            craft.transform.SetParent(root.transform);
            var controller = craft.AddComponent<SpacecraftController>();
            controller.spacecraftIndex = i;
            controller.spacecraftParentBodyIndex = 0;
            Craft.SpacecraftList.Add(craft);
        }
        Bodies.ViewIsLocal = Bodies.ViewIsSpacecraftLocal = true;
        Cameras.CameraTarget = Craft.SpacecraftList[0];
        Cameras.CameraTargetName = Cameras.CameraTarget.name;
        Cameras.CameraTargetIndex = 0;
        Cameras.CameraTargetIsSpacecraftOrEffector = true;
        Settings.TruePathLinesVisible = true;
        Settings.ChiefSpacecraftIndex = 1;
        Settings.FixedBodyIsSpacecraft = false;
        Settings.FixedBodyIndex = Settings.RelativeBodyIndex = 0;
        root.AddComponent<TruePathLinePlotter>();
        line = root.AddComponent<TruePathOrbitLine>();
        line.InitializeTruePathLine(Cameras.CameraTarget, 0, isUnitTest: true);
    }

    [TearDown]
    public void TearDownTrajectory()
    {
        Object.DestroyImmediate(root);
        ResetScene();
        Cameras.MainCamera = previousCamera;
        DataManager.IsLiveSim = previousLive;
        Random.state = previousRandom;
    }

    [TestCase(5, 1, 30f, 1f)]     // body fixed, close to spacecraft
    [TestCase(5, 1, 1000f, 1f)]   // exactly on the wall
    [TestCase(5, 1, 1001f, 2.5f)] // clamped camera, scaled spacecraft
    [TestCase(4, 1, 900f, 2.5f)]  // rotating frame
    [TestCase(2, 1, 30f, 1f)]     // chief Hill frame
    [TestCase(2, 2, 900f, 1f)]    // chief velocity frame
    [TestCase(1, 1, 30f, 1f)]     // inertial
    public void PreservesLocalDepthAndHidesFarArc(int mode, int relativeMode, float range, float scale)
    {
        Settings.TruePathLineMode = mode;
        Settings.SpacecraftRelativeOrbitMode = relativeMode;
        if (mode == 4)
        {
            // Hold the axes fixed to isolate projection from rotation of the reference frame.
            Settings.RotatingFrameBody1Index = Settings.RotatingFrameBody2Index = 0;
            for (int i = 0; i < 3; i++)
            {
                MessageList.GetMessageAtIndex(i).CelestialBodies[0].Velocity[1] = 1; // [m/s]
            }
        }

        Bodies.SpacecraftLocalViewScale = scale;
        Cameras.DistanceToProjectionWallUnityUnits = Wall * scale;
        var camera = Cameras.MainCamera;
        camera.transform.rotation = Quaternion.Euler(-10, 0, 0); // [deg]
        camera.gameObject.AddComponent<ZoomController>().PlaceCamera(range);
        planet.UpdateCelestialBody();
        line.CallTruePathUpdate();
        AllocationAssert.NoManagedAllocations(line.CallTruePathUpdate);

        var eye = camera.transform.position;
        var forward = camera.transform.forward;
        float ratio = (float)planet.GetRatioProjectionToTrueDistanceFromCam();
        Assert.Greater(ratio, 1, "The small body must project outward.");
        Vector3 toTarget = range * scale * forward;
        Vector3 expectedTarget = eye + toTarget * (range > Wall ? ratio : 1);
        Assert.That(Vector3.Distance(line.Sample_pointToDrawOnscreen(2), expectedTarget), Is.LessThan(0.02f),
            "The current point must stay at the spacecraft depth.");
        if (range < Wall)
        {
            Vector3 nearby = 30 * scale * Vector3.right; // [Unity units]
            Assert.That(Vector3.Distance(line.Sample_pointToDrawOnscreen(1), nearby), Is.LessThan(0.001f));
        }

        Vector3 farRay = toTarget + 2 * Radius * scale * Vector3.forward;
        Vector3 far = line.Sample_pointToDrawOnscreen(0) - eye;
        Vector3 center = planet.transform.position - eye;
        float bodyRadius = planet.planetRadius * scale * ratio;
        Assert.Less(Vector3.Cross(far.normalized, center).magnitude, bodyRadius, "The ray must cross the body.");
        Assert.Greater(far.magnitude, center.magnitude + bodyRadius, "The far arc must lie behind the surface.");
        Assert.That(Vector3.Distance(far, farRay * ratio), Is.LessThan(0.05f), "Projected position along the camera ray");
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void ActualOrbitUsesEachSamplesCenterAndAttitude(int mode)
    {
        Settings.TruePathLineMode = mode;
        Settings.SpacecraftRelativeOrbitMode = 3;
        Bodies.SpacecraftLocalViewScale = 1; // [Unity units/m]
        Cameras.DistanceToProjectionWallUnityUnits = Wall;
        Cameras.MainCamera.gameObject.AddComponent<ZoomController>().PlaceCamera(30); // [m]
        if (mode == 2) PlaceMovingChief(20); // [m]
        // The fixture parents both stand-in vehicles to the moving camera.
        Cameras.CameraTarget.transform.position = Vector3.zero;
        for (int i = 1; i < 3; i++)
        {
            var craft = MessageList.GetMessageAtIndex(i).Spacecraft[0];
            craft.Rotation.Add(new[] { 0d, 0d, i == 1 ? 1d : 0d });
            craft.CenterOfMassB = new VizMessage.Types.Spacecraft.Types.CenterOfMassOffset { Y = i }; // [m]
        }
        planet.UpdateCelestialBody();
        line.CallTruePathUpdate();
        var history = line.Sample_mySpacecraftPositionHistoryBSK(0, 3);
        Assert.AreEqual(MessageList.GetMessageAtIndex(0).Spacecraft[0].Position[1], history[0][1]);
        Assert.AreEqual(MessageList.GetMessageAtIndex(1).Spacecraft[0].Position[1] - 1, history[1][1]);
        Assert.AreEqual(MessageList.GetMessageAtIndex(2).Spacecraft[0].Position[1] + 2, history[2][1]);
        Assert.That(Vector3.Distance(line.Sample_pointToDrawOnscreen(2), 2 * Vector3.right), Is.LessThan(0.001f));
        Settings.TrackCenterOfMass = true;
        Cameras.CameraTarget.transform.position = 2 * Vector3.left;
        planet.UpdateCelestialBody();
        line.CallTruePathUpdate();
        Assert.Less(line.Sample_pointToDrawOnscreen(2).magnitude, 0.001f);
        AllocationAssert.NoManagedAllocations(line.CallTruePathUpdate);
    }

    [Test]
    public void LiveAppendProjectsOnlyNewPointsAcrossTheWall()
    {
        Settings.TruePathLineMode = 1;
        Bodies.SpacecraftLocalViewScale = 1; // [Unity units/m]
        Cameras.DistanceToProjectionWallUnityUnits = Wall;
        Cameras.MainCamera.gameObject.AddComponent<ZoomController>().PlaceCamera(30); // [m]
        planet.UpdateCelestialBody();
        Assert.Greater(planet.GetRatioProjectionToTrueDistanceFromCam(), 1);
        line.CallTruePathUpdate();
        var original = line.truePathLinePlotter.pointsToDrawOnscreen[0];

        // Stay on the selected sample while additional distant vertices arrive.
        AddFrame(-Radius, 30); // [m]
        line.CallTruePathUpdate();
        AddFrame(-Radius, 60); // [m]
        AllocationAssert.NoManagedAllocations(line.CallTruePathUpdate);
        var points = line.truePathLinePlotter.pointsToDrawOnscreen;
        Assert.AreEqual(original, points[0], "A retained vertex must not be projected twice");
        Assert.AreEqual(5, line.GetCount_pointsToDrawOnscreen());
        var appended = points[4];
        Assert.AreNotEqual(Vector3.zero, appended);
        MessageList.VisibleHistoryUpdateCount++;
        line.CallTruePathUpdate();
        Assert.AreEqual(appended, line.truePathLinePlotter.pointsToDrawOnscreen[4]);
    }

    [TestCase(5, 0f, TestName = "BodyFixedFrameStaysAtBWhileChiefMassMoves")]
    [TestCase(2, 1f, TestName = "ChiefRelativeFrameFollowsMovingCenter")]
    public void MovingMassDistinguishesBodyFixedAndChiefRelativeTrajectories(int mode, float expectedMotion)
    {
        Settings.TruePathLineMode = mode;
        Settings.FixedBodyIsSpacecraft = true;
        Settings.FixedBodyIndex = Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOrbitMode = 3; // inertial axes
        Bodies.SpacecraftLocalViewScale = 1; // [Unity units/m]
        Cameras.DistanceToProjectionWallUnityUnits = Wall;
        Cameras.MainCamera.gameObject.AddComponent<ZoomController>().PlaceCamera(30); // [m]

        // Both bodies remain stationary. Only the reference spacecraft's C moves.
        for (int i = 0; i < 3; i++)
        {
            var vehicles = MessageList.GetMessageAtIndex(i).Spacecraft;
            vehicles[0].Position[0] = Center + Radius;
            vehicles[0].Position[1] = 0;
            vehicles[0].Rotation.Add(new[] { 0d, 0d, 0d });
            vehicles[0].CenterOfMassB = new VizMessage.Types.Spacecraft.Types.CenterOfMassOffset { Y = 0.25 }; // [m]
            vehicles[1].Position[0] = Center + Radius + 10; // [m]
            vehicles[1].Rotation.Add(new[] { 0d, 0d, 0d });
            vehicles[1].CenterOfMassB = new VizMessage.Types.Spacecraft.Types.CenterOfMassOffset { Y = i * 0.5 }; // [m]
        }
        Cameras.CameraTarget.transform.position = Vector3.zero;
        Craft.SpacecraftList[1].transform.position = Vector3.back * 10; // [Unity units]
        planet.UpdateCelestialBody();
        line.CallTruePathUpdate();
        var current = line.Sample_pointToDrawOnscreen(2);
        var start = line.Sample_pointToDrawOnscreen(0);
        Assert.AreEqual(0.25f, current.x, 0.001f, "The plotted spacecraft follows its own C");
        Assert.AreEqual(expectedMotion, start.x - current.x, 0.001f);
    }

    [Test]
    public void PausedTrajectoryFollowsCameraAcrossProjectionWall()
    {
        Settings.TruePathLineMode = 1;
        Bodies.SpacecraftLocalViewScale = 1; // [Unity units/m]
        Cameras.DistanceToProjectionWallUnityUnits = Wall;
        var camera = Cameras.MainCamera;
        var zoom = camera.gameObject.AddComponent<ZoomController>();
        zoom.PlaceCamera(30); // [m]
        planet.UpdateCelestialBody();
        line.CallTruePathUpdate();
        var points = line.truePathLinePlotter.pointsToDrawOnscreen;
        var far = points[0];
        foreach (float range in new[] { 900f, 1001f, 30f }) // [m]
        {
            zoom.PlaceCamera(range);
            planet.UpdateCelestialBody();
            AllocationAssert.NoManagedAllocations(line.CallTruePathUpdate);
            Assert.AreNotEqual(far, points[0]);
            far = points[0];
            // A cold projection of the same frame must agree on both sides of the wall.
            var updated = (Vector3[])points.Clone();
            MessageList.VisibleHistoryUpdateCount++;
            line.CallTruePathUpdate();
            Assert.AreEqual(updated, line.truePathLinePlotter.pointsToDrawOnscreen);
        }
    }

    [Test]
    public void RelativeTrajectoryFollowsAnchorAndRestoresThePreviousRow()
    {
        Settings.TruePathLineMode = 3;
        Bodies.SpacecraftLocalViewScale = 1; // [Unity units/m]
        var craft = Craft.SpacecraftList[0].transform;
        line.CallTruePathUpdate();
        var points = line.truePathLinePlotter.pointsToDrawOnscreen;
        // This displacement is below Unity's approximate Vector3 equality threshold.
        craft.position = 1e-6f * Vector3.right; // [Unity units]
        line.CallTruePathUpdate();
        Assert.AreEqual(craft.position, points[2]);
        MessageList.SetNextIndex(1);
        line.CallTruePathUpdate();
        Assert.AreEqual(craft.position, points[1]);
        Assert.AreEqual(planet.transform.position + Radius * Vector3.back, points[2]);
    }

    private void PlaceMovingChief(float separation)
    {
        // Give both spacecraft the same drift. It must cancel in the relative history.
        for (int i = 0; i < 3; i++)
        {
            var craft = MessageList.GetMessageAtIndex(i).Spacecraft;
            double drift = (i - 2) * 12.5; // [m]
            craft[0].Position[1] += drift;
            craft[1].Position[0] = Center + Radius;
            craft[1].Position[1] = separation + drift;
            craft[1].Rotation.Add(new double[] { 0, 0, 0 });
        }

        // Let the spacecraft controller place the chief, including its own wall projection.
        var template = Resources.Load<GameObject>("Prefabs/basiliskSpacecraftTemplate");
        var chief = Object.Instantiate(template, root.transform).GetComponent<SpacecraftController>();
        Craft.SpacecraftList[1] = chief.gameObject;
        Cameras.MainCamera.enabled = true;
        chief.InitializeSpacecraft(1, inTestMode: true);
        chief.UpdateSpacecraft();
        Assert.AreEqual(separation > Wall, chief.GetRatioProjectionToTrueDistanceFromCam() > 1);
    }

    [TestCase(2, 20f, 30f, 1f, TestName = "SmallBodyOccludesFarArcWithNearChief")]
    [TestCase(2, 2000f, 30f, 1f, TestName = "ProjectedChiefDoesNotRescaleOrbit")]
    [TestCase(2, 20f, 900f, 2.5f, TestName = "SmallSpacecraftPreservesChiefRelativeDepth")]
    [TestCase(2, 2000f, 1001f, 2.5f, TestName = "ClampedCameraProjectsChiefRelativeOrbitOnce")]
    [TestCase(3, 0f, 30f, 1f, TestName = "ProjectedBodyPreservesNearbyOrbitDepth")]
    public void RelativeOrbitUsesParentDepth(int mode, float separation, float range, float scale)
    {
        Settings.TruePathLineMode = mode;
        Settings.SpacecraftRelativeOrbitMode = 3;
        Bodies.SpacecraftLocalViewScale = scale;
        Cameras.DistanceToProjectionWallUnityUnits = Wall * scale;
        var camera = Cameras.MainCamera;
        camera.transform.rotation = Quaternion.Euler(-10, 0, 0); // [deg]
        camera.gameObject.AddComponent<ZoomController>().PlaceCamera(range);
        planet.UpdateCelestialBody();
        if (mode == 2) PlaceMovingChief(separation);

        line.CallTruePathUpdate();
        var points = line.truePathLinePlotter.pointsToDrawOnscreen;
        var eye = camera.transform.position;
        var center = planet.transform.position - eye;
        float ratio = (float)planet.GetRatioProjectionToTrueDistanceFromCam();
        Assert.Greater(ratio, 1);
        var toTarget = range * scale * camera.transform.forward;
        var far = points[0] - eye;
        float bodyRadius = planet.planetRadius * scale * ratio;
        Assert.Less(Vector3.Cross(far.normalized, center).magnitude, bodyRadius, "The ray must cross the body.");
        Assert.Greater(far.magnitude, center.magnitude + bodyRadius, "The far arc must be behind the body.");
        var expectedFar = (toTarget + 2 * Radius * scale * Vector3.forward) * ratio;
        Assert.Less(Vector3.Distance(expectedFar, far), 0.05f, "Apply the parent projection once.");
        var nearby = 30 * scale * Vector3.right; // [Unity units]
        if (range > Wall) nearby = eye + (toTarget + nearby) * ratio;
        Assert.Less(Vector3.Distance(nearby, points[1]), 0.02f, "Nearby sample depth");
        Assert.AreEqual(Craft.SpacecraftList[0].transform.position, points[2]);
        AllocationAssert.NoManagedAllocations(line.CallTruePathUpdate);
        Assert.AreSame(points, line.truePathLinePlotter.pointsToDrawOnscreen);
    }

    [Test]
    public void ChiefAsCameraTargetKeepsDeputyAtItsOwnPosition()
    {
        const float separation = 20; // [m]
        const float range = 30; // [m]
        Settings.TruePathLineMode = 2;
        Settings.SpacecraftRelativeOrbitMode = 3;
        Bodies.SpacecraftLocalViewScale = 1; // [Unity units/m]
        Cameras.DistanceToProjectionWallUnityUnits = Wall;
        Cameras.MainCamera.gameObject.AddComponent<ZoomController>().PlaceCamera(range);
        PlaceMovingChief(separation);

        // Move the origin to the chief. The current point belongs to the deputy.
        Cameras.CameraTargetIndex = 1;
        Cameras.CameraTarget = Craft.SpacecraftList[1];
        Cameras.CameraTargetName = Cameras.CameraTarget.name;
        Cameras.CameraTarget.transform.position = Vector3.zero;
        Vector3 deputy = separation * Vector3.left;
        Craft.SpacecraftList[0].transform.position = deputy;
        planet.UpdateCelestialBody();
        line.CallTruePathUpdate();
        var points = line.truePathLinePlotter.pointsToDrawOnscreen;
        Assert.AreEqual(deputy, points[2]);
        Assert.AreEqual(deputy + 30 * Vector3.right, points[1]); // [Unity units]
        Vector3 eye = Cameras.MainCamera.transform.position;
        Vector3 far = deputy + 2 * Radius * Vector3.forward - eye;
        float ratio = (float)planet.GetRatioProjectionToTrueDistanceFromCam();
        Assert.Greater(ratio, 1);
        Assert.Less(Vector3.Distance(far * ratio, points[0] - eye), 0.05f);
    }
}
#endif
