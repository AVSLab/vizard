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

    private void Draw()
    {
        orbit.SendMessage("Update", SendMessageOptions.RequireReceiver);
        track.SendMessage("FixedUpdate", SendMessageOptions.RequireReceiver);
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

    [TestCase(0.0, 2, TestName = "StationaryToRotatingParentUsesNewRotation")]
    [TestCase(0.125, 1, TestName = "SwitchingRotatingParentsUsesNewRate")]
    public void ChangeParentDuringLivePlayback(double earthSpinFraction, int marsUpdateInterval)
    {
        var mars = new GameObject("Mars");
        mars.transform.SetParent(earth.transform);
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

            Draw();
            Assert.AreEqual(parent, track.parentBodyIndex);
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
        Draw();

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
}
#endif
