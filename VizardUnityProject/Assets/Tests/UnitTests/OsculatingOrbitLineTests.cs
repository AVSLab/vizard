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
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using VizProtobufferMessage;
using Bodies = CelestialBodyStateUtilities;
using Cameras = MainCameraUtilities;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;
using Settings = VizardGUISettings;

/// <summary>Check the two arcs drawn by the orbit prefab from spacecraft position and velocity.</summary>
public class OsculatingOrbitLineTests : PlaybackTestFixture
{
    private enum View { Spacecraft, Planet, SolarSystem }

    private const int Segments = 180;
    private const double Step = 2 * Math.PI / Segments; // [rad]
    private const double Periapsis = 7000; // [km]
    private const double EarthX = 1.5e11; // [m]
    private const double CameraRange = 29.3; // [m]
    private GameObject earth;
    private Camera camera;
    private RenderTexture viewport;
    private OsculatingOrbitLine orbit;
    private Action updateOrbit;
    private LineRenderer past;
    private LineRenderer future;

    private List<GameObject> previousBodies;
    private int previousSun;
    private (double wall, string target, int chief) previousProjection;
    private (bool local, bool spacecraft) previousView;
    private (double spacecraft, double planet, double solar) previousScales;
    private (Camera camera, bool test, double range) previousCamera;
    private (GameObject target, int index, bool spacecraft) previousTarget;
    private VizMessage.Types.VizSettingsPb previousSettings;
    private (bool visible, bool relative, int mode) previousLines;
    private (bool live, bool mostRecent) previousStream;
    private Random.State previousRandom;

    [SetUp]
    public void SetUpOrbit()
    {
        previousBodies = Bodies.CelestialBodiesList;
        previousSun = Bodies.SunIndex;
        previousProjection = (Cameras.DistanceToProjectionWallUnityUnits, Cameras.CameraTargetName,
            Settings.ChiefSpacecraftIndex);
        previousView = (Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal);
        previousScales = (Bodies.SpacecraftLocalViewScale, Bodies.LocalPlanetViewScale, Bodies.HelioCenteredViewScale);
        previousCamera = (Cameras.MainCamera, Cameras.CameraInUnitTestMode, Cameras.TrueCameraDistanceToTargetMeters);
        previousTarget = (Cameras.CameraTarget, Cameras.CameraTargetIndex, Cameras.CameraTargetIsSpacecraftOrEffector);
        previousSettings = PersistentUserSettings.persistentSettingsFromLastSave;
        previousLines = (Settings.OsculatingOrbitLinesVisible, Settings.SpacecraftRelativeOsculatingOrbits,
            Settings.SpacecraftRelativeOrbitMode);
        previousStream = (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage);
        previousRandom = Random.state;

        earth = new GameObject("Earth");
        Bodies.CelestialBodiesList = new List<GameObject> { earth };
        Bodies.SunIndex = -1;
        earth.AddComponent<PlanetController>().mu = Bodies.GetMu(earth.name);
        Bodies.SpacecraftLocalViewScale = 1; // [Unity units/m]
        Bodies.LocalPlanetViewScale = 1e5; // [m/Unity unit]
        Bodies.HelioCenteredViewScale = 1e9; // [m/Unity unit]
        DataManager.IsLiveSim = true;
        Settings.OsculatingOrbitLinesVisible = true;
        Settings.SpacecraftRelativeOsculatingOrbits = false;
        PersistentUserSettings.persistentSettingsFromLastSave = new VizMessage.Types.VizSettingsPb
        {
            OrbitLineSegments = Segments,
            OsculatingOrbitLineRange = { -180, 180 } // [deg]
        };

        camera = new GameObject("Orbit test camera").AddComponent<Camera>();
        camera.transform.SetParent(earth.transform);
        camera.enabled = false;
        viewport = new RenderTexture(2366, 1472, 0);
        camera.targetTexture = viewport;
        camera.aspect = (float)viewport.width / viewport.height;
        camera.fieldOfView = 60; // [deg]
        camera.farClipPlane = 2e7f; // [m]
        Cameras.MainCamera = camera;
        Cameras.CameraInUnitTestMode = false;
        Cameras.CameraTargetIndex = 0;
        Cameras.TrueCameraDistanceToTargetMeters = CameraRange;

        var template = Resources.Load<GameObject>("Prefabs/OrbitLineTemplate");
        orbit = Object.Instantiate(template, earth.transform).GetComponent<OsculatingOrbitLine>();
        orbit.isSpacecraft = true;
        orbit.UpdateOrbitLineSegmentCountAndOrbitRange();
        updateOrbit = orbit.LateUpdate;
        past = orbit.osculatingOrbitLinePlotter.oscOrbitPastLineRenderer;
        future = orbit.osculatingOrbitLinePlotter.oscOrbitFutureLineRenderer;
    }

    [TearDown]
    public void TearDownOrbit()
    {
        if (camera != null) camera.targetTexture = null;
        Object.DestroyImmediate(viewport);
        Object.DestroyImmediate(earth);
        Bodies.CelestialBodiesList = previousBodies;
        Bodies.SunIndex = previousSun;
        (Cameras.DistanceToProjectionWallUnityUnits, Cameras.CameraTargetName,
            Settings.ChiefSpacecraftIndex) = previousProjection;
        (Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal) = previousView;
        (Bodies.SpacecraftLocalViewScale, Bodies.LocalPlanetViewScale, Bodies.HelioCenteredViewScale) = previousScales;
        (Cameras.MainCamera, Cameras.CameraInUnitTestMode, Cameras.TrueCameraDistanceToTargetMeters) = previousCamera;
        (Cameras.CameraTarget, Cameras.CameraTargetIndex, Cameras.CameraTargetIsSpacecraftOrEffector) = previousTarget;
        PersistentUserSettings.persistentSettingsFromLastSave = previousSettings;
        (Settings.OsculatingOrbitLinesVisible, Settings.SpacecraftRelativeOsculatingOrbits,
            Settings.SpacecraftRelativeOrbitMode) = previousLines;
        (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage) = previousStream;
        Random.state = previousRandom;
    }

    // Equatorial orbit with periapsis on Basilisk's +X axis. In Unity, (X,Y,Z) becomes (Y,Z,-X).
    private void AddFrame(double eccentricity = 0, double anomaly = 0, double earthX = 0,
        double periapsisKm = Periapsis)
    {
        double p = periapsisKm * (1 + eccentricity); // [km]
        double c = Math.Cos(anomaly);
        double s = Math.Sin(anomaly);
        double r = 1000 * p / (1 + eccentricity * c); // [m]
        double speedScale = 1000 * Math.Sqrt(Bodies.GetMu(earth.name) / p); // [m/s]
        var body = new VizMessage.Types.CelestialBody
        {
            BodyName = earth.name,
            Position = { earthX, 0, 0 }, // [m]
            Velocity = { 0, 0, 0 },
            Rotation = { 1, 0, 0, 0, 1, 0, 0, 0, 1 }
        };
        var craft = new VizMessage.Types.Spacecraft
        {
            Position = { earthX + r * c, r * s, 0 }, // [m]
            Velocity = { -speedScale * s, speedScale * (eccentricity + c), 0 } // [m/s]
        };
        MessageList.AddLiveMessage(new VizMessage
        {
            CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = MessageList.TimestepsTotal + 1 },
            CelestialBodies = { body },
            Spacecraft = { craft }
        });
        MessageList.SetNextIndex(MessageList.TimestepsTotal - 1);
    }

    private void Draw(View view, PlanetController planet = null)
    {
        Bodies.ViewIsLocal = view != View.SolarSystem;
        Bodies.ViewIsSpacecraftLocal = view == View.Spacecraft;
        Cameras.CameraTargetIsSpacecraftOrEffector = view == View.Spacecraft;
        Cameras.CameraTarget = view == View.Spacecraft ? orbit.gameObject : earth;
        Cameras.CameraTargetName = Cameras.CameraTarget.name;
        if (planet != null) planet.UpdateCelestialBody();

        updateOrbit();
        Assert.IsTrue(past.enabled && past.gameObject.activeInHierarchy);
        Assert.IsTrue(future.enabled && future.gameObject.activeInHierarchy);
        Assert.Greater(past.positionCount, 1);
        Assert.Greater(future.positionCount, 1);
        Assert.AreEqual(past.GetPosition(past.positionCount - 1), future.GetPosition(0));
    }

    private void LookAlongOrbit(float direction)
    {
        camera.nearClipPlane = 10; // [m]
        camera.transform.forward = new Vector3(direction * 0.768f, 0.335f, 0.546f);
        camera.transform.position = -(float)CameraRange * camera.transform.forward; // [m]
    }

    [Test]
    public void OsculatingOrbitUsesCenterStateRegardlessOfCameraPoint()
    {
        var saved = Settings.TrackCenterOfMass;
        try
        {
            AddFrame(eccentricity: 0.1);
            var craft = MessageList.CurrentMessage.Spacecraft[0];
            craft.Rotation.Add(new[] { 0d, 0d, 1d }); // Half turn about body Z.
            craft.CenterOfMassB = new VizMessage.Types.Spacecraft.Types.CenterOfMassOffset { X = 2 }; // [m]
            craft.Position[0] += 2; // [m] B lies two meters beyond the periapsis at C.
            craft.CenterOfMassVelocity.Add(craft.Velocity);
            craft.Velocity[1] += 3; // [m/s] Deliberately different from C.
            LookAlongOrbit(1);
            Settings.TrackCenterOfMass = false;
            Draw(View.Spacecraft);
            Assert.AreEqual(0.1, orbit.GetOrbitalElements()[1], 1e-10);
            Assert.That(Vector3.Distance(future.GetPosition(0), 2 * Vector3.forward), Is.LessThan(0.001f));
            int revision = orbit.ElementRevision;
            Settings.TrackCenterOfMass = true;
            Draw(View.Spacecraft);
            Assert.AreEqual(revision, orbit.ElementRevision);
            Assert.Less(future.GetPosition(0).magnitude, 0.001f);
            Draw(View.Planet);
            Assert.AreEqual(0.1, orbit.GetOrbitalElements()[1], 1e-10);

            // Unchanged B and attitude, new CM velocity at the same index.
            craft.CenterOfMassVelocity[1] += 1; // [m/s]
            Draw(View.Planet);
            Assert.Greater(orbit.ElementRevision, revision);
            Assert.Greater(orbit.GetOrbitalElements()[1], 0.1);
            craft.CenterOfMassB = null;
            Assert.AreEqual(craft.Position[0], OrbitState.Position(craft).x);
            Assert.AreEqual(craft.Velocity[1], OrbitState.State(craft).velocity.y);
        }
        finally
        {
            Settings.TrackCenterOfMass = saved;
        }
    }

    [Test]
    public void DisabledPlottersSuspendAndResumeOsculatingOrbits()
    {
        AddFrame();
        Draw(View.Planet);
        var plotter = orbit.osculatingOrbitLinePlotter;
        plotter.UpdateLinePlotters(false, false);
        updateOrbit();
        Assert.IsFalse(plotter.enabled);
        Assert.IsFalse(future.enabled || past.enabled);
        plotter.UpdateLinePlotters(true, true);
        Draw(View.Planet);
    }

    [Test]
    public void SpacecraftViewFollowsProjectedCircleThroughFirstTwoDegrees()
    {
        AddFrame();
        LookAlongOrbit(1);
        Draw(View.Spacecraft);

        // Compare points on the exact circle to the corresponding projected chord.
        // X increases monotonically over this arc, even where the image turns back.
        const int samples = 128;
        float worstError = 0; // [pixels]
        int right = 1;
        for (int i = 1; i < samples; ++i)
        {
            double angle = Step * i / samples; // [rad]
            Vector3 point = CirclePoint(angle);
            while (right < future.positionCount - 1 && future.GetPosition(right).x < point.x) ++right;
            Assert.GreaterOrEqual(future.GetPosition(right).x, point.x);
            Vector2 expected = VisiblePixel(point);
            Vector2 a = VisiblePixel(future.GetPosition(right - 1));
            Vector2 b = VisiblePixel(future.GetPosition(right));
            worstError = Mathf.Max(worstError, DistanceToSegment(expected, a, b));
        }
        Assert.Less(worstError, 0.5f, "Maximum projected error in pixels");
        Assert.Greater(future.positionCount, Segments / 2 + 1);
        Assert.Less(future.GetPosition(0).magnitude, 1e-4f); // [m]
    }

    private sealed class ZoomController : MainCameraMovementController
    {
        public void PlaceCamera(float rangeMeters)
        {
            cameraRigTransform = transform;
            Cameras.TrueCameraDistanceToTargetMeters = 0;
            CalculateCameraPositionForSpacecraftLocal(rangeMeters, transform.forward);
        }
    }

    [TestCase(1.0, 900f)]
    [TestCase(1.0, 1800f)]
    [TestCase(2.5, 5000f)]
    public void PanKeepsBothArcsOnTargetWhilePaused(double scale, float rangeMeters)
    {
        AddFrame();
        LookAlongOrbit(1);
        Bodies.SpacecraftLocalViewScale = scale;
        Cameras.DistanceToProjectionWallUnityUnits = 1000 * scale; // [Unity units]
        camera.gameObject.AddComponent<ZoomController>().PlaceCamera(rangeMeters);
        var planet = CreatePlanet();
        Draw(View.Spacecraft, planet);
        double depth = rangeMeters * scale; // [Unity units]
        if (depth > Cameras.DistanceToProjectionWallUnityUnits)
            depth *= planet.GetRatioProjectionToTrueDistanceFromCam();
        CheckSpacecraftAnchor(depth);

        // Both callbacks run in LateUpdate. Unity does not guarantee the order of ties.
        int Order(Type type) => (Attribute.GetCustomAttribute(type, typeof(DefaultExecutionOrder))
            as DefaultExecutionOrder)?.order ?? 0;
        Assert.Greater(Order(typeof(OsculatingOrbitLine)), Order(typeof(MainCameraMovementController)));

        // Pan, reverse, then stop without advancing the simulation.
        foreach (float degrees in new[] { 1f, -0.5f, 0f })
        {
            camera.transform.RotateAround(Vector3.zero, camera.transform.up, degrees);
            updateOrbit();
            Assert.AreEqual(past.GetPosition(past.positionCount - 1), future.GetPosition(0));
            CheckSpacecraftAnchor(depth);
        }
    }

    [TestCase(1.0, 1800f, TestName = "StandardSpacecraftBeyondProjectionWall")]
    [TestCase(2.5, 900f, TestName = "SmallSpacecraftInsideProjectionWall")]
    [TestCase(2.5, 1800f, TestName = "SmallSpacecraftBeyondProjectionWall")]
    public void ZoomPreservesOsculatingOrbitProjection(double scale, float rangeMeters)
    {
        AddFrame();
        LookAlongOrbit(1);

        // Project the first two degrees of the exact circle from the true camera range.
        camera.transform.position = -rangeMeters * camera.transform.forward;
        const int samples = 256;
        var expected = new Vector2[samples];
        for (int i = 0; i < samples; ++i)
        {
            expected[i] = VisiblePixel(CirclePoint(Step * (i + 1) / samples));
        }

        const double wallRange = 1000; // [m]
        Bodies.SpacecraftLocalViewScale = scale;
        Cameras.DistanceToProjectionWallUnityUnits = wallRange * scale; // [Unity units]
        camera.farClipPlane *= (float)scale;
        camera.gameObject.AddComponent<ZoomController>().PlaceCamera(rangeMeters);
        var planet = CreatePlanet();
        Draw(View.Spacecraft, planet);
        Assert.That(planet.GetRatioProjectionToTrueDistanceFromCam(), Is.GreaterThan(0).And.LessThan(1));
        CheckProjectedArc(expected);

        // Both orbit modes must meet at the spacecraft, including its projected depth.
        double depth = rangeMeters * scale; // [Unity units]
        if (rangeMeters > wallRange)
        {
            depth *= planet.GetRatioProjectionToTrueDistanceFromCam();
        }
        CheckSpacecraftAnchor(depth);

        var chief = MessageList.CurrentMessage.Spacecraft[0].Clone();
        chief.Position[0] += 1000; // [m]
        MessageList.CurrentMessage.Spacecraft.Add(chief);
        Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        Draw(View.Spacecraft);
        CheckSpacecraftAnchor(depth);
    }

    [TestCase(1.0, 30f)]
    [TestCase(1.0, 999f)]
    [TestCase(1.0, 1000f)]
    [TestCase(1.0, 1001f)]
    [TestCase(2.5, 30f)]
    public void ProjectedSmallBodyOccludesBothFarArcs(double scale, float rangeMeters)
    {
        // Use the fixture's gravity with the geometry of the Bennu arrival orbit.
        const double orbitRadius = 1045; // [m]
        const double wallRange = 1000; // [m]
        AddFrame(periapsisKm: orbitRadius / 1000);
        var planet = CreatePlanet();
        planet.planetRadius = 282.5f; // [m]
        Bodies.SpacecraftLocalViewScale = scale;
        Cameras.DistanceToProjectionWallUnityUnits = wallRange * scale; // [Unity units]
        camera.transform.rotation = Quaternion.Euler(-14, 0, 0); // [deg]
        camera.gameObject.AddComponent<ZoomController>().PlaceCamera(rangeMeters);
        Draw(View.Spacecraft, planet);

        double ratio = planet.GetRatioProjectionToTrueDistanceFromCam();
        Assert.Greater(ratio, 1, "The body must be projected farther away than its physical position.");
        CheckSpacecraftAnchor(rangeMeters * scale * (rangeMeters > wallRange ? ratio : 1));

        // The opposite point must stay on its true sightline, behind the projected body.
        Vector3 eye = camera.transform.position;
        Vector3 center = planet.transform.position - eye;
        float radius = planet.transform.localScale.x;
        Vector3 opposite = rangeMeters * camera.transform.forward + (float)(2 * orbitRadius) * Vector3.forward;
        Vector2 expected = VisiblePixel(eye + opposite * (float)scale);
        foreach (Vector3 far in new[] { past.GetPosition(0), future.GetPosition(future.positionCount - 1) })
        {
            Assert.Less(Vector2.Distance(expected, VisiblePixel(far)), 0.5f, "Far arc offset in pixels");
            Vector3 ray = (far - eye).normalized;
            Assert.Less(Vector3.Cross(ray, center).magnitude, radius, "Sightline must intersect the body.");
            Assert.Greater((far - eye).magnitude, Vector3.Dot(ray, center) + radius,
                "Far arc must lie behind the body.");
        }
    }

    [Test]
    public void SmallBodyProjectionPreservesLocalDepthAndOrderingAcrossWall()
    {
        const float range = 900; // [m]
        const float scale = 2.5f; // [Unity units/m]
        AddFrame(periapsisKm: 1.045); // [km]
        Bodies.SpacecraftLocalViewScale = scale;
        Cameras.DistanceToProjectionWallUnityUnits = 1000 * scale; // [Unity units]
        camera.gameObject.AddComponent<ZoomController>().PlaceCamera(range);

        // Record the physical arc before the body is projected. Looking radially
        // inward, distance from the camera increases from the spacecraft to the opposite point.
        Draw(View.Spacecraft);
        var original = new Vector3[future.positionCount];
        future.GetPositions(original);
        var planet = CreatePlanet();
        planet.planetRadius = 282.5f; // [m]
        Draw(View.Spacecraft, planet);

        Vector3 eye = camera.transform.position;
        float projectedCenter = Vector3.Distance(eye, planet.transform.position);
        double trueCenter = projectedCenter / planet.GetRatioProjectionToTrueDistanceFromCam();
        Assert.AreEqual(original.Length, future.positionCount);
        int intermediate = 0;
        float previous = 0; // [Unity units]
        for (int i = 0; i < original.Length; ++i)
        {
            Vector3 point = future.GetPosition(i);
            float distance = Vector3.Distance(eye, original[i]);
            float depth = Vector3.Distance(eye, point);
            Assert.Greater(depth, previous, "Depth must increase along the receding arc.");
            previous = depth;
            if (distance <= Cameras.DistanceToProjectionWallUnityUnits)
            {
                Assert.AreEqual(original[i], point, "Local vertices must stay at physical depth.");
            }
            else if (distance < trueCenter)
            {
                ++intermediate;
                Assert.That(depth, Is.GreaterThan(distance).And.LessThan(projectedCenter));
            }
        }
        Assert.Greater(intermediate, 0, "The arc must sample the transition beyond the wall.");
    }

    private void CheckSpacecraftAnchor(double depth)
    {
        Vector3 split = camera.WorldToScreenPoint(future.GetPosition(0));
        Assert.Less(Vector2.Distance(split, camera.pixelRect.center), 0.5f, "Split offset in pixels");
        Assert.AreEqual(depth, split.z, depth * 1e-3, "Split depth in Unity units");
    }

    private void CheckProjectedArc(Vector2[] expected)
    {
        // Compare each reference pixel to the nearest segment on the rendered future arc.
        var pixels = new Vector2[future.positionCount];
        for (int i = 0; i < pixels.Length; ++i)
        {
            Vector3 pixel = camera.WorldToScreenPoint(future.GetPosition(i));
            Assert.That(pixel.z, Is.InRange(camera.nearClipPlane, camera.farClipPlane));
            pixels[i] = pixel;
        }
        float worstError = 0; // [pixels]
        foreach (Vector2 point in expected)
        {
            float nearest = float.PositiveInfinity;
            for (int i = 1; i < pixels.Length; ++i)
            {
                nearest = Mathf.Min(nearest, DistanceToSegment(point, pixels[i - 1], pixels[i]));
            }
            worstError = Mathf.Max(worstError, nearest);
        }
        Assert.Less(worstError, 0.5f, "Maximum projected error in pixels");
    }

    private PlanetController CreatePlanet()
    {
        // Initialize the real planet separately from the stationary test root.
        Bodies.CelestialBodiesList.Clear();
        var template = Resources.Load<GameObject>("Prefabs/CelestialBodyTemplate");
        var planet = Object.Instantiate(template, earth.transform).GetComponent<PlanetController>();
        planet.gameObject.SetActive(false);
        camera.tag = "MainCamera";
        camera.enabled = true;
        planet.InitializeCelestialBody(0, "earth", isCustom: false, inTestMode: true);
        camera.enabled = false;
        return planet;
    }

    private static Vector3 CirclePoint(double angle)
    {
        const double radius = Periapsis * 1000; // [m]
        return new Vector3((float)(radius * Math.Sin(angle)), 0, (float)(radius * (1 - Math.Cos(angle))));
    }

    private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        Vector2 chord = b - a;
        float t = chord.sqrMagnitude > 0 ? Mathf.Clamp01(Vector2.Dot(point - a, chord) / chord.sqrMagnitude) : 0;
        return Vector2.Distance(point, a + t * chord);
    }

    private Vector2 VisiblePixel(Vector3 point)
    {
        Vector3 pixel = camera.WorldToScreenPoint(point);
        Assert.That(pixel.z, Is.InRange(camera.nearClipPlane, camera.farClipPlane));
        Assert.IsTrue(camera.pixelRect.Contains((Vector2)pixel), $"Off-screen projection {pixel}");
        return pixel;
    }

    private void DrawAndCheckUniformCircle(View view)
    {
        double metersPerUnit = view == View.Planet ? Bodies.LocalPlanetViewScale : Bodies.HelioCenteredViewScale;
        float centerZ = view == View.Planet ? 0 : (float)(-EarthX / metersPerUnit);
        float radius = (float)(Periapsis * 1000 / metersPerUnit);

        // Choose a visible, oblique arc that would trigger refinement if the camera were passed to the sampler.
        camera.transform.position = new Vector3(0, radius, centerZ - radius);
        camera.transform.forward = new Vector3(0, -1, 1);
        camera.nearClipPlane = radius / 4; // [Unity units]
        Draw(view);
        CheckUniformArc(past, -Segments / 2, centerZ, radius);
        CheckUniformArc(future, 0, centerZ, radius);
    }

    private static void CheckUniformArc(LineRenderer line, int firstStep, float centerZ, float radius)
    {
        Assert.AreEqual(Segments / 2 + 1, line.positionCount);
        for (int i = 0; i < line.positionCount; ++i)
        {
            double angle = (firstStep + i) * Step; // [rad]
            var expected = new Vector3((float)(radius * Math.Sin(angle)), 0, centerZ - (float)(radius * Math.Cos(angle)));
            Assert.Less(Vector3.Distance(expected, line.GetPosition(i)), 2e-5f, $"Vertex {i} at {angle} rad");
        }
    }

    [Test]
    public void PlanetViewUsesUniformAnglesAroundEarth()
    {
        AddFrame(earthX: EarthX);
        DrawAndCheckUniformCircle(View.Planet);
    }

    [Test]
    public void SolarSystemViewUsesUniformAnglesAroundScaledEarthPosition()
    {
        AddFrame(earthX: EarthX);
        DrawAndCheckUniformCircle(View.SolarSystem);
    }

    [Test]
    public void SwitchingViewsRebuildsBothArcsAndKeepsSplitAtSpacecraft()
    {
        AddFrame();
        DrawAndCheckUniformCircle(View.Planet);
        LookAlongOrbit(-1);
        Draw(View.Spacecraft);
        Assert.Greater(past.positionCount, Segments / 2 + 1);
        Assert.Less(future.GetPosition(0).magnitude, 1e-4f); // [m]
        DrawAndCheckUniformCircle(View.Planet);
    }

    [Test]
    public void InboundOpenOrbitsStayOnPhysicalBranchAndSplitAtSpacecraft()
    {
        var range = PersistentUserSettings.persistentSettingsFromLastSave.OsculatingOrbitLineRange;
        range[0] = -360; // [deg]
        range[1] = 360; // [deg]
        orbit.UpdateOrbitLineSegmentCountAndOrbitRange();
        const double inbound = -Math.PI / 3; // [rad]
        foreach (double e in new[] { 1.5, 1.0 })
        {
            AddFrame(e, inbound);
            Draw(View.Planet);
            double limit = 0.99 * Math.Acos(-1 / e); // [rad]
            double p = Periapsis * 1000 * (1 + e) / Bodies.LocalPlanetViewScale; // [Unity units]
            Assert.AreEqual(-limit, Anomaly(past.GetPosition(0)), 1e-6, $"Past limit for e={e}");
            Assert.AreEqual(inbound, Anomaly(future.GetPosition(0)), 1e-6, $"Split for e={e}");
            Assert.AreEqual(limit, Anomaly(future.GetPosition(future.positionCount - 1)), 1e-6, $"Future limit for e={e}");
            foreach (var line in new[] { past, future })
            {
                double previous = -Math.PI; // [rad]
                for (int i = 0; i < line.positionCount; ++i)
                {
                    Vector3 point = line.GetPosition(i);
                    double angle = Anomaly(point); // [rad]
                    Assert.Greater(angle, previous, $"Vertex {i} for e={e}");
                    double radius = p / (1 + e * Math.Cos(angle)); // [Unity units]
                    Assert.AreEqual(radius, point.magnitude, 2e-6 * radius, $"Radius at vertex {i} for e={e}");
                    previous = angle;
                }
            }
        }
    }

    private static double Anomaly(Vector3 point) => Math.Atan2(point.x, -point.z);

    [Test]
    public void OrbitalElementSnapshotSurvivesNextFrame()
    {
        AddFrame(0.1);
        Draw(View.Planet);
        var first = orbit.GetOrbitalElements();
        AddFrame(0.4);
        Draw(View.Planet);
        Assert.AreEqual(0.1, first[1], 1e-12);
        Assert.AreEqual(0.4, orbit.GetOrbitalElements()[1], 1e-12);
    }

    [TestCase(false, TestName = "OsculatingAllocationUniformPlanetView")]
    [TestCase(true, TestName = "OsculatingAllocationAdaptiveSpacecraftView")]
    public void RedrawReusesOrbitStorage(bool adaptive)
    {
        AddFrame(earthX: EarthX);
        LookAlongOrbit(1);
        Draw(adaptive ? View.Spacecraft : View.Planet);
        int count = future.positionCount;
        if (adaptive) Assert.Greater(count, Segments / 2 + 1);

        AllocationAssert.NoManagedAllocations(updateOrbit);
        Assert.AreEqual(count, future.positionCount);
        Assert.AreEqual(past.GetPosition(past.positionCount - 1), future.GetPosition(0));
    }

    [Test]
    public void OsculatingAllocationShorterArcUsesOnlyCurrentVertices()
    {
        AddFrame();
        LookAlongOrbit(1);
        Draw(View.Spacecraft);
        Assert.Greater(future.positionCount, Segments / 2 + 1);

        // Switching to uniform sampling shortens the arc without changing resolution.
        Bodies.ViewIsSpacecraftLocal = false;
        Cameras.CameraTargetIsSpacecraftOrEffector = false;
        Cameras.CameraTarget = earth;
        Cameras.CameraTargetName = earth.name;
        AllocationAssert.NoManagedAllocations(updateOrbit);
        float radius = (float)(Periapsis * 1000 / Bodies.LocalPlanetViewScale);
        CheckUniformArc(past, -Segments / 2, 0, radius);
        CheckUniformArc(future, 0, 0, radius);
    }

    [TestCase(1, TestName = "OsculatingAllocationHillFrame")]
    [TestCase(2, TestName = "OsculatingAllocationVelocityFrame")]
    public void RelativeRedrawUsesCurrentInclinedDeputyWithoutAllocating(int mode)
    {
        int previousMode = Settings.SpacecraftRelativeOrbitMode;
        try
        {
            const double e = 0.2;
            AddFrame(e, earthX: EarthX);
            var deputy = MessageList.CurrentMessage.Spacecraft[0];
            MessageList.CurrentMessage.Spacecraft.Add(deputy.Clone());
            Settings.ChiefSpacecraftIndex = 1;
            Settings.SpacecraftRelativeOsculatingOrbits = true;
            Settings.SpacecraftRelativeOrbitMode = mode;
            Draw(View.Planet);

            // Rotate just the deputy orbit 90 degrees about the periapsis axis.
            deputy.Velocity[2] = deputy.Velocity[1];
            deputy.Velocity[1] = 0;
            AllocationAssert.NoManagedAllocations(updateOrbit);

            // Both start at periapsis with the chief frame aligned to the inertial axes.
            // At 90 degrees true anomaly the deputy minus chief position is (0, -p, p).
            double r = Periapsis * 1000 / Bodies.LocalPlanetViewScale; // [Unity units]
            double p = r * (1 + e); // [Unity units]
            double tilt = mode == 1 ? 0 : Math.Atan(e); // [rad]
            var expected = new Vector3((float)(-p * Math.Sin(tilt)), (float)p, (float)(p * Math.Cos(tilt) - r));
            Assert.Less(Vector3.Distance(expected, future.GetPosition(Segments / 4)), 2e-5f);
            Assert.AreEqual(past.GetPosition(past.positionCount - 1), future.GetPosition(0));
        }
        finally
        {
            Settings.SpacecraftRelativeOrbitMode = previousMode;
        }
    }

    [TestCase(1.001, 0.01)]
    [TestCase(3.0, -3.0)]
    public void HyperbolicDeputyRecoversKnownAnomaly(double eccentricity, double anomaly)
    {
        double mean = eccentricity * Math.Sinh(anomaly) - anomaly;
        double recovered = OrbitalMotion.MeanAnomalyToHyperbolicAnomaly(mean, eccentricity);
        Assert.AreEqual(anomaly, recovered, 1e-11); // [rad]
    }

    [TestCase(1, TestName = "MeterSeparationInHillFrame")]
    [TestCase(2, TestName = "MeterSeparationInVelocityFrame")]
    public void CloseDeputyKeepsAlongTrackSeparation(int mode)
    {
        const double e = 0.2;
        AddFrame(e);
        var fleet = MessageList.CurrentMessage.Spacecraft;
        var deputy = fleet[0];
        fleet.Add(deputy.Clone());
        Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        Settings.SpacecraftRelativeOrbitMode = mode;
        Draw(View.Planet);

        // Rotate the deputy's orbit about +Z by one meter at periapsis.
        const double separation = 1; // [m]
        double angle = separation / (Periapsis * 1000); // [rad]
        double speed = deputy.Velocity[1]; // [m/s]
        deputy.Position[0] = Periapsis * 1000 * Math.Cos(angle);
        deputy.Position[1] = Periapsis * 1000 * Math.Sin(angle);
        deputy.Velocity[0] = -speed * Math.Sin(angle);
        deputy.Velocity[1] = speed * Math.Cos(angle);
        AllocationAssert.NoManagedAllocations(updateOrbit);

        // Unity X is the initial transverse direction. At +/- 90 degrees the
        // separation scales with radius and projects onto the tilted velocity axis.
        double scale = Bodies.LocalPlanetViewScale; // [m/Unity unit]
        double tilt = mode == 1 ? 0 : Math.Atan(e); // [rad]
        double expected = separation * (1 + e) * Math.Cos(tilt); // [m]
        Assert.AreEqual(separation, future.GetPosition(0).x * scale, 1e-5); // [m]
        Assert.AreEqual(expected, past.GetPosition(Segments / 4).x * scale, 1e-5); // [m]
        Assert.AreEqual(expected, future.GetPosition(Segments / 4).x * scale, 1e-5); // [m]
    }

    [Test]
    public void NearEscapeDeputyKeepsMeasuredSeparationAtEpoch()
    {
        SetUpFormation(0);
        var deputy = MessageList.CurrentMessage.Spacecraft[0];
        const double e = 0.99999999;
        const double f = -0.4; // [rad]
        const double separation = 1; // [m]
        double p = Periapsis * (1 + e * Math.Cos(f)); // [km]
        double speed = 1000 * Math.Sqrt(Bodies.GetMu(earth.name) / p); // [m/s]
        deputy.Position[1] = separation;
        deputy.Velocity[0] = speed * e * Math.Sin(f);
        deputy.Velocity[1] = speed * (1 + e * Math.Cos(f));
        deputy.Velocity[2] = 0;
        updateOrbit();

        Assert.AreEqual(separation, future.GetPosition(0).x * Bodies.LocalPlanetViewScale, 1e-5); // [m]
        Assert.AreEqual(future.GetPosition(0), past.GetPosition(past.positionCount - 1));
    }

    [TestCase(0.0, 4)]
    [TestCase(0.92, -3)]
    [TestCase(0.99999, 0)]
    [TestCase(1.0, 0)]
    [TestCase(1.001, 0)]
    [TestCase(1.5, 0)]
    public void InclinedDeputyMatchesTrueAnomalyGeometry(double eccentricity, int revolutions)
    {
        const double initial = -0.45; // [rad]
        double mu = Bodies.GetMu(earth.name); // [km^3/s^2]
        double e = eccentricity;
        double a = e == 1 ? 0 : Periapsis / (1 - e); // [km]
        // Nonzero inclination, node and argument of periapsis exercise both orbital axes.
        double wrapped = e < 1 ? initial + 2 * Math.PI : initial; // [rad]
        double[] elements = { a, e, 0.7, 1.1, 0.35, wrapped, 0, 0, Periapsis, 0 }; // [km, rad]
        var deputy = new OrbitalMotion.PropagatedOrbit(elements, mu);
        foreach (double f in new[] { -1.2, initial, 0.0, 1.4 }) // [rad]
        {
            double dt = TimeFromPeriapsis(f, revolutions) - TimeFromPeriapsis(initial, 0); // [s]
            var actual = deputy.PositionAt(dt);
            double[] reference = OrbitalMotion.elem2pos(f, elements);
            var expected = new double3(reference[0], reference[1], reference[2]);
            Assert.Less(math.distance(actual, expected), 1e-6, $"Position error in km at {f} rad");
        }

        // Derive flight time from true anomaly without using the propagation solvers.
        double TimeFromPeriapsis(double f, int turns)
        {
            if (e == 1)
            {
                double d = Math.Sin(f) / (1 + Math.Cos(f));
                return Math.Sqrt(2 * Math.Pow(Periapsis, 3) / mu) * (d + d * d * d / 3);
            }
            double scale = Math.Sqrt(Math.Abs(a * a * a) / mu); // [s]
            if (e < 1)
            {
                double E = Math.Atan2(Math.Sqrt(1 - e * e) * Math.Sin(f), e + Math.Cos(f)); // [rad]
                return scale * (E - e * Math.Sin(E) + turns * 2 * Math.PI);
            }
            double sinhH = Math.Sqrt(e * e - 1) * Math.Sin(f) / (1 + e * Math.Cos(f));
            return scale * (e * sinhH - Math.Asinh(sinhH));
        }
    }

    private void SetUpFormation(double eccentricity = 0.2)
    {
        AddFrame(eccentricity);
        var fleet = MessageList.CurrentMessage.Spacecraft;
        var chief = fleet[0].Clone();
        fleet.Add(chief);

        // One deputy has a rotated periapsis. The other has a polar orbit.
        var other = chief.Clone();
        other.Position[1] = other.Position[0];
        other.Position[0] = 0;
        other.Velocity[0] = -other.Velocity[1];
        other.Velocity[1] = 0;
        fleet.Add(other);
        fleet[0].Velocity[2] = fleet[0].Velocity[1];
        fleet[0].Velocity[1] = 0;
        Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOrbitMode = 1;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        Draw(View.Planet);
    }

    private OsculatingOrbitLine SecondDeputy()
    {
        var template = Resources.Load<GameObject>("Prefabs/OrbitLineTemplate");
        var line = Object.Instantiate(template, earth.transform).GetComponent<OsculatingOrbitLine>();
        line.bodyIndex = 2;
        line.isSpacecraft = true;
        line.UpdateOrbitLineSegmentCountAndOrbitRange();
        return line;
    }

    [TestCase(0.2)]
    [TestCase(1.5)]
    public void SharedChiefNeedsNoAdditionalSampleStoragePerDeputy(double eccentricity)
    {
        SetUpFormation(eccentricity);
        var other = SecondDeputy();
        // Only the first line should have to allocate chief samples.
        AllocationAssert.NoManagedAllocations(() => other.CalculateChiefSpacecraftPositionsAndVelocities());
    }

    [TestCase(0.2, 1)]
    [TestCase(1.5, 2)]
    public void SharedChiefPropagatesOnceAcrossDeputiesAndCameraChanges(double eccentricity, int mode)
    {
        SetUpFormation(eccentricity);
        var other = SecondDeputy();
        Action updateOther = other.LateUpdate;
        Settings.SpacecraftRelativeOrbitMode = mode;
        // Change the chief velocity in place without changing the message or frame number.
        MessageList.CurrentMessage.Spacecraft[1].Velocity[1] *= 1.01;

        var recorder = UnityEngine.Profiling.Recorder.Get("Vizard.PropagateChiefOrbit");
        Assert.IsTrue(recorder.isValid);
        recorder.enabled = false;
        recorder.FilterToCurrentThread();
        try
        {
            recorder.enabled = true;
            updateOther();
            updateOrbit();
            Bodies.LocalPlanetViewScale *= 2;
            updateOrbit();
        }
        finally
        {
            recorder.enabled = false;
            recorder.CollectFromAllThreads();
        }
        Assert.AreEqual(1, recorder.sampleBlockCount, "One propagation for the changed chief");
        float radius = (float)(Periapsis * 1000 / Bodies.LocalPlanetViewScale);
        Assert.Less(Vector3.Distance(radius * Vector3.back, future.GetPosition(0)), 2e-5f);
        var otherArc = other.osculatingOrbitLinePlotter.oscOrbitFutureLineRenderer;
        Assert.Less(Vector3.Distance(2 * radius * Vector3.right, otherArc.GetPosition(0)), 2e-5f);
    }

    [Test]
    public void SharedChiefRecomputesAxesWhenModeChanges()
    {
        SetUpFormation();
        int quarter = Segments / 4;
        Vector3 hill = future.GetPosition(quarter);
        Settings.SpacecraftRelativeOrbitMode = 2;
        AllocationAssert.NoManagedAllocations(updateOrbit);
        // The velocity frame is tilted by atan(e) at 90 degrees true anomaly.
        double p = 1.2 * Periapsis * 1000 / Bodies.LocalPlanetViewScale; // [Unity units]
        Assert.AreEqual(-p * Math.Sin(Math.Atan(0.2)), future.GetPosition(quarter).x, 2e-5);
        Settings.SpacecraftRelativeOrbitMode = 1;
        updateOrbit();
        Assert.AreEqual(hill, future.GetPosition(quarter));
    }

    [Test]
    public void SharedChiefFollowsNewChiefAndInPlaceStateChanges()
    {
        SetUpFormation();
        var fleet = MessageList.CurrentMessage.Spacecraft;
        Vector3 original = future.GetPosition(Segments / 4);
        // Turning the chief's orbit to coincide with the deputy collapses their separation.
        fleet[1].Velocity[2] = fleet[1].Velocity[1];
        fleet[1].Velocity[1] = 0;
        updateOrbit();
        Assert.Less(Vector3.Distance(future.GetPosition(0), future.GetPosition(Segments / 4)), 2e-5f);

        Settings.ChiefSpacecraftIndex = 2;
        updateOrbit();
        float radius = (float)(Periapsis * 1000 / Bodies.LocalPlanetViewScale);
        Assert.Less(Vector3.Distance(radius * Vector3.back, future.GetPosition(0)), 2e-5f);
        Assert.Greater(Vector3.Distance(original, future.GetPosition(Segments / 4)), 1f);

        // The chief moves while the deputy and camera target stay fixed.
        fleet[2].Position[1] += 100000; // [m]
        updateOrbit();
        Assert.Less(Vector3.Distance(radius * Vector3.back, future.GetPosition(0)), 2e-5f);
    }

    [Test]
    public void SharedChiefResamplesShiftedRangeAndNewResolution()
    {
        SetUpFormation();
        Vector3 quarter = future.GetPosition(Segments / 4);
        var settings = PersistentUserSettings.persistentSettingsFromLastSave;
        // Shift the split without changing the number of vertices.
        settings.OsculatingOrbitLineRange[0] = -90; // [deg]
        settings.OsculatingOrbitLineRange[1] = 270; // [deg]
        orbit.UpdateOrbitLineSegmentCountAndOrbitRange();
        updateOrbit();
        Assert.AreEqual(Segments / 4 + 1, past.positionCount);
        Assert.Less(Vector3.Distance(quarter, future.GetPosition(Segments / 4)), 2e-5f);

        settings.OrbitLineSegments = 2 * Segments;
        orbit.UpdateOrbitLineSegmentCountAndOrbitRange();
        updateOrbit();
        Assert.AreEqual(Segments / 2 + 1, past.positionCount);
        Assert.Less(Vector3.Distance(quarter, future.GetPosition(Segments / 2)), 2e-5f);
    }

    [Test]
    public void SharedChiefUsesParentMotionAtUnchangedPlaybackIndex()
    {
        SetUpFormation();
        var message = MessageList.CurrentMessage;
        // Co-located spacecraft must stay together when the parent's velocity changes.
        message.Spacecraft[0].Velocity[1] = message.Spacecraft[1].Velocity[1];
        message.Spacecraft[0].Velocity[2] = 0;
        updateOrbit();
        int index = MessageList.CurrentIndex;
        message.CelestialBodies[0].Velocity[1] = 500; // [m/s]
        AllocationAssert.NoManagedAllocations(updateOrbit);
        Assert.AreEqual(index, MessageList.CurrentIndex);
        Assert.Less(Vector3.Distance(future.GetPosition(0), future.GetPosition(Segments / 4)), 2e-5f);
    }

    [Test]
    public void SharedChiefRebuildsWhenNewParentHasSameIndex()
    {
        SetUpFormation();
        // A replacement scene can have identical state vectors and indices but different gravity.
        var venus = new GameObject("Venus");
        venus.transform.SetParent(earth.transform);
        double mu = Bodies.GetMu(venus.name); // [km^3/s^2]
        venus.AddComponent<PlanetController>().mu = (float)mu;
        Bodies.CelestialBodiesList[0] = venus;
        MessageList.CurrentMessage.CelestialBodies[0].BodyName = venus.name;
        Cameras.CameraTarget = venus;
        Cameras.CameraTargetName = venus.name;
        updateOrbit();

        // The two orbits still share their periapsis speed, so both reach 90 degrees together.
        double speed = MessageList.CurrentMessage.Spacecraft[1].Velocity[1] / 1000; // [km/s]
        double p = Periapsis * Periapsis * speed * speed / mu; // [km]
        Assert.AreEqual(p * 1000 / Bodies.LocalPlanetViewScale, future.GetPosition(Segments / 4).y, 2e-5);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RepeatedFramesSkipElementsAndOrbitGeometry(bool paused)
    {
        AddFrame(earthX: EarthX);
        LookAlongOrbit(1);
        MessageList.PlaybackPaused = paused;
        Draw(View.Spacecraft);
        AssertProfilerSamples("Vizard.OsculatingElements", 0, updateOrbit);
        AssertProfilerSamples("Vizard.RedrawOsculatingOrbit", 0, updateOrbit);
        AllocationAssert.NoManagedAllocations(updateOrbit);

        // Replace the physical state without advancing the selected playback index.
        MessageList.CurrentMessage.Spacecraft[0].Velocity[1] *= 1.01;
        AssertProfilerSamples("Vizard.OsculatingElements", 1, updateOrbit);
        Assert.AreEqual(0.0201, orbit.GetOrbitalElements()[1], 1e-9);
        AssertProfilerSamples("Vizard.RedrawOsculatingOrbit", 0, updateOrbit);
    }

    [Test]
    public void AdaptiveSegmentsShareProjectedEndpointsAcrossBothArcs()
    {
        AddFrame();
        LookAlongOrbit(1);
        Draw(View.Spacecraft);
        var sampler = new OsculatingOrbitSampler();
        var center = new double3(0, 0, Periapsis * 1000); // [m]
        int split = sampler.Sample(orbit.GetOrbitalElements(), center, 1000, -Math.PI, Math.PI, Segments, camera);
        Assert.Greater(sampler.PointCount, Segments + 1);
        Assert.Less(sampler.Vertices[split].magnitude, 1e-6f); // [m] roundoff from state to elements
        // Each final vertex plus at most one rejected midpoint per final segment.
        Assert.That(sampler.ClipEvaluations, Is.InRange(sampler.PointCount, 2 * sampler.PointCount - 1));
    }

    [Test]
    public void CameraMoveReusesBaseMidpointsAndRechecksSubdivision()
    {
        AddFrame();
        LookAlongOrbit(1);
        Draw(View.Spacecraft);
        var elements = orbit.GetOrbitalElements();
        var center = new double3(0, 0, Periapsis * 1000); // [m]
        var sampler = new OsculatingOrbitSampler();
        int split = sampler.Sample(elements, center, 1000, -Math.PI, Math.PI, Segments, camera);
        Assert.AreEqual(Segments, sampler.BaseMidpointEvaluations);

        LookAlongOrbit(-1);
        int moved = sampler.Sample(elements, center, 1000, -Math.PI, Math.PI, Segments, camera, reuseSamples: true);
        Assert.AreNotEqual(split, moved);
        Assert.AreEqual(0, sampler.BaseMidpointEvaluations);
        CheckAgainstFreshSampler(sampler, moved, elements, center, 1000, Math.PI, Segments);
        LookAlongOrbit(1);
        AllocationAssert.NoManagedAllocations(() =>
            sampler.Sample(elements, center, 1000, -Math.PI, Math.PI, Segments, camera, reuseSamples: true));
    }

    [Test]
    public void PlanetViewStateChangeInvalidatesSpacecraftMidpoints()
    {
        AddFrame();
        LookAlongOrbit(1);
        Draw(View.Spacecraft);
        var center = new double3(0, 0, Periapsis * 1000); // [m]
        var sampler = new OsculatingOrbitSampler();
        sampler.Sample(orbit.GetOrbitalElements(), center, 1000, -Math.PI, Math.PI, Segments, camera);

        AddFrame(eccentricity: 0.65);
        Draw(View.Planet);
        var elements = orbit.GetOrbitalElements();
        sampler.Sample(elements, double3.zero, 1, -Math.PI, Math.PI, Segments, null);
        Assert.AreEqual(0, sampler.ClipEvaluations);
        Assert.AreEqual(0, sampler.BaseMidpointEvaluations);
        int split = sampler.Sample(elements, center, 1000, -Math.PI, Math.PI, Segments, camera, reuseSamples: true);
        Assert.AreEqual(Segments, sampler.BaseMidpointEvaluations);
        CheckAgainstFreshSampler(sampler, split, elements, center, 1000, Math.PI, Segments);
    }

    [Test]
    public void ZoomOutCompletesMidpointsAfterSubdivisionLimit()
    {
        AddFrame();
        Draw(View.Planet);
        var elements = orbit.GetOrbitalElements();
        var sampler = new OsculatingOrbitSampler();
        const int segments = 40;
        const double extent = 4 * Math.PI; // [rad]
        // Four revolutions seen face-on use up the extra vertices before the final arc.
        camera.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
        camera.transform.position = Vector3.up * (float)(2 * Periapsis); // [km]
        sampler.Sample(elements, double3.zero, 1, -extent, extent, segments, camera);
        int sampled = sampler.BaseMidpointEvaluations;
        Assert.That(sampled, Is.InRange(1, segments - 1));

        camera.transform.position = Vector3.up * (float)(100 * Periapsis); // [km]
        int split = sampler.Sample(elements, double3.zero, 1, -extent, extent, segments, camera, reuseSamples: true);
        Assert.AreEqual(segments - sampled, sampler.BaseMidpointEvaluations);
        CheckAgainstFreshSampler(sampler, split, elements, double3.zero, 1, extent, segments);
    }

    private void CheckAgainstFreshSampler(OsculatingOrbitSampler sampler, int split, double[] elements,
        double3 center, double scale, double extent, int segments)
    {
        var fresh = new OsculatingOrbitSampler();
        int expected = fresh.Sample(elements, center, scale, -extent, extent, segments, camera);
        Assert.AreEqual(expected, split);
        Assert.AreEqual(fresh.PointCount, sampler.PointCount);
        for (int i = 0; i < fresh.PointCount; i++)
            Assert.AreEqual(fresh.Vertices[i], sampler.Vertices[i], $"Vertex {i}");
    }

    [Test]
    public void AdaptiveSamplingTracksCameraAndViewportWithoutRecomputingElements()
    {
        AddFrame();
        LookAlongOrbit(1);
        Draw(View.Spacecraft);
        int count = future.positionCount;
        LookAlongOrbit(-1);
        AssertProfilerSamples("Vizard.OsculatingElements", 0, updateOrbit);
        Assert.AreNotEqual(count, future.positionCount);
        camera.fieldOfView = 35; // [deg]
        AssertProfilerSamples("Vizard.RedrawOsculatingOrbit", 1, updateOrbit);
        camera.rect = new Rect(0, 0, 0.5f, 0.5f);
        AssertProfilerSamples("Vizard.RedrawOsculatingOrbit", 1, updateOrbit);
        AssertProfilerSamples("Vizard.RedrawOsculatingOrbit", 0, updateOrbit);
    }

    [Test]
    public void DeputyReprojectsCachedOffsetsAndReactsToChiefEdits()
    {
        SetUpFormation();
        int quarter = Segments / 4;
        Vector3 point = future.GetPosition(quarter);
        Bodies.LocalPlanetViewScale *= 2;
        AssertProfilerSamples("Vizard.PropagateDeputyOrbit", 0, updateOrbit);
        Assert.AreEqual(point * 0.5f, future.GetPosition(quarter));
        AssertProfilerSamples("Vizard.RedrawOsculatingOrbit", 0, updateOrbit);
        MessageList.CurrentMessage.Spacecraft[1].Velocity[1] *= 1.01;
        AssertProfilerSamples("Vizard.PropagateDeputyOrbit", 1, updateOrbit);
        Assert.AreNotEqual(point * 0.5f, future.GetPosition(quarter));
    }

    [Test]
    public void ColorAndRendererChangesReuseCurrentOrbitVertices()
    {
        AddFrame();
        Draw(View.Planet);
        var plotter = orbit.osculatingOrbitLinePlotter;
        Vector3 last = future.GetPosition(Segments / 2);
        MessageList.CurrentMessage.Spacecraft[0].OscOrbitLineColor.Add(new[] { 255, 0, 0 });
        AssertProfilerSamples("Vizard.RedrawOsculatingOrbit", 0, updateOrbit);
        Assert.AreEqual(1f, future.startColor.r);
        Assert.AreEqual(0f, future.startColor.g);
        plotter.UpdateLinePlotters(true, false);
        updateOrbit();
        Assert.Zero(future.positionCount);
        plotter.UpdateLinePlotters(true, true);
        AssertProfilerSamples("Vizard.RedrawOsculatingOrbit", 0, updateOrbit);
        Assert.AreEqual(last, future.GetPosition(Segments / 2));
    }

    [Test]
    public void OrbitSelectionHidesBothArcsAndFollowsTheCurrentSample()
    {
        AddFrame();
        Draw(View.Planet);
        AddFrame(anomaly: 0.5); // [rad]
        MessageList.CurrentMessage.Spacecraft[0].ShowOsculatingOrbitLine = -1;
        updateOrbit();
        Assert.IsFalse(past.enabled || future.enabled);
        MessageList.SetNextIndex(0);
        Draw(View.Planet);
        MessageList.SetNextIndex(1);
        updateOrbit();
        Assert.IsFalse(past.enabled || future.enabled);
        MessageList.CurrentMessage.Spacecraft[0].ShowOsculatingOrbitLine = 1;
        Draw(View.Planet);
    }

    [Test]
    public void HiddenOrbitCatchesUpAfterGroundTrackAdvances()
    {
        bool previous = Settings.OsculatingGroundTrackOn;
        try
        {
            AddFrame();
            Draw(View.Planet);
            Settings.OsculatingOrbitLinesVisible = false;
            Settings.OsculatingGroundTrackOn = true;
            var range = PersistentUserSettings.persistentSettingsFromLastSave.OsculatingGroundTrackRange;
            range.Add(new[] { -180, 180 }); // [deg]
            var track = orbit.groundTrackOsculating;
            track.InitializeGroundTrackLine(0, 0, orbit);
            AddFrame(anomaly: Math.PI / 2);
            updateOrbit();
            Assert.Greater(track.markerSphere.transform.localPosition.x, 0.99f); // [body radii]
            Settings.OsculatingOrbitLinesVisible = true;
            AssertProfilerSamples("Vizard.OsculatingElements", 0, updateOrbit);
            float radius = (float)(Periapsis * 1000 / Bodies.LocalPlanetViewScale);
            Assert.Less(Vector3.Distance(Vector3.right * radius, future.GetPosition(0)), 1e-5f);
        }
        finally
        {
            Settings.OsculatingGroundTrackOn = previous;
        }
    }

    [TestCase(1)]
    [TestCase(2)]
    public void ChiefRelativeOriginFollowsSpacecraftAcrossViews(int mode)
    {
        AddFrame(0.2, earthX: EarthX);
        var fleet = MessageList.CurrentMessage.Spacecraft;
        var chief = fleet[0].Clone();
        chief.Position[1] += 200; // [m]
        fleet.Add(chief);
        Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        Settings.SpacecraftRelativeOrbitMode = mode;
        Draw(View.Planet);
        double local = -Periapsis * 1000.0 / Bodies.LocalPlanetViewScale;
        Assert.AreEqual(local, future.GetPosition(0).z, 1e-4);
        Draw(View.SolarSystem);
        Assert.AreEqual(-fleet[0].Position[0] / Bodies.HelioCenteredViewScale, future.GetPosition(0).z, 1e-5);
        Draw(View.Planet);
        Assert.AreEqual(local, future.GetPosition(0).z, 1e-4);
    }

    [TestCase(1)]
    [TestCase(2)]
    public void DifferentPrimaryFallsBackToOrdinaryOrbitUntilReunited(int mode)
    {
        AddFrame(0.1);
        var moon = new GameObject("Moon");
        moon.transform.SetParent(earth.transform);
        Bodies.CelestialBodiesList.Add(moon);
        moon.AddComponent<PlanetController>().mu = Bodies.GetMu(moon.name);
        var message = MessageList.CurrentMessage;
        var body = message.CelestialBodies[0].Clone();
        body.BodyName = moon.name;
        body.Position[0] = 384400000; // [m]
        message.CelestialBodies.Add(body);
        var fleet = message.Spacecraft;
        var chief = fleet[0].Clone();
        chief.Position[0] = body.Position[0] + 2000000; // [m]
        chief.Velocity[1] = 1000.0 * Math.Sqrt(Bodies.GetMu(moon.name) / 2000.0); // [m/s]
        fleet.Add(chief);
        Draw(View.Planet);
        var epoch = future.GetPosition(0);
        var advanced = future.GetPosition(5);
        Assert.AreEqual(0, orbit.parentBodyIndex);
        Assert.AreEqual(1, OrbitVectorMath.FindPrimaryBody(1, true)[0]);
        Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOrbitMode = mode;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        string previous = Settings.ConsoleMsgText;
        try
        {
            Settings.ConsoleMsgText = "";
            Draw(View.Planet);
            Assert.AreEqual(epoch, future.GetPosition(0));
            Assert.AreEqual(advanced, future.GetPosition(5));
            string warning = Settings.ConsoleMsgText;
            StringAssert.Contains("different primary", warning);
            Draw(View.Planet);
            Assert.AreEqual(warning, Settings.ConsoleMsgText);

            fleet[1] = fleet[0].Clone();
            Draw(View.Planet);
            Assert.Less(Vector3.Distance(epoch, future.GetPosition(5)), 1e-4f);
            fleet[1] = chief;
            Draw(View.Planet);
            Assert.AreEqual(advanced, future.GetPosition(5));
            Assert.AreNotEqual(warning, Settings.ConsoleMsgText);
        }
        finally
        {
            Settings.ConsoleMsgText = previous;
        }
    }

    [TestCase(-1.0, 1)]
    [TestCase(1.0, 1)]
    [TestCase(-1.0, 2)]
    [TestCase(1.0, 2)]
    public void IdenticalParabolicDeputiesStayWithChief(double anomaly, int mode)
    {
        AddFrame(1.0, anomaly);
        var fleet = MessageList.CurrentMessage.Spacecraft;
        fleet.Add(fleet[0].Clone());
        Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        Settings.SpacecraftRelativeOrbitMode = mode;
        Draw(View.Planet);
        Assert.AreEqual(0, orbit.GetOrbitalElements()[0]);
        var epoch = future.GetPosition(0);
        foreach (var arc in new[] { past, future })
            for (int i = 0; i < arc.positionCount; i++)
                Assert.Less(Vector3.Distance(epoch, arc.GetPosition(i)), 1e-4f, $"Vertex {i}");
    }

    [TestCase(1)]
    [TestCase(2)]
    public void RadialChiefUsesOrdinaryOrbitUntilThePlaneIsDefined(int mode)
    {
        AddFrame();
        var fleet = MessageList.CurrentMessage.Spacecraft;
        var chief = fleet[0].Clone();
        chief.Velocity[0] = -1; // [m/s]
        chief.Velocity[1] = 0;
        fleet.Add(chief);
        Draw(View.Planet);
        var expected = future.GetPosition(5);
        Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        Settings.SpacecraftRelativeOrbitMode = mode;
        var previous = Settings.ConsoleMsgText;
        try
        {
            Draw(View.Planet);
            Assert.AreEqual(expected, future.GetPosition(5));
            fleet[1] = fleet[0].Clone();
            Draw(View.Planet);
            Assert.Less(Vector3.Distance(future.GetPosition(0), future.GetPosition(5)), 1e-4f);
        }
        finally { Settings.ConsoleMsgText = previous; }
    }

    [Test]
    public void RadialMotionHidesTheUndefinedArcAndRecovers()
    {
        AddFrame();
        Draw(View.Planet);
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        craft.Velocity[0] = 1; // [m/s]
        craft.Velocity[1] = 0;
        updateOrbit();
        Assert.IsFalse(future.enabled || past.enabled);
        AddFrame();
        Draw(View.Planet);
    }

    [TestCase(-131.0)]
    [TestCase(131.0)]
    public void NearAsymptoteBothArcsMeetAtTheSpacecraft(double degrees)
    {
        AddFrame(1.5, degrees * Math.PI / 180);
        Draw(View.Planet);
        var r = MessageList.CurrentMessage.Spacecraft[0].Position;
        var atEpoch = new Vector3((float)r[1], 0, -(float)r[0]) / (float)Bodies.LocalPlanetViewScale;
        Assert.Less(Vector3.Distance(atEpoch, future.GetPosition(0)), 0.01f);
    }

    [TestCase(-125.0)]
    [TestCase(125.0)]
    public void NearAsymptoteChiefTimeAdvancesInTheCorrectDirection(double degrees)
    {
        AddFrame(1.5, degrees * Math.PI / 180);
        var fleet = MessageList.CurrentMessage.Spacecraft;
        fleet.Add(fleet[0].Clone());
        // Rotate the deputy's hyperbola 90 degrees about periapsis. Separation
        // is sqrt(2) times the absolute transverse coordinate, increasing outbound.
        var deputy = fleet[0];
        deputy.Position[2] = deputy.Position[1];
        deputy.Position[1] = 0;
        deputy.Velocity[2] = deputy.Velocity[1];
        deputy.Velocity[1] = 0;
        Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        Settings.SpacecraftRelativeOrbitMode = 1;
        Draw(View.Planet);
        var r = fleet[1].Position;
        var origin = new Vector3((float)r[1], 0, -(float)r[0]) / (float)Bodies.LocalPlanetViewScale;
        float epoch = Vector3.Distance(future.GetPosition(0), origin);
        Assert.AreEqual(Math.Sqrt(2) * Math.Abs(r[1]) / Bodies.LocalPlanetViewScale, epoch, 0.01);
        var arc = degrees > 0 ? future : past;
        for (int i = 1; i < arc.positionCount; i++)
        {
            float distance = Vector3.Distance(arc.GetPosition(degrees > 0 ? i : arc.positionCount - 1 - i), origin);
            Assert.Greater(distance, epoch);
            epoch = distance;
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void CelestialOrbitUsesGravityOfNewPrimary(bool startFar)
    {
        AddFrame();
        var sun = new GameObject("sun") { tag = "Sun" };
        sun.transform.SetParent(earth.transform);
        Bodies.SunIndex = 1;
        Bodies.CelestialBodiesList.Add(sun);
        var visitor = new GameObject("custom");
        visitor.transform.SetParent(earth.transform);
        visitor.AddComponent<PlanetController>().updateParentBody = true;
        Bodies.CelestialBodiesList.Add(visitor);
        var bodies = MessageList.CurrentMessage.CelestialBodies;
        var star = bodies[0].Clone();
        star.BodyName = "sun";
        star.Position[0] = -1.5e11; // [m]
        bodies.Add(star);
        var rock = bodies[0].Clone();
        rock.BodyName = "custom";
        rock.Position[0] = startFar ? 5e9 : 7e6; // [m]
        rock.Velocity[1] = 1000 * Math.Sqrt(Bodies.GetMu("earth") / 7000); // [m/s]
        bodies.Add(rock);
        orbit.InitializeOrbitLine(visitor, 2, false);
        Assert.AreEqual(startFar ? 1 : 0, orbit.parentBodyIndex);
        rock.Position[0] = 7e6; // [m]
        Draw(View.SolarSystem);
        Assert.AreEqual(0, orbit.parentBodyIndex);
        var elements = orbit.GetOrbitalElements();
        Assert.AreEqual(7000, elements[0], 1e-6, "Earth-relative semimajor axis [km]");
        Assert.AreEqual(0, elements[1], 1e-7);

        rock.Position[0] = 5e9; // [m]
        rock.Velocity[1] = 1000 * Math.Sqrt(Bodies.GetMu("sun") / 1.55e8); // [m/s]
        Draw(View.SolarSystem);
        Assert.AreEqual(1, orbit.parentBodyIndex);
        Assert.AreEqual(0, orbit.GetOrbitalElements()[1], 1e-7);
    }

    [TestCase(-0.001)]
    [TestCase(0.000001)]
    [TestCase(0.001)]
    [TestCase(0.01)]
    [TestCase(0.1)]
    [TestCase(1.0)]
    public void NearRadialArcsMeetAtMeasuredPosition(double transverse)
    {
        AddFrame();
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        craft.Velocity[0] = 1; // [m/s]
        craft.Velocity[1] = transverse;
        Draw(View.Planet);
        var atEpoch = new Vector3(0, 0, -(float)craft.Position[0]) / (float)Bodies.LocalPlanetViewScale;
        Assert.Less(Vector3.Distance(atEpoch, future.GetPosition(0)), 0.01f,
            $"epoch {atEpoch} rendered {future.GetPosition(0)}");
    }

    [TestCase(-1, 1, 0.2)]
    [TestCase(-1, 1, 1.5)]
    [TestCase(-1, 1, 1.0)]
    [TestCase(-91, 89, 0.2)]
    [TestCase(-90, 90, 0.2)]
    [TestCase(-91, 1, 0.2)]
    public void ChiefRelativeArcsRespectBothSidesOfEpoch(int start, int end, double e)
    {
        SetUpFormation(e);
        var settings = PersistentUserSettings.persistentSettingsFromLastSave;
        settings.OsculatingOrbitLineRange[0] = start;
        settings.OsculatingOrbitLineRange[1] = end;
        orbit.UpdateOrbitLineSegmentCountAndOrbitRange();
        updateOrbit();
        Assert.GreaterOrEqual(future.positionCount, 2, "Missing future arc");
        double f = end * Math.PI / 180; // [rad]
        double radius = Periapsis * (1 + e) * 1000 / (1 + e * Math.Cos(f)) / Bodies.LocalPlanetViewScale;
        Assert.AreEqual(radius * Math.Sin(f), future.GetPosition(future.positionCount - 1).y, 0.0001,
            "The polar deputy has the same true anomaly as the equatorial chief");
    }


    [Test]
    public void OsculatingLineColorRewindsToConfiguredDefault()
    {
        AddFrame();
        Draw(View.Planet);
        var saved = future.startColor;
        AddFrame();
        MessageList.CurrentMessage.Spacecraft[0].OscOrbitLineColor.Add(new[] { 255, 0, 0, 255 });
        Draw(View.Planet);
        Assert.AreNotEqual(saved, future.startColor);
        MessageList.SetNextIndex(0);
        Draw(View.Planet);
        Assert.AreEqual(saved, future.startColor);
        MessageList.SetNextIndex(1);
        Draw(View.Planet);
        Assert.AreEqual(0f, future.startColor.g);
    }

    [TestCase(0)]
    [TestCase(1)]
    public void OsculatingLineColorSupportsExplicitBlackWithoutResampling(int red)
    {
        AddFrame();
        Draw(View.Planet);
        var rgba = MessageList.CurrentMessage.Spacecraft[0].OscOrbitLineColor;
        rgba.Add(new[] { 255, 0, 0, 255 });
        Draw(View.Planet);
        rgba[0] = red;
        AssertProfilerSamples("Vizard.RedrawOsculatingOrbit", 0, updateOrbit);
        Assert.AreEqual(red / 255f, future.startColor.r, 1e-6f);
        Assert.Zero(future.startColor.g);
        Assert.Zero(future.startColor.b);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OsculatingLineColorRestoresDefaultWhenSettingIsCleared(bool sentinel)
    {
        AddFrame();
        var plotter = orbit.osculatingOrbitLinePlotter;
        plotter.lineColor = Color.cyan;
        var rgba = MessageList.CurrentMessage.Spacecraft[0].OscOrbitLineColor;
        rgba.Add(new[] { 255, 0, 0 });
        Draw(View.Planet);
        Assert.Zero(future.startColor.g);
        rgba.Clear();
        if (sentinel) rgba.Add(new[] { -1, 0, 0 });
        Draw(View.Planet);
        Assert.AreEqual(1f, future.startColor.g);
        Assert.AreEqual(1f, future.startColor.b);
    }

    [Test]
    public void SwitchingFromVelocityToInertialPreservesUnrotatedDeputyOffsets()
    {
        SetUpFormation(0);
        Settings.SpacecraftRelativeOrbitMode = 2;
        updateOrbit();
        int quarter = Segments / 4;
        Vector3 velocity = future.GetPosition(quarter);
        Settings.SpacecraftRelativeOrbitMode = 3;
        updateOrbit();
        float radius = (float)(Periapsis * 1000 / Bodies.LocalPlanetViewScale); // [Unity units]
        // At a quarter orbit the chief is on +Y and the deputy is on +Z.
        var expected = radius * new Vector3(-1, 1, -1);
        Assert.Less(Vector3.Distance(expected, future.GetPosition(quarter)), 1e-4f);
        Settings.SpacecraftRelativeOrbitMode = 2;
        updateOrbit();
        Assert.AreEqual(velocity, future.GetPosition(quarter));
    }

    [TestCase(0)]
    [TestCase(128)]
    [TestCase(255)]
    public void OsculatingFadeRespectsSuppliedAlphaAcrossRewind(int alpha)
    {
        AddFrame();
        var first = MessageList.CurrentMessage.Spacecraft[0].OscOrbitLineColor;
        first.Add(new[] { 255, 0, 0, alpha });
        Draw(View.Planet);
        void CheckOpacity()
        {
            // Unity stores the LineRenderer gradient as 8-bit color.
            Assert.AreEqual(0.9f * alpha / 255, future.startColor.a, 1f / 255);
            Assert.AreEqual(0.2f * alpha / 255, past.endColor.a, 1f / 255);
        }
        CheckOpacity();
        AddFrame();
        MessageList.SetNextIndex(1);
        var second = MessageList.CurrentMessage.Spacecraft[0].OscOrbitLineColor;
        second.Clear();
        second.Add(new[] { 255, 0, 0 });
        Draw(View.Planet);
        Assert.AreEqual(0.9f, future.startColor.a, 1f / 255);
        MessageList.SetNextIndex(0);
        Draw(View.Planet);
        CheckOpacity();
    }

    [TestCase(0.3, 0.7)]
    [TestCase(0.9, -0.55)]
    [TestCase(0.9999999, -0.55)]
    [TestCase(0.99999999, -0.55)]
    [TestCase(0.99999999, 0.55)]
    [TestCase(1.0000001, -0.55)]
    [TestCase(1.1, -0.55)]
    [TestCase(1.0, -0.55)]
    public void CoincidentSpacecraftStayTogetherAcrossEscapeBoundary(double eccentricity, double anomaly)
    {
        AddFrame(eccentricity, anomaly);
        var fleet = MessageList.CurrentMessage.Spacecraft;
        fleet.Add(fleet[0].Clone());
        Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        Settings.SpacecraftRelativeOrbitMode = 1;
        CheckCoincidentSamples();
    }

    [TestCase(0.1, 180)]
    [TestCase(0.1, 360)]
    [TestCase(0.999998, 360)]
    [TestCase(0.999999, 360)]
    [TestCase(0.9999999, 180)]
    [TestCase(0.99999999, 180)]
    [TestCase(0.99999999, 360)]
    [TestCase(0.99999999, 60)]
    public void CoincidentOrbitsStayTogetherAcrossApoapsis(double ecc, int angle)
    {
        AddFrame(ecc, -0.55);
        var fleet = MessageList.CurrentMessage.Spacecraft;
        fleet.Add(fleet[0].Clone());
        Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        Settings.SpacecraftRelativeOrbitMode = 1;
        CheckCoincidentSamples(angle);
    }

    private void CheckCoincidentSamples(int angle = 60)
    {
        var settings = PersistentUserSettings.persistentSettingsFromLastSave;
        settings.OsculatingOrbitLineRange[0] = -angle; // [deg]
        settings.OsculatingOrbitLineRange[1] = angle; // [deg]
        orbit.UpdateOrbitLineSegmentCountAndOrbitRange();
        Draw(View.Planet);
        Assert.Greater(past.positionCount, 1);
        Assert.Greater(future.positionCount, 1);
        Vector3 center = future.GetPosition(0);
        double worst = 0;
        foreach (var renderer in new[] { past, future })
            for (int i = 0; i < renderer.positionCount; i++)
                worst = Math.Max(worst, Vector3.Distance(center, renderer.GetPosition(i)) * Bodies.LocalPlanetViewScale);
        Assert.Less(worst, 2.0, "maximum apparent separation of identical states in meters");
    }

    // Transverse and radial components in m/s. Exercise Hill and inertial output.
    [TestCase(0.01, -1000.0, 3)]
    [TestCase(0.01, 1000.0, 1)]
    [TestCase(0.00001, 1000.0, 1)]
    [TestCase(0.00001, 1000.0, 3)]
    [TestCase(0.000001, 1.0, 1)]
    [TestCase(1.0, 1000.0, 1)]
    [TestCase(7000.0, 1000.0, 1)]
    [TestCase(0.01, -12000.0, 3)]
    [TestCase(0.01, 12000.0, 1)]
    [TestCase(1.0, 12000.0, 1)]
    [TestCase(100.0, -12000.0, 1)]
    [TestCase(7000.0, 12000.0, 1)]
    public void NearlyRadialChiefAndDeputyRemainCoincident(double transverse, double radial, int mode)
    {
        AddFrame();
        var fleet = MessageList.CurrentMessage.Spacecraft;
        fleet[0].Velocity[0] = radial;
        fleet[0].Velocity[1] = transverse;
        fleet.Add(fleet[0].Clone());
        Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        Settings.SpacecraftRelativeOrbitMode = mode;
        CheckCoincidentSamples();
    }

    [TestCase(-12.0)]
    [TestCase(12.0)]
    public void NearRadialHyperbolicChiefReconstructsMeasuredState(double radial)
    {
        double mu = Bodies.GetMu(earth.name); // [km^3/s^2]
        var r = new double3(7000, 0, 0); // [km]
        var v = new double3(radial, 0.00001, 0); // [km/s]
        var elements = new double[10];
        Assert.IsTrue(OrbitalMotion.TryWriteElements(mu, r, v, elements));
        var chief = new OrbitalMotion.PropagatedOrbit(elements, mu);
        chief.HyperbolicStateAt(0, out var position, out var velocity);
        Assert.Less(math.distance(position, r), 1e-6); // [km]
        Assert.Less(math.distance(velocity, v), 1e-8); // [km/s]
    }

    [TestCase(0.2, -1)]
    [TestCase(0.2, 1)]
    [TestCase(1.0, 1)]
    [TestCase(1.2, -1)]
    public void ChiefTurnsRespectDeputyPeriod(double eccentricity, int direction)
    {
        double mu = Bodies.GetMu(earth.name); // [km^3/s^2]
        double a = eccentricity == 1 ? 0 : Periapsis / (1 - eccentricity); // [km]
        double[] elements = { a, eccentricity, 0, 0, 0, 0, Periapsis, 0, Periapsis, 0 }; // [km, rad]
        var deputy = new OrbitalMotion.PropagatedOrbit(elements, mu);
        double chiefAxis = 12000; // [km]
        double turn = direction * 2 * Math.PI * Math.Sqrt(Math.Pow(chiefAxis, 3) / mu); // [s]
        const double partial = 35; // [s]
        Assert.Less(math.distance(deputy.PositionAt(turn + partial), deputy.PositionAt(partial, turn)), 1e-6); // [km]
    }

    [TestCase(0.98)]
    [TestCase(0.9999)]
    [TestCase(1.0)]
    [TestCase(1.0001)]
    [TestCase(1.01)]
    public void SolarEscapeGeometryRecoversPeriapsis(double ecc)
    {
        const double r = 149597870.7;   // km
        const double mu = 132712440018; // km^3/s^2
        var point = new double3(r, 0, 0);
        var velocity = new double3(0, Math.Sqrt(mu * (1 + ecc) / r), 0);
        double[] elements = new double[10];
        Assert.IsTrue(OrbitalMotion.TryWriteElements(mu, point, velocity, elements));
        Assert.AreEqual(Math.Sign(1 - ecc), Math.Sign(elements[0]), "Incorrect conic branch");
        var calculated = new OrbitalMotion.OrbitGeometry(elements).Position(elements[5]);
        Assert.Less(math.distance(point, calculated), 0.01, "Position error at periapsis [km]");
    }

    [TestCase(1e-4)]
    [TestCase(1e-8)]
    [TestCase(5e-9)]
    [TestCase(0)]
    public void SolarGeometryPreservesSmallInclination(double inc)
    {
        const double r = 149597870.7;   // km
        const double mu = 132712440018; // km^3/s^2
        var point = new double3(0, r * Math.Cos(inc), r * Math.Sin(inc));
        var velocity = new double3(-Math.Sqrt(mu / r), 0, 0);
        var elements = new double[10];
        Assert.IsTrue(OrbitalMotion.TryWriteElements(mu, point, velocity, elements));
        var calculated = new OrbitalMotion.OrbitGeometry(elements).Position(elements[5]);
        Assert.Less(math.distance(point, calculated), 0.01,
                    "Position error in km, inclination reconstructed " + elements[2]);
    }

    [TestCase(0.95)]
    [TestCase(0.99999999)]
    [TestCase(0.99999999999)]
    [TestCase(1.0)]
    [TestCase(1.00000000001)]
    [TestCase(1.4)]
    public void CoincidentFormationRemainsTogetherNearEscape(double e)
    {
        AddFrame(e, 0);
        var fleet = MessageList.CurrentMessage.Spacecraft;
        fleet.Add(fleet[0].Clone());
        Settings.ChiefSpacecraftIndex = 1;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        Settings.SpacecraftRelativeOrbitMode = 1;
        Draw(View.Planet);
        var epoch = future.GetPosition(0);
        double max = 0;
        for (int i = 1; i <= 12; i++)
            max = Math.Max(max, Vector3.Distance(epoch, future.GetPosition(i)) * Bodies.LocalPlanetViewScale);
        Assert.Less(max, 1.0, "False separation [m], first 12 vertices of a coincident formation");
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void EllipticSolverRetainsTinyMeanAnomaly(int sign)
    {
        // E - e sin(E) at E = 1 microradian, evaluated with 64 decimal
        // digits using the binary64 value of the eccentricity.
        const double mean = 1.0166667494068701657e-17; // [rad]
        Assert.AreEqual(sign * 1e-6, OrbitalMotion.KepEqnElliptical(sign * mean, 0.99999999999), 1e-16);
    }
}
#endif
