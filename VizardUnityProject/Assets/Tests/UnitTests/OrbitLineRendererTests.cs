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

public class OrbitLineRendererTests
{
    private OsculatingOrbitLine orbit;
    private Vector3[] points;
    private bool previousVisibility;

    [SetUp]
    public void CreateLines()
    {
        previousVisibility = VizardGUISettings.TruePathLinesVisible;
        var prefab = Resources.Load<GameObject>("Prefabs/OrbitLineTemplate");
        orbit = Object.Instantiate(prefab).GetComponent<OsculatingOrbitLine>();
        points = new Vector3[9];
        for (int i = 0; i < points.Length; i++) points[i] = new Vector3(i, -i, i + 1);
    }

    [TearDown]
    public void DestroyLines()
    {
        VizardGUISettings.TruePathLinesVisible = previousVisibility;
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
        AllocationAssert.NoManagedAllocations(plotter.PlotPointsTruePathLineRenderers);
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
        AllocationAssert.NoManagedAllocations(plotter.PlotPointsTruePathLineRenderers);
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
        AllocationAssert.NoManagedAllocations(() => plotter.PlotLine(points, split));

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
        AllocationAssert.NoManagedAllocations(() => plotter.PlotLine(points, 4));
        Assert.AreEqual(0, plotter.oscOrbitPastLineRenderer.positionCount);
        Assert.AreEqual(0, plotter.oscOrbitFutureLineRenderer.positionCount);
    }

    [Test]
    public void ChangingRenderModeWhileActualOrbitsAreHiddenKeepsTheSelection()
    {
        var actual = ActualLine(false);
        var renderer = actual.GetComponentInChildren<LineRenderer>(true);
        var plotter = orbit.osculatingOrbitLinePlotter;
        VizardGUISettings.TruePathLinesVisible = false;
        orbit.ToggleTruePathLineGameObject(false);
        plotter.UpdateLinePlotters(true, false, true);
        plotter.UpdateLinePlotters(true, true, true);
        Assert.IsFalse(renderer.gameObject.activeInHierarchy);

        VizardGUISettings.TruePathLinesVisible = true;
        orbit.ToggleTruePathLineGameObject(true);
        actual.PlotPointsTruePathLineRenderers();
        Assert.IsTrue(renderer.gameObject.activeInHierarchy);
        CheckRange(renderer, 0, points.Length);
    }

    [Test]
    public void ColorRunsUseTheOrbitMaterialAndGroundTracksKeepTheirOwnMaterial()
    {
        VizardGUISettings.TruePathLinesVisible = true;
        var ground = ActualLine(true);
        var original = ground.GetComponentInChildren<LineRenderer>(true).sharedMaterial;
        var actual = ActualLine(false);
        actual.applyLineColorChanges = true;
        actual.lineColors.Add(Color.blue);
        actual.colorChangeIndices.Add(MessageList.FirstMessageIndexOfPlottedMessages + 4);
        actual.PlotPointsTruePathLineRenderers();
        var lines = actual.GetComponentsInChildren<LineRenderer>(true);
        Assert.AreEqual(2, lines.Length);

        var plotter = orbit.osculatingOrbitLinePlotter;
        plotter.enabled = true;
        plotter.UpdateLineRendererLineThickness(2, true); // [Unity units]
        var material = plotter.oscOrbitFutureLineRenderer.sharedMaterial;
        Assert.AreNotSame(original, material);
        Assert.AreSame(material, plotter.oscOrbitPastLineRenderer.sharedMaterial);
        foreach (var line in lines)
        {
            Assert.AreSame(material, line.sharedMaterial);
            Assert.AreEqual(2, line.startWidth);
        }
        Assert.AreEqual(Color.red, lines[0].startColor);
        Assert.AreEqual(Color.blue, lines[1].startColor);
        Assert.AreSame(original, ground.GetComponentInChildren<LineRenderer>(true).sharedMaterial);

        plotter.UpdateLinePlotters(false, true, true);
        foreach (var line in lines) Assert.AreSame(original, line.sharedMaterial);
        plotter.UpdateLinePlotters(true, true, true);
        foreach (var line in lines) Assert.AreSame(material, line.sharedMaterial);
    }

    private const int Size = 129; // Odd dimensions put the optical axis at a pixel center.

    private Camera OrbitCamera()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("The orbit pixel tests require a graphics device.");

        orbit.enabled = false;
        orbit.groundTrackOsculating.gameObject.SetActive(false);
        orbit.groundTrackLineTruePath.gameObject.SetActive(false);
        var host = new GameObject("Orbit test camera");
        host.transform.SetParent(orbit.transform);
        var camera = host.AddComponent<Camera>();
        camera.enabled = false;
        camera.tag = "MainCamera";
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.cullingMask = LayerMask.GetMask("OrbitLine", "HeadsUpDisplays");
        camera.orthographic = true;
        camera.orthographicSize = Size * 0.5f; // [Unity units] one unit per pixel
        return camera;
    }

    private static Color[] RenderOrbit(Camera camera)
    {
        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var pixels = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            return pixels.GetPixels();
        }
        finally
        {
            camera.targetTexture = null;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(pixels);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OrbitBlendsOnceAndRespectsOcclusion(bool actual)
    {
        var camera = OrbitCamera();
        VizardGUISettings.TruePathLinesVisible = actual;
        var blocker = GameObject.CreatePrimitive(PrimitiveType.Cube);
        blocker.transform.SetParent(orbit.transform);
        blocker.layer = LayerMask.NameToLayer("OrbitLine");
        blocker.transform.position = 10 * Vector3.forward; // [Unity units]
        blocker.transform.localScale = Vector3.one * 8; // [Unity units]

        var plotter = orbit.osculatingOrbitLinePlotter;
        plotter.enabled = !actual;
        plotter.lineColor = Color.red;
        var path = ActualLine(false);
        path.lineColors[0] = new Color(1, 0, 0, 0.5f);
        path.pointsToDrawOnscreen = new[] // [Unity units]
        {
            new Vector3(-54, 0, 20), new Vector3(0, 0, 20), new Vector3(54, 0, 20)
        };
        plotter.UpdateLineRendererLineThickness(5, true); // [Unity units]
        Color[] Draw(bool gl, bool renderer)
        {
            plotter.UpdateLinePlotters(gl, renderer, true);
            if (actual) path.PlotPointsTruePathLineRenderers();
            else plotter.PlotLine(path.pointsToDrawOnscreen, 0);
            return RenderOrbit(camera);
        }

        int center = Size * (Size / 2) + Size / 2;
        var combined = Draw(true, true);
        var plain = Draw(false, true);
        Assert.That(combined[center].r - combined[center].g, Is.LessThan(0.05f), "The cube hides the far arc");
        Assert.That(combined[center + 27].r, Is.InRange(0.15f, 0.7f));
        Assert.That(combined[center + 27].r, Is.EqualTo(plain[center + 27].r).Within(0.02f),
            "Drawing the translucent center twice makes it brighter than the rest of the strip");
        Assert.That(combined[center + 27 + Size].r, Is.EqualTo(plain[center + 27].r).Within(0.02f));
        Assert.Less(combined[center + 27 + 4 * Size].r, 0.02f);
        if (!actual) Assert.Greater(combined[center - 27].r, combined[center + 27].r, "Future arc fade");
        Assert.Greater(Draw(true, false)[center + 27].r, 0.1f, "OpenGL-only mode");
        Assert.Less(Draw(false, false)[center + 27].r, 0.02f, "Both plotters disabled");
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SubpixelOrbitKeepsAVisibleCoreInTheLineRenderer(bool actual)
    {
        var camera = OrbitCamera();
        camera.orthographic = false;
        camera.fieldOfView = 60; // [deg]
        camera.farClipPlane = 200000; // [Unity units]
        // Isolate the strip. The legacy OpenGL callback only runs on the main camera.
        camera.tag = "Untagged";
        VizardGUISettings.TruePathLinesVisible = actual;
        var plotter = orbit.osculatingOrbitLinePlotter;
        plotter.enabled = !actual;
        plotter.lineColor = Color.red;
        var path = ActualLine(false);
        path.pointsToDrawOnscreen = new[] // [Unity units]
        {
            new Vector3(-50000, 200, 100000), new Vector3(0, 200, 100000), new Vector3(50000, 200, 100000)
        };
        plotter.UpdateLineRendererLineThickness(0.0625f, true); // [Unity units]
        if (actual) path.PlotPointsTruePathLineRenderers();
        else plotter.PlotLine(path.pointsToDrawOnscreen, 0);

        var pixels = RenderOrbit(camera);
        int row = Size * (Size / 2);
        for (int x = 20; x < Size - 20; x++)
        {
            Assert.Greater(pixels[row + x].r, 0.1f, $"Gap at column {x}");
            Assert.Less(pixels[row + x + 2 * Size].r, 0.02f);
        }
    }

    [TestCase(1, false)]
    [TestCase(2, false)]
    [TestCase(3, false)]
    [TestCase(2, true)]
    public void FirstActualSegmentDrawsWithEitherRenderer(int count, bool useLineRenderer)
    {
        var camera = OrbitCamera();
        VizardGUISettings.TruePathLinesVisible = true;
        var plotter = orbit.osculatingOrbitLinePlotter;
        plotter.enabled = false;
        var path = ActualLine(false);
        path.pointsToDrawOnscreen = new Vector3[count];
        for (int i = 0; i < count; ++i)
            path.pointsToDrawOnscreen[i] = new Vector3(-54 + 108 * i / Mathf.Max(1, count - 1), 0, 20); // [Unity units]
        plotter.UpdateLineRendererLineThickness(5, true);
        plotter.UpdateLinePlotters(true, useLineRenderer, true);
        path.PlotPointsTruePathLineRenderers();
        var pixels = RenderOrbit(camera);
        int seen = 0;
        foreach (var pixel in pixels)
            if (pixel.r > 0.1f) ++seen;
        if (count == 1) Assert.Zero(seen);
        else Assert.Greater(seen, 0);
    }

    [TestCase(95, false)]
    [TestCase(95, true)]
    [TestCase(50, false)]
    [TestCase(100, false)]
    public void PastOsculatingArcRemainsVisibleForAsymmetricRanges(int split, bool useRenderer)
    {
        var camera = OrbitCamera();
        VizardGUISettings.TruePathLinesVisible = false;
        var plot = orbit.osculatingOrbitLinePlotter;
        plot.enabled = true;
        plot.lineColor = Color.red;
        var path = ActualLine(false);
        path.pointsToDrawOnscreen = new Vector3[101];
        for (int i = 0; i <= 100; i++) path.pointsToDrawOnscreen[i] = new Vector3(-50 + i, 0, 20);
        plot.UpdateLineRendererLineThickness(5, true);
        plot.UpdateLinePlotters(true, useRenderer, true);
        plot.PlotLine(path.pointsToDrawOnscreen, split);
        var pixels = RenderOrbit(camera);
        int center = Size * (Size / 2) + Size / 2;
        float signal = 0;
        for (int x = split - 7; x < split - 1; x++)
            for (int row = -1; row <= 1; row++)
                signal = Mathf.Max(signal, pixels[center + row * Size + x - 50].r);
        Assert.Greater(pixels[center - 45].r, 0.05f);
        Assert.Greater(signal, 0.05f, "tail of past arc is invisible");
    }
}
#endif
