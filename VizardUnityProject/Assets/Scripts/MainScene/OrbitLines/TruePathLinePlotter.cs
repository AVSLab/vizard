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

using System.Collections.Generic;
using UnityEngine;
using VizProtobufferMessage;
/// <summary>
/// Draws the true path orbit or ground track line with OpenGL and/or Unity LineRenderers
/// </summary>
public class TruePathLinePlotter : MonoBehaviour
{
    [HideInInspector]public bool isOrbitLine;
    private Transform truePathLineGroup;
    private bool visible = true;

    // Leave the controller awake to pick up later visibility changes, including after a seek.
    internal void SetVisible(bool value)
    {
        if (visible == value) return;
        visible = value;
        if (truePathLineGroup) truePathLineGroup.gameObject.SetActive(visible && plotWithLineRenderers);
    }
    private List<LineRenderer> truePathLinePieces = new List<LineRenderer>();
    
    public Color defaultTruePathColor = new Color(0f, (210f / 255f), 1f, 1f);
    public List<Color> lineColors = new List<Color>();
    public List<int> colorChangeIndices = new List<int>();
    [HideInInspector]public bool applyLineColorChanges;
    static Material lineMaterial;
    [HideInInspector] public bool plotWithOpenGL = true;
    [HideInInspector] public bool plotWithLineRenderers = true;
    // Orbit lines retain their projection for OpenGL. Ground tracks keep their history in the renderers.
    [HideInInspector] public Vector3[] pointsToDrawOnscreen = new Vector3[] { };
    private int? orbitPointCount;
    internal int PointCount => orbitPointCount ?? pointsToDrawOnscreen.Length;

    internal void SetOrbitPointCount(int count, int preserve)
    {
        int capacity = pointsToDrawOnscreen.Length;
        if (count > capacity || count < PointCount)
        {
            // Release spare capacity on compression or when this becomes the hidden reference line.
            int size = DataManager.IsLiveSim && count > PointCount && PointCount > 0
                ? OrbitHistory.Capacity(capacity, count) : count;
            var points = size == 0 ? System.Array.Empty<Vector3>() : new Vector3[size];
            if (preserve > 0) System.Array.Copy(pointsToDrawOnscreen, points, preserve);
            pointsToDrawOnscreen = points;
        }
        orbitPointCount = count;
    }

    public void InitializeDrawTruePathLine(bool isUnitTest=false)
    {
        lineColors.Add(defaultTruePathColor);
        if (!isUnitTest)
        {
            truePathLineGroup = transform.GetChild(0);
            truePathLinePieces.Add(truePathLineGroup.GetChild(0).GetComponent<LineRenderer>());
            UpdateLineThickness(CurrentLineThickness());
        }
    }

    void OnEnable()
    {
        UpdateLineThickness(CurrentLineThickness());
    }

    private float CurrentLineThickness()
    {
        return isOrbitLine
            ? SpacecraftStateUtilities.GetCurrentSpacecraftOrbitLineWidth()
            : SpacecraftStateUtilities.GetCurrentGroundTrackLineWidth(transform.localScale.x);
    }
    
    public void BuildTrajectoryColorHistory(int spacecraftIndex)
    {
        hasLineColor = false;
        MessageList.GetTruePathColorHistory(this, spacecraftIndex, isOrbitLine);
        applyLineColorChanges = lineColors.Count > 1;
    }

    public void OnRenderObject() 
    {
        if (visible && isOrbitLine) //Ground track lines dont use the OpenGL call
        {
            //This is to draw the OpenGL true path lines
            if (VizardGUISettings.TruePathLinesVisible && plotWithOpenGL && !plotWithLineRenderers)
            {
                int count = PointCount;
                if (count >= 2 && Camera.current.CompareTag("MainCamera"))
                {

                    int changeIndex = 1;
                    int startFrameNumber = MessageList.FirstMessageIndexOfPlottedMessages;
                    CreateLineMaterial();

                    GL.PushMatrix();
                    lineMaterial.SetPass(0);
                    GL.MultMatrix(transform.localToWorldMatrix);

                    GL.Begin(GL.LINES);
                    GL.Color(lineColors[0]);
                    for (int i = 0;
                         i < (count - 1);
                         i++) // End at less than one because we need two points to draw line
                    {
                        if (applyLineColorChanges)
                        {
                            if (i + startFrameNumber == colorChangeIndices[changeIndex])
                            {
                                GL.Color(lineColors[changeIndex]);
                                changeIndex += 1;
                                if (changeIndex >= colorChangeIndices.Count)
                                {
                                    changeIndex = 0;
                                }
                            }
                        }

                        if (applyLineColorChanges && i + startFrameNumber + 1 == colorChangeIndices[changeIndex]
                            && MessageList.IsRunStart(i + startFrameNumber + 1)) continue;
                        GL.Vertex3(pointsToDrawOnscreen[i].x, pointsToDrawOnscreen[i].y, pointsToDrawOnscreen[i].z);
                        GL.Vertex3(pointsToDrawOnscreen[i + 1].x, pointsToDrawOnscreen[i + 1].y,
                            pointsToDrawOnscreen[i + 1].z);
                    }

                    GL.End();
                    GL.PopMatrix();
                }
            }
        }
    }

    private bool hasLineColor;
    private (int red, int green, int blue, int alpha) lastLineColor;

    internal bool RecordLineColor(int index, VizMessage.Types.Spacecraft craft)
    {
        int count = lineColors.Count;
        // Missing components inherit the previous color within a run. Repeated RGB and opaque RGBA are equivalent.
        var components = isOrbitLine ? craft.TrueTrajectoryLineColor : craft.GroundTrackLineColor;
        bool split = count > 0 && MessageList.IsRunStart(index);
        if (count == 0 || split) hasLineColor = false;
        if (components.Count < 3)
        {
            if (count > 0 && !split) return false;
        }
        else
        {
            var rgba = (components[0], components[1], components[2], components.Count >= 4 ? components[3] : 255);
            if (hasLineColor && rgba == lastLineColor) return false;
            lastLineColor = rgba;
            hasLineColor = true;
        }

        Color previous = count == 0 || split ? defaultTruePathColor : lineColors[count - 1];
        Color color = isOrbitLine
            ? SpacecraftStateUtilities.GetTruePathColorFromMessage(craft, previous)
            : SpacecraftStateUtilities.GetGroundTrackColorFromMessage(craft, previous);
        if (count > 0 && !split && color == previous) return false;

        lineColors.Add(color);
        colorChangeIndices.Add(index);
        applyLineColorChanges = count > 0;
        return true;
    }

    internal void AppendGroundTrackPoint(int index, Vector3 point, VizMessage.Types.Spacecraft craft,
        GroundTrackSurface surface = null)
    {
        int piece = lineColors.Count - 1;
        // A color change shares a vertex. A restart has no connecting segment.
        if (!MessageList.IsRunStart(index))
        {
            var line = truePathLinePieces[piece];
            if (surface != null) surface.Append(line, point);
            else
            {
                int offset = index - colorChangeIndices[piece];
                line.positionCount = offset + 1;
                line.SetPosition(offset, point);
            }
        }
        if (!RecordLineColor(index, craft)) return;
        EnsureLineRenderers();
        var next = truePathLinePieces[piece + 1];
        next.startColor = next.endColor = lineColors[piece + 1];
        next.positionCount = 1;
        next.SetPosition(0, point);
    }

    private void EnsureLineRenderers()
    {
        if (truePathLinePieces.Count >= colorChangeIndices.Count) return;
        // Only initialize new segments. Leave the existing line's width and geometry untouched.
        float width = truePathLinePieces.Count == 0 ? CurrentLineThickness() : truePathLinePieces[0].startWidth;
        var template = Resources.Load<GameObject>("Prefabs/TruePathLineRenderer");
        while (truePathLinePieces.Count < colorChangeIndices.Count)
        {
            var extraLine = Instantiate(template, truePathLineGroup, false).GetComponent<LineRenderer>();
            extraLine.useWorldSpace = isOrbitLine;
            extraLine.startWidth = extraLine.endWidth = width;
            if (isOrbitLine) extraLine.ConfigureOrbit(plotWithOpenGL && plotWithLineRenderers);
            truePathLinePieces.Add(extraLine);
        }
    }

    private int LastVertex(int piece, int first, int count)
    {
        if (piece + 1 >= colorChangeIndices.Count) return count - 1;
        int next = colorChangeIndices[piece + 1];
        return next - first - (MessageList.IsRunStart(next) ? 1 : 0);
    }

    // Only the last submitted piece can grow. A new color shares its first vertex
    // with the preceding piece, including when several changes arrive in one batch.
    internal bool TryAppendOrbitPoints(int previousCount)
    {
        int first = MessageList.FirstMessageIndexOfPlottedMessages;
        int piece = colorChangeIndices.Count - 1;
        while (piece >= 0 && colorChangeIndices[piece] >= first + previousCount) piece--;
        if (piece < 0 || piece >= truePathLinePieces.Count) return false;

        var line = truePathLinePieces[piece];
        int start = colorChangeIndices[piece] - first;
        if (line.positionCount != previousCount - start) return false;
        int end = LastVertex(piece, first, PointCount);
        // A large catch-up is cheaper as a bulk copy than hundreds of native calls.
        const int maxIndividualWrites = 64;
        if (end - previousCount + 1 > maxIndividualWrites)
        {
            SetCurrentLineRenderer(piece, pointsToDrawOnscreen, start, end - start + 1);
        }
        else
        {
            line.positionCount = end - start + 1;
            for (int i = previousCount; i <= end; i++)
                line.SetPosition(i - start, pointsToDrawOnscreen[i]);
        }

        if (piece + 1 == colorChangeIndices.Count) return true;
        EnsureLineRenderers();
        while (++piece < colorChangeIndices.Count)
        {
            start = colorChangeIndices[piece] - first;
            end = LastVertex(piece, first, PointCount);
            SetCurrentLineRenderer(piece, pointsToDrawOnscreen, start, end - start + 1);
        }
        return true;
    }

    public void PlotPointsTruePathLineRenderers()
    {
        PlotPointsTruePathLineRenderers(pointsToDrawOnscreen, MessageList.FirstMessageIndexOfPlottedMessages,
            PointCount);
    }

    internal void PlotPointsTruePathLineRenderers(Vector3[] points, int first, int count,
        GroundTrackSurface surface = null)
    {
        if (!plotWithLineRenderers) return;
        if (count == 0)
        {
            DisableExcessLineRenderers(-1);
            return;
        }

        EnsureLineRenderers();
        int piece = 0;
        int start = 0;
        while (applyLineColorChanges && piece + 1 < colorChangeIndices.Count)
        {
            int end = LastVertex(piece, first, count);
            if (end < start || end >= count) break;
            SetCurrentLineRenderer(piece, points, start, end - start + 1, surface);
            piece++;
            start = colorChangeIndices[piece] - first;
        }
        SetCurrentLineRenderer(piece, points, start, count - start, surface);
        DisableExcessLineRenderers(piece);
    }

    private void SetCurrentLineRenderer(int piece, Vector3[] points, int start, int count,
        GroundTrackSurface surface = null)
    {
        var line = truePathLinePieces[piece];
        line.startColor = line.endColor = lineColors[piece];
        // Split at message boundaries before adding terrain vertices so colors and restarts stay aligned.
        if (surface != null) surface.Draw(line, points, start, count);
        else line.SetPositionRange(points, start, count);
    }

    private void DisableExcessLineRenderers(int lastUsedIndex)
    {
        for (int i = lastUsedIndex + 1; i < truePathLinePieces.Count; i++)
        {
            truePathLinePieces[i].positionCount = 0;
        }
    }

    public void UpdateLineThickness(float newWidth)
    {
        if (!isOrbitLine && truePathLinePieces.Count > 0 && truePathLinePieces[0].startWidth == newWidth) return;
        foreach (LineRenderer line in truePathLinePieces)
        {
            line.startWidth = newWidth;
            line.endWidth = newWidth;
            if (isOrbitLine) line.ConfigureOrbit(plotWithOpenGL && plotWithLineRenderers);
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
    
    public void ToggleLinePlotters(bool showOpenGLLines, bool showLineRendererLines)
    {
        plotWithOpenGL = showOpenGLLines;
        if (isOrbitLine)
        {
            // Rendering mode changes must preserve the per-spacecraft selection.
            plotWithLineRenderers = showLineRendererLines;
            foreach (var line in truePathLinePieces) line.ConfigureOrbit(plotWithOpenGL && plotWithLineRenderers);
        }
        else
        {
            plotWithLineRenderers = showLineRendererLines && VizardGUISettings.TruePathGroundTrackOn;
        }

        transform.GetChild(0).gameObject.SetActive(visible && plotWithLineRenderers);
    }
    
}
