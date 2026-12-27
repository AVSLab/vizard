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
using Settings = VizardGUISettings;

public class GroundTrackTruePathTests : PlaybackTestFixture
{
    private const float Radius = 1.001f; // body radii, including the ground-track offset
    private GameObject root;
    private GroundTrackTruePath track;
    private LineRenderer line;
    private Action draw;
    private List<GameObject> previousBodies;
    private List<GameObject> previousSpacecraft;
    private VizMessage.Types.VizSettingsPb previousSettings;
    private (bool live, bool mostRecent, bool visible, bool fixedToCraft) previousFlags;

    [SetUp]
    public void CreateTrack()
    {
        previousBodies = Bodies.CelestialBodiesList;
        previousSpacecraft = SpacecraftStateUtilities.SpacecraftList;
        previousSettings = PersistentUserSettings.persistentSettingsFromLastSave;
        previousFlags = (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage,
            Settings.TruePathGroundTrackOn, Settings.FixedBodyIsSpacecraft);
        DataManager.IsLiveSim = true;
        Settings.TruePathGroundTrackOn = true;
        Settings.FixedBodyIsSpacecraft = false;
        PersistentUserSettings.persistentSettingsFromLastSave = new VizMessage.Types.VizSettingsPb();

        root = new GameObject("Ground track test");
        var craft = new GameObject("Spacecraft");
        craft.transform.SetParent(root.transform);
        craft.AddComponent<SpacecraftController>().spacecraftParentBodyIndex = 1;
        SpacecraftStateUtilities.SpacecraftList = new List<GameObject> { craft };
        Bodies.CelestialBodiesList = new List<GameObject> { new GameObject("Earth"), new GameObject("Moon") };
        foreach (var body in Bodies.CelestialBodiesList) body.transform.SetParent(root.transform);

        var template = Resources.Load<GameObject>("Prefabs/OrbitLineTemplate");
        track = Object.Instantiate(template, root.transform).GetComponent<OsculatingOrbitLine>().groundTrackLineTruePath;
        line = track.GetComponentInChildren<LineRenderer>(true);
        draw = (Action)Delegate.CreateDelegate(typeof(Action), track, "FixedUpdate");
    }

    [TearDown]
    public void DestroyTrack()
    {
        Object.DestroyImmediate(root);
        Bodies.CelestialBodiesList = previousBodies;
        SpacecraftStateUtilities.SpacecraftList = previousSpacecraft;
        PersistentUserSettings.persistentSettingsFromLastSave = previousSettings;
        (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage,
            Settings.TruePathGroundTrackOn, Settings.FixedBodyIsSpacecraft) = previousFlags;
    }

    private static VizMessage Frame(double angle = 0)
    {
        double c = Math.Cos(angle);
        double s = Math.Sin(angle);
        return new VizMessage
        {
            CelestialBodies =
            {
                new VizMessage.Types.CelestialBody
                {
                    Position = { 10, -10, 0 }, // [m]
                    Rotation = { 1, 0, 0, 0, 1, 0, 0, 0, 1 }
                },
                new VizMessage.Types.CelestialBody
                {
                    Position = { 0, 0, 0 },
                    Rotation = { c, s, 0, -s, c, 0, 0, 0, 1 }
                }
            },
            Spacecraft = { new VizMessage.Types.Spacecraft { Position = { 10, 0, 0 }, Rotation = { 0, 0, 0 } } } // [m], MRPs
        };
    }

    private void StartTrack(int index)
    {
        MessageList.SetNextIndex(index);
        track.InitializeTruePathGroundTrack(0);
        draw();
    }

    private static void CheckPoint(LineRenderer segment, int index, Vector3 expected)
    {
        Assert.IsFalse(segment.useWorldSpace);
        Vector3 actual = segment.transform.TransformPoint(segment.GetPosition(index));
        Assert.Less(Vector3.Distance(expected, actual), 1e-5f, $"Vertex {index} was {actual}, expected {expected}");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void GroundTrackUsesMoonRotationWithSpacecraftOrbitReference(bool hasSecondSpacecraft)
    {
        Settings.FixedBodyIsSpacecraft = true;
        var first = Frame();
        var next = Frame();
        if (hasSecondSpacecraft)
        {
            // Spacecraft 1 turns while celestial body 1 stays fixed.
            first.Spacecraft.Add(new VizMessage.Types.Spacecraft { Rotation = { 0, 0, 0 } });
            next.Spacecraft.Add(new VizMessage.Types.Spacecraft { Rotation = { 0, 0, Math.Tan(Math.PI / 8) } });
        }
        MessageList.AddLiveMessage(first);
        MessageList.AddLiveMessage(next);
        StartTrack(1);

        CheckPoint(line, 0, Radius * Vector3.back);
        CheckPoint(line, 1, Radius * Vector3.back);
    }

    [Test]
    public void GroundTrackProjectsCenterOfMassRatherThanBodyOrigin()
    {
        var frame = Frame();
        frame.Spacecraft[0].CenterOfMassB = new VizMessage.Types.Spacecraft.Types.CenterOfMassOffset
            { X = -10, Y = 10 }; // [m]
        MessageList.AddLiveMessage(frame);
        StartTrack(0);
        CheckPoint(line, 0, Radius * Vector3.right);
    }

    [Test]
    public void GroundTrackDrawsAtIndexZero()
    {
        MessageList.AddLiveMessage(Frame());
        StartTrack(0);
        Assert.AreEqual(1, line.positionCount);
        CheckPoint(line, 0, Radius * Vector3.back);
        Assert.AreEqual(line.transform.TransformPoint(line.GetPosition(0)), track.markerSphere.transform.position);
    }

    [Test]
    public void GroundTrackRotatesAsOneObjectAcrossSeeks()
    {
        MessageList.AddLiveMessage(Frame());
        MessageList.AddLiveMessage(Frame(Math.PI / 2));
        MessageList.AddLiveMessage(Frame(Math.PI));
        StartTrack(1);
        CheckPoint(line, 0, Radius * Vector3.right);
        CheckPoint(line, 1, Radius * Vector3.back);
        var points = new Vector3[3];
        Assert.AreEqual(3, line.GetPositions(points));

        MessageList.SetNextIndex(2);
        AllocationAssert.NoManagedAllocations(draw);
        CheckPoint(line, 0, Radius * Vector3.forward);
        CheckPoint(line, 1, Radius * Vector3.right);
        CheckPoint(line, 2, Radius * Vector3.back);
        MessageList.SetNextIndex(0);
        draw();
        CheckPoint(line, 0, Radius * Vector3.back);
        for (int i = 0; i < points.Length; i++) Assert.AreEqual(points[i], line.GetPosition(i));
    }

    [Test]
    public void GroundTrackFollowsBodyAndRebuildsOnNewReferenceWhilePaused()
    {
        MessageList.AddLiveMessage(Frame());
        MessageList.AddLiveMessage(Frame());
        StartTrack(1);
        var moon = Bodies.CelestialBodiesList[1].transform;
        moon.position = Vector3.up;
        moon.localScale = 2 * Vector3.one;
        draw();
        CheckPoint(line, 0, moon.position + 2 * Radius * Vector3.back);

        MessageList.CurrentMessage.Spacecraft[0].GroundTrackBodyName = "Earth";
        draw();
        CheckPoint(line, 0, Radius * Vector3.right);
        Assert.AreEqual(line.transform.TransformPoint(line.GetPosition(1)), track.markerSphere.transform.position);
        MessageList.CurrentMessage.Spacecraft[0].GroundTrackBodyName = "";
        draw();
        CheckPoint(line, 0, moon.position + 2 * Radius * Vector3.back);
    }

    [Test]
    public void GroundTrackReplacesGeometryWhenHistoryChangesAtSameIndex()
    {
        MessageList.AddLiveMessage(Frame());
        MessageList.AddLiveMessage(Frame());
        StartTrack(1);
        MessageList.GetMessageAtIndex(0).Spacecraft[0].Position[0] = -10; // [m]
        MessageList.VisibleHistoryUpdateCount++;
        draw();
        CheckPoint(line, 0, Radius * Vector3.forward);
    }

    [Test]
    public void GroundTrackUsesFirstVisibleFrameAsLocalOrigin()
    {
        DataManager.IsLiveSim = false;
        LoadRecording("orbitVectorMathTestFile.bin", 10_000); // bytes
        StartTrack(1);
        MessageList.SetNextIndex(320, sliderMoved: true);
        MessageList.SetNextIndex(320);
        draw();
        int first = MessageList.FirstMessageIndexOfPlottedMessages;
        Assert.Greater(first, 0);
        Assert.AreEqual(MessageList.LastMessageIndexOfPlottedMessages - first + 1, line.positionCount);
        Assert.AreEqual(line.GetPosition(MessageList.CurrentIndex - first), track.markerSphere.transform.localPosition);
    }

    [Test]
    public void GroundTrackMapsTiltedBodyAxesToUnity()
    {
        var tilted = Frame();
        // Body axes in inertial coordinates are +Y, +Z, +X.
        var rotation = tilted.CelestialBodies[1].Rotation;
        rotation.Clear();
        rotation.Add(new double[] { 0, 1, 0, 0, 0, 1, 1, 0, 0 });
        MessageList.AddLiveMessage(Frame());
        MessageList.AddLiveMessage(tilted);
        StartTrack(1);
        CheckPoint(line, 0, Radius * Vector3.right);
        CheckPoint(line, 1, Radius * Vector3.back);
        MessageList.SetNextIndex(0);
        draw();
        CheckPoint(line, 1, Radius * Vector3.up);
    }

    [TestCase(1)]
    [TestCase(4)]
    public void GroundTrackAppendsOnlyNewSamplesWithoutAllocating(int samples)
    {
        MessageList.AddLiveMessage(Frame());
        MessageList.AddLiveMessage(Frame());
        StartTrack(1);
        // Warm the append path and put a sentinel in the renderer to catch a full resubmission.
        MessageList.AddLiveMessage(Frame());
        MessageList.SetNextIndex(2);
        draw();
        line.SetPosition(0, Vector3.down);

        for (int i = 0; i < samples; i++) MessageList.AddLiveMessage(Frame(Math.PI / 2));
        MessageList.SetNextIndex(2 + samples);
        AllocationAssert.NoManagedAllocations(draw);
        Assert.AreEqual(3 + samples, line.positionCount);
        Assert.AreEqual(Vector3.down, line.GetPosition(0));
        CheckPoint(line, 2, Radius * Vector3.right);
        for (int i = 3; i < line.positionCount; i++) CheckPoint(line, i, Radius * Vector3.back);
        Assert.AreEqual(line.GetPosition(2 + samples), track.markerSphere.transform.localPosition);
    }

    [Test]
    public void DelayedSurfaceRebuildsPausedTrackAndKeepsLiveColorsAndRunBreaks()
    {
        var planet = Bodies.CelestialBodiesList[1].AddComponent<PlanetController>();
        MessageList.AddLiveMessage(Frame());
        MessageList.AddLiveMessage(Frame(Math.PI / 2));
        StartTrack(0);
        MessageList.PlaybackPaused = true;
        Assert.AreEqual(Radius, track.markerSphere.transform.localPosition.magnitude, 1e-5f);
        GroundTrackSurfaceTests.Box(planet);
        draw();
        Assert.AreEqual(2, line.positionCount);
        UnityEngine.Rendering.AsyncGPUReadback.WaitAllRequests();
        draw();
        Assert.Greater(line.positionCount, 2);
        Assert.AreEqual(.751f, track.markerSphere.transform.localPosition.magnitude, 1e-5f);
        Assert.AreEqual(track.markerSphere.transform.localPosition, line.GetPosition(0));
        // Zoom while paused must leave the submitted geometry untouched.
        var original = line.GetPosition(1);
        line.SetPosition(1, Vector3.up);
        planet.transform.localScale = 2 * Vector3.one;
        AllocationAssert.NoManagedAllocations(draw);
        Assert.AreEqual(Vector3.up, line.GetPosition(1));
        line.SetPosition(1, original);
        planet.transform.localScale = Vector3.one;
        for (int i = 1; i < line.positionCount; ++i)
        {
            Vector3 mid = .5f * (line.GetPosition(i - 1) + line.GetPosition(i));
            Assert.GreaterOrEqual(Mathf.Max(Mathf.Abs(mid.x), Mathf.Abs(mid.z) / .75f), .998f);
        }
        int initial = line.positionCount;
        var red = Frame();
        red.Spacecraft[0].GroundTrackLineColor.Add(new[] { 255, 0, 0 });
        MessageList.AddLiveMessage(red);
        var end = Frame(Math.PI / 2);
        end.CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = 4 };
        MessageList.AddLiveMessage(end);
        MessageList.SetNextIndex(3);
        draw();
        var pieces = track.GetComponentsInChildren<LineRenderer>(true);
        Assert.Greater(line.positionCount, initial);
        Assert.AreEqual(Color.red, pieces[1].startColor);
        Assert.AreEqual(line.GetPosition(line.positionCount - 1), pieces[1].GetPosition(0));
        Assert.AreEqual(track.markerSphere.transform.localPosition, pieces[1].GetPosition(pieces[1].positionCount - 1));
        int count = line.positionCount;
        int redCount = pieces[1].positionCount;
        var restart = Frame();
        restart.Settings = new VizMessage.Types.VizSettingsPb();
        restart.CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = 1 };
        MessageList.AddLiveMessage(restart);
        MessageList.SetNextIndex(4);
        draw();
        Assert.AreEqual(redCount, pieces[1].positionCount, "Do not interpolate across a simulation restart");
        Assert.AreEqual(1, track.GetComponentsInChildren<LineRenderer>(true)[2].positionCount);
        MessageList.VisibleHistoryUpdateCount++;
        draw();
        Assert.AreEqual(count, line.positionCount);
        Assert.AreEqual(redCount, pieces[1].positionCount);
        planet.FinalizeAppliedModel(GameObject.CreatePrimitive(PrimitiveType.Sphere), true);
        draw();
        Assert.AreEqual(3, line.positionCount);
        Assert.AreEqual(Radius, track.markerSphere.transform.localPosition.magnitude, 1e-5f);
    }

    [Test]
    public void GroundTrackPreservesColorBoundariesOnAppendAndRebuild()
    {
        MessageList.AddLiveMessage(Frame());
        MessageList.AddLiveMessage(Frame(Math.PI / 2));
        StartTrack(1);
        var red = Frame();
        red.Spacecraft[0].GroundTrackLineColor.Add(new[] { 255, 0, 0 });
        var green = Frame(Math.PI);
        green.Spacecraft[0].GroundTrackLineColor.Add(new[] { 0, 255, 0 });
        MessageList.AddLiveMessage(red);
        MessageList.AddLiveMessage(Frame());
        MessageList.AddLiveMessage(green);
        MessageList.AddLiveMessage(Frame(Math.PI / 2));
        MessageList.SetNextIndex(5);
        draw();
        var segments = track.GetComponentsInChildren<LineRenderer>(true);
        Assert.AreEqual(3, segments.Length);
        Assert.AreEqual(Color.red, segments[1].startColor);
        Assert.AreEqual(Color.green, segments[2].startColor);
        Assert.AreEqual(3, segments[0].positionCount);
        Assert.AreEqual(3, segments[1].positionCount);
        Assert.AreEqual(2, segments[2].positionCount);
        CheckPoint(segments[0], 2, Radius * Vector3.right);
        CheckPoint(segments[1], 0, Radius * Vector3.right);
        CheckPoint(segments[1], 2, Radius * Vector3.left);
        CheckPoint(segments[2], 0, Radius * Vector3.left);
        CheckPoint(segments[2], 1, Radius * Vector3.back);

        MessageList.SetNextIndex(3);
        draw();
        Assert.AreEqual(segments[1].GetPosition(1), track.markerSphere.transform.localPosition);
        var expected = new Vector3[segments.Length][];
        for (int i = 0; i < segments.Length; i++)
        {
            expected[i] = new Vector3[segments[i].positionCount];
            segments[i].GetPositions(expected[i]);
        }
        MessageList.VisibleHistoryUpdateCount++;
        draw();
        for (int i = 0; i < segments.Length; i++)
        {
            var actual = new Vector3[segments[i].positionCount];
            segments[i].GetPositions(actual);
            Assert.AreEqual(expected[i], actual);
        }
    }

    [Test]
    public void GroundTrackCatchesUpAfterBeingHiddenAndAfterCompression()
    {
        MessageList.AddLiveMessage(Frame());
        MessageList.AddLiveMessage(Frame());
        StartTrack(1);
        track.ToggleTruePathGroundTrackLine(false);
        MessageList.AddLiveMessage(Frame(Math.PI));
        MessageList.AddLiveMessage(Frame());
        draw();
        Assert.AreEqual(2, line.positionCount);
        track.ToggleTruePathGroundTrackLine(true);
        draw();
        Assert.AreEqual(4, line.positionCount);
        CheckPoint(line, 2, Radius * Vector3.forward);

        MessageList.CompressLiveMessages(1, 2);
        MessageList.AddLiveMessage(Frame());
        MessageList.AddLiveMessage(Frame());
        MessageList.SetNextIndex(1);
        draw();
        Assert.AreEqual(4, line.positionCount);
        CheckPoint(line, 0, Radius * Vector3.forward);
        MessageList.AddLiveMessage(Frame());
        draw();
        Assert.AreEqual(5, line.positionCount);
        CheckPoint(line, 4, Radius * Vector3.forward);
    }

    [Test]
    public void PausedSpacecraftViewRescalesAllTrackColorsAcrossProjectionWall()
    {
        var view = (Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal);
        try
        {
            Bodies.ViewIsLocal = Bodies.ViewIsSpacecraftLocal = true;
            MessageList.AddLiveMessage(Frame());
            var red = Frame(Math.PI / 2);
            red.Spacecraft[0].GroundTrackLineColor.Add(new[] { 255, 0, 0 });
            MessageList.AddLiveMessage(red);
            MessageList.AddLiveMessage(Frame(Math.PI));
            var body = Bodies.CelestialBodiesList[1].transform;
            body.localScale = 5000f * Vector3.one; // [Unity units] projected Bennu
            StartTrack(1);
            MessageList.PlaybackPaused = true;
            var pieces = track.GetComponentsInChildren<LineRenderer>();
            Assert.AreEqual(2, pieces.Length);
            var point = line.GetPosition(1);
            foreach (float radius in new[] { 5000f, 282.5f, 5000f }) // [Unity units]
            {
                body.localScale = radius * Vector3.one;
                AllocationAssert.NoManagedAllocations(draw);
                foreach (var piece in pieces)
                {
                    Assert.AreEqual(.01f, piece.startWidth / radius, 1e-6f);
                    Assert.AreEqual(piece.startWidth, piece.endWidth);
                }
                Assert.AreEqual(point, line.GetPosition(1));
            }
        }
        finally
        {
            (Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal) = view;
        }
    }

    [Test]
    public void GroundTrackKeepsLineWidthAcrossLiveColorChanges()
    {
        MessageList.AddLiveMessage(Frame());
        StartTrack(0);
        const float width = 0.125f; // Unity units
        track.UpdateMarkerAndLineRendererLineThickness(width);
        var red = Frame();
        red.Spacecraft[0].GroundTrackLineColor.Add(new[] { 255, 0, 0 });
        MessageList.AddLiveMessage(red);
        draw();
        var segments = track.GetComponentsInChildren<LineRenderer>(true);
        Assert.AreEqual(2, segments.Length);
        foreach (var segment in segments)
        {
            Assert.AreEqual(width, segment.startWidth);
            Assert.AreEqual(width, segment.endWidth);
        }

        // Replacing the history with a single color releases the second segment for reuse.
        red.Spacecraft[0].GroundTrackLineColor.Clear();
        MessageList.VisibleHistoryUpdateCount++;
        draw();
        Assert.AreEqual(0, segments[1].positionCount);
        var blue = Frame();
        blue.Spacecraft[0].GroundTrackLineColor.Add(new[] { 0, 0, 255 });
        MessageList.AddLiveMessage(blue);
        draw();
        Assert.AreEqual(Color.blue, segments[1].startColor);
        Assert.AreEqual(1, segments[1].positionCount);
        Assert.AreEqual(width, segments[1].startWidth);
    }

    [Test]
    public void SliderMovesMarkerWithoutReplacingBufferedGroundTrack()
    {
        DataManager.IsLiveSim = false;
        LoadRecording("orbitVectorMathTestFile.bin", 10_000); // bytes
        StartTrack(1);
        // A full submission would overwrite this sentinel.
        line.SetPosition(0, Vector3.down);
        MessageList.SetNextIndex(5, sliderMoved: true);
        draw();
        Assert.AreEqual(line.GetPosition(5), track.markerSphere.transform.localPosition);
        Assert.AreEqual(Vector3.down, line.GetPosition(0));
    }

    [Test]
    public void GroundTrackSharesOnlyMatchingBodyAndTimeSamples()
    {
        MessageList.AddLiveMessage(Frame());
        MessageList.AddLiveMessage(Frame(Math.PI / 2));
        MessageList.AddLiveMessage(Frame(Math.PI));
        int version = MessageList.VisibleHistoryUpdateCount;
        var moon = MessageList.GetGroundTrackFrames(1, 0, 1, version);
        var earth = MessageList.GetGroundTrackFrames(0, 0, 1, version);
        Assert.AreSame(moon, MessageList.GetGroundTrackFrames(1, 0, 1, version));
        Assert.AreNotSame(moon, earth);
        Assert.AreEqual(Radius * Vector3.right, earth[0].BodyFixedPoint(earth[0].Spacecraft[0]));
        Assert.AreEqual(Radius * Vector3.back, moon[0].BodyFixedPoint(moon[0].Spacecraft[0]));

        var shifted = MessageList.GetGroundTrackFrames(1, 1, 2, version);
        Assert.AreSame(MessageList.GetMessageAtIndex(1).Spacecraft, shifted[0].Spacecraft);
        Assert.Less(Vector3.Distance(Radius * Vector3.left, shifted[0].BodyFixedPoint(shifted[0].Spacecraft[0])), 1e-5f);
        var expanded = MessageList.GetGroundTrackFrames(1, 0, 2, version);
        Assert.AreEqual(3, expanded.Length);
        Assert.AreSame(MessageList.GetMessageAtIndex(2).Spacecraft, expanded[2].Spacecraft);
    }

    [Test]
    public void GroundTrackRefreshesBodyStateWithoutAllocatingOnSameLengthRebuild()
    {
        MessageList.AddLiveMessage(Frame());
        MessageList.AddLiveMessage(Frame());
        StartTrack(1);
        MessageList.GetMessageAtIndex(0).CelestialBodies[1].Position[0] = 20; // [m]
        MessageList.VisibleHistoryUpdateCount++;
        AllocationAssert.NoManagedAllocations(draw);
        CheckPoint(line, 0, Radius * Vector3.forward);
        CheckPoint(line, 1, Radius * Vector3.back);
    }

    [Test]
    public void GroundTrackReleasesRowsWhenTheBufferIsCleared()
    {
        MessageList.AddLiveMessage(Frame());
        var old = MessageList.GetGroundTrackFrames(1, 0, 0, MessageList.VisibleHistoryUpdateCount);
        MessageList.ClearMessages();
        var replacement = Frame(Math.PI);
        MessageList.AddLiveMessage(replacement);
        var next = MessageList.GetGroundTrackFrames(1, 0, 0, MessageList.VisibleHistoryUpdateCount);
        Assert.AreNotSame(old, next);
        Assert.AreSame(replacement.Spacecraft, next[0].Spacecraft);
    }

    [Test]
    public void GroundTrackCoalescesRepeatedColorsAndPreservesAlphaAndDefault()
    {
        var plotter = track.GetComponent<TruePathLinePlotter>();
        plotter.defaultTruePathColor = Color.magenta;
        void AddFrame(params int[] color)
        {
            var frame = Frame();
            frame.Spacecraft[0].GroundTrackLineColor.Add(color);
            MessageList.AddLiveMessage(frame);
        }

        AddFrame();
        AddFrame(255, 0, 255);
        AddFrame(255, 0, 255, 255);
        AddFrame(255, 0, 255, 64);
        AddFrame();
        AddFrame(0, 0);
        AddFrame(255, 0, 255, 64);
        AddFrame(255, 0, 255);
        StartTrack(7);
        var colors = new[] { Color.magenta, new Color(1, 0, 1, 64 / 255f), Color.magenta };
        CollectionAssert.AreEqual(colors, plotter.lineColors);
        CollectionAssert.AreEqual(new[] { 0, 3, 7 }, plotter.colorChangeIndices);

        // The first explicit color after a rebuild must be compared against the new default.
        plotter.defaultTruePathColor = Color.cyan;
        MessageList.VisibleHistoryUpdateCount++;
        draw();
        CollectionAssert.AreEqual(new[] { 0, 1, 3, 7 }, plotter.colorChangeIndices);
        Assert.AreEqual(Color.cyan, plotter.lineColors[0]);
        Assert.AreEqual(Color.magenta, plotter.lineColors[1]);
    }

    private GroundTrackTruePath[] CreateFleet(int count)
    {
        var template = Resources.Load<GameObject>("Prefabs/OrbitLineTemplate");
        var tracks = new GroundTrackTruePath[count];
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                var craft = new GameObject("Spacecraft " + i);
                craft.transform.SetParent(root.transform);
                craft.AddComponent<SpacecraftController>().spacecraftParentBodyIndex = 1;
                SpacecraftStateUtilities.SpacecraftList.Add(craft);
            }
            var controller = SpacecraftStateUtilities.SpacecraftList[i].GetComponent<SpacecraftController>();
            controller.spacecraftIndex = i;
            var orbit = i == 0 ? track.GetComponentInParent<OsculatingOrbitLine>() :
                Object.Instantiate(template, root.transform).GetComponent<OsculatingOrbitLine>();
            controller.orbitLine = orbit.gameObject;
            tracks[i] = orbit.groundTrackLineTruePath;
            tracks[i].InitializeTruePathGroundTrack(i);
            FirstSegment(tracks[i]).positionCount = 0;
        }
        return tracks;
    }

    private static LineRenderer FirstSegment(GroundTrackTruePath target)
    {
        return target.GetComponentInChildren<LineRenderer>(true);
    }

    private static Action DrawTrack(GroundTrackTruePath target)
    {
        return (Action)Delegate.CreateDelegate(typeof(Action), target, "FixedUpdate");
    }

    private static VizMessage AddFleetFrame(int count)
    {
        var sample = Frame();
        for (int i = 1; i < count; i++)
        {
            var craft = sample.Spacecraft[0].Clone();
            craft.Position[1] = i; // [m]
            sample.Spacecraft.Add(craft);
        }
        MessageList.AddLiveMessage(sample);
        return sample;
    }

    [Test]
    public void GroupSkipsScriptHiddenPeerUntilASeekRestoresIt()
    {
        var tracks = CreateFleet(3);
        AddFleetFrame(3);
        AddFleetFrame(3).Spacecraft[1].ShowTrueTrajectoryGroundTrack = -1;
        MessageList.SetNextIndex(1);
        DrawTrack(tracks[0])();
        var peer = tracks[1];
        var segment = FirstSegment(peer);
        Assert.Zero(segment.positionCount);
        DrawTrack(peer)();
        Assert.IsFalse(segment.gameObject.activeInHierarchy || peer.markerSphere.activeSelf);
        Assert.Zero(segment.positionCount);
        Assert.AreEqual(2, FirstSegment(tracks[2]).positionCount);
        MessageList.SetNextIndex(0);
        DrawTrack(peer)();
        Assert.IsTrue(segment.gameObject.activeInHierarchy && peer.markerSphere.activeSelf);
        Assert.AreEqual(2, segment.positionCount);
        Assert.AreEqual(segment.GetPosition(0), peer.markerSphere.transform.localPosition);
    }

    [Test]
    public void GroundTrackGroupRebuildsOnceRegardlessOfCallbackOrder()
    {
        var tracks = CreateFleet(18);
        AddFleetFrame(tracks.Length);
        AddFleetFrame(tracks.Length);
        MessageList.SetNextIndex(1);

        DrawTrack(tracks[15])();
        for (int i = 0; i < 16; i++)
        {
            var segment = FirstSegment(tracks[i]);
            Assert.AreEqual(2, segment.positionCount);
            Assert.AreEqual(Radius * new Vector3(i, 0, -10).normalized, segment.GetPosition(0));
        }
        Assert.AreEqual(0, FirstSegment(tracks[16]).positionCount);
        DrawTrack(tracks[17])();
        Assert.AreEqual(2, FirstSegment(tracks[16]).positionCount);

        // A later callback must still move its marker, without resubmitting the history.
        line.SetPosition(0, Vector3.down);
        draw();
        Assert.AreEqual(Vector3.down, line.GetPosition(0));
        Assert.AreEqual(line.GetPosition(1), track.markerSphere.transform.localPosition);
    }

    [Test]
    public void GroundTrackGroupSkipsOtherBodiesHiddenTracksAndMissingLines()
    {
        var tracks = CreateFleet(6);
        var frame = AddFleetFrame(tracks.Length);
        frame.Spacecraft[1].GroundTrackBodyName = "Earth";
        tracks[2].ToggleTruePathGroundTrackLine(false);
        tracks[3].enabled = false;
        SpacecraftStateUtilities.SpacecraftList[4].GetComponent<SpacecraftController>().orbitLine = null;
        draw();
        for (int i = 1; i < 5; i++) Assert.AreEqual(0, FirstSegment(tracks[i]).positionCount);
        Assert.AreEqual(1, FirstSegment(tracks[5]).positionCount);

        DrawTrack(tracks[1])();
        CheckPoint(FirstSegment(tracks[1]), 0, Radius * Vector3.right);
        line.SetPosition(0, Vector3.down);
        tracks[2].ToggleTruePathGroundTrackLine(true);
        DrawTrack(tracks[2])();
        Assert.AreEqual(1, FirstSegment(tracks[2]).positionCount);
        Assert.AreEqual(Vector3.down, line.GetPosition(0));
    }

    [Test]
    public void GroundTrackGroupKeepsColorsAndRefreshesPausedMarkers()
    {
        var tracks = CreateFleet(2);
        var second = DrawTrack(tracks[1]);
        AddFleetFrame(2);
        var current = AddFleetFrame(2);
        current.Spacecraft[1].GroundTrackLineColor.Add(new[] { 255, 0, 0 });
        MessageList.SetNextIndex(1);
        draw();
        var segments = tracks[1].GetComponentsInChildren<LineRenderer>(true);
        Assert.AreEqual(2, segments.Length);
        Assert.AreEqual(1, track.GetComponentsInChildren<LineRenderer>(true).Length);
        Assert.AreEqual(Color.red, segments[1].startColor);
        Assert.AreEqual(segments[0].GetPosition(1), segments[1].GetPosition(0));
        second();

        current.Spacecraft[1].Position[0] = 0; // [m]
        MessageList.VisibleHistoryUpdateCount++;
        draw();
        Assert.AreEqual(Radius * Vector3.right, segments[1].GetPosition(0));
        second();
        Assert.AreEqual(Radius * Vector3.right, tracks[1].markerSphere.transform.localPosition);
        Assert.AreEqual(Radius * Vector3.back, track.markerSphere.transform.localPosition);
    }

    [Test]
    public void GroundTrackGroupReusesStorageAndPreservesLiveAppends()
    {
        var tracks = CreateFleet(16);
        AddFleetFrame(tracks.Length);
        AddFleetFrame(tracks.Length);
        draw();
        MessageList.VisibleHistoryUpdateCount++;
        AllocationAssert.NoManagedAllocations(draw);
        var last = FirstSegment(tracks[15]);
        Assert.AreEqual(2, last.positionCount);
        last.SetPosition(0, Vector3.down);
        AddFleetFrame(tracks.Length);
        AddFleetFrame(tracks.Length);
        MessageList.SetNextIndex(3);
        draw();
        Assert.AreEqual(2, last.positionCount);
        DrawTrack(tracks[15])();
        Assert.AreEqual(4, last.positionCount);
        Assert.AreEqual(Vector3.down, last.GetPosition(0));
        Assert.AreEqual(last.GetPosition(3), tracks[15].markerSphere.transform.localPosition);
    }

    [Test]
    public void GroundTrackGroupLeavesCompletedTrackAloneIfItsControllerChangesParent()
    {
        var tracks = CreateFleet(2);
        var sample = AddFleetFrame(2);
        sample.Spacecraft[1].GroundTrackBodyName = "Earth";
        draw();
        CheckPoint(line, 0, Radius * Vector3.back);

        // A controller may update its parent after its track has already run this tick.
        SpacecraftStateUtilities.SpacecraftList[0].GetComponent<SpacecraftController>().spacecraftParentBodyIndex = 0;
        DrawTrack(tracks[1])();
        CheckPoint(line, 0, Radius * Vector3.back);
        Assert.AreEqual(line.GetPosition(0), track.markerSphere.transform.localPosition);

        draw();
        CheckPoint(line, 0, Radius * Vector3.right);
        Assert.AreEqual(line.GetPosition(0), track.markerSphere.transform.localPosition);
    }

    [Test]
    public void GroundTrackGroupShrinksForLongHistories()
    {
        var tracks = CreateFleet(4);
        const int count = 16_385; // Only three histories fit in the 65,536-vertex budget.
        var sample = AddFleetFrame(tracks.Length);
        for (int i = 1; i < count; i++) MessageList.AddLiveMessage(sample);
        draw();
        Assert.AreEqual(count, FirstSegment(tracks[2]).positionCount);
        Assert.AreEqual(0, FirstSegment(tracks[3]).positionCount);
        DrawTrack(tracks[3])();
        Assert.AreEqual(count, FirstSegment(tracks[3]).positionCount);
    }

    [TestCase(0)]
    [TestCase(9)]
    public void MissingOrZeroBodyRotationKeepsGroundTrackOnSurface(int entries)
    {
        var frame = Frame();
        var rotation = frame.CelestialBodies[1].Rotation;
        rotation.Clear();
        rotation.Add(new double[entries]);
        MessageList.AddLiveMessage(frame);
        StartTrack(0);
        Assert.AreEqual(Radius, track.markerSphere.transform.localPosition.magnitude, 1e-5);
        CheckPoint(line, 0, Radius * Vector3.back);
        CollectionAssert.AreEqual(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 },
            MessageList.GetRotationDCM_BSK(false, 1, 0));
        Assert.AreEqual(entries, rotation.Count);

        var next = Frame();
        next.Spacecraft[0].Position[1] = 10; // [m]
        MessageList.AddLiveMessage(next);
        MessageList.SetNextIndex(1);
        draw();
        CheckPoint(line, 1, Radius * (Vector3.back + Vector3.right).normalized);
    }
}
#endif
