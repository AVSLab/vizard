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
using UnityEngine.Profiling;

public class OrbitLineRendererTests
{
    private OsculatingOrbitLine orbit;
    private Vector3[] points;

    [SetUp]
    public void CreateLines()
    {
        var prefab = Resources.Load<GameObject>("Prefabs/OrbitLineTemplate");
        orbit = Object.Instantiate(prefab).GetComponent<OsculatingOrbitLine>();
        points = new Vector3[9];
        for (int i = 0; i < points.Length; i++) points[i] = new Vector3(i, -i, i + 1);
    }

    [TearDown]
    public void DestroyLines()
    {
        Object.DestroyImmediate(orbit.gameObject);
    }

    private TruePathLinePlotter ActualLine(bool groundTrack)
    {
        var plotter = groundTrack
            ? orbit.groundTrackLineTruePath.GetComponent<TruePathLinePlotter>()
            : orbit.truePathOrbitLine.GetComponent<TruePathLinePlotter>();
        plotter.InitializeDrawTruePathLine();
        plotter.plotWithLineRenderers = true;
        plotter.pointsToDrawOnscreen = points;
        plotter.lineColors = new List<Color> { Color.red };
        plotter.colorChangeIndices = new List<int> { MessageList.FirstMessageIndexOfPlottedMessages };
        plotter.applyLineColorChanges = false;
        return plotter;
    }

    private static void AssertNoAllocations(System.Action redraw)
    {
        // Record only the warmed renderer call on the main thread, excluding fixture setup and assertions.
        var recorder = Recorder.Get("GC.Alloc");
        Assert.IsTrue(recorder.isValid);
        recorder.enabled = false;
        recorder.FilterToCurrentThread();
        try
        {
            recorder.enabled = true;
            redraw();
        }
        finally
        {
            recorder.enabled = false;
            recorder.CollectFromAllThreads();
        }
        Assert.AreEqual(0, recorder.sampleBlockCount, "Managed allocations during redraw");
    }

    private void CheckRange(LineRenderer line, int start, int count)
    {
        Assert.AreEqual(count, line.positionCount);
        for (int i = 0; i < count; i++) Assert.AreEqual(points[start + i], line.GetPosition(i));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void WholeLineRedrawUsesCurrentVerticesWithoutAllocating(bool groundTrack)
    {
        var plotter = ActualLine(groundTrack);
        plotter.PlotPointsTruePathLineRenderers();
        points[4] = Vector3.down;
        AssertNoAllocations(plotter.PlotPointsTruePathLineRenderers);
        CheckRange(plotter.GetComponentInChildren<LineRenderer>(true), 0, points.Length);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ColorRunsShareEndpointsAndRedrawWithoutAllocating(bool groundTrack)
    {
        var plotter = ActualLine(groundTrack);
        int first = MessageList.FirstMessageIndexOfPlottedMessages;
        plotter.applyLineColorChanges = true;
        plotter.lineColors.Add(Color.green);
        plotter.lineColors.Add(Color.blue);
        plotter.colorChangeIndices.Add(first + 2);
        plotter.colorChangeIndices.Add(first + 6);
        plotter.PlotPointsTruePathLineRenderers();

        // Move the shared vertex so that the two offset ranges change length.
        plotter.colorChangeIndices[2] = first + 5;
        points[5] = Vector3.up;
        AssertNoAllocations(plotter.PlotPointsTruePathLineRenderers);
        var lines = plotter.GetComponentsInChildren<LineRenderer>(true);
        Assert.AreEqual(3, lines.Length);
        CheckRange(lines[0], 0, 3);
        CheckRange(lines[1], 2, 4);
        CheckRange(lines[2], 5, 4);
        for (int i = 0; i < lines.Length; i++)
        {
            Assert.AreEqual(plotter.lineColors[i], lines[i].startColor);
            Assert.AreEqual(plotter.lineColors[i], lines[i].endColor);
            Assert.AreEqual(!groundTrack, lines[i].useWorldSpace);
        }

        plotter.applyLineColorChanges = false;
        plotter.PlotPointsTruePathLineRenderers();
        CheckRange(lines[0], 0, points.Length);
        Assert.AreEqual(0, lines[1].positionCount);
        Assert.AreEqual(0, lines[2].positionCount);
        plotter.pointsToDrawOnscreen = System.Array.Empty<Vector3>();
        plotter.PlotPointsTruePathLineRenderers();
        Assert.AreEqual(0, lines[0].positionCount);
    }

    [TestCase(0)]
    [TestCase(5)]
    [TestCase(8)]
    public void OsculatingArcsFollowMovingSplitWithoutAllocating(int split)
    {
        var plotter = orbit.osculatingOrbitLinePlotter;
        plotter.plotWithLineRenderer = true;
        plotter.PlotLine(points, 2);
        points[split] = Vector3.left;
        AssertNoAllocations(() => plotter.PlotLine(points, split));

        var past = plotter.oscOrbitPastLineRenderer;
        var future = plotter.oscOrbitFutureLineRenderer;
        CheckRange(past, 0, split == 0 ? 0 : split + 1);
        CheckRange(future, split, split == points.Length - 1 ? 0 : points.Length - split);
        Assert.AreEqual(past.startColor, future.endColor);
    }

    [Test]
    public void OpenGLOnlyDoesNotAllocateLineRendererSegments()
    {
        var plotter = orbit.osculatingOrbitLinePlotter;
        plotter.plotWithLineRenderer = true;
        plotter.PlotLine(points, 3);
        plotter.plotWithLineRenderer = false;
        AssertNoAllocations(() => plotter.PlotLine(points, 4));
        Assert.AreEqual(0, plotter.oscOrbitPastLineRenderer.positionCount);
        Assert.AreEqual(0, plotter.oscOrbitFutureLineRenderer.positionCount);
    }
}
#endif
