/*
 ISC License

 Copyright (c) 2025, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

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
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Assertions.Comparers;
using Bodies = CelestialBodyStateUtilities;
using Settings = VizardGUISettings;

public class TestTruePathTrajectory : PlaybackTestFixture
{
    private GameObject root;
    private Camera previousCamera;
    private (bool live, bool mostRecent) previousStream;
    private TruePathOrbitLine line1;
    private TruePathOrbitLine line2;

    [SetUp]
    public void CreateScene()
    {
        previousCamera = MainCameraUtilities.MainCamera;
        previousStream = (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage);
        ResetTrajectoryState();
        LoadOrbitRecording();

        root = new GameObject("Trajectory test");
        MainCameraUtilities.MainCamera = root.AddComponent<Camera>();
        MainCameraUtilities.MainCamera.enabled = false;
        MainCameraUtilities.CameraInUnitTestMode = true;

        CreateBody(0, "earth");
        CreateBody(1, "moon");
        line1 = CreateSpacecraftAndLine(0);
        line2 = CreateSpacecraftAndLine(1);
        MainCameraUtilities.CameraTarget = SpacecraftStateUtilities.SpacecraftList[0];
        MainCameraUtilities.CameraTargetIndex = 0;
        MainCameraUtilities.CameraTargetIsSpacecraftOrEffector = true;
        Settings.TruePathLinesVisible = true;
    }

    private static void ResetTrajectoryState()
    {
        MainCameraUtilities.ResetMainCameraUtilities();
        SpacecraftStateUtilities.ResetSpacecraftStateUtilities();
        Bodies.ResetCelestialBodyStateUtilities();
        Settings.ResetVizardGUISettings();
    }

    private void CreateBody(int index, string key)
    {
        var body = Object.Instantiate(Resources.Load<GameObject>("Prefabs/CelestialBodyTemplate"), root.transform);
        body.GetComponent<PlanetController>().InitializeCelestialBody(index, key, false, inTestMode: true);
        Bodies.IndexToBodyDictionary[index] = body.name;
    }

    private TruePathOrbitLine CreateSpacecraftAndLine(int index)
    {
        var prefab = Resources.Load<GameObject>("Prefabs/basiliskSpacecraftTemplate");
        var craft = Object.Instantiate(prefab, root.transform);
        craft.GetComponent<SpacecraftController>().InitializeSpacecraft(index, inTestMode: true);
        SpacecraftStateUtilities.SpacecraftList.Add(craft);
        var host = new GameObject($"Trajectory {index}");
        host.transform.SetParent(root.transform);
        host.AddComponent<TruePathLinePlotter>();
        var line = host.AddComponent<TruePathOrbitLine>();
        line.InitializeTruePathLine(craft, index, isUnitTest: true);
        return line;
    }

    [TearDown]
    public void DestroyScene()
    {
        Object.DestroyImmediate(root);
        MainCameraUtilities.MainCamera = previousCamera;
        (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage) = previousStream;
        ResetTrajectoryState();
    }

    private void UpdateLines()
    {
        line1.CallTruePathUpdate();
        line2.CallTruePathUpdate();
    }

    private static void CheckPoint(TruePathOrbitLine line, int index, Vector3 expected)
    {
        Vector3 actual = line.Sample_pointToDrawOnscreen(index);
        // Some solar system coordinates are smaller than the absolute tolerance.
        if (!expected.Equals(Vector3.zero))
        {
            Assert.AreNotEqual(Vector3.zero, actual, $"Point {index} on {line.name} collapsed to the origin");
        }
        Assert.That(Vector3.Distance(expected, actual), Is.LessThanOrEqualTo(FloatComparer.kEpsilon),
            $"Point {index} on {line.name}: expected {expected:G9}, got {actual:G9}");
    }

    [Test]
    public void CameraTargetRelativeTrajectory()
    {
        Settings.TruePathLineMode = 1;
        Settings.RelativeTruePathChangeCount++;
        Bodies.ViewIsLocal = false;
        Bodies.ViewIsSpacecraftLocal = false;
        line1.CallTruePathUpdate();

        var history = line1.Sample_mySpacecraftPositionHistoryBSK(0, 10);
        for (int i = 0; i < 10; i++)
        {
            Assert.AreEqual(MessageList.GetMessageAtIndex(i).Spacecraft[0].Position.ToArray(), history[i]);
        }

        // These reference points use absolute coordinates at solar system scale.
        CheckPoint(line1, 99, new Vector3(0.3193563f, 0, -0.2527806f));
        CheckPoint(line1, 167, new Vector3(0.3520018f, 0, 0.06392068f));
        CheckPoint(line1, 563, new Vector3(-0.2661532f, 0, -0.2781071f));

        // Local views use the current spacecraft position as their origin.
        Bodies.ViewIsLocal = true;
        Bodies.ViewIsSpacecraftLocal = true;
        CheckPoint(line1, 99, LocalPosition(99, 1));
        Bodies.ViewIsSpacecraftLocal = false;
        CheckPoint(line1, 167, LocalPosition(167, 1e-5));
    }

    private static Vector3 LocalPosition(int index, double unitsPerMeter)
    {
        var current = MessageList.CurrentMessage.Spacecraft[0].Position;
        var sample = MessageList.GetMessageAtIndex(index).Spacecraft[0].Position;
        return new Vector3((float)((sample[1] - current[1]) * unitsPerMeter),
            (float)((sample[2] - current[2]) * unitsPerMeter), (float)((current[0] - sample[0]) * unitsPerMeter));
    }

    [Test]
    public void SpacecraftRelativeHillFrame()
    {
        double[] dcm =
        {
            -0.839172915364253, 0.543864705711867, 7.46880440030615E-08,
            0.543864705711868, 0.839172915364256, -9.11783349279405E-09,
            -6.76350514581911E-08, 3.29687521579662E-08, -0.999999999999997
        };
        CheckSpacecraftFrame(1, dcm, new[] { -0.108003984384132, -11.1798182128502, 2.99999997783004 },
            new Vector3(-1.774578E-05f, -2.340374E-13f, -1.105896E-05f),
            new Vector3(-1.774578f, -2.340374E-08f, -1.105896f));
    }

    [Test]
    public void SpacecraftRelativeVelocityFrame()
    {
        double[] dcm =
        {
            -0.898893864524172, 0.438166429933644, 7.5242533214968E-08,
            0.438166429933645, 0.898893864524174, 0,
            -6.76350514581911E-08, 3.29687521579662E-08, -0.999999999999997
        };
        CheckSpacecraftFrame(2, dcm, new[] { -0.291508294896689, -11.1765389565387, 2.99999997783004 },
            new Vector3(-1.312929E-05f, 2.532594E-14f, -7.724908E-06f),
            new Vector3(-1.312929f, 2.532594E-09f, -0.7724907f));
    }

    private void CheckSpacecraftFrame(int mode, double[] dcm, double[] relativePosition,
        Vector3 planetPoint, Vector3 spacecraftPoint)
    {
        Bodies.ViewIsLocal = true;
        Bodies.ViewIsSpacecraftLocal = false;
        Settings.TruePathLineMode = 2;
        Settings.SpacecraftRelativeOrbitMode = mode;
        Settings.RelativeTruePathChangeCount++;
        SpacecraftStateUtilities.UpdateChiefSpacecraft(1);
        Assert.AreEqual(1, Settings.ChiefSpacecraftIndex);
        UpdateLines();
        CheckRelativeFrame(line1);
        Assert.AreEqual(1, line1.GetIndexOfRelativeBody());

        double[] origin = { 328364972.723979, 235619259.822744, 3 };
        CheckRotatingFrame(dcm, origin, relativePosition, new double[3]);
        CheckPoint(line1, 5, planetPoint);
        CheckPointCounts(0);

        MainCameraUtilities.UnitTestCameraPosition = new double[] { 350, 0, 350 };
        Bodies.ViewIsSpacecraftLocal = true;
        UpdateLines();
        CheckRotatingFrame(dcm, origin, relativePosition, new double[3]);
        CheckPoint(line1, 5, spacecraftPoint);
        CheckPointCounts(0);
    }

    private void CheckRotatingFrame(double[] dcm, double[] origin, double[] first, double[] second)
    {
        // The rotating frame and relative positions must be independent of the camera view.
        foreach (var line in new[] { line1, line2 })
        {
            Assert.That(line.Sample_rotatingFrameDCMs(16), Is.EqualTo(dcm).Within(FloatComparer.kEpsilon));
            Assert.That(line.Sample_rotatingFramePositions(700), Is.EqualTo(origin).Within(FloatComparer.kEpsilon));
        }
        Assert.That(line1.Sample_relativeToRotatingFrameBodyPositions_BSK(821),
            Is.EqualTo(first).Within(FloatComparer.kEpsilon));
        Assert.That(line2.Sample_relativeToRotatingFrameBodyPositions_BSK(821),
            Is.EqualTo(second).Within(FloatComparer.kEpsilon));
    }

    private void CheckPointCounts(int secondCount)
    {
        Assert.AreEqual(951, line1.GetCount_pointsToDrawOnscreen());
        Assert.AreEqual(secondCount, line2.GetCount_pointsToDrawOnscreen());
    }

    private static void CheckRelativeFrame(TruePathOrbitLine line)
    {
        Assert.AreEqual(Settings.TruePathLineMode, line.GetLastFrameTruePathLineMode());
        Assert.AreEqual(Settings.SpacecraftRelativeOrbitMode, line.GetLastFrameSpacecraftRelMode());
        Assert.AreEqual(Settings.ChiefSpacecraftIndex, line.GetIndexOfRelativeSpacecraft());
        // The default (-1) selects each spacecraft's own parent body.
        Assert.AreEqual(-1, Settings.RelativeBodyIndex);
        Assert.AreNotEqual(Settings.RelativeBodyIndex, line.GetIndexOfRelativeBody());
    }

    [Test]
    public void SpacecraftRelativeInertialFrame()
    {
        Bodies.ViewIsSpacecraftLocal = true;
        Bodies.ViewIsLocal = true;
        Settings.TruePathLineMode = 2;
        Settings.SpacecraftRelativeOrbitMode = 3;
        SpacecraftStateUtilities.UpdateChiefSpacecraft(0);
        Settings.RelativeTruePathChangeCount++;
        Assert.AreEqual(0, Settings.ChiefSpacecraftIndex);
        UpdateLines();
        CheckRelativeFrame(line1);
        CheckRelativeFrame(line2);
        Assert.AreEqual(1, line1.GetIndexOfRelativeBody());

        var history = line2.Sample_mySpacecraftPositionHistoryBSK(150, 5);
        var relative = line2.Sample_relativeToBodyPositions_Unity(150, 5);
        for (int i = 0; i < 5; i++)
        {
            var message = MessageList.GetMessageAtIndex(150 + i);
            var position = message.Spacecraft[1].Position.ToArray();
            var chief = message.Spacecraft[line2.GetIndexOfRelativeSpacecraft()].Position.ToArray();
            Assert.AreEqual(position, history[i]);
            Assert.AreEqual(OrbitVectorMath.TransformFromBSKCStoUnity(OrbitVectorMath.Subtract(position, chief)),
                relative[i]);
        }

        CheckPoint(line2, 99, new Vector3(5f, 3f, -10f));
        Bodies.ViewIsSpacecraftLocal = false;
        CheckPoint(line2, 167, new Vector3(5E-05f, 3E-05f, -0.0001f));
        Bodies.ViewIsLocal = false;
        CheckPoint(line2, 563, new Vector3(5E-09f, 3E-09f, -1E-08f));
    }

    [Test]
    public void CelestialBodyRelativeTrajectory()
    {
        Bodies.ViewIsSpacecraftLocal = true;
        Bodies.ViewIsLocal = true;
        Settings.TruePathLineMode = 3;
        Settings.SpacecraftRelativeOrbitMode = 3;
        Settings.RelativeTruePathChangeCount++;
        UpdateLines();
        CheckRelativeFrame(line1);
        CheckRelativeFrame(line2);
        int bodyIndex = line1.GetIndexOfRelativeBody();
        Assert.AreEqual(1, bodyIndex);

        var history = line1.Sample_mySpacecraftPositionHistoryBSK(226, 5);
        var relative = line1.Sample_relativeToBodyPositions_Unity(226, 5);
        for (int i = 0; i < 5; i++)
        {
            var message = MessageList.GetMessageAtIndex(226 + i);
            var position = message.Spacecraft[0].Position.ToArray();
            var body = message.CelestialBodies[bodyIndex].Position.ToArray();
            Assert.AreEqual(position, history[i]);
            Assert.AreEqual(OrbitVectorMath.TransformFromBSKCStoUnity(OrbitVectorMath.Subtract(position, body)),
                relative[i]);
        }

        Vector3 offset = OrbitVectorMath.ReturnVector3(line1.Sample_relativeToBodyPositions_Unity(83, 1)[0]);
        CheckPoint(line1, 83, Bodies.GetCelestialBodyObject(bodyIndex).transform.position + offset);
        Bodies.ViewIsSpacecraftLocal = false;
        line1.CallTruePathUpdate();
        offset = OrbitVectorMath.ReturnVector3(line1.Sample_relativeToBodyPositions_Unity(167, 1)[0]);
        var origin = MainCameraUtilities.GetScaledObjectPositionRelToCamTgt(bodyIndex, false);
        CheckPoint(line1, 167, OrbitVectorMath.ReturnVector3(origin) + offset / (float)Bodies.GetCurrentScale());
        Bodies.ViewIsLocal = false;
        line1.CallTruePathUpdate();
        CheckPoint(line1, 563, new Vector3(-0.03220068f, 0, 0.02761615f));
    }

    [Test]
    public void TwoBodyRotatingFrame()
    {
        Bodies.ViewIsSpacecraftLocal = true;
        Bodies.ViewIsLocal = true;
        Settings.RotatingFrameBody1Index = 0;
        Settings.RotatingFrameBody2Index = 1;
        Bodies.CalculateRotatingFramePositionAndVelocityHistories();
        Settings.TruePathLineMode = 4;
        Settings.RelativeTruePathChangeCount++;
        UpdateLines();
        Assert.AreEqual(Settings.TruePathLineMode, line1.GetLastFrameTruePathLineMode());

        // Use the array-based reference calculations, independent of the cached frame history.
        double[] Axes(int row)
        {
            var pair = MessageList.GetMessageAtIndex(row).CelestialBodies;
            return OrbitVectorMath.CalculateRotatingFrame(
                OrbitVectorMath.Subtract(pair[1].Position.ToArray(), pair[0].Position.ToArray()),
                OrbitVectorMath.Subtract(pair[1].Velocity.ToArray(), pair[0].Velocity.ToArray()));
        }

        double[] Origin(int row)
        {
            var pair = MessageList.GetMessageAtIndex(row).CelestialBodies;
            return OrbitVectorMath.CalculateCenterOfMass(pair[0].Position.ToArray(), pair[1].Position.ToArray(),
                Bodies.GetMu("earth"), Bodies.GetMu("moon"));
        }

        double[] InPairFrame(int row, int craft)
        {
            var position = MessageList.GetMessageAtIndex(row).Spacecraft[craft].Position.ToArray();
            return OrbitVectorMath.ApplyTransformationMatrixToVector(Axes(row),
                OrbitVectorMath.Subtract(position, Origin(row)));
        }

        void CheckView(int row)
        {
            CheckRotatingFrame(Axes(16), Origin(700), InPairFrame(821, 0), InPairFrame(821, 1));
            int current = MessageList.CurrentIndex;
            var toInertial = OrbitVectorMath.TransposeMatrix(Axes(current));
            var offset = Origin(current);
            if (Bodies.ViewIsLocal)
                offset = OrbitVectorMath.Subtract(offset, MessageList.CurrentMessage.Spacecraft[0].Position.ToArray());
            double scale = Bodies.ViewIsSpacecraftLocal ? Bodies.GetCurrentScale() : 1 / Bodies.GetCurrentScale();
            for (int i = 0; i < 2; i++)
            {
                var relative = OrbitVectorMath.ApplyTransformationMatrixToVector(toInertial, InPairFrame(row, i));
                var p = OrbitVectorMath.ScaleVector(OrbitVectorMath.Add(relative, offset), scale);
                CheckPoint(i == 0 ? line1 : line2, row, new Vector3((float)p[1], (float)p[2], (float)-p[0]));
            }
            CheckPointCounts(951);
        }

        CheckView(5);
        MainCameraUtilities.UnitTestCameraPosition = new double[] { 88, 12, 65 };
        Bodies.ViewIsSpacecraftLocal = false;
        UpdateLines();
        CheckView(88);
        Bodies.ViewIsLocal = false;
        UpdateLines();
        CheckView(88);
    }

    [Test]
    public void SpacecraftFixedFrame()
    {
        Bodies.ViewIsSpacecraftLocal = true;
        Bodies.ViewIsLocal = true;
        Settings.TruePathLineMode = 5;
        Settings.FixedBodyIsSpacecraft = true;
        Settings.FixedBodyIndex = 1;
        Settings.RelativeTruePathChangeCount++;
        UpdateLines();
        Assert.AreEqual(Settings.TruePathLineMode, line1.GetLastFrameTruePathLineMode());

        double[] dcm =
        {
            0.483630006189873, 0.428516155878856, 0.763201101455961,
            -0.814815398085568, -0.0980213144111087, 0.571373510904886,
            0.319652755588687, -0.898201383917842, 0.301755513243143
        };
        Assert.That(line1.Sample_fixedFrameDCMs(256), Is.EqualTo(dcm).Within(FloatComparer.kEpsilon));
        Assert.That(line2.Sample_fixedFrameDCMs(256), Is.EqualTo(dcm).Within(FloatComparer.kEpsilon));
        double[] expected = { -6.08555527679512, 8.25750719412046, 5.36466139771373 };
        Assert.That(line1.Sample_scRelativeToFixedBodyPositions_fixedBSK(444),
            Is.EqualTo(expected).Within(FloatComparer.kEpsilon));
        Assert.That(line2.Sample_scRelativeToFixedBodyPositions_fixedBSK(444),
            Is.EqualTo(new double[3]).Within(FloatComparer.kEpsilon));

        CheckPoint(line1, 5, new Vector3(-0.0221054f, 0.1655897f, 0.03715974f));
        Bodies.ViewIsSpacecraftLocal = false;
        UpdateLines();
        CheckPoint(line1, 5, new Vector3(-2.21054E-07f, 1.655897E-06f, 3.715974E-07f));
        Bodies.ViewIsLocal = false;
        UpdateLines();
        var target = MessageList.CurrentMessage.Spacecraft[0].Position;
        var targetSolar = new Vector3((float)target[1], (float)target[2], (float)-target[0]) /
                          (float)Bodies.HelioCenteredViewScale;
        CheckPoint(line1, 5, targetSolar + new Vector3(-2.21054E-11f, 1.655897E-10f, 3.715974E-11f));
        CheckPointCounts(0);
    }

    [TestCase(1, 1, false, TestName = "LiveTrajectorySolarInertial")]
    [TestCase(2, 1, false, TestName = "LiveTrajectoryChiefHill")]
    [TestCase(2, 2, false, TestName = "LiveTrajectoryChiefVelocity")]
    [TestCase(2, 3, false, TestName = "LiveTrajectoryChiefInertial")]
    [TestCase(3, 1, false, TestName = "LiveTrajectoryBodyRelative")]
    [TestCase(4, 1, false, TestName = "LiveTrajectoryTwoBodyRotating")]
    [TestCase(5, 1, false, TestName = "LiveTrajectoryBodyFixed")]
    [TestCase(5, 1, true, TestName = "LiveTrajectorySpacecraftFixed")]
    public void LiveTrajectoryMatchesBufferedPlayback(int mode, int relativeMode, bool fixedToSpacecraft)
    {
        var frames = StartLiveTrajectory();
        MainCameraUtilities.CameraTarget = SpacecraftStateUtilities.SpacecraftList[1];
        MainCameraUtilities.CameraTargetIndex = 1;
        Bodies.ViewIsLocal = mode != 1;
        Bodies.ViewIsSpacecraftLocal = false;
        Settings.TruePathLineMode = mode;
        Settings.SpacecraftRelativeOrbitMode = relativeMode;
        Settings.FixedBodyIsSpacecraft = fixedToSpacecraft;
        Settings.FixedBodyIndex = 1;
        Settings.UseSpacecraftParentBodyForFixedFrameTraj = false;
        Settings.RelativeTruePathChangeCount++;
        if (mode == 2) SpacecraftStateUtilities.UpdateChiefSpacecraft(1);
        if (mode == 4)
        {
            Settings.RotatingFrameBody1Index = 0;
            Settings.RotatingFrameBody2Index = 1;
            Bodies.CalculateRotatingFramePositionAndVelocityHistories();
        }
        UpdateLines();

        MessageList.AddLiveMessage(frames[2]);
        MessageList.SetNextIndex(2);
        UpdateLines();
        Assert.AreEqual(3, line1.GetCount_pointsToDrawOnscreen());
        CheckLatestLivePoint();

        // The reference spacecraft can update first, and several messages can arrive between ticks.
        MessageList.AddLiveMessage(frames[3]);
        MessageList.AddLiveMessage(frames[4]);
        MessageList.SetNextIndex(4);
        line2.CallTruePathUpdate();
        line1.CallTruePathUpdate();
        var first = PlottedPoints(line1);
        var second = PlottedPoints(line2);
        Assert.AreEqual(frames.Length, first.Length);
        Assert.AreEqual(mode == 2 || fixedToSpacecraft ? 0 : frames.Length, second.Length);
        CheckLatestLivePoint();

        // Recompute the same history from scratch, including the shared reference frame.
        DataManager.IsLiveSim = false;
        MessageList.VisibleHistoryUpdateCount++;
        if (mode == 4) Bodies.CalculateRotatingFramePositionAndVelocityHistories();
        UpdateLines();
        Assert.AreNotEqual(Vector3.zero, line1.truePathLinePlotter.pointsToDrawOnscreen[3]);
        Assert.AreEqual(first, PlottedPoints(line1));
        Assert.AreEqual(second, PlottedPoints(line2));
    }

    private static Vector3[] PlottedPoints(TruePathOrbitLine line)
    {
        return line.truePathLinePlotter.pointsToDrawOnscreen.Take(line.GetCount_pointsToDrawOnscreen()).ToArray();
    }

    [TestCase(1, 1, false)]
    [TestCase(2, 1, false)]
    [TestCase(2, 2, false)]
    [TestCase(2, 3, false)]
    [TestCase(3, 1, false)]
    [TestCase(4, 1, false)]
    [TestCase(5, 1, false)]
    [TestCase(5, 1, true)]
    public void LiveAppendReusesSpareHistoryRows(int mode, int relativeMode, bool fixedToSpacecraft)
    {
        var frames = StartLiveTrajectory();
        ConfigureTrajectory(mode, relativeMode, true, fixedToSpacecraft);
        UpdateLines();
        MessageList.AddLiveMessage(frames[2]);
        MessageList.SetNextIndex(2);
        UpdateLines();
        var vertices = line1.truePathLinePlotter.pointsToDrawOnscreen;

        // Queue two messages within the newly reserved capacity. Include shared frame updates.
        MessageList.AddLiveMessage(frames[3]);
        MessageList.AddLiveMessage(frames[4]);
        MessageList.SetNextIndex(4);
        AllocationAssert.NoManagedAllocations(UpdateLines);
        Assert.AreSame(vertices, line1.truePathLinePlotter.pointsToDrawOnscreen);
        Assert.AreEqual(5, line1.GetCount_pointsToDrawOnscreen());
        CheckLatestLivePoint();
    }

    [Test]
    public void LiveHistoryGrowsGeometricallyAndRendersOnlyValidPoints()
    {
        var frames = StartLiveTrajectory();
        var path = CreateLiveOrbit().truePathOrbitLine;
        var renderer = path.GetComponentInChildren<LineRenderer>(true);
        MainCameraUtilities.SolarSystemViewRequested();
        path.CallTruePathUpdate();
        var vertices = path.truePathLinePlotter.pointsToDrawOnscreen;
        int replacements = 0;
        for (int i = 2; i < 130; i++)
        {
            // Cycle the positions, but keep the stream clock moving forward.
            var telemetry = frames[i % frames.Length].Clone();
            telemetry.Settings = null;
            telemetry.CurrentTime.FrameNumber = i + 1;
            telemetry.CurrentTime.SimTimeElapsed = MessageList.GetMessageAtIndex(i - 1).CurrentTime.SimTimeElapsed + 1e9; // [ns]
            MessageList.AddLiveMessage(telemetry);
            MessageList.SetNextIndex(i);
            path.CallTruePathUpdate();
            var current = path.truePathLinePlotter.pointsToDrawOnscreen;
            if (!ReferenceEquals(vertices, current)) replacements++;
            vertices = current;
            Assert.AreEqual(i + 1, path.GetCount_pointsToDrawOnscreen());
            Assert.AreEqual(i + 1, renderer.positionCount);
            Assert.AreEqual(vertices[i], renderer.GetPosition(i));
        }
        Assert.LessOrEqual(replacements, 12, "128 single appends should need only logarithmically many resizes");
        CheckSolarOrbit(path, 0);

        MessageList.CompressLiveMessages(1, 4);
        path.CallTruePathUpdate();
        Assert.AreEqual(33, renderer.positionCount);
        Assert.Less(path.truePathLinePlotter.pointsToDrawOnscreen.Length, 130);
        CheckSolarOrbit(path, 0);
    }

    [Test]
    public void LiveRotatingHistoryRebuildsAfterCompressionAndQueuedMessages()
    {
        var frames = StartLiveTrajectory();
        for (int i = 2; i < frames.Length; i++) MessageList.AddLiveMessage(frames[i]);
        ConfigureTrajectory(4, 1, true, false);
        UpdateLines();
        var retained = line1.Sample_rotatingFramePositions(2);
        Assert.AreNotEqual(line1.Sample_rotatingFramePositions(1), retained);

        MessageList.CompressLiveMessages(1, 2);
        MessageList.AddLiveMessage(frames[0]);
        MessageList.AddLiveMessage(frames[1]);
        Assert.AreEqual(5, MessageList.TimestepsTotal);
        MessageList.SetNextIndex(4);
        UpdateLines();
        Assert.AreEqual(retained, line1.Sample_rotatingFramePositions(1));
        var projected = PlottedPoints(line1);
        MessageList.VisibleHistoryUpdateCount++;
        Bodies.CalculateRotatingFramePositionAndVelocityHistories();
        UpdateLines();
        Assert.AreEqual(projected, PlottedPoints(line1));
    }

    private static VizProtobufferMessage.VizMessage[] StartLiveTrajectory()
    {
        // Replay a short section of the two-spacecraft Earth-Moon recording through the live API.
        var frames = Enumerable.Range(0, 5).Select(i => MessageList.GetMessageAtIndex(i).Clone()).ToArray();
        frames[3].Spacecraft[1].Position[0] += 1000; // [m] vary the separation inside the batch
        MessageList.ResetForTests();
        DataManager.IsLiveSim = true;
        MessageList.AddLiveMessage(frames[0]);
        MessageList.AddLiveMessage(frames[1]);
        MessageList.SetNextIndex(1);
        return frames;
    }

    private void CheckLatestLivePoint()
    {
        // The latest vertex must coincide with spacecraft 0 in every reference frame.
        var craft = MessageList.CurrentMessage.Spacecraft;
        var position = craft[0].Position.ToArray();
        if (Bodies.ViewIsLocal)
        {
            position = OrbitVectorMath.Subtract(position, craft[MainCameraUtilities.CameraTargetIndex].Position.ToArray());
        }
        double scale = Bodies.GetCurrentScale();
        var expected = new Vector3((float)(position[1] / scale), (float)(position[2] / scale), (float)(-position[0] / scale));
        var actual = line1.truePathLinePlotter.pointsToDrawOnscreen[MessageList.CurrentIndex];
        Assert.Less(Vector3.Distance(expected, actual), 1e-5f, $"Expected {expected:G9}, got {actual:G9}");
    }

    [Test]
    public void LiveTrajectorySwitchToChiefFrameIncludesQueuedSample()
    {
        var frames = StartLiveTrajectory();
        Bodies.ViewIsLocal = true;
        Bodies.ViewIsSpacecraftLocal = false;
        Settings.TruePathLineMode = 1;
        UpdateLines();

        Settings.TruePathLineMode = 2;
        Settings.SpacecraftRelativeOrbitMode = 1;
        Settings.RelativeTruePathChangeCount++;
        SpacecraftStateUtilities.UpdateChiefSpacecraft(1);
        MessageList.AddLiveMessage(frames[2]);
        MessageList.SetNextIndex(2);
        UpdateLines();
        Assert.AreEqual(MessageList.TimestepsTotal, line1.GetCount_pointsToDrawOnscreen());
        Assert.AreEqual(0, line2.GetCount_pointsToDrawOnscreen());
    }

    [Test]
    public void LiveTrajectoryZoomFromPlanetToSolarViewKeepsAppendedPoint()
    {
        var frames = StartLiveTrajectory();
        Bodies.ViewIsLocal = true;
        Bodies.ViewIsSpacecraftLocal = false;
        Settings.TruePathLineMode = 1;
        UpdateLines();
        MessageList.AddLiveMessage(frames[2]);
        MessageList.SetNextIndex(2);
        UpdateLines();

        Bodies.ViewIsLocal = false;
        UpdateLines();
        Assert.AreEqual(3, line1.GetCount_pointsToDrawOnscreen());
        CheckLatestLivePoint();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PlanetSolarZoomRoundTripPreservesBufferedOrbits(bool targetMoon)
    {
        Settings.TruePathLineMode = 1;
        MessageList.SetNextIndex(167);
        if (targetMoon)
        {
            MainCameraUtilities.CameraTarget = Bodies.GetCelestialBodyObject(1);
            MainCameraUtilities.CameraTargetIndex = 1;
            MainCameraUtilities.CameraTargetIsSpacecraftOrEffector = false;
        }

        // Initialize in planet view and zoom without advancing playback or changing the target.
        MainCameraUtilities.LocalViewRequested();
        UpdateLines();
        var first = line1.truePathLinePlotter.pointsToDrawOnscreen;
        var second = line2.truePathLinePlotter.pointsToDrawOnscreen;
        var localFirst = first.ToArray();
        var localSecond = second.ToArray();

        MainCameraUtilities.SolarSystemViewRequested();
        UpdateLines();
        CheckSolarOrbit(line1, 0);
        CheckSolarOrbit(line2, 1);
        Assert.AreNotEqual(localFirst[99], first[99]);

        MainCameraUtilities.LocalViewRequested();
        UpdateLines();
        // Zooming only changes the projection. Reuse each line's vertex buffer.
        Assert.AreSame(first, line1.truePathLinePlotter.pointsToDrawOnscreen);
        Assert.AreSame(second, line2.truePathLinePlotter.pointsToDrawOnscreen);
        Assert.AreEqual(localFirst, first);
        Assert.AreEqual(localSecond, second);
    }

    [Test]
    public void PlanetSolarZoomPlotsLiveSamplesReceivedInBothViews()
    {
        var frames = StartLiveTrajectory();
        Settings.TruePathLineMode = 1;
        MainCameraUtilities.SolarSystemViewRequested();
        UpdateLines();

        // The live history grows beyond the number of points drawn on the first solar visit.
        MainCameraUtilities.LocalViewRequested();
        MessageList.AddLiveMessage(frames[2]);
        MessageList.SetNextIndex(2);
        UpdateLines();
        MainCameraUtilities.SolarSystemViewRequested();
        UpdateLines();
        CheckSolarOrbit(line1, 0);
        CheckSolarOrbit(line2, 1);

        MessageList.AddLiveMessage(frames[3]);
        MessageList.AddLiveMessage(frames[4]);
        MessageList.SetNextIndex(4);
        UpdateLines();
        CheckSolarOrbit(line1, 0);
        CheckSolarOrbit(line2, 1);
    }

    private static void CheckSolarOrbit(TruePathOrbitLine line, int spacecraft)
    {
        // Inspect the last update directly. The sampling helpers can trigger another projection.
        var points = line.truePathLinePlotter.pointsToDrawOnscreen;
        int count = line.GetCount_pointsToDrawOnscreen();
        Assert.AreEqual(MessageList.TimestepsTotal, count);
        double unitsPerMeter = 1 / Bodies.HelioCenteredViewScale;
        for (int i = 0; i < count; i++)
        {
            var position = MessageList.GetMessageAtIndex(i).Spacecraft[spacecraft].Position;
            var expected = new Vector3((float)(position[1] * unitsPerMeter), (float)(position[2] * unitsPerMeter),
                (float)(-position[0] * unitsPerMeter));
            Assert.AreEqual(expected, points[i], $"Spacecraft {spacecraft}, solar sample {i}");
        }
    }

    [TestCase(1, 1, false, false, TestName = "CoordinateRedrawSolar")]
    [TestCase(1, 1, true, false, TestName = "CoordinateRedrawPlanet")]
    [TestCase(2, 1, true, false, TestName = "CoordinateRedrawHill")]
    [TestCase(2, 2, true, false, TestName = "CoordinateRedrawVelocity")]
    [TestCase(2, 3, true, false, TestName = "CoordinateRedrawChiefInertial")]
    [TestCase(3, 1, true, false, TestName = "CoordinateRedrawBodyRelative")]
    [TestCase(4, 1, true, false, TestName = "CoordinateRedrawRotating")]
    [TestCase(5, 1, true, false, TestName = "CoordinateRedrawBodyFixed")]
    [TestCase(5, 1, true, true, TestName = "CoordinateRedrawSpacecraftFixed")]
    public void OrbitRedrawReusesHistory(int mode, int relativeMode, bool local, bool fixedToSpacecraft)
    {
        ConfigureTrajectory(mode, relativeMode, local, fixedToSpacecraft);
        // Build histories first, then move the camera target with playback and redraw both lines.
        MessageList.SetNextIndex(28);
        UpdateLines();
        MessageList.SetNextIndex(167);
        AllocationAssert.NoManagedAllocations(UpdateLines);
        Assert.AreEqual(951, line1.GetCount_pointsToDrawOnscreen());
        Assert.AreEqual(mode == 2 || Settings.FixedBodyIsSpacecraft ? 0 : 951, line2.GetCount_pointsToDrawOnscreen());
        CheckLatestLivePoint();
    }

    private static void ConfigureTrajectory(int mode, int relativeMode, bool local, bool fixedToSpacecraft)
    {
        MainCameraUtilities.CameraTarget = SpacecraftStateUtilities.SpacecraftList[1];
        MainCameraUtilities.CameraTargetIndex = 1;
        Bodies.ViewIsLocal = local;
        Bodies.ViewIsSpacecraftLocal = false;
        Settings.TruePathLineMode = mode;
        Settings.SpacecraftRelativeOrbitMode = relativeMode;
        Settings.ChiefSpacecraftIndex = 1;
        Settings.UseSpacecraftParentBodyForRelativeTraj = true;
        Settings.FixedBodyIsSpacecraft = fixedToSpacecraft;
        Settings.FixedBodyIndex = 1;
        Settings.UseSpacecraftParentBodyForFixedFrameTraj = false;
        if (mode == 4)
        {
            Settings.RotatingFrameBody1Index = 0;
            Settings.RotatingFrameBody2Index = 1;
            Bodies.CalculateRotatingFramePositionAndVelocityHistories();
        }
    }

    private static void AssertRedraws(int expected, System.Action update)
    {
        // Count the actual work on this thread without a hardware-dependent time limit.
        var recorder = UnityEngine.Profiling.Recorder.Get("Vizard.RedrawActualOrbit");
        Assert.IsTrue(recorder.isValid);
        recorder.enabled = false;
        recorder.FilterToCurrentThread();
        try
        {
            recorder.enabled = true;
            update();
        }
        finally
        {
            recorder.enabled = false;
            recorder.CollectFromAllThreads();
        }
        Assert.AreEqual(expected, recorder.sampleBlockCount, "Actual orbit redraws");
    }

    [TestCase(1, 1, false)]
    [TestCase(2, 1, false)]
    [TestCase(2, 2, false)]
    [TestCase(2, 3, false)]
    [TestCase(3, 1, false)]
    [TestCase(4, 1, false)]
    [TestCase(5, 1, false)]
    [TestCase(5, 1, true)]
    public void PausedOrbitReusesProjection(int mode, int relativeMode, bool fixedToSpacecraft)
    {
        ConfigureTrajectory(mode, relativeMode, true, fixedToSpacecraft);
        MessageList.SetNextIndex(167);
        UpdateLines();
        // Changing the viewing direction in planet view has no effect on world-space vertices.
        MainCameraUtilities.MainCamera.transform.rotation = Quaternion.Euler(10, 20, 0); // [deg]
        AssertRedraws(0, UpdateLines);
        CheckLatestLivePoint();
    }

    [TestCase(1, TestName = "SolarOrbitSurvivesPlaybackAndSeek")]
    [TestCase(2, TestName = "ChiefCenteredInertialOrbitSurvivesPlaybackAndSeek")]
    [TestCase(3, TestName = "PlanetCenteredRelativeOrbitSurvivesPlaybackAndSeek")]
    public void AdvancingPlaybackPreservesStationaryOrbit(int mode)
    {
        ConfigureTrajectory(mode, 3, mode != 1, false);
        if (mode == 3)
        {
            Settings.UseSpacecraftParentBodyForRelativeTraj = false;
            Settings.RelativeBodyIndex = 1;
            MainCameraUtilities.CameraTarget = Bodies.GetCelestialBodyObject(1);
            MainCameraUtilities.CameraTargetIsSpacecraftOrEffector = false;
        }
        UpdateLines();
        var points = line1.truePathLinePlotter.pointsToDrawOnscreen.ToArray();
        AssertRedraws(0, () =>
        {
            MessageList.SetNextIndex(167);
            UpdateLines();
            MessageList.SetNextIndex(28, sliderMoved: true);
            UpdateLines();
        });
        Assert.AreEqual(points, line1.truePathLinePlotter.pointsToDrawOnscreen);
    }

    [Test]
    public void PausedOrbitRefreshesForTargetScaleAndReplacementHistory()
    {
        StartLiveTrajectory();
        var path = CreateLiveOrbit().truePathOrbitLine;
        var renderer = path.GetComponentInChildren<LineRenderer>(true);
        path.CallTruePathUpdate();
        var current = MessageList.CurrentIndex;
        Assert.AreEqual(Vector3.zero, renderer.GetPosition(current));
        AssertRedraws(3, () =>
        {
            MainCameraUtilities.CameraTarget = SpacecraftStateUtilities.SpacecraftList[1];
            MainCameraUtilities.CameraTargetIndex = 1;
            path.CallTruePathUpdate();
            var point = renderer.GetPosition(current);
            Assert.AreNotEqual(Vector3.zero, point);
            Bodies.LocalPlanetViewScale *= 2;
            path.CallTruePathUpdate();
            Assert.AreEqual(point / 2, renderer.GetPosition(current));

            // Same range, target and scale. The history generation alone changed.
            var first = renderer.GetPosition(0);
            MessageList.GetMessageAtIndex(0).Spacecraft[0].Position[1] += 1000; // [m]
            MessageList.VisibleHistoryUpdateCount++;
            path.CallTruePathUpdate();
            Assert.AreNotEqual(first, renderer.GetPosition(0));
            path.CallTruePathUpdate();
        });
    }

    [Test]
    public void DisabledPlottersDeferLiveOrbitUpdatesUntilShown()
    {
        var frames = StartLiveTrajectory();
        var path = CreateLiveOrbit().truePathOrbitLine;
        var plot = path.truePathLinePlotter;
        var renderer = path.GetComponentInChildren<LineRenderer>(true);
        path.CallTruePathUpdate();
        plot.ToggleLinePlotters(false, false);
        MessageList.AddLiveMessage(frames[2]);
        AssertRedraws(0, path.CallTruePathUpdate);
        plot.ToggleLinePlotters(true, true);
        path.CallTruePathUpdate();
        Assert.AreEqual(3, renderer.positionCount);
        Assert.AreEqual(plot.pointsToDrawOnscreen[2], renderer.GetPosition(2));
    }

    [Test]
    public void LineRendererCatchesUpOnceAfterOpenGLOnlyUpdates()
    {
        var frames = StartLiveTrajectory();
        var path = CreateLiveOrbit().truePathOrbitLine;
        var plot = path.truePathLinePlotter;
        var renderer = path.GetComponentInChildren<LineRenderer>(true);
        path.CallTruePathUpdate();
        plot.ToggleLinePlotters(true, false);
        MessageList.AddLiveMessage(frames[2]);
        path.CallTruePathUpdate();
        Assert.AreEqual(3, path.GetCount_pointsToDrawOnscreen());
        Assert.AreEqual(2, renderer.positionCount);
        plot.ToggleLinePlotters(false, true);
        AssertRedraws(1, () =>
        {
            path.CallTruePathUpdate();
            path.CallTruePathUpdate();
        });
        Assert.AreEqual(3, renderer.positionCount);
        Assert.AreEqual(plot.pointsToDrawOnscreen[2], renderer.GetPosition(2));
    }

    [Test]
    public void HiddenTrajectorySkipsHistoryAndRecoversInTheHiddenChiefFrame()
    {
        StartLiveTrajectory();
        var orbit = CreateLiveOrbit();
        var path = orbit.truePathOrbitLine;
        var renderer = path.GetComponentInChildren<LineRenderer>(true);
        var sample = MessageList.CurrentMessage;
        sample.Spacecraft[0].ShowTrueTrajectoryLine = -1;
        sample.Spacecraft[1].ShowTrueTrajectoryLine = -1;
        SelectChiefFrame();
        path.CallTruePathUpdate();
        Assert.Zero(path.truePathLinePlotter.PointCount);
        Assert.IsFalse(renderer.gameObject.activeInHierarchy);
        orbit.osculatingOrbitLinePlotter.UpdateLinePlotters(true, false, true);
        orbit.osculatingOrbitLinePlotter.UpdateLinePlotters(true, true, true);
        Assert.IsFalse(renderer.gameObject.activeInHierarchy);
        sample.Spacecraft[0].ShowTrueTrajectoryLine = 1;
        path.CallTruePathUpdate();
        Assert.IsTrue(renderer.gameObject.activeInHierarchy);
        Assert.AreEqual(2, renderer.positionCount);
        Assert.AreEqual(2, SpacecraftStateUtilities.ChiefPositions.GetLength(0));
        sample.Spacecraft[0].ShowTrueTrajectoryLine = -1;
        path.CallTruePathUpdate();
        Assert.IsFalse(renderer.gameObject.activeInHierarchy);
    }

    [Test]
    public void ChangingChiefClearsAndRestoresTheRenderedLine()
    {
        StartLiveTrajectory();
        var path = CreateLiveOrbit().truePathOrbitLine;
        var renderer = path.GetComponentInChildren<LineRenderer>(true);
        SelectChiefFrame(3);
        path.CallTruePathUpdate();
        var expected = renderer.GetPosition(0);
        AssertRedraws(2, () =>
        {
            Settings.ChiefSpacecraftIndex = 0;
            path.CallTruePathUpdate();
            Assert.AreEqual(0, renderer.positionCount);
            Assert.IsEmpty(path.truePathLinePlotter.pointsToDrawOnscreen);
            path.CallTruePathUpdate();
            Settings.ChiefSpacecraftIndex = 1;
            path.CallTruePathUpdate();
        });
        Assert.AreEqual(2, renderer.positionCount);
        Assert.AreEqual(expected, renderer.GetPosition(0));
    }

    [Test]
    public void ChiefCenteredOrbitRedrawsWhenOnlyTheAxesRotate()
    {
        ConfigureTrajectory(2, 1, true, false);
        MessageList.SetNextIndex(28);
        line1.CallTruePathUpdate();
        var previous = line1.truePathLinePlotter.pointsToDrawOnscreen[28];
        MessageList.SetNextIndex(167);
        AssertRedraws(1, () =>
        {
            line1.CallTruePathUpdate();
            line1.CallTruePathUpdate();
        });
        Assert.AreNotEqual(previous, line1.truePathLinePlotter.pointsToDrawOnscreen[28]);
        CheckLatestLivePoint();
    }

    [Test]
    public void FixedReferenceTypeChangeAtSameIndexRefreshesHistory()
    {
        ConfigureTrajectory(5, 1, true, false);
        MessageList.SetNextIndex(167);
        UpdateLines();

        // Broadcast settings can switch directly from body 1 to spacecraft 1.
        Settings.FixedBodyIsSpacecraft = true;
        UpdateLines();
        Assert.IsEmpty(line2.truePathLinePlotter.pointsToDrawOnscreen);
        var updated = line1.truePathLinePlotter.pointsToDrawOnscreen.ToArray();
        MessageList.VisibleHistoryUpdateCount++;
        UpdateLines();
        Assert.AreEqual(line1.truePathLinePlotter.pointsToDrawOnscreen, updated);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CoordinateRedrawGroundTrackUpdatesMarkerWithoutAllocating(bool live)
    {
        var frames = live ? StartLiveTrajectory() : null;
        var prefab = Resources.Load<GameObject>("Prefabs/OrbitLineTemplate");
        var orbit = Object.Instantiate(prefab, root.transform).GetComponent<OsculatingOrbitLine>();
        var track = orbit.groundTrackLineTruePath;
        Settings.TruePathGroundTrackOn = true;
        Settings.FixedBodyIsSpacecraft = false;
        track.InitializeTruePathGroundTrack(0);
        var draw = (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), track, "FixedUpdate");
        MessageList.SetNextIndex(1);
        draw();
        if (live)
        {
            // Append several samples and a nontrivial rotation before measuring the next redraw.
            var rotation = frames[3].CelestialBodies[1].Rotation;
            rotation.Clear();
            rotation.Add(new double[] { 0, 1, 0, -1, 0, 0, 0, 0, 1 });
            for (int i = 2; i < frames.Length; i++) MessageList.AddLiveMessage(frames[i]);
            MessageList.SetNextIndex(2);
            draw();
        }

        MessageList.SetNextIndex(live ? 3 : 167);
        AllocationAssert.NoManagedAllocations(draw);

        var line = track.GetComponentInChildren<LineRenderer>(true);
        Assert.AreEqual(MessageList.TimestepsTotal, line.positionCount);
        var message = MessageList.CurrentMessage;
        var offset = OrbitVectorMath.Subtract(message.Spacecraft[0].Position.ToArray(),
            message.CelestialBodies[1].Position.ToArray());
        var expected = OrbitVectorMath.ReturnVector3(OrbitVectorMath.TransformFromBSKCStoUnity(offset)).normalized;
        var current = line.GetPosition(MessageList.CurrentIndex);
        Assert.Less(Vector3.Distance(expected, line.transform.TransformDirection(current).normalized), 1e-5f);
        Assert.AreEqual(current, track.markerSphere.transform.localPosition);

        if (live)
        {
            var appended = new Vector3[line.positionCount];
            line.GetPositions(appended);
            MessageList.VisibleHistoryUpdateCount++;
            MessageList.SetNextIndex(2);
            draw();
            MessageList.SetNextIndex(3);
            draw();
            var rebuilt = new Vector3[line.positionCount];
            line.GetPositions(rebuilt);
            Assert.AreEqual(appended, rebuilt);
        }
    }

    private void SelectChiefFrame(int mode = 1)
    {
        Bodies.ViewIsLocal = true;
        Bodies.ViewIsSpacecraftLocal = false;
        Settings.TruePathLineMode = 2;
        Settings.SpacecraftRelativeOrbitMode = mode;
        SpacecraftStateUtilities.UpdateChiefSpacecraft(1);
    }

    private static void CheckSharedChiefHistory(TruePathOrbitLine line)
    {
        // Each rebuild replaces both arrays. Reference identity catches redundant work without timing the test.
        var positions = SpacecraftStateUtilities.ChiefPositions;
        var rotations = SpacecraftStateUtilities.ChiefDCMs;
        line.CallTruePathUpdate();
        Assert.AreSame(positions, SpacecraftStateUtilities.ChiefPositions);
        Assert.AreSame(rotations, SpacecraftStateUtilities.ChiefDCMs);
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void ChiefHistoryIsReusedWhenReturningFromInertialView(int mode)
    {
        // The recording has a constant inertial separation. Center the view on the chief.
        MainCameraUtilities.CameraTarget = SpacecraftStateUtilities.SpacecraftList[1];
        MainCameraUtilities.CameraTargetIndex = 1;
        Bodies.ViewIsLocal = true;
        Bodies.ViewIsSpacecraftLocal = false;
        Settings.TruePathLineMode = 1;
        UpdateLines();

        var initialRotations = SpacecraftStateUtilities.ChiefDCMs;
        SelectChiefFrame(mode);
        if (mode == 3) Assert.AreSame(initialRotations, SpacecraftStateUtilities.ChiefDCMs);
        CheckSharedChiefHistory(line1);
        CheckSharedChiefHistory(line2);
        var rotations = SpacecraftStateUtilities.ChiefDCMs;
        var point = line1.Sample_pointToDrawOnscreen(5);
        Assert.AreNotEqual(Vector3.zero, point);

        Settings.TruePathLineMode = 1;
        UpdateLines();
        // A menu notification alone does not change the chief or its axes.
        Settings.RelativeTruePathChangeCount++;
        SelectChiefFrame(mode);
        Assert.AreSame(rotations, SpacecraftStateUtilities.ChiefDCMs);
        CheckSharedChiefHistory(line2);
        CheckSharedChiefHistory(line1);
        Assert.AreEqual(point, line1.Sample_pointToDrawOnscreen(5));
    }

    [Test]
    public void ChiefHistoryRefreshesOnceWhenParentChanges()
    {
        SelectChiefFrame();
        UpdateLines();
        var previous = line1.Sample_rotatingFrameDCMs(16);
        var chief = SpacecraftStateUtilities.SpacecraftList[1].GetComponent<SpacecraftController>();
        Assert.AreEqual(1, chief.spacecraftParentBodyIndex);
        chief.spacecraftParentBodyIndex = 0;
        line1.CallTruePathUpdate();
        Assert.AreNotEqual(previous, line1.Sample_rotatingFrameDCMs(16));
        CheckSharedChiefHistory(line2);
        Assert.AreEqual(line1.Sample_rotatingFrameDCMs(16), line2.Sample_rotatingFrameDCMs(16));
    }

    [Test]
    public void ChiefHistoryFollowsBroadcastChiefChangeWithSameParent()
    {
        SelectChiefFrame();
        UpdateLines();
        // Broadcast synchronization sets the chief directly without changing the GUI counter.
        Settings.ChiefSpacecraftIndex = 0;
        line2.CallTruePathUpdate();
        Assert.AreEqual(0, line2.GetIndexOfRelativeSpacecraft());
        Assert.AreEqual(MessageList.GetMessageAtIndex(16).Spacecraft[0].Position.ToArray(),
            line2.Sample_rotatingFramePositions(16));
        CheckSharedChiefHistory(line1);
        Assert.AreEqual(0, line1.GetCount_pointsToDrawOnscreen());
        Assert.AreEqual(MessageList.TimestepsTotal, line2.GetCount_pointsToDrawOnscreen());
    }

    [Test]
    public void ChiefHistoryUsesNewAxesWhenSwitchingFromHillToVelocity()
    {
        SelectChiefFrame();
        UpdateLines();
        Settings.SpacecraftRelativeOrbitMode = 2;
        line1.CallTruePathUpdate();
        var frame = MessageList.GetMessageAtIndex(16);
        var chief = frame.Spacecraft[1];
        var parent = frame.CelestialBodies[1];
        var expected = OrbitVectorMath.CalculateVelocityFrame(
            OrbitVectorMath.Subtract(chief.Position.ToArray(), parent.Position.ToArray()),
            OrbitVectorMath.Subtract(chief.Velocity.ToArray(), parent.Velocity.ToArray()));
        Assert.AreEqual(expected, line1.Sample_rotatingFrameDCMs(16));
        CheckSharedChiefHistory(line2);
    }

    [Test]
    public void ChiefHistoryRefreshesOnceForSameLengthBufferReplacement()
    {
        SelectChiefFrame();
        UpdateLines();
        var position = MessageList.GetMessageAtIndex(16).Spacecraft[1].Position;
        position[0] += 1000; // [m]
        MessageList.VisibleHistoryUpdateCount++;
        line2.CallTruePathUpdate();
        CheckSharedChiefHistory(line1);
        Assert.AreEqual(position.ToArray(), line1.Sample_rotatingFramePositions(16));
    }

    [TestCase(0)]
    [TestCase(2)]
    public void ChiefHistoryRefreshesOnceAfterLiveCompression(int queuedMessages)
    {
        var frames = StartLiveTrajectory();
        for (int i = 2; i < frames.Length; i++) MessageList.AddLiveMessage(frames[i]);
        SelectChiefFrame();
        UpdateLines();

        MessageList.CompressLiveMessages(1, 2);
        // The live stream can return to its old length before the next orbit update.
        for (int i = 0; i < queuedMessages; i++) MessageList.AddLiveMessage(frames[i]);
        MessageList.SetNextIndex(2 + queuedMessages);
        line1.CallTruePathUpdate();
        Assert.AreEqual(3 + queuedMessages, SpacecraftStateUtilities.ChiefPositions.GetLength(0));
        Assert.AreEqual(frames[2].Spacecraft[1].Position.ToArray(), line1.Sample_rotatingFramePositions(1));
        CheckSharedChiefHistory(line2);
    }

    [Test]
    public void ChiefHistoryIncludesMessagesReceivedWhileInertialViewWasActive()
    {
        var frames = StartLiveTrajectory();
        SelectChiefFrame();
        UpdateLines();
        Settings.TruePathLineMode = 1;
        UpdateLines();
        MessageList.AddLiveMessage(frames[2]);
        MessageList.AddLiveMessage(frames[3]);
        MessageList.SetNextIndex(3);

        SelectChiefFrame();
        line2.CallTruePathUpdate();
        CheckSharedChiefHistory(line1);
        Assert.AreEqual(4, line1.GetCount_pointsToDrawOnscreen());
        Assert.AreEqual(frames[3].Spacecraft[1].Position.ToArray(), line1.Sample_rotatingFramePositions(3));
    }

    [Test]
    public void SliderRetainsChiefHistoryUntilBufferReplacement()
    {
        DataManager.IsLiveSim = false;
        LoadRecording("orbitVectorMathTestFile.bin", 10_000); // bytes
        SelectChiefFrame();
        UpdateLines();
        MessageList.SetNextIndex(5, sliderMoved: true);
        CheckSharedChiefHistory(line1);
        var previous = SpacecraftStateUtilities.ChiefPositions;
        MessageList.SetNextIndex(300, sliderMoved: true);
        MessageList.SetNextIndex(300, sliderMoved: true);
        UpdateLines();
        Assert.AreNotSame(previous, SpacecraftStateUtilities.ChiefPositions);
        Assert.AreEqual(MessageList.CurrentMessage.Spacecraft[1].Position.ToArray(),
            line1.Sample_rotatingFramePositions(0));
    }

    private OsculatingOrbitLine CreateLiveOrbit()
    {
        DataManager.IsLiveSim = true;
        Bodies.ViewIsLocal = true;
        Bodies.ViewIsSpacecraftLocal = false;
        Settings.TruePathLineMode = 1;
        Settings.TruePathGroundTrackOn = true;
        MessageList.SetNextIndex(MessageList.TimestepsTotal - 1);
        var craft = SpacecraftStateUtilities.SpacecraftList[0];
        var prefab = Resources.Load<GameObject>("Prefabs/OrbitLineTemplate");
        var orbit = Object.Instantiate(prefab, root.transform).GetComponent<OsculatingOrbitLine>();
        craft.GetComponent<SpacecraftController>().orbitLine = orbit.gameObject;
        SpacecraftStateUtilities.ParentSpacecraftList.Add(craft);
        orbit.truePathOrbitLine.InitializeTruePathLine(craft, 0);
        orbit.truePathOrbitLine.truePathLinePlotter.ToggleLinePlotters(false, true);
        orbit.groundTrackLineTruePath.InitializeTruePathGroundTrack(0);
        orbit.groundTrackLineTruePath.ToggleTruePathGroundTrackLine(true);
        orbit.groundTrackLineTruePath.UpdateMarkerAndLineRendererLineThickness(1);
        return orbit;
    }

    private CompressMessagesPanelMethods CreateCompressionPanel()
    {
        var host = new GameObject("Compression", typeof(RectTransform));
        host.transform.SetParent(root.transform);
        void Control<T>(out T control) where T : Component
        {
            var child = new GameObject(typeof(T).Name, typeof(RectTransform));
            child.transform.SetParent(host.transform);
            control = child.AddComponent<T>();
        }

        var panel = host.AddComponent<CompressMessagesPanelMethods>();
        Control(out panel.numerator);
        Control(out panel.denominator);
        Control(out panel.ApplyButton);
        Control(out panel.CancelButton);
        Control(out panel.errorText);
        panel.SendMessage("Start", SendMessageOptions.RequireReceiver);
        return panel;
    }

    private void ApplyCompression()
    {
        var panel = CreateCompressionPanel();
        panel.ApplyButton.onClick.Invoke();
        Assert.IsFalse(panel.gameObject.activeSelf);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LiveCompressionRedrawsRetainedSamplesAndNextAppend(bool ground)
    {
        var orbit = CreateLiveOrbit();
        var track = orbit.groundTrackLineTruePath;
        var path = orbit.truePathOrbitLine;
        var draw = ground
            ? (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), track, "FixedUpdate")
            : path.CallTruePathUpdate;
        var line = ground ? track.GetComponentInChildren<LineRenderer>(true)
                          : path.GetComponentInChildren<LineRenderer>(true);
        draw();
        Assert.AreEqual(951, line.positionCount);
        var original = new Vector3[line.positionCount];
        line.GetPositions(original);
        var next = MessageList.CurrentMessage.Clone();
        next.CurrentTime.FrameNumber++;
        next.CurrentTime.SimTimeElapsed += 1e9; // [ns]
        next.Spacecraft[0].Position[1] += 1000; // [m]

        ApplyCompression();
        Assert.AreEqual(476, MessageList.TimestepsTotal);
        draw();
        Assert.AreEqual(476, line.positionCount);
        for (int i = 0; i < line.positionCount; i++)
            Assert.AreEqual(original[2 * i], line.GetPosition(i), $"Retained vertex {i}");

        MessageList.AddLiveMessage(next);
        MessageList.SetNextIndex(476);
        draw();
        Assert.AreEqual(477, line.positionCount);
        if (ground) Assert.AreEqual(track.markerSphere.transform.localPosition, line.GetPosition(476));
        else Assert.AreEqual(next.Spacecraft[0].Position.ToArray(), path.Sample_mySpacecraftPositionHistoryBSK(476, 1)[0]);
    }

    [Test]
    public void LiveCompressionRebuildsColorsAndChiefFrameWhenLengthAndIndexStayTheSame()
    {
        var frames = StartLiveTrajectory();
        for (int i = 2; i < frames.Length; i++) MessageList.AddLiveMessage(frames[i]);
        for (int i = 0; i < frames.Length; i++)
        {
            var craft = frames[i].Spacecraft[0];
            var color = i == 4 ? new[] { 0, 0, 255 } :
                i % 2 == 0 ? new[] { 255, 0, 0 } : new[] { 0, 255, 0 };
            craft.TrueTrajectoryLineColor.Clear();
            craft.GroundTrackLineColor.Clear();
            craft.TrueTrajectoryLineColor.Add(color);
            craft.GroundTrackLineColor.Add(color);
        }
        var orbit = CreateLiveOrbit();
        var path = orbit.truePathOrbitLine;
        var track = orbit.groundTrackLineTruePath;
        SelectChiefFrame();
        MessageList.SetNextIndex(0);
        void Draw()
        {
            path.CallTruePathUpdate();
            track.SendMessage("FixedUpdate", SendMessageOptions.RequireReceiver);
        }
        Draw();
        ApplyCompression();
        // Reuse the earlier positions as telemetry, without replaying a run setup.
        var telemetry = frames[0].Clone();
        telemetry.Settings = null;
        MessageList.AddLiveMessage(telemetry);
        MessageList.AddLiveMessage(frames[2]);
        Assert.AreEqual(0, MessageList.CurrentIndex);
        Assert.AreEqual(5, MessageList.TimestepsTotal);
        Draw();

        var expected = new[] { frames[0], frames[2], frames[4], frames[0], frames[2] };
        var positions = path.Sample_mySpacecraftPositionHistoryBSK(0, expected.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.AreEqual(expected[i].Spacecraft[0].Position.ToArray(), positions[i]);
            Assert.AreEqual(expected[i].Spacecraft[1].Position.ToArray(), path.Sample_rotatingFramePositions(i));
        }
        foreach (var plot in new[] { path.truePathLinePlotter, track.GetComponent<TruePathLinePlotter>() })
        {
            Assert.AreEqual(new[] { 0, 2, 3 }, plot.colorChangeIndices);
            Assert.AreEqual(new[] { Color.red, Color.blue, Color.red }, plot.lineColors);
            var pieces = plot.GetComponentsInChildren<LineRenderer>(true);
            Assert.AreEqual(new[] { 3, 2, 2, 0, 0 }, pieces.Select(piece => piece.positionCount).ToArray());
        }
    }

    [TestCase(4, 2)]
    [TestCase(3, 1)]
    [TestCase(5, 2)]
    public void LiveCompressionKeepsSelectedOrPrecedingSample(int selected, int expected)
    {
        var frames = StartLiveTrajectory();
        for (int i = 2; i < frames.Length; i++) MessageList.AddLiveMessage(frames[i]);
        // Use ordinary telemetry here. A restart is always retained.
        var last = frames[4].Clone();
        last.CurrentTime.FrameNumber++;
        last.CurrentTime.SimTimeElapsed += 1e9; // [ns]
        MessageList.AddLiveMessage(last);
        MessageList.SetNextIndex(selected);
        DataManager.DisplayMostRecentMessage = false;
        MessageList.PlaybackPaused = true;
        int version = MessageList.VisibleHistoryUpdateCount;
        MessageList.CompressLiveMessages(1, 2);
        Assert.AreEqual(expected, MessageList.CurrentIndex);
        Assert.AreSame(frames[2 * expected], MessageList.CurrentMessage);
        Assert.AreEqual(version + 1, MessageList.VisibleHistoryUpdateCount);
        Assert.IsTrue(MessageList.PlaybackPaused);
        Assert.IsFalse(DataManager.DisplayMostRecentMessage);
    }

#if UNITY_EDITOR
    [TestCase("VizardMainScene")]
    [TestCase("VizardVR_MainScene")]
    public void LiveCompressionPanelShowsAndAppliesTheRetainedFraction(string sceneName)
    {
        // Check serialized controls without starting the rest of the simulation.
        var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene($"Assets/Scenes/{sceneName}.unity");
        CompressMessagesPanelMethods panel;
        try
        {
            var source = scene.GetRootGameObjects()
                .SelectMany(item => item.GetComponentsInChildren<CompressMessagesPanelMethods>(true)).Single();
            panel = Object.Instantiate(source, root.transform);
        }
        finally
        {
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
        }

        DataManager.IsLiveSim = true;
        Assert.IsNotNull(panel.errorText);
        Assert.IsNotNull(panel.numerator.textComponent);
        Assert.IsNotNull(panel.denominator.textComponent);
        panel.gameObject.SetActive(true);
        panel.SendMessage("Start", SendMessageOptions.RequireReceiver);
        Assert.AreEqual("1", panel.numerator.text);
        Assert.AreEqual("2", panel.denominator.text);
        panel.numerator.text = "0";
        Assert.IsFalse(panel.ApplyButton.interactable);
        panel.ApplyButton.onClick.Invoke();
        Assert.AreEqual(951, MessageList.TimestepsTotal);

        panel.numerator.text = "1";
        panel.denominator.text = "4";
        Assert.IsTrue(panel.ApplyButton.interactable);
        StringAssert.StartsWith("4", panel.denominator.textComponent.text);
        StringAssert.Contains("25", panel.errorText.text);
        StringAssert.Contains("retained", panel.errorText.text);
        panel.ApplyButton.onClick.Invoke();
        Assert.AreEqual(238, MessageList.TimestepsTotal);
    }
#endif

    [Test]
    public void LiveCompressionKeepsTheRequestedRowsAcrossSuccessivePasses()
    {
        DataManager.IsLiveSim = true;
        var original = Enumerable.Range(0, 951).Select(MessageList.GetMessageAtIndex).ToArray();
        MessageList.SetNextIndex(950);
        MessageList.CompressLiveMessages(2, 3);
        Assert.AreEqual(634, MessageList.TimestepsTotal);
        Assert.AreSame(original[949], MessageList.CurrentMessage);
        for (int i = 0; i < 634; i++)
            Assert.AreSame(original[i / 2 * 3 + i % 2], MessageList.GetMessageAtIndex(i));

        MessageList.CompressLiveMessages(1, 2);
        Assert.AreEqual(317, MessageList.LoadedMessagesCount);
        Assert.AreSame(original[948], MessageList.CurrentMessage);
        for (int i = 0; i < 317; i++)
            Assert.AreSame(original[3 * i], MessageList.GetMessageAtIndex(i));
    }

    [TestCase(0, 2)]
    [TestCase(-1, 2)]
    [TestCase(1, 0)]
    [TestCase(2, 2)]
    [TestCase(3, 2)]
    public void LiveCompressionRejectsInvalidFractionWithoutChangingHistory(int keep, int total)
    {
        DataManager.IsLiveSim = true;
        MessageList.SetNextIndex(400);
        var selected = MessageList.CurrentMessage;
        int version = MessageList.VisibleHistoryUpdateCount;
        MessageList.CompressLiveMessages(keep, total);
        Assert.AreEqual(951, MessageList.TimestepsTotal);
        Assert.AreEqual(version, MessageList.VisibleHistoryUpdateCount);
        Assert.AreEqual(400, MessageList.CurrentIndex);
        Assert.AreSame(selected, MessageList.CurrentMessage);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PairAxesUseSeparationAndRelativeVelocity(bool translated)
    {
        var frames = StartLiveTrajectory();
        double primary = Bodies.GetMu("earth");
        double secondary = Bodies.GetMu("moon");
        double offset = translated ? 1.5e11 : 0; // [m]
        foreach (var frame in frames)
        {
            for (int i = 0; i < 2; i++)
            {
                var body = frame.CelestialBodies[i];
                double weight = (i == 0 ? -secondary : primary) / (primary + secondary);
                body.Position[0] = offset;
                body.Position[1] = weight * 384400000; // [m]
                body.Position[2] = 0;
                body.Velocity[0] = -weight * 1024; // [m/s]
                body.Velocity[1] = translated ? 30000 : 0; // [m/s]
                body.Velocity[2] = 0;
            }
        }
        ConfigureTrajectory(4, 1, false, false);
        UpdateLines();
        Assert.That(line1.Sample_rotatingFrameDCMs(1),
            Is.EqualTo(new double[] { 0, 1, 0, -1, 0, 0, 0, 0, 1 }).Within(1e-12));
        Assert.That(line1.Sample_rotatingFramePositions(1),
            Is.EqualTo(new double[] { offset, 0, 0 }).Within(1e-4));
        CheckLatestLivePoint();
    }

    [Test]
    public void CoincidentBodiesUseFiniteInertialAxes()
    {
        foreach (var frame in StartLiveTrajectory())
        {
            var pair = frame.CelestialBodies;
            for (int j = 0; j < 3; j++)
            {
                pair[1].Position[j] = pair[0].Position[j];
                pair[1].Velocity[j] = pair[0].Velocity[j];
            }
        }
        ConfigureTrajectory(4, 1, false, false);
        UpdateLines();
        Assert.AreEqual(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, line1.Sample_rotatingFrameDCMs(1));
        CheckLatestLivePoint();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FixedPathStaysOnSpacecraftAcrossViews(bool spacecraft)
    {
        ConfigureTrajectory(5, 1, true, spacecraft);
        MessageList.SetNextIndex(167);
        foreach (bool local in new[] { true, false, true })
        {
            Bodies.ViewIsLocal = local;
            UpdateLines();
            CheckLatestLivePoint();
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LiveOrbitColorsMatchRebuildAcrossBatchesAndPausedPlayback(bool batched)
    {
        var frames = StartLiveTrajectory();
        foreach (var frame in frames) frame.Spacecraft[0].TrueTrajectoryLineColor.Clear();
        frames[0].Spacecraft[0].TrueTrajectoryLineColor.Add(new[] { 255, 0, 0 });
        frames[1].Spacecraft[0].TrueTrajectoryLineColor.Add(new[] { 255, 0, 0, 255 });
        frames[2].Spacecraft[0].TrueTrajectoryLineColor.Add(new[] { 0, 0, 255 });
        // The fourth sample omits its color and inherits blue.
        frames[4].Spacecraft[0].TrueTrajectoryLineColor.Add(new[] { 255, 0, 0, 128 });
        var path = CreateLiveOrbit().truePathOrbitLine;
        var plot = path.truePathLinePlotter;
        path.CallTruePathUpdate();
        Assert.AreEqual(new[] { Color.red }, plot.lineColors);
        MessageList.PlaybackPaused = batched;
        for (int i = 2; i < frames.Length; i++)
        {
            MessageList.AddLiveMessage(frames[i]);
            if (batched) continue;
            MessageList.SetNextIndex(i);
            path.CallTruePathUpdate();
        }
        path.CallTruePathUpdate();
        Assert.IsTrue(plot.applyLineColorChanges);
        Assert.AreEqual(new[] { 0, 2, 4 }, plot.colorChangeIndices);
        Assert.AreEqual(new[] { Color.red, Color.blue, new Color(1, 0, 0, 128 / 255f) }, plot.lineColors);
        var pieces = plot.GetComponentsInChildren<LineRenderer>(true);
        Assert.AreEqual(new[] { 3, 3, 1 }, pieces.Select(piece => piece.positionCount).ToArray());
        for (int i = 1; i < pieces.Length; i++)
        {
            Assert.AreEqual(pieces[i - 1].GetPosition(2), pieces[i].GetPosition(0));
            Assert.AreEqual(plot.lineColors[i], pieces[i].startColor);
        }
        var colors = plot.lineColors.ToArray();
        var indices = plot.colorChangeIndices.ToArray();
        plot.BuildTrajectoryColorHistory(0);
        Assert.AreEqual(colors, plot.lineColors);
        Assert.AreEqual(indices, plot.colorChangeIndices);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StableProjectionAppendsWithoutRewritingSubmittedVertices(bool colorChange)
    {
        var frames = StartLiveTrajectory();
        var path = CreateLiveOrbit().truePathOrbitLine;
        Bodies.ViewIsLocal = false;
        foreach (var frame in frames)
        {
            frame.Spacecraft[0].TrueTrajectoryLineColor.Clear();
            frame.Spacecraft[0].TrueTrajectoryLineColor.Add(new[] { 255, 0, 0 });
        }
        if (colorChange)
        {
            frames[2].Spacecraft[0].TrueTrajectoryLineColor.Clear();
            frames[2].Spacecraft[0].TrueTrajectoryLineColor.Add(new[] { 0, 0, 255 });
        }
        path.CallTruePathUpdate();
        var plot = path.truePathLinePlotter;
        var first = plot.GetComponentInChildren<LineRenderer>(true);
        var sentinel = new Vector3(4, 5, 6);
        first.SetPosition(0, sentinel);
        for (int i = 2; i < frames.Length; i++) MessageList.AddLiveMessage(frames[i]);
        MessageList.SetNextIndex(4);
        path.CallTruePathUpdate();
        Assert.AreEqual(sentinel, first.GetPosition(0), "Re-uploaded the unchanged prefix");
        var pieces = plot.GetComponentsInChildren<LineRenderer>(true);
        Assert.AreEqual(colorChange ? 3 : 1, pieces.Length);
        for (int i = 0; i < pieces.Length; i++)
        {
            int start = plot.colorChangeIndices[i];
            int end = i + 1 < pieces.Length ? plot.colorChangeIndices[i + 1] : 4;
            Assert.AreEqual(end - start + 1, pieces[i].positionCount);
            for (int row = start; row <= end; row++)
                if (row > 0) Assert.AreEqual(plot.pointsToDrawOnscreen[row], pieces[i].GetPosition(row - start));
        }

        Bodies.ViewIsLocal = true;
        path.CallTruePathUpdate();
        Assert.AreEqual(plot.pointsToDrawOnscreen[0], first.GetPosition(0), "Missed projection change");
        Assert.AreNotEqual(sentinel, first.GetPosition(0));
    }

    [TestCase(1, true)]
    [TestCase(80, false)]
    public void OrbitRendererCatchesUpAcrossSkippedUploads(int batch, bool glOnly)
    {
        var frames = StartLiveTrajectory();
        var path = CreateLiveOrbit().truePathOrbitLine;
        Bodies.ViewIsLocal = false;
        foreach (var frame in frames) frame.Spacecraft[0].TrueTrajectoryLineColor.Clear();
        var plot = path.truePathLinePlotter;
        var line = plot.GetComponentInChildren<LineRenderer>(true);
        path.CallTruePathUpdate();
        if (glOnly)
        {
            plot.ToggleLinePlotters(true, false);
            MessageList.AddLiveMessage(frames[2]);
            path.CallTruePathUpdate();
            Assert.AreEqual(2, line.positionCount);
            plot.ToggleLinePlotters(false, true);
        }
        for (int i = 0; i < batch; i++) MessageList.AddLiveMessage(frames[3 + i % 2]);
        path.CallTruePathUpdate();
        Assert.AreEqual(MessageList.TimestepsTotal, line.positionCount);
        for (int i = 0; i < line.positionCount; i++)
            Assert.AreEqual(plot.pointsToDrawOnscreen[i], line.GetPosition(i));
    }

    [TestCase(1)]
    [TestCase(2)]
    public void StationaryChiefUsesFiniteInertialAxes(int mode)
    {
        var frames = StartLiveTrajectory();
        SpacecraftStateUtilities.SpacecraftList[1].GetComponent<SpacecraftController>().spacecraftParentBodyIndex = 1;
        foreach (var frame in frames)
        {
            for (int j = 0; j < 3; j++)
                frame.Spacecraft[1].Velocity[j] = frame.CelestialBodies[1].Velocity[j];
        }
        ConfigureTrajectory(2, mode, false, false);
        UpdateLines();
        CollectionAssert.AreEqual(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, line1.Sample_rotatingFrameDCMs(1));
    }

    [TestCase(-1, -1)]
    [TestCase(0, 0)]
    [TestCase(1, 999)]
    [TestCase(0, 1)]
    public void TrainerRotatingFrameValidatesBothIndicesBeforeSwitching(int first, int second)
    {
        var old = (DataManager.SocketIsReceiveOnly, DataManager.FirstMessageDisplayed,
            VizInputUtilities.ForceBroadcastSyncSettings);
        try
        {
            DataManager.SocketIsReceiveOnly = true;
            DataManager.FirstMessageDisplayed = false;
            VizInputUtilities.ForceBroadcastSyncSettings = true;
            Settings.TruePathLineMode = 1;
            var manager = root.AddComponent<BroadcastSyncSettingsManager>();
            var sync = new VizProtobufferMessage.VizBroadcastSyncSettings
            {
                TrueTrajectoryLinesOn = 4, ForceTrainerSettings = true
            };
            if (first >= 0) sync.TruePathBodySetting.Add(new[] { -1, first, second });
            MessageList.LatestBroadcastSyncSettings = sync;
            manager.SendMessage("FixedUpdate");
            if (first != 0 || second != 1)
            {
                Assert.AreEqual(1, Settings.TruePathLineMode);
                return;
            }
            void CheckPair(int a, int b)
            {
                Assert.AreEqual(4, Settings.TruePathLineMode);
                Assert.AreEqual((a, b), (Settings.RotatingFrameBody1Index, Settings.RotatingFrameBody2Index));
                Assert.DoesNotThrow(UpdateLines);
            }
            CheckPair(0, 1);
            sync.TruePathBodySetting[1] = 1;
            sync.TruePathBodySetting[2] = 0;
            manager.SendMessage("FixedUpdate");
            CheckPair(1, 0);
            sync.TruePathBodySetting[2] = 1;
            manager.SendMessage("FixedUpdate");
            CheckPair(1, 0);
        }
        finally
        {
            (DataManager.SocketIsReceiveOnly, DataManager.FirstMessageDisplayed,
                VizInputUtilities.ForceBroadcastSyncSettings) = old;
        }
    }

    [Test]
    public void MissingRotatingFramePairDoesNotBreakDrawing()
    {
        Settings.TruePathLineMode = 4;
        Assert.DoesNotThrow(UpdateLines);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RestartKeepsSeparateStripsAfterCompression(bool ground)
    {
        var orbit = CreateLiveOrbit();
        var track = orbit.groundTrackLineTruePath;
        var path = orbit.truePathOrbitLine;
        var draw = ground
            ? (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), track, "FixedUpdate")
            : path.CallTruePathUpdate;
        var plot = ground ? track.GetComponentInChildren<TruePathLinePlotter>(true) : path.truePathLinePlotter;
        draw();
        int count = MessageList.TimestepsTotal;
        var restart = MessageList.FirstMessage.Clone();
        restart.Settings ??= new VizProtobufferMessage.VizMessage.Types.VizSettingsPb();
        restart.CurrentTime.FrameNumber = 1;
        restart.CurrentTime.SimTimeElapsed = 0;
        MessageList.AddLiveMessage(restart);
        MessageList.SetNextIndex(count);
        draw();
        void CheckStrips(int prior, int current)
        {
            var strips = plot.GetComponentsInChildren<LineRenderer>(true);
            Assert.AreEqual(prior, strips[0].positionCount);
            Assert.AreEqual(current, strips[1].positionCount);
            Assert.AreEqual(new[] { 0, prior }, plot.colorChangeIndices);
        }
        CheckStrips(count, 1);
        var next = restart.Clone();
        next.Settings = null;
        next.CurrentTime.FrameNumber++;
        next.CurrentTime.SimTimeElapsed = 1e9; // [ns]
        MessageList.AddLiveMessage(next);
        MessageList.SetNextIndex(count + 1);
        draw();
        CheckStrips(count, 2);
        // Preserve the last old frame and the new setup, even when the stride skips it.
        MessageList.CompressLiveMessages(1, 2);
        draw();
        CheckStrips(count / 2 + 1, 2);
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void RelativeFrameFromSetupMatchesMenuSelection(int mode)
    {
        var old = PersistentUserSettings.persistentSettingsFromLastSave;
        try
        {
            PersistentUserSettings.persistentSettingsFromLastSave = new VizProtobufferMessage.VizMessage.Types.VizSettingsPb();
            root.AddComponent<UserGUISettings>().ApplyOrbitLinesAndCSSettings(
                new VizProtobufferMessage.VizMessage.Types.VizSettingsPb
                {
                    RelativeOrbitFrame = mode, TrueTrajectoryLinesOn = 2, OrbitLineSegments = 180
                });
            Assert.AreEqual(mode, Settings.SpacecraftRelativeOrbitMode);
        }
        finally { PersistentUserSettings.persistentSettingsFromLastSave = old; }
    }

    [TestCase(2, -1)]
    [TestCase(2, 0)]
    [TestCase(3, 99)]
    [TestCase(5, 99)]
    public void TrainerResolvesTargetsWithinTheSelectedBodyList(int mode, int selected)
    {
        var old = (DataManager.SocketIsReceiveOnly, DataManager.FirstMessageDisplayed,
            VizInputUtilities.ForceBroadcastSyncSettings);
        try
        {
            DataManager.SocketIsReceiveOnly = true;
            DataManager.FirstMessageDisplayed = false;
            VizInputUtilities.ForceBroadcastSyncSettings = true;
            Settings.TruePathLineMode = 1;
            Settings.ChiefSpacecraftIndex = 0;
            var frames = StartLiveTrajectory();
            MessageList.ResetForTests();
            for (int i = 0; i < 2; i++)
            {
                frames[i].Spacecraft.RemoveAt(1);
                MessageList.AddLiveMessage(frames[i]);
            }
            MessageList.CurrentIndex = 1;
            SpacecraftStateUtilities.SpacecraftList.RemoveAt(1);
            MainCameraUtilities.CameraTarget = Bodies.CelestialBodiesList[1];
            MainCameraUtilities.CameraTargetIndex = 1;
            MainCameraUtilities.CameraTargetIsSpacecraftOrEffector = false;
            var manager = root.AddComponent<BroadcastSyncSettingsManager>();
            var sync = new VizProtobufferMessage.VizBroadcastSyncSettings
                { TrueTrajectoryLinesOn = mode, ForceTrainerSettings = true };
            sync.TruePathBodySetting.Add(new[] { mode == 2 ? 1 : -1, selected });
            MessageList.LatestBroadcastSyncSettings = sync;
            manager.SendMessage("FixedUpdate");
            Assert.DoesNotThrow(() => line1.CallTruePathUpdate());
            Assert.AreEqual(mode == 2 ? 2 : 1, Settings.TruePathLineMode);
            if (mode == 2) Assert.AreEqual(0, Settings.ChiefSpacecraftIndex);
        }
        finally
        {
            (DataManager.SocketIsReceiveOnly, DataManager.FirstMessageDisplayed,
                VizInputUtilities.ForceBroadcastSyncSettings) = old;
        }
    }
}
#endif
