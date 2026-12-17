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
        orbit = Object.Instantiate(template, earth.transform).GetComponent<OsculatingOrbitLine>();
        orbit.isSpacecraft = true;
        track = orbit.groundTrackOsculating;
        line = track.GetComponent<LineRenderer>();
    }

    [TearDown]
    public void TearDownGroundTrack()
    {
        Object.DestroyImmediate(earth);
        Bodies.CelestialBodiesList = previousBodies;
        PersistentUserSettings.persistentSettingsFromLastSave = previousSettings;
        (VizardGUISettings.OsculatingGroundTrackOn, VizardGUISettings.OsculatingOrbitLinesVisible) = previousVisibility;
        (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage) = previousStream;
        Random.state = previousRandom;
    }

    private void AddFrame(double parentAngle = 0)
    {
        DataManager.IsLiveSim = true;
        double time = MessageList.TimestepsTotal * SampleInterval; // [s]
        double phase = time * meanMotion; // [rad]
        double c = Math.Cos(parentAngle);
        double s = Math.Sin(parentAngle);
        double x = Radius * 1000 * Math.Cos(phase); // [m]
        double y = Radius * 1000 * Math.Sin(phase); // [m]
        var body = new VizMessage.Types.CelestialBody
        {
            BodyName = earth.name,
            Position = { 0, 0, 0 },
            Velocity = { 0, 0, 0 },
            Rotation = { c, s, 0, -s, c, 0, 0, 0, 1 }
        };
        var craft = new VizMessage.Types.Spacecraft
        {
            Position = { x, y, 0 },
            Velocity = { -meanMotion * y, meanMotion * x, 0 }
        };
        MessageList.AddLiveMessage(new VizMessage
        {
            CurrentTime = new VizMessage.Types.TimeStamp
            {
                FrameNumber = MessageList.TimestepsTotal + 1,
                SimTimeElapsed = time * 1e9 // [ns]
            },
            CelestialBodies = { body },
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
        var position = MessageList.CurrentMessage.Spacecraft[0].Position;
        var expected = new Vector3((float)position[1], (float)position[2], -(float)position[0]).normalized * SurfaceRadius;
        Assert.Less(Vector3.Distance(expected, track.markerSphere.transform.localPosition), 1e-5f);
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

    private void CheckQuarterOrbit(double angleAhead)
    {
        double angle = MessageList.CurrentIndex * SampleInterval * meanMotion + angleAhead; // [rad]
        var expected = new Vector3((float)Math.Sin(angle), 0, -(float)Math.Cos(angle)) * SurfaceRadius;
        Assert.Less(Vector3.Distance(expected, line.GetPosition(3 * Segments / 4)), 1e-5f);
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
