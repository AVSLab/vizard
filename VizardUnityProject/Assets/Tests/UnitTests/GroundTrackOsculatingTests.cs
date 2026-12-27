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
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

/// <summary>Exercise the orbit prefab as live frames arrive and during buffered playback.</summary>
public class GroundTrackOsculatingTests : PlaybackTestFixture
{
    private const int Segments = 180;
    private const double Radius = 7000; // [km]
    private const double SampleInterval = 10; // [s]
    private const float SurfaceRadius = 1.001f; // planet radii, including the line offset
    private GameObject earth;
    private OsculatingOrbitLine orbit;
    private GroundTrackOsculating track;
    private LineRenderer line;
    private double meanMotion;

    private List<GameObject> previousBodies;
    private VizMessage.Types.VizSettingsPb previousSettings;
    private (bool groundTrack, bool orbit) previousVisibility;
    private (bool live, bool mostRecent) previousStream;
    private Random.State previousRandom;

    [SetUp]
    public void SetUpGroundTrack()
    {
        previousRandom = Random.state;
        previousBodies = Bodies.CelestialBodiesList;
        previousSettings = PersistentUserSettings.persistentSettingsFromLastSave;
        previousVisibility = (VizardGUISettings.OsculatingGroundTrackOn, VizardGUISettings.OsculatingOrbitLinesVisible);
        previousStream = (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage);

        PersistentUserSettings.persistentSettingsFromLastSave = new VizMessage.Types.VizSettingsPb
        {
            OrbitLineSegments = Segments,
            OsculatingGroundTrackRange = { -180, 180 } // [deg]
        };
        VizardGUISettings.OsculatingOrbitLinesVisible = false;
        VizardGUISettings.OsculatingGroundTrackOn = true;
        earth = new GameObject("Earth");
        Bodies.CelestialBodiesList = new List<GameObject> { earth };
        double mu = Bodies.GetMu(earth.name);
        earth.AddComponent<PlanetController>().mu = (float)mu;
        meanMotion = Math.Sqrt(mu / (Radius * Radius * Radius)); // [rad/s]

        var template = Resources.Load<GameObject>("Prefabs/OrbitLineTemplate");
        // The orbit prefab and the projected body move independently in the scene.
        orbit = Object.Instantiate(template).GetComponent<OsculatingOrbitLine>();
        orbit.isSpacecraft = true;
        track = orbit.groundTrackOsculating;
        line = track.GetComponent<LineRenderer>();
    }

    [TearDown]
    public void TearDownGroundTrack()
    {
        if (orbit != null) Object.DestroyImmediate(orbit.gameObject);
        Object.DestroyImmediate(earth);
        Bodies.CelestialBodiesList = previousBodies;
        PersistentUserSettings.persistentSettingsFromLastSave = previousSettings;
        (VizardGUISettings.OsculatingGroundTrackOn, VizardGUISettings.OsculatingOrbitLinesVisible) = previousVisibility;
        (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage) = previousStream;
        Random.state = previousRandom;
    }

    private static VizMessage.Types.CelestialBody Body(string name, double angle, double originX = 0)
    {
        double c = Math.Cos(angle);
        double s = Math.Sin(angle);
        return new VizMessage.Types.CelestialBody
        {
            BodyName = name,
            Position = { originX, 0, 0 }, // [m]
            Velocity = { 0, 0, 0 },
            Rotation = { c, s, 0, -s, c, 0, 0, 0, 1 }
        };
    }

    private void AddFrame(double parentAngle = 0)
    {
        AddCircularFrame(meanMotion, 0, Body(earth.name, parentAngle));
    }

    private static void AddCircularFrame(double orbitalRate, int parentIndex, params VizMessage.Types.CelestialBody[] bodies)
    {
        DataManager.IsLiveSim = true;
        double time = MessageList.TimestepsTotal * SampleInterval; // [s]
        double phase = time * orbitalRate; // [rad]
        double x = Radius * 1000 * Math.Cos(phase); // [m]
        double y = Radius * 1000 * Math.Sin(phase); // [m]
        var craft = new VizMessage.Types.Spacecraft
        {
            Position = { bodies[parentIndex].Position[0] + x, y, 0 }, // [m]
            Velocity = { -orbitalRate * y, orbitalRate * x, 0 } // [m/s]
        };
        MessageList.AddLiveMessage(new VizMessage
        {
            CurrentTime = new VizMessage.Types.TimeStamp
            {
                FrameNumber = MessageList.TimestepsTotal + 1,
                SimTimeElapsed = time * 1e9 // [ns]
            },
            CelestialBodies = { bodies },
            Spacecraft = { craft }
        });
        MessageList.SetNextIndex(MessageList.TimestepsTotal - 1);
    }

    private void Draw(bool trackFirst = false)
    {
        if (trackFirst) track.SendMessage("FixedUpdate", SendMessageOptions.RequireReceiver);
        orbit.LateUpdate();
        if (!trackFirst) track.SendMessage("FixedUpdate", SendMessageOptions.RequireReceiver);
    }

    private void CheckTrack()
    {
        Assert.IsTrue(line.enabled);
        Assert.IsTrue(track.markerSphere.activeSelf);
        Assert.AreEqual(Segments + 1, line.positionCount);
        for (int i = 0; i < line.positionCount; i++)
        {
            Assert.AreEqual(SurfaceRadius, line.GetPosition(i).magnitude, 1e-5f, $"Vertex {i}");
        }
        Assert.Less(Vector3.Distance(CurrentSubpoint(), track.markerSphere.transform.localPosition), 1e-5f);
    }

    private Vector3 CurrentSubpoint()
    {
        var position = MessageList.CurrentMessage.Spacecraft[0].Position;
        var parent = MessageList.CurrentMessage.CelestialBodies[track.parentBodyIndex].Position;
        return new Vector3((float)(position[1] - parent[1]), (float)(position[2] - parent[2]),
            (float)(parent[0] - position[0])).normalized * SurfaceRadius;
    }

    [Test]
    public void HiddenOrbitComputesElementsOnlyWhenItsTrackNeedsThem()
    {
        AddFrame();
        AddFrame();
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        VizardGUISettings.OsculatingOrbitLinesVisible = true;
        craft.ShowOsculatingOrbitLine = -1;
        craft.ShowOsculatingGroundTrack = -1;
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        Assert.Zero(orbit.ElementRevision);
        Assert.IsFalse(orbit.osculatingOrbitLinePlotter.enabled);
        Assert.IsFalse(line.enabled || track.markerSphere.activeSelf);
        craft.ShowOsculatingGroundTrack = 1;
        Draw();
        CheckTrack();
        Assert.AreEqual(1, orbit.ElementRevision);
        Assert.IsFalse(orbit.osculatingOrbitLinePlotter.enabled);
        craft.ShowOsculatingGroundTrack = -1;
        Draw();
        Assert.IsFalse(line.enabled || track.markerSphere.activeSelf);
    }

    [Test]
    public void SingleLiveFrameInitializesWithGroundTracksOff()
    {
        VizardGUISettings.OsculatingGroundTrackOn = false;
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        Assert.IsFalse(line.enabled);
        Assert.IsFalse(track.markerSphere.activeSelf);
    }

    [Test]
    public void EnabledTrackWaitsForSecondFrame()
    {
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        Assert.IsTrue(line.enabled);
        Draw();
        Draw();
        Assert.Zero(line.positionCount);

        // While displaying the first frame, the second frame makes a forward estimate possible.
        AddFrame(meanMotion * SampleInterval / 4);
        MessageList.SetNextIndex(0);
        Draw();
        CheckTrack();
        CheckQuarterOrbit(3 * Math.PI / 8);
    }

    [Test]
    public void SecondLiveFrameRevealsRotatingParent()
    {
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        // The parent spins at a quarter of the orbital rate, turning 22.5 degrees per quarter orbit.
        double rotationStep = meanMotion * SampleInterval / 4; // [rad]
        AddFrame(rotationStep);
        Draw();
        CheckTrack();
        CheckQuarterOrbit(3 * Math.PI / 8);

        // No new attitude sample. The previous rate still applies at the newest frame.
        AddFrame(rotationStep);
        Draw();
        CheckQuarterOrbit(3 * Math.PI / 8);

        // The next update spans two intervals at half the orbital rate.
        AddFrame(5 * rotationStep);
        Draw();
        CheckQuarterOrbit(Math.PI / 4);
    }

    [Test]
    public void SecondLiveFrameRevealsStationaryParent()
    {
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        AddFrame();
        Draw();
        CheckTrack();
        CheckQuarterOrbit(Math.PI / 2);
    }

    [Test]
    public void FirstDistinctLiveAttitudeReusesStationaryTrackBuffers()
    {
        AddFrame();
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        CheckQuarterOrbit(Math.PI / 2);

        // The first change spans two intervals. No sample buffer should grow on this update.
        AddFrame(2 * SampleInterval * meanMotion / 4);
        AllocationAssert.NoManagedAllocations(orbit.LateUpdate);
        CheckTrack();
        CheckQuarterOrbit(3 * Math.PI / 8);
    }

    [TestCase(0.0, 3, TestName = "TiltedSpinAcrossMultipleGroundTrackRevolutions")]
    [TestCase(0.72, 1, TestName = "TiltedSpinAlongAnEccentricGroundTrack")]
    public void InclinedTrackMatchesFullAttitudeMatrices(double eccentricity, int revolutions)
    {
        // The body starts tilted and its spin is not aligned with any coordinate axis.
        var attitude = OrbitalMotion.PRV2DCM(new double3(0.45, -0.22, 0.35), out _); // [rad]
        var spin = new double3(0.23, -0.16, 0.31) * meanMotion; // [rad/s]
        var next = math.mul(OrbitalMotion.PRV2DCM(spin * SampleInterval, out _), attitude);
        AddFrame();
        AddFrame();
        for (int i = 0; i < 2; i++)
        {
            var rotation = MessageList.GetMessageAtIndex(i).CelestialBodies[0].Rotation;
            rotation.Clear();
            rotation.Add(OrbitVectorMath.RowMajorValues(i == 0 ? attitude : next));
        }

        // Begin at periapsis on +X. Incline the orbital plane about that axis.
        MessageList.SetNextIndex(0);
        const double inclination = 0.6; // [rad]
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        double speed = craft.Velocity[1] * Math.Sqrt(1 + eccentricity); // [m/s]
        craft.Velocity[1] = speed * Math.Cos(inclination);
        craft.Velocity[2] = speed * Math.Sin(inclination);
        track.InitializeGroundTrackLine(0, 0, orbit);
        ChangeGroundTrackRange(-180 * revolutions, 180 * revolutions);
        int count = Segments * revolutions;
        Assert.AreEqual(count + 1, line.positionCount);
        Assert.Less(Vector3.Distance(CurrentSubpoint(), track.markerSphere.transform.localPosition), 1e-6f);

        double e = eccentricity;
        double n = meanMotion * Math.Pow(1 - e, 1.5); // [rad/s]
        for (int i = 0; i <= count; i++)
        {
            double f = (i - count / 2) * (2 * Math.PI / Segments); // [rad]
            // Keep the full angle for the circular, multi-revolution case.
            double anomaly = e == 0 ? f : Math.Atan2(Math.Sqrt(1 - e * e) * Math.Sin(f), e + Math.Cos(f)); // [rad]
            double time = (anomaly - e * Math.Sin(anomaly)) / n; // [s]
            var direction = new double3(Math.Cos(f), Math.Sin(f) * Math.Cos(inclination),
                Math.Sin(f) * Math.Sin(inclination));
            var future = math.mul(OrbitalMotion.PRV2DCM(time * spin, out _), attitude);
            var projected = math.mul(math.transpose(attitude), math.mul(future, direction));
            var expected = SurfaceRadius * new Vector3((float)projected.y, (float)projected.z, (float)-projected.x);
            Assert.Less(Vector3.Distance(expected, line.GetPosition(i)), 1e-6f, $"Vertex {i}");
        }
    }

    [TestCase(true, TestName = "FirstRotationUpdateOnThirdFrameCorrectsTheTrack")]
    [TestCase(false, TestName = "ContinuousRotationKeepsTheTrackAligned")]
    public void LiveRotationUpdates(bool holdSecondAttitude)
    {
        double step = meanMotion * SampleInterval / 4; // [rad]
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        AddFrame(holdSecondAttitude ? 0 : step);
        Draw();
        CheckQuarterOrbit(holdSecondAttitude ? Math.PI / 2 : 3 * Math.PI / 8);

        // The third frame supplies the same cumulative rotation in both streams.
        for (int i = 2; i <= 3; i++)
        {
            AddFrame(i * step);
            Draw();
            CheckTrack();
            CheckQuarterOrbit(3 * Math.PI / 8);
        }
    }

    [TestCase(true, true, TestName = "DrawingEveryFrameKeepsTheLatestRotationRate")]
    [TestCase(true, false, TestName = "SkippingTheRotationUpdateRecoversTheLatestRate")]
    [TestCase(false, false, TestName = "FirstDrawDuringAHoldUsesTheLatestRotationRate")]
    public void RotationRateDuringHeldAttitude(bool drawInitialRate, bool drawRateChange)
    {
        // All three schedules receive the same five frames. Only the redraws differ.
        double step = meanMotion * SampleInterval / 4; // [rad]
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        AddFrame(step);
        if (drawInitialRate)
        {
            Draw();
            CheckQuarterOrbit(3 * Math.PI / 8);
        }

        // The attitude repeats once, then advances four steps over two sample intervals.
        // The parent now rotates at half the orbital rate.
        AddFrame(step);
        if (drawRateChange) Draw();
        AddFrame(5 * step);
        if (drawRateChange)
        {
            Draw();
            CheckQuarterOrbit(Math.PI / 4);
        }

        AddFrame(5 * step);
        Draw();
        CheckTrack();
        CheckQuarterOrbit(Math.PI / 4);
    }

    [TestCase(0.0, 2, false, TestName = "StationaryToRotatingParentUsesNewRotation")]
    [TestCase(0.125, 1, false, TestName = "SwitchingRotatingParentsUsesNewRate")]
    [TestCase(0.0, 1, true, TestName = "GroundTrackChangesParentWhenPhysicsRunsFirst")]
    public void ChangeParentDuringLivePlayback(double earthSpinFraction, int marsUpdateInterval, bool trackFirst)
    {
        var mars = new GameObject("Mars");
        mars.transform.SetParent(earth.transform);
        mars.transform.position = 3 * Vector3.right; // [Unity units]
        mars.transform.localScale = 2 * Vector3.one;
        Bodies.CelestialBodiesList.Add(mars);
        double marsMu = Bodies.GetMu(mars.name);
        mars.AddComponent<PlanetController>().mu = (float)marsMu;
        double marsMotion = Math.Sqrt(marsMu / (Radius * Radius * Radius)); // [rad/s]
        const double separation = 8e10; // [m]

        // Supply circular states near each planet and let Vizard choose the parent.
        // With updates every other frame, the last switch to Mars falls between attitude updates.
        int[] parents = { 0, 0, 1, 1, 0, 1 };
        for (int i = 0; i < parents.Length; i++)
        {
            double time = i * SampleInterval; // [s]
            double marsTime = (i - i % marsUpdateInterval) * SampleInterval; // [s]
            int parent = parents[i];
            AddCircularFrame(parent == 1 ? marsMotion : meanMotion, parent,
                Body(earth.name, time * meanMotion * earthSpinFraction),
                Body(mars.name, marsTime * marsMotion / 4, separation));
            if (i == 0)
            {
                track.InitializeGroundTrackLine(0, 0, orbit);
                continue;
            }

            // Establish the initial track before testing the first change of parent.
            Draw(trackFirst && i > 1);
            Assert.AreEqual(parent, track.parentBodyIndex);
            var body = Bodies.CelestialBodiesList[parent].transform;
            Assert.AreEqual(body.position, track.transform.position);
            Assert.AreEqual(body.localScale, track.transform.localScale);
            CheckTrack();
            double spinFraction = parent == 1 ? 0.25 : earthSpinFraction;
            CheckQuarterOrbit((1 - spinFraction) * Math.PI / 2);
        }
    }

    private void CheckQuarterOrbit(double angleAhead)
    {
        Vector3 current = CurrentSubpoint();
        double phase = Math.Atan2(current.x, -current.z); // [rad]
        Vector3 point = line.GetPosition(3 * Segments / 4);
        double actual = Math.IEEERemainder(Math.Atan2(point.x, -point.z) - phase, 2 * Math.PI); // [rad]
        var expected = new Vector3((float)Math.Sin(phase + angleAhead), 0, -(float)Math.Cos(phase + angleAhead));
        Assert.AreEqual(angleAhead * 180 / Math.PI, actual * 180 / Math.PI, 0.0005, // [deg]
            $"Ground-track advance at frame {MessageList.CurrentIndex + 1}");
        Assert.Less(Vector3.Distance(expected * SurfaceRadius, point), 1e-5f);
    }

    [TestCase(false, 250f, 1f, TestName = "PlaybackTrackFollowsBodyTranslationBetweenFrames")]
    [TestCase(false, 0f, 4000f, TestName = "PlaybackTrackFollowsBodyScaleBetweenFrames")]
    [TestCase(true, 250f, 4000f, TestName = "LiveTrackFollowsBodyProjectionBetweenFrames")]
    public void TrackFollowsProjectionBetweenFrames(bool live, float offset, float radius)
    {
        if (live)
        {
            AddFrame();
            AddFrame(meanMotion * SampleInterval / 4);
        }
        else
        {
            DataManager.IsLiveSim = false;
            LoadRecording(BufferRecording);
        }
        MessageList.PlaybackPaused = false;
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        CheckTrack();
        Assert.IsFalse(line.useWorldSpace);
        var points = new Vector3[line.positionCount];
        line.GetPositions(points);
        int frame = MessageList.CurrentIndex;

        // A zoom changes the displayed body between simulation samples. Both
        // the track and the marker must follow it without a pause or new data.
        earth.transform.position = new Vector3(offset, -offset, 2 * offset); // [Unity units]
        earth.transform.localScale = Vector3.one * radius; // [Unity units]
        track.SendMessage("FixedUpdate", SendMessageOptions.RequireReceiver);

        Assert.AreEqual(frame, MessageList.CurrentIndex);
        Assert.IsFalse(MessageList.PlaybackPaused);
        Vector3 center = earth.transform.position;
        Vector3 expectedMarker = center + radius * CurrentSubpoint();
        Assert.Less(Vector3.Distance(expectedMarker, track.markerSphere.transform.position), 0.01f,
            "The marker must follow the displayed body.");
        Assert.AreEqual(points.Length, line.positionCount);
        for (int i = 0; i < points.Length; i++)
        {
            Assert.AreEqual(points[i], line.GetPosition(i), $"Local vertex {i} changed during zoom");
            Vector3 expected = center + radius * points[i];
            Vector3 actual = line.transform.TransformPoint(line.GetPosition(i));
            Assert.Less(Vector3.Distance(expected, actual), 0.01f, $"World vertex {i}");
        }
    }

    [Test]
    public void PlaybackDrawsOnFirstUpdateWithMultipleFramesLoaded()
    {
        DataManager.IsLiveSim = false;
        // This recording supplies a stationary Earth and an open spacecraft orbit.
        LoadRecording(BufferRecording);
        Assert.Greater(MessageList.NumberOfMessagesInBuffer(), 1);
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        CheckTrack();

        MessageList.SetNextIndex(5);
        Draw();
        CheckTrack();
    }

    private const double HyperbolicEccentricity = 1.5;
    private const double Spin = 0.0001; // [rad/s]
    private const double RadiansPerDegree = Math.PI / 180;

    private void StartHyperbolicTrack(double anomalyDegrees, int startDegrees, int endDegrees, double spin = Spin)
    {
        AddFrame();
        AddFrame(spin * SampleInterval);
        // Equatorial flyby with periapsis on +X. Use the same periapsis radius as the circular fixture.
        double f = anomalyDegrees * RadiansPerDegree;
        double p = Radius * (1 + HyperbolicEccentricity); // [km]
        double r = 1000 * p / (1 + HyperbolicEccentricity * Math.Cos(f)); // [m]
        double speed = 1000 * Math.Sqrt(Bodies.GetMu(earth.name) / p); // [m/s]
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        craft.Position[0] = r * Math.Cos(f);
        craft.Position[1] = r * Math.Sin(f);
        craft.Velocity[0] = -speed * Math.Sin(f);
        craft.Velocity[1] = speed * (HyperbolicEccentricity + Math.Cos(f));

        var range = PersistentUserSettings.persistentSettingsFromLastSave.OsculatingGroundTrackRange;
        range[0] = startDegrees;
        range[1] = endDegrees;
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        Assert.AreEqual(HyperbolicEccentricity, orbit.GetOrbitalElements()[1], 1e-10);
    }

    private void ChangeGroundTrackRange(int startDegrees, int endDegrees)
    {
        var range = PersistentUserSettings.persistentSettingsFromLastSave.OsculatingGroundTrackRange;
        range[0] = startDegrees;
        range[1] = endDegrees;
        track.UpdateOrbitLineSegmentCountAndGroundTrackRange();
        Draw();
    }

    private double SecondsFromPeriapsis(double f)
    {
        // Independent check of the rotation epoch using sinh(H) from the true anomaly.
        const double e = HyperbolicEccentricity;
        double sinhH = Math.Sqrt(e * e - 1) * Math.Sin(f) / (1 + e * Math.Cos(f));
        double h = Math.Log(sinhH + Math.Sqrt(1 + sinhH * sinhH));
        double a = Radius / (e - 1); // [km] magnitude of the semimajor axis
        return Math.Sqrt(a * a * a / Bodies.GetMu(earth.name)) * (e * sinhH - h);
    }

    private void CheckHyperbolicVertex(int index, double anomalyDegrees, double currentDegrees)
    {
        double f = anomalyDegrees * RadiansPerDegree;
        double elapsed = SecondsFromPeriapsis(f) - SecondsFromPeriapsis(currentDegrees * RadiansPerDegree);
        double angle = f - Spin * elapsed;
        var expected = new Vector3((float)Math.Sin(angle), 0, -(float)Math.Cos(angle)) * SurfaceRadius;
        Assert.Less(Vector3.Distance(expected, line.GetPosition(index)), 1e-5f, $"Vertex {index}");
    }

    [Test]
    public void MeasuredEscapeStateUsesConsistentGroundTrackFlightTime()
    {
        AddFrame();
        AddFrame(Spin * SampleInterval);
        double mu = Bodies.GetMu(earth.name); // [km^3/s^2]
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        craft.Position[0] = Radius * 1000; // [m]
        craft.Position[1] = 0;
        craft.Velocity[0] = 0;
        craft.Velocity[1] = 1000 * Math.Sqrt(mu * (2 + 1e-11) / Radius); // [m/s]
        var range = PersistentUserSettings.persistentSettingsFromLastSave.OsculatingGroundTrackRange;
        range[0] = 0; // [deg]
        range[1] = 90; // [deg]
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        Assert.Less(orbit.GetOrbitalElements()[0], 0);
        double elapsed = (4.0 / 3) * Math.Sqrt(2 * Radius * Radius * Radius / mu); // [s]
        double angle = Math.PI / 2 - Spin * elapsed; // [rad]
        var expected = new Vector3((float)Math.Sin(angle), 0, -(float)Math.Cos(angle)) * SurfaceRadius;
        Assert.Less(Vector3.Distance(expected, line.GetPosition(line.positionCount - 1)), 2e-7f);
    }

    [Test]
    public void HyperbolicPastTrackEndsAtCurrentSubpoint()
    {
        StartHyperbolicTrack(0, -90, 0, spin: 0);
        Assert.AreEqual(46, line.positionCount);
        Assert.Less(Vector3.Distance(CurrentSubpoint(), track.markerSphere.transform.localPosition), 1e-5f);
        Assert.AreEqual(line.GetPosition(45), track.markerSphere.transform.localPosition);
        Assert.Less(Vector3.Distance(SurfaceRadius * Vector3.left, line.GetPosition(0)), 1e-5f);
    }

    [TestCase(-10, 0, 30)]
    [TestCase(0, 10, -30)]
    public void HyperbolicTrackResizesAroundCurrentEpoch(int startDegrees, int endDegrees, int currentDegrees)
    {
        StartHyperbolicTrack(currentDegrees, -180, 180);
        CheckTrack();
        ChangeGroundTrackRange(startDegrees, endDegrees);
        Assert.AreEqual(6, line.positionCount);
        Assert.Less(Vector3.Distance(CurrentSubpoint(), track.markerSphere.transform.localPosition), 1e-5f);
        Assert.AreEqual(line.GetPosition(startDegrees == 0 ? 0 : 5), track.markerSphere.transform.localPosition);
        for (int i = 0; i < line.positionCount; i++)
            CheckHyperbolicVertex(i, currentDegrees + startDegrees + 2 * i, currentDegrees);

        ChangeGroundTrackRange(-180, 180);
        CheckTrack();
    }

    [Test]
    public void HyperbolicTrackResetsRotationEpochEvenWhenPreviousIndexStillFits()
    {
        StartHyperbolicTrack(0, -10, 10);
        ChangeGroundTrackRange(-90, 0);
        CheckHyperbolicVertex(0, -90, 0);
        CheckHyperbolicVertex(45, 0, 0);
        ChangeGroundTrackRange(0, 90);
        CheckHyperbolicVertex(0, 0, 0);
        CheckHyperbolicVertex(45, 90, 0);
    }

    [Test]
    public void HyperbolicTrackKeepsBothEndpointsAfterAsymmetricClipping()
    {
        StartHyperbolicTrack(-40, -180, 13);
        double limit = 0.99 * Math.Acos(-1 / HyperbolicEccentricity) / RadiansPerDegree; // [deg]
        CheckHyperbolicVertex(0, -limit, -40);
        CheckHyperbolicVertex(line.positionCount - 1, -27, -40);
        Assert.Less(Vector3.Distance(CurrentSubpoint(), track.markerSphere.transform.localPosition), 1e-5f);
    }

    [Test]
    public void HyperbolicTrackUsesActualEpochWhenClippingExcludesTheSpacecraft()
    {
        // The requested interval ends before the current epoch.
        StartHyperbolicTrack(131, -10, -2);
        Assert.AreEqual(Vector3.zero, track.markerSphere.transform.localPosition);
        CheckHyperbolicVertex(0, 121, 131);
    }

    [TestCase(-180, -170)]
    [TestCase(170, 180)]
    public void HyperbolicTrackClearsAndRecoversWhenEntireRangeIsClipped(int startDegrees, int endDegrees)
    {
        StartHyperbolicTrack(0, -180, 180);
        ChangeGroundTrackRange(startDegrees, endDegrees);
        Assert.Zero(line.positionCount);
        Assert.AreEqual(Vector3.zero, track.markerSphere.transform.localPosition);
        ChangeGroundTrackRange(0, 90);
        Assert.AreEqual(46, line.positionCount);
        CheckHyperbolicVertex(0, 0, 0);
        CheckHyperbolicVertex(45, 90, 0);
    }

    [TestCase(1, true)]
    [TestCase(1, false)]
    [TestCase(4, true)]
    [TestCase(4, false)]
    public void LiveGroundTrackUsesCurrentSampleInEitherCallbackOrder(int advance, bool trackFirst)
    {
        double step = meanMotion * SampleInterval / 4; // [rad]
        AddFrame();
        AddFrame(step);
        track.InitializeGroundTrackLine(0, 0, orbit);
        MessageList.PlaybackPaused = false;
        Draw();
        for (int i = 1; i <= advance; i++) AddFrame((i + 1) * step);

        Draw(trackFirst);
        CheckTrack();
        CheckQuarterOrbit(3 * Math.PI / 8);
        Draw();
        CheckTrack();
    }

    [Test]
    public void GroundTrackCanRunBeforeTheFirstOrbitUpdate()
    {
        AddFrame();
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw(trackFirst: true);
        CheckTrack();
        CheckQuarterOrbit(Math.PI / 2);
    }

    [Test]
    public void GroundTrackFollowsPlaybackThatAdvancesAfterThePhysicsTick()
    {
        AddFrame();
        AddFrame();
        AddFrame();
        DataManager.IsLiveSim = false;
        MessageList.PlaybackPaused = false;
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();

        // The playback controller can seek after the track's FixedUpdate but before rendering.
        track.SendMessage("FixedUpdate", SendMessageOptions.RequireReceiver);
        MessageList.SetNextIndex(0);
        orbit.LateUpdate();
        CheckTrack();
        CheckQuarterOrbit(Math.PI / 2);
    }

    [Test]
    public void MultiplePhysicsTicksBeforeRenderingUseTheNewestSample()
    {
        AddFrame();
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        MessageList.PlaybackPaused = false;
        Draw();
        for (int i = 0; i < 3; i++)
        {
            AddFrame();
            track.SendMessage("FixedUpdate", SendMessageOptions.RequireReceiver);
        }
        orbit.LateUpdate();
        CheckTrack();
        CheckQuarterOrbit(Math.PI / 2);
    }

    [Test]
    public void EnablingTrackBetweenTicksUsesCurrentBodyProjection()
    {
        AddFrame();
        AddFrame();
        VizardGUISettings.OsculatingGroundTrackOn = false;
        track.InitializeGroundTrackLine(0, 0, orbit);
        earth.transform.position = 5 * Vector3.right; // [Unity units]
        earth.transform.localScale = 7 * Vector3.one;
        track.SendMessage("FixedUpdate", SendMessageOptions.RequireReceiver);

        VizardGUISettings.OsculatingGroundTrackOn = true;
        track.ToggleOsculatingGroundTrackLine(true);
        orbit.LateUpdate();
        CheckTrack();
        Assert.AreEqual(earth.transform.position, track.transform.position);
        Assert.AreEqual(earth.transform.localScale, track.transform.localScale);
    }

    [Test]
    public void GroundTrackFollowsFirstSampleAfterBufferSeek()
    {
        DataManager.IsLiveSim = false;
        LoadRecording(BufferRecording);
        MessageList.PlaybackPaused = false;
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        CheckTrack();
        Vector3 previous = track.markerSphere.transform.localPosition;

        // The first request replaces the buffer while the viewer still shows the old message.
        const int target = 110;
        MessageList.SetNextIndex(target);
        Assert.AreEqual(target, MessageList.DesiredNextIndex);
        Draw(trackFirst: true);
        Assert.AreEqual(previous, track.markerSphere.transform.localPosition);

        MessageList.SetNextIndex(target);
        Assert.AreEqual(target, MessageList.CurrentIndex);
        Draw(trackFirst: true);
        CheckTrack();
    }

    [Test]
    public void LiveCompressionReestimatesRotationAtUnchangedIndex()
    {
        double step = meanMotion * SampleInterval / 4; // [rad]
        AddFrame();
        AddFrame(step);
        AddFrame(4 * step);
        MessageList.SetNextIndex(0);
        MessageList.PlaybackPaused = false;
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        CheckQuarterOrbit(3 * Math.PI / 8);

        // The first two retained attitudes span twice the time and four times the angle.
        MessageList.CompressLiveMessages(1, 2);
        Draw();
        CheckTrack();
        CheckQuarterOrbit(Math.PI / 4);
    }

    [Test]
    public void LiveCompressionToOneFrameClearsTrackUntilNextSample()
    {
        AddFrame();
        AddFrame(meanMotion * SampleInterval / 4);
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        CheckTrack();
        MessageList.CompressLiveMessages(1, 2);
        Draw();
        Assert.Zero(line.positionCount);
        Assert.AreEqual(Vector3.zero, track.markerSphere.transform.localPosition);
        AddFrame();
        Draw();
        CheckTrack();
        CheckQuarterOrbit(Math.PI / 2);
    }

    [TestCase(false, TestName = "OsculatingAllocationStationaryGroundTrack")]
    [TestCase(true, TestName = "OsculatingAllocationRotatingGroundTrack")]
    public void NewGroundTrackSampleUpdatesMarkerWithoutAllocating(bool rotating)
    {
        double spinStep = rotating ? meanMotion * SampleInterval / 4 : 0; // [rad]
        AddFrame();
        AddFrame(spinStep);
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        var previous = track.markerSphere.transform.localPosition;

        AddFrame(2 * spinStep);
        MessageList.CurrentMessage.Spacecraft[0].GroundTrackLineColor.Add(new[] { 255, 0, 0, 255 });
        AllocationAssert.NoManagedAllocations(orbit.LateUpdate);
        CheckTrack();
        Assert.AreNotEqual(previous, track.markerSphere.transform.localPosition);
        Assert.AreEqual(Color.red, line.startColor);
        CheckQuarterOrbit(rotating ? 3 * Math.PI / 8 : Math.PI / 2);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void OsculatingTrackMatchesRecordedColorAcrossSparseFrames(int components)
    {
        AddFrame();
        AddFrame();
        var command = MessageList.CurrentMessage.Clone();
        command.CurrentTime.FrameNumber = 3;
        command.CurrentTime.SimTimeElapsed = 2 * SampleInterval * 1e9; // [ns]
        command.Spacecraft[0].GroundTrackLineColor.Add(new[] { 255, 0, 0, 51 });
        MessageList.AddLiveMessage(command);
        var sparse = command.Clone();
        sparse.CurrentTime.FrameNumber = 4;
        sparse.CurrentTime.SimTimeElapsed = 3 * SampleInterval * 1e9; // [ns]
        var color = sparse.Spacecraft[0].GroundTrackLineColor;
        color.Clear();
        for (int i = 0; i < components; i++) color.Add(0);
        MessageList.AddLiveMessage(sparse);
        MessageList.SetNextIndex(3);
        track.InitializeGroundTrackLine(0, 0, orbit);
        var saved = MessageList.MessageForRecording(3, 3).Spacecraft[0];
        var expected = SpacecraftStateUtilities.GetGroundTrackColorFromMessage(saved, Color.white);
        Assert.AreEqual(new Color(1, 0, 0, 0.2f), expected);
        foreach (int index in new[] { 3, 1, 2, 3 })
        {
            MessageList.SetNextIndex(index, true);
            Draw();
            CheckTrack();
            Assert.AreEqual(index == 1 ? Color.white : expected, line.startColor);
            Assert.AreEqual(line.startColor, line.endColor);
        }
        Assert.AreEqual(components, color.Count);

        var restart = MessageList.GetMessageAtIndex(0).Clone();
        restart.Settings = new VizMessage.Types.VizSettingsPb();
        MessageList.AddLiveMessage(restart);
        MessageList.SetNextIndex(4);
        Draw();
        Assert.AreEqual(Color.white, line.startColor);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void PausedOrbitChangesSurfaceWithoutChangingItsInertialSubpoint(bool rotating)
    {
        AddFrame(rotating ? 0 : Math.PI / 2);
        AddFrame(Math.PI / 2);
        track.InitializeGroundTrackLine(0, 0, orbit);
        MessageList.PlaybackPaused = true;
        Draw();
        var expected = track.markerSphere.transform.position.normalized;
        var planet = earth.GetComponent<PlanetController>();
        GroundTrackSurfaceTests.Box(planet);
        Draw();
        CheckTrack();
        UnityEngine.Rendering.AsyncGPUReadback.WaitAllRequests();
        Draw();
        Assert.Greater(line.positionCount, Segments + 1);
        var marker = track.markerSphere.transform;
        Assert.Less(Vector3.Distance(expected, marker.position.normalized), 1e-5f);
        Assert.AreEqual(planet.TrackSurface.Project(marker.localPosition.normalized).magnitude,
            marker.localPosition.magnitude, 1e-5f);
        bool found = false;
        for (int i = 0; i < line.positionCount; i++)
            found |= line.GetPosition(i) == marker.localPosition;
        Assert.IsTrue(found, "The marker must stay on its original orbit sample after refinement");
        earth.transform.localScale = Vector3.one * 10;
        AssertProfilerSamples("Vizard.RedrawOsculatingGroundTrack", 0, () => Draw());
        earth.transform.localScale = Vector3.one;
        planet.FinalizeAppliedModel(GameObject.CreatePrimitive(PrimitiveType.Sphere), true);
        Draw();
        CheckTrack();
        Assert.AreEqual(Quaternion.identity, line.transform.localRotation);
    }

    [Test]
    public void RadialFlightUsesTerrainForTheMarkerWithNoOrbit()
    {
        AddFrame(Math.PI / 2);
        AddFrame(Math.PI / 2);
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        craft.Position[0] = 0;
        craft.Position[1] = 7000000; // [m]
        craft.Velocity[0] = 0;
        craft.Velocity[1] = 1; // [m/s]
        track.InitializeGroundTrackLine(0, 0, orbit);
        GroundTrackSurfaceTests.Box(earth.GetComponent<PlanetController>());
        Draw();
        UnityEngine.Rendering.AsyncGPUReadback.WaitAllRequests();
        Draw();
        Assert.Zero(line.positionCount);
        Assert.Less(Vector3.Distance(.751f * Vector3.back, track.markerSphere.transform.localPosition), 1e-5f);
        Assert.Less(Vector3.Distance(.751f * Vector3.right, track.markerSphere.transform.position), 1e-5f);
    }

    [Test]
    public void SpacecraftViewRescalesOsculatingStrokeWithoutRebuildingPausedOrbit()
    {
        var view = (Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal);
        try
        {
            Bodies.ViewIsLocal = Bodies.ViewIsSpacecraftLocal = true;
            AddFrame();
            AddFrame(meanMotion * SampleInterval / 4);
            earth.transform.localScale = 60000f * Vector3.one; // [Unity units]
            track.InitializeGroundTrackLine(0, 0, orbit);
            MessageList.PlaybackPaused = true;
            Draw();
            Assert.AreEqual(100f, line.startWidth, "Preserve the existing width for large planets");
            earth.transform.localScale = 282.5f * Vector3.one; // [Unity units]
            AssertProfilerSamples("Vizard.RedrawOsculatingGroundTrack", 0, () => Draw(trackFirst: true));
            Assert.AreEqual(2.825f, line.startWidth, 1e-5f);
            Assert.AreEqual(line.startWidth, line.endWidth);
            track.ToggleOsculatingGroundTrackLine(false);
            earth.transform.localScale = 5000f * Vector3.one; // [Unity units]
            track.ToggleOsculatingGroundTrackLine(true);
            Assert.AreEqual(50f, line.startWidth, 1e-5f);
            earth.transform.localScale = 60000f * Vector3.one; // [Unity units]
            Draw();
            Assert.AreEqual(100f, line.startWidth);
        }
        finally
        {
            (Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal) = view;
        }
    }

    [Test]
    public void PausedTrackFollowsZoomAndStyleWithoutRebuildingVertices()
    {
        AddFrame();
        AddFrame(meanMotion * SampleInterval / 4);
        track.InitializeGroundTrackLine(0, 0, orbit);
        MessageList.PlaybackPaused = true;
        Draw();
        earth.transform.localScale = 10 * Vector3.one; // [Unity units]
        earth.transform.position = Vector3.right; // [Unity units]
        track.UpdateMarkerAndLineRendererLineThickness(0.25f); // [Unity units]
        MessageList.CurrentMessage.Spacecraft[0].GroundTrackLineColor.Add(new[] { 255, 0, 0, 255 });
        AssertProfilerSamples("Vizard.RedrawOsculatingGroundTrack", 0, () => Draw(trackFirst: true));
        CheckTrack();
        Assert.AreEqual(earth.transform.localScale, line.transform.localScale);
        Assert.AreEqual(earth.transform.position, line.transform.position);
        Assert.AreEqual(Color.red, line.startColor);
        Assert.AreEqual(0.25f, line.startWidth);
        AssertProfilerSamples("Vizard.RedrawOsculatingGroundTrack", 1, () => ChangeGroundTrackRange(-90, 90));
        Assert.AreEqual(Segments / 2 + 1, line.positionCount);
    }

    [Test]
    public void NewLiveAttitudeUpdatesTrackAtHeldPlaybackIndex()
    {
        AddFrame();
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        MessageList.PlaybackPaused = false;
        Draw();
        CheckQuarterOrbit(Math.PI / 2);
        AddFrame(2 * meanMotion * SampleInterval / 4);
        MessageList.SetNextIndex(1);
        Draw();
        CheckQuarterOrbit(3 * Math.PI / 8);
        AssertProfilerSamples("Vizard.RedrawOsculatingGroundTrack", 0, () => Draw());
    }

    [Test]
    public void EditedSpacecraftAtSameIndexMovesTrackAndMarker()
    {
        AddFrame();
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        MessageList.PlaybackPaused = false;
        Draw();
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        (craft.Position[0], craft.Position[1]) = (-craft.Position[1], craft.Position[0]);
        (craft.Velocity[0], craft.Velocity[1]) = (-craft.Velocity[1], craft.Velocity[0]);
        Draw();
        CheckTrack();
        CheckQuarterOrbit(Math.PI / 2);
        AssertProfilerSamples("Vizard.RedrawOsculatingGroundTrack", 0, () => Draw());
    }

    [TestCase(-0.8)]
    [TestCase(0.8)]
    public void ParabolicTrackUsesSignedTimeFromPeriapsis(double anomaly)
    {
        AddFrame();
        AddFrame(Spin * SampleInterval);
        double p = Radius * 2; // [km]
        double r = 1000 * p / (1 + Math.Cos(anomaly)); // [m]
        double speed = 1000 * Math.Sqrt(Bodies.GetMu(earth.name) / p); // [m/s]
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        craft.Position[0] = r * Math.Cos(anomaly);
        craft.Position[1] = r * Math.Sin(anomaly);
        craft.Velocity[0] = -speed * Math.Sin(anomaly);
        craft.Velocity[1] = speed * (1 + Math.Cos(anomaly));
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        Assert.AreEqual(0, orbit.GetOrbitalElements()[0]);
        CheckTrack();
        ChangeGroundTrackRange(-90, 90);

        double TimeFromPeriapsis(double angle)
        {
            double d = Math.Tan(angle / 2);
            return Math.Sqrt(2 * Math.Pow(Radius, 3) / Bodies.GetMu(earth.name)) * (d + d * d * d / 3);
        }

        foreach (int step in new[] { -5, 5 })
        {
            var position = line.GetPosition(Segments / 4 + step);
            double next = anomaly + step * 2 * RadiansPerDegree;
            double expected = next - (TimeFromPeriapsis(next) - TimeFromPeriapsis(anomaly)) * Spin;
            Assert.AreEqual(expected, Math.Atan2(position.x, -position.z), 1e-5);
        }
    }

    [TestCase(0.0001, 1)]
    [TestCase(0.0001, -1)]
    [TestCase(0.01, 1)]
    public void FastTelemetryRetainsSmallSignedEarthRotation(double dt, int direction)
    {
        double spin = direction * 7.292115e-5; // [rad/s]
        AddFrame();
        AddFrame(spin * dt);
        var message = MessageList.CurrentMessage;
        message.CurrentTime.SimTimeElapsed = dt * 1e9; // [ns]
        var craft = message.Spacecraft[0];
        double angle = dt * meanMotion; // [rad]
        craft.Position[0] = Radius * 1000 * Math.Cos(angle); // [m]
        craft.Position[1] = Radius * 1000 * Math.Sin(angle); // [m]
        craft.Velocity[0] = -craft.Position[1] * meanMotion;
        craft.Velocity[1] = craft.Position[0] * meanMotion;
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        CheckTrack();
        CheckQuarterOrbit((1 - spin / meanMotion) * Math.PI / 2);
    }

    [Test]
    public void IdentityRotationHasZeroRate()
    {
        var identity = new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
        Assert.AreEqual(new double[3], OrbitalMotion.DCM2PRV(identity));
    }

    [Test]
    public void HalfTurnRecoversAxisEvenWithZeroSkew()
    {
        var halfTurn = new double[] { 0, -1, 0, -1, 0, 0, 0, 0, -1 };
        var vector = OrbitalMotion.DCM2PRV(halfTurn);
        Assert.AreEqual(Math.PI, OrbitVectorMath.Magnitude(vector), 1e-12);
        Assert.That(OrbitalMotion.PRV2DCM(vector), Is.EqualTo(halfTurn).Within(1e-12));
    }

    [TestCase(1, -3, 2)]
    [TestCase(1, 2, -3)]
    public void NearHalfTurnRetainsSignedAxis(double x, double y, double z)
    {
        var axis = OrbitVectorMath.Normalized(new[] { x, y, z });
        var expected = OrbitVectorMath.ScaleVector(axis, Math.PI - 1e-9);
        var matrix = OrbitalMotion.PRV2DCM((double[])expected.Clone());
        Assert.That(OrbitalMotion.DCM2PRV(matrix), Is.EqualTo(expected).Within(1e-12));
    }

    [TestCase(0d)]
    [TestCase(7500d)]
    public void GroundMarkerUsesCenterForRadialAndOrbitalFlight(double transverseSpeed)
    {
        AddFrame();
        AddFrame(Spin * SampleInterval);
        track.InitializeGroundTrackLine(0, 0, orbit);
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        craft.Position[0] = 7000000; // [m]
        craft.Position[1] = -1; // [m]
        craft.Rotation.Add(new[] { 0d, 0d, 0d });
        craft.CenterOfMassB = new VizMessage.Types.Spacecraft.Types.CenterOfMassOffset { Y = 1 }; // [m]
        craft.Velocity[0] = 1; // [m/s]
        craft.Velocity[1] = transverseSpeed; // [m/s]
        Draw();
        Assert.AreEqual(transverseSpeed != 0, orbit.HasOrbit);
        var marker = track.markerSphere.transform.localPosition;
        Assert.AreEqual(-SurfaceRadius, marker.z, 1e-6f);
        // Convert the angular error to transverse displacement at the spacecraft.
        Assert.AreEqual(0, marker.x * craft.Position[0] / SurfaceRadius, 0.01); // [m]
    }

    [TestCase(-1.0)]
    [TestCase(0.0)]
    [TestCase(1.0)]
    public void RadialFlightKeepsSubpointAndRecoversOnReturningToOrbit(double speed)
    {
        AddFrame();
        AddFrame(Spin * SampleInterval);
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        CheckTrack();
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        craft.Position[0] = 7000000; // [m]
        craft.Position[1] = 0;
        craft.Velocity[0] = speed; // [m/s]
        craft.Velocity[1] = 0;
        Draw();
        Assert.Zero(line.positionCount);
        Assert.Less(Vector3.Distance(CurrentSubpoint(), track.markerSphere.transform.localPosition), 1e-5f);
        AddFrame(2 * Spin * SampleInterval);
        Draw();
        CheckTrack();
    }

    [TestCase(-131.0, -180, 180)]
    [TestCase(131.0, -180, 180)]
    [TestCase(131.0, -10, 0)]
    [TestCase(-131.0, 0, 10)]
    public void NearAsymptoteGroundTrackKeepsTheRequestedEpoch(double degrees, int start, int end)
    {
        StartHyperbolicTrack(degrees, start, end);
        Assert.Less(Vector3.Distance(CurrentSubpoint(), track.markerSphere.transform.localPosition), 1e-5f);
        if (end == 0) CheckHyperbolicVertex(line.positionCount - 1, degrees, degrees);
        if (start == 0) CheckHyperbolicVertex(0, degrees, degrees);
    }

    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void RotationHistoryStopsAtClockReset(bool rotating, bool sameBoundaryAttitude)
    {
        double angle = rotating ? meanMotion * SampleInterval / 4 : 0; // [rad]
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        AddFrame(angle);
        Draw();
        CheckQuarterOrbit(rotating ? 3 * Math.PI / 8 : Math.PI / 2);
        for (int i = 0; i < 2; ++i)
        {
            var next = MessageList.GetMessageAtIndex(i).Clone();
            if (i == 0) next.Settings = new VizMessage.Types.VizSettingsPb();
            next.CelestialBodies[0] = Body(earth.name, sameBoundaryAttitude ? angle : 0);
            MessageList.AddLiveMessage(next);
            MessageList.SetNextIndex(MessageList.TimestepsTotal - 1);
            Draw();
            CheckTrack();
            CheckQuarterOrbit(Math.PI / 2);
        }
        MessageList.SetNextIndex(1);
        Draw();
        CheckQuarterOrbit(rotating ? 3 * Math.PI / 8 : Math.PI / 2);
        MessageList.SetNextIndex(3);
        Draw();
        CheckQuarterOrbit(Math.PI / 2);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FrameCounterRestartStopsParentRateEstimation(bool restart)
    {
        AddFrame();
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        var next = MessageList.CurrentMessage.Clone();
        next.CurrentTime.FrameNumber = restart ? 1 : 3;
        next.CurrentTime.SimTimeElapsed += SampleInterval * 1e9;
        next.Settings = new VizMessage.Types.VizSettingsPb();
        next.CelestialBodies[0] = Body(earth.name, meanMotion * SampleInterval / 4);
        MessageList.AddLiveMessage(next);
        MessageList.SetNextIndex(2);
        Assert.AreEqual(restart, MessageList.IsRunStart(2));
        Draw();
        CheckTrack();
        CheckQuarterOrbit(restart ? Math.PI / 2 : 7 * Math.PI / 16);
        if (restart)
        {
            MessageList.SetNextIndex(1);
            Draw();
            CheckQuarterOrbit(Math.PI / 2);
        }
    }

    [TestCase(1)]
    [TestCase(4)]
    public void CompressionCannotMixAttitudesFromDifferentRuns(int stride)
    {
        AddFrame();
        AddFrame();
        AddFrame();
        for (int i = 0; i < 2; ++i)
        {
            var next = MessageList.CurrentMessage.Clone();
            next.CurrentTime.FrameNumber = i + 1;
            next.CurrentTime.SimTimeElapsed = (3 + i) * SampleInterval * 1e9; // [ns]
            next.Settings = i == 0 ? new VizMessage.Types.VizSettingsPb() : null;
            next.CelestialBodies[0] = Body(earth.name, meanMotion * SampleInterval / 4);
            MessageList.AddLiveMessage(next);
            MessageList.SetNextIndex(MessageList.TimestepsTotal - 1);
        }
        MessageList.CompressLiveMessages(1, stride);
        Assert.IsTrue(MessageList.IsRunStart(MessageList.CurrentIndex - 1));
        track.InitializeGroundTrackLine(0, 0, orbit);
        Draw();
        CheckTrack();
        CheckQuarterOrbit(Math.PI / 2);
    }

    [TestCase(0.3, -0.55)]
    [TestCase(0.9999999, -0.55)]
    [TestCase(0.99999999, -0.55)]
    [TestCase(0.99999999, 0.55)]
    public void ClosedGroundTrackMatchesIntegratedFlightTime(double e, double f)
    {
        const double spin = 7.292115e-5; // [rad/s]
        AddFrame();
        track.InitializeGroundTrackLine(0, 0, orbit);
        AddFrame(spin * SampleInterval);
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        double mu = Bodies.GetMu(earth.name);
        double p = Radius * (1 + e);
        double r = p / (1 + e * Math.Cos(f));
        craft.Position[0] = 1000 * r * Math.Cos(f); // [m]
        craft.Position[1] = 1000 * r * Math.Sin(f); // [m]
        craft.Velocity[0] = -1000 * Math.Sqrt(mu / p) * Math.Sin(f); // [m/s]
        craft.Velocity[1] = 1000 * Math.Sqrt(mu / p) * (e + Math.Cos(f)); // [m/s]
        Draw();
        // Integrate r^2/h over 60 degrees independently of the eccentric anomaly solver.
        double step = Math.PI / 3 / 4096; // [rad]
        double elapsed = 0;
        for (int i=0; i<4096; i++)
        {
            double d = p / (1 + e * Math.Cos(f + (i + .5)*step));
            elapsed += d*d / Math.Sqrt(mu*p) * step;
        }
        Vector3 subpoint = line.GetPosition(Segments/2+30);
        double angle = Math.Atan2(subpoint.x, -subpoint.z);
        double errorMeters = Math.Abs(angle - (f + Math.PI/3 - spin*elapsed)) * 6378137; // [m]
        Assert.Less(errorMeters, 10, "equatorial error in meters after a 60 degree arc");
    }
}
#endif
