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

using UnityEngine;
/// <summary>
/// Draws the osculating orbit line with OpenGL and/or Unity LineRenderers
/// </summary>
public class OsculatingOrbitLinePlotter : MonoBehaviour
{
    static Material lineMaterial;
    public LineRenderer oscOrbitFutureLineRenderer;
    public LineRenderer oscOrbitPastLineRenderer;
    public TruePathLinePlotter truePathOrbitLinePlotter;
    public Color lineColor;
    private Vector3[] lineVertices;
    private int vertexCount;
    private int indexOfCurrentTimestepPoint;
    private readonly float minValue = 0.2f;
    private readonly float maxValue = 0.9f;
    private readonly float midValue = 0.55f;
    [HideInInspector] public bool plotWithOpenGL = true;
    [HideInInspector] public bool plotWithLineRenderer = true;

    void OnEnable()
    {
        ConfigureRenderers();
    }

    private void ConfigureRenderers()
    {
        bool minimumWidth = plotWithOpenGL && plotWithLineRenderer;
        oscOrbitFutureLineRenderer.enabled = isActiveAndEnabled && plotWithLineRenderer;
        oscOrbitPastLineRenderer.enabled = isActiveAndEnabled && plotWithLineRenderer;
        oscOrbitFutureLineRenderer.ConfigureOrbit(minimumWidth);
        oscOrbitPastLineRenderer.ConfigureOrbit(minimumWidth);
    }

    void OnDisable()
    {
        oscOrbitFutureLineRenderer.enabled = false;
        oscOrbitPastLineRenderer.enabled = false;
    }

    private Color FadedColor(float opacity) =>
        new Color(lineColor.r, lineColor.g, lineColor.b, lineColor.a * opacity);

    //Plot an array of points as a continuous line
    public void PlotLine(Vector3[] pointsToPlot, int currentTimestepIndex)
    {
        PlotLine(pointsToPlot, currentTimestepIndex, pointsToPlot.Length);
    }

    // The adaptive sampler can retain a buffer larger than the current arc.
    internal void PlotLine(Vector3[] pointsToPlot, int currentTimestepIndex, int count)
    {
        vertexCount = count;
        indexOfCurrentTimestepPoint = currentTimestepIndex;
        Color startColor = FadedColor(maxValue);
        Color endColor = FadedColor(minValue);
        Color midColor = FadedColor(midValue);

        int futureLength = vertexCount - indexOfCurrentTimestepPoint;
        int pastLength = indexOfCurrentTimestepPoint + 1;
        if (indexOfCurrentTimestepPoint == 0)
        {
            pastLength = 0;
            midColor = endColor;
        }
        else if (indexOfCurrentTimestepPoint == vertexCount - 1)
        {
            futureLength = 0;
            midColor = startColor;
        }

        SetPointsAndColor(oscOrbitFutureLineRenderer, pointsToPlot, indexOfCurrentTimestepPoint, futureLength,
            startColor, midColor);
        SetPointsAndColor(oscOrbitPastLineRenderer, pointsToPlot, 0, pastLength, midColor, endColor);
        lineVertices = pointsToPlot;
    }

    private void SetPointsAndColor(LineRenderer lineRendererToUse, Vector3[] points, int start, int count,
        Color colorToUseStart, Color colorToUseEnd)
    {
        if (plotWithLineRenderer)
        {
            lineRendererToUse.startColor = colorToUseStart;
            lineRendererToUse.endColor = colorToUseEnd;
            lineRendererToUse.SetPositionRange(points, start, count);
        }
        else
        {
            lineRendererToUse.positionCount = 0;
        }
    }

    public void UpdateLineRendererLineThickness(float newValue, bool isSpacecraftLine = false)
    {
        oscOrbitFutureLineRenderer.startWidth = newValue;
        oscOrbitFutureLineRenderer.endWidth = newValue;
        oscOrbitPastLineRenderer.startWidth = newValue;
        oscOrbitPastLineRenderer.endWidth = newValue;
        ConfigureRenderers();
        if (isSpacecraftLine)
        {
            truePathOrbitLinePlotter.UpdateLineThickness(newValue);
        }
    }

    public void UpdateLinePlotters(bool useOpenGL, bool useLineRenderer, bool isSpacecraftLine = false)
    {
        plotWithOpenGL = useOpenGL;
        plotWithLineRenderer = useLineRenderer;
        ConfigureRenderers();

        if (isSpacecraftLine)
        {
            truePathOrbitLinePlotter.ToggleLinePlotters(useOpenGL, useLineRenderer);
        }
    }

    public void OnRenderObject()
    {
        if (plotWithOpenGL && !plotWithLineRenderer)
        {
            if (Camera.current.CompareTag("MainCamera"))
            {
                CreateLineMaterial();
                lineMaterial.SetPass(0);

                GL.PushMatrix();
                GL.MultMatrix(transform.localToWorldMatrix);

                // Match the two independent gradients used by the LineRenderers.
                int split = indexOfCurrentTimestepPoint;
                int last = vertexCount - 1;
                GL.Begin(GL.LINES);
                DrawArc(0, split, split == last ? maxValue : midValue, minValue);
                DrawArc(split, last, maxValue, split == 0 ? minValue : midValue);
                GL.End();
                GL.PopMatrix();
            }
        }
    }
    

    private void DrawArc(int first, int last, float startAlpha, float endAlpha)
    {
        if (last <= first) return;
        float step = 1f / (last - first);
        GL.Color(FadedColor(startAlpha));
        for (int i = first; i < last; i++)
        {
            GL.Vertex(lineVertices[i]);
            GL.Color(FadedColor(Mathf.Lerp(startAlpha, endAlpha, (i + 1 - first) * step)));
            GL.Vertex(lineVertices[i + 1]);
        }
    }

    static void CreateLineMaterial()
    {
        if (!lineMaterial)
        {
            // Unity has a built-in shader that is useful for drawing
            // simple colored things.
            Shader shader = Shader.Find("Hidden/Internal-Colored");
            lineMaterial = new Material(shader);
            lineMaterial.hideFlags = HideFlags.HideAndDontSave;
            // Turn on alpha blending
            lineMaterial.SetInt("_SrcBlend", (int) UnityEngine.Rendering.BlendMode.SrcAlpha);
            lineMaterial.SetInt("_DstBlend", (int) UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            // Turn backface culling off
            lineMaterial.SetInt("_Cull", (int) UnityEngine.Rendering.CullMode.Off);
            // Turn off depth writes
            lineMaterial.SetInt("_ZWrite", 0);
        }
    }
    
    
}