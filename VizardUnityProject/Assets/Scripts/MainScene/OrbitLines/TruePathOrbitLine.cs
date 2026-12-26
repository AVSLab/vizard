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
using Unity.Mathematics;
using UnityEngine;
using Unity.Profiling;

/// <summary>
///  Assembles and maintains position history for scenario object
///  and transforms those positions into the current frame
///  specified by user
/// </summary>
public class TruePathOrbitLine : MonoBehaviour
{
    [HideInInspector] public TruePathLinePlotter truePathLinePlotter;
    protected int SpacecraftIndex;
    protected GameObject SpacecraftObject;
    private OrbitLineVisibility visibility;
    internal bool Selected => visibility == null
        ? VizardGUISettings.TruePathLinesVisible
        : visibility.Visible(OrbitLineVisibility.Kind.Trajectory, MessageList.CurrentMessage.Spacecraft[SpacecraftIndex]);
    private int indexOfRelativeSpacecraft = -1;
    private int indexOfRelativeBody = -1;

    private int lastFrameTruePathLineMode;
    private int lastFrameSpacecraftRelMode;
    private bool lastFixedBodyIsSpacecraft;
    private int visibleHistoryUpdateCount = -1; //Tracks message buffer updates
    private int relativeTruePathChangeCount = -1; //Tracks changes in true path trajectory settings

    // All active histories contain this many valid rows, independent of their capacity.
    private int historyCount;
    private double[,] mySpacecraftPositionHistoryBSK;
    private double[,] relativeToBodyPositionsUnity;

    private double[,] relativeToRotatingFrameBodyPositionsBSK= {};
    private double[,] rotatingFramePositions= {};
    private double[,] rotatingFrameDCMs= {};

    private double[,] scRelativeToFixedBodyPositionsFixedBSK= {};
    private double[,] fixedFrameDCMs= {};

    void Awake()
    {
        truePathLinePlotter = GetComponent<TruePathLinePlotter>();
        if (truePathLinePlotter != null)
        {
            truePathLinePlotter.isOrbitLine = true;
        }
    }

    public void InitializeTruePathLine(GameObject scObject, int scIndex, bool isUnitTest = false)
    {
        SpacecraftObject = scObject;
        SpacecraftIndex = scIndex;
        visibility = GetComponentInParent<OsculatingOrbitLine>()?.Visibility ?? new OrbitLineVisibility();
        indexOfRelativeBody = SpacecraftObject.GetComponent<SpacecraftController>().spacecraftParentBodyIndex;
        indexOfRelativeSpacecraft = VizardGUISettings.ChiefSpacecraftIndex;
        truePathLinePlotter.InitializeDrawTruePathLine(isUnitTest);
    }

    private void UpdateAllCounters()
    {
        visibleHistoryUpdateCount = MessageList.VisibleHistoryUpdateCount;
        relativeTruePathChangeCount = VizardGUISettings.RelativeTruePathChangeCount;
        lastFrameTruePathLineMode = VizardGUISettings.TruePathLineMode;
        lastFrameSpacecraftRelMode = VizardGUISettings.SpacecraftRelativeOrbitMode;
        lastFixedBodyIsSpacecraft = VizardGUISettings.FixedBodyIsSpacecraft;
    }

    void FixedUpdate()
    {
        UpdateHistoriesAndPointsToDraw();
    }

    private void UpdateHistoriesAndPointsToDraw()
    {
        if (MessageList.InBufferLoad) return;
        bool selected = Selected;
        truePathLinePlotter.SetVisible(selected);
        if (!selected) return;
        if (!truePathLinePlotter.plotWithLineRenderers && !truePathLinePlotter.plotWithOpenGL) return;

        if (VizardGUISettings.TruePathLineMode == 4 &&
            !CelestialBodyStateUtilities.ValidRotatingPair(VizardGUISettings.RotatingFrameBody1Index,
                VizardGUISettings.RotatingFrameBody2Index))
            VizardGUISettings.TruePathLineMode = 1;

        // A broadcast can add messages while we draw. Use one range for every array on this line.
        int firstMessage = MessageList.FirstMessageIndexOfPlottedMessages;
        int count = MessageList.LastMessageIndexOfPlottedMessages - firstMessage + 1;
        int previousCount = historyCount;
        bool rebuild = visibleHistoryUpdateCount != MessageList.VisibleHistoryUpdateCount || count < previousCount;
        bool append = !rebuild && DataManager.IsLiveSim && count > previousCount;
        int referenceBody = GetReferenceBodyIndex();
        bool changeFrame = referenceBody != indexOfRelativeBody ||
                           lastFrameTruePathLineMode != VizardGUISettings.TruePathLineMode ||
                           (VizardGUISettings.TruePathLineMode == 2 &&
                            indexOfRelativeSpacecraft != VizardGUISettings.ChiefSpacecraftIndex) ||
                           (VizardGUISettings.TruePathLineMode == 5 &&
                            lastFixedBodyIsSpacecraft != VizardGUISettings.FixedBodyIsSpacecraft) ||
                           relativeTruePathChangeCount != VizardGUISettings.RelativeTruePathChangeCount ||
                           lastFrameSpacecraftRelMode != VizardGUISettings.SpacecraftRelativeOrbitMode;

        if (rebuild || append)
        {
            mySpacecraftPositionHistoryBSK = ReadPositions(true, SpacecraftIndex, firstMessage, count,
                mySpacecraftPositionHistoryBSK, rebuild ? 0 : previousCount, append ? truePathLinePlotter : null);
            historyCount = count;
            if (rebuild) truePathLinePlotter.BuildTrajectoryColorHistory(SpacecraftIndex);
        }

        if (rebuild || append || changeFrame)
        {
            indexOfRelativeSpacecraft = VizardGUISettings.ChiefSpacecraftIndex;
            indexOfRelativeBody = referenceBody;
            // Reuse transformed samples only while the reference frame stays the same.
            BuildRelativePositionHistory(firstMessage, rebuild || changeFrame ? 0 : previousCount);
            // Replaced buffers can have exactly the same length, origin and rotation.
            if (rebuild || changeFrame) lastProjection = default;
        }

        UpdateAllCounters();
        UpdatePointsToDraw();
    }

    private int GetReferenceBodyIndex()
    {
        switch (VizardGUISettings.TruePathLineMode)
        {
            case 2:
                var chief = SpacecraftStateUtilities.SpacecraftList[VizardGUISettings.ChiefSpacecraftIndex];
                return chief.GetComponent<SpacecraftController>().spacecraftParentBodyIndex;
            case 3:
                return VizardGUISettings.UseSpacecraftParentBodyForRelativeTraj
                    ? SpacecraftObject.GetComponent<SpacecraftController>().spacecraftParentBodyIndex
                    : VizardGUISettings.RelativeBodyIndex;
            case 5:
                return VizardGUISettings.UseSpacecraftParentBodyForFixedFrameTraj &&
                       !VizardGUISettings.FixedBodyIsSpacecraft
                    ? SpacecraftObject.GetComponent<SpacecraftController>().spacecraftParentBodyIndex
                    : VizardGUISettings.FixedBodyIndex;
            default:
                return -1;
        }
    }

    private static double[,] ReadPositions(bool spacecraft, int index, int firstMessage, int count,
        double[,] previous, int firstRow, TruePathLinePlotter appendColors = null, bool bodyFixed = false)
    {
        var positions = OrbitHistory.Resize(previous, count, 3, firstRow);
        if (index == -1) return positions;

        for (int i = firstRow; i < count; i++)
        {
            var message = MessageList.GetMessageAtIndex(firstMessage + i);
            // Record new color boundaries on the same pass as the live spacecraft positions.
            appendColors?.RecordLineColor(firstMessage + i, message.Spacecraft[index]);
            var position = bodyFixed
                ? OrbitState.BodyOrigin(message, index, spacecraft)
                : OrbitState.Position(message, index, spacecraft);
            for (int j = 0; j < 3; j++) positions[i, j] = position[j];
        }
        return positions;
    }

    private void BuildRelativePositionHistory(int firstMessage, int firstRow)
    {
        switch (VizardGUISettings.TruePathLineMode)
        {
            case 1: // Uncorrected inertial positions need no reference history.
                break;
            case 2:
                if (VizardGUISettings.SpacecraftRelativeOrbitMode == 3)
                {
                    BuildRelativeBodyData(true, indexOfRelativeSpacecraft, firstMessage, firstRow);
                }
                else
                {
                    SpacecraftStateUtilities.EnsureChiefHistory(indexOfRelativeSpacecraft, indexOfRelativeBody,
                        firstMessage, historyCount);
                    BuildRotationFrameData(SpacecraftStateUtilities.ChiefPositions,
                        SpacecraftStateUtilities.ChiefDCMs, firstRow);
                }
                break;
            case 3:
                BuildRelativeBodyData(false, indexOfRelativeBody, firstMessage, firstRow);
                break;
            case 4:
                CelestialBodyStateUtilities.EnsureRotatingFrameHistory(firstMessage, historyCount);
                BuildRotationFrameData(CelestialBodyStateUtilities.CenterOfMassPositions,
                    CelestialBodyStateUtilities.CenterOfMassDCMs, firstRow);
                break;
            case 5:
                BuildFixedFrameData(firstMessage, firstRow);
                break;
        }
    }

    private void BuildRelativeBodyData(bool spacecraft, int index, int firstMessage, int firstRow)
    {
        int count = historyCount;
        relativeToBodyPositionsUnity = ReadPositions(spacecraft, index, firstMessage, count,
            relativeToBodyPositionsUnity, firstRow);
        for (int i = firstRow; i < count; i++)
        {
            // Subtract in Basilisk coordinates before converting the new rows to Unity axes.
            double x = mySpacecraftPositionHistoryBSK[i, 0] - relativeToBodyPositionsUnity[i, 0];
            double y = mySpacecraftPositionHistoryBSK[i, 1] - relativeToBodyPositionsUnity[i, 1];
            double z = mySpacecraftPositionHistoryBSK[i, 2] - relativeToBodyPositionsUnity[i, 2];
            relativeToBodyPositionsUnity[i, 0] = y;
            relativeToBodyPositionsUnity[i, 1] = z;
            relativeToBodyPositionsUnity[i, 2] = -x;
        }
    }

    private void BuildRotationFrameData(double[,] origins, double[,] rotations, int firstRow)
    {
        // Another spacecraft may already have extended the shared frame histories.
        rotatingFramePositions = origins;
        rotatingFrameDCMs = rotations;
        relativeToRotatingFrameBodyPositionsBSK = OrbitHistory.Resize(relativeToRotatingFrameBodyPositionsBSK,
            historyCount, 3, firstRow);
        TransformRelativePositions(origins, rotations, relativeToRotatingFrameBodyPositionsBSK, firstRow);
    }

    private void BuildFixedFrameData(int firstMessage, int firstRow)
    {
        int count = historyCount;
        bool spacecraft = VizardGUISettings.FixedBodyIsSpacecraft;
        scRelativeToFixedBodyPositionsFixedBSK = ReadPositions(spacecraft, indexOfRelativeBody, firstMessage,
            count, scRelativeToFixedBodyPositionsFixedBSK, firstRow, bodyFixed: true);
        fixedFrameDCMs = OrbitHistory.Resize(fixedFrameDCMs, count, 9, firstRow);
        System.Span<double> rotation = stackalloc double[9];
        for (int i = firstRow; i < count; i++)
        {
            MessageList.GetRotationDCM_BSK(spacecraft, indexOfRelativeBody, firstMessage + i, rotation);
            for (int j = 0; j < 9; j++) fixedFrameDCMs[i, j] = rotation[j];
        }

        TransformRelativePositions(scRelativeToFixedBodyPositionsFixedBSK, fixedFrameDCMs,
            scRelativeToFixedBodyPositionsFixedBSK, firstRow);
    }

    private void TransformRelativePositions(double[,] origins, double[,] rotations, double[,] positions, int firstRow)
    {
        for (int i = firstRow; i < historyCount; i++)
        {
            // In a fixed frame the output replaces the origin, so read all three components first.
            double x = mySpacecraftPositionHistoryBSK[i, 0] - origins[i, 0];
            double y = mySpacecraftPositionHistoryBSK[i, 1] - origins[i, 1];
            double z = mySpacecraftPositionHistoryBSK[i, 2] - origins[i, 2];
            OrbitVectorMath.StoreFramePosition(rotations, i, x, y, z, positions);
        }
    }

    // Compare the inputs actually used to write the vertices. Playback can advance without
    // changing a trajectory, and the camera or projected parent can move while paused.
    private enum ProjectionKind
    {
        None, Hidden, SolarInertial, LocalInertial, Rotated, LocalRelative, SolarRelative, SpacecraftRelative
    }

    private struct Projection
    {
        public ProjectionKind kind;
        public double scale;
        public double3 origin;
        public double3 offset;
        public double3x3 rotation;
        public Vector3 center;
        public int anchorRow;
        public Vector3 anchor;
        public OrbitLineProjection.DepthProjection depth;

        public bool Matches(in Projection other)
        {
            // Unity's Vector3 == uses a tolerance that can hide small but visible changes.
            return kind == other.kind && scale == other.scale && origin.Equals(other.origin) &&
                   offset.Equals(other.offset) && rotation.Equals(other.rotation) && center.Equals(other.center) &&
                   anchorRow == other.anchorRow && anchor.Equals(other.anchor) && depth.Matches(other.depth);
        }
    }

    private Projection lastProjection;
    private bool uploadPending;
    private static readonly ProfilerMarker RedrawMarker = new ProfilerMarker("Vizard.RedrawActualOrbit");

    private void UpdatePointsToDraw()
    {
        int count = historyCount;
        if (!TryGetProjection(count, out var projection)) return;

        if (projection.kind == ProjectionKind.Hidden) count = 0;
        int previousCount = truePathLinePlotter.PointCount;
        bool sameProjection = lastProjection.Matches(projection);
        bool changed = !sameProjection || count != previousCount;
        bool useRenderer = truePathLinePlotter.plotWithLineRenderers;
        bool needsUpload = useRenderer && uploadPending;
        if (!changed && !needsUpload) return;

        using (RedrawMarker.Auto())
        {
            if (changed)
            {
                // Only project the new suffix if the existing points are still in the same frame.
                int firstRow = sameProjection && count > previousCount ? previousCount : 0;
                truePathLinePlotter.SetOrbitPointCount(count, firstRow);
                ProjectPoints(projection, truePathLinePlotter.pointsToDrawOnscreen, firstRow, count);
                lastProjection = projection;
                uploadPending = true;
            }

            // OpenGL reads the retained points directly. Catch up once if LineRenderers were off.
            if (useRenderer)
            {
                if (!sameProjection || needsUpload || previousCount == 0 || count <= previousCount ||
                    !truePathLinePlotter.TryAppendOrbitPoints(previousCount))
                    truePathLinePlotter.PlotPointsTruePathLineRenderers();
                uploadPending = false;
            }
        }
    }

    private bool TryGetProjection(int count, out Projection projection)
    {
        projection = new Projection { anchorRow = -1 };
        // The reference spacecraft has no visible trajectory in its own frame.
        if (count == 0 || (lastFrameTruePathLineMode == 2 && indexOfRelativeSpacecraft == SpacecraftIndex) ||
            (lastFrameTruePathLineMode == 5 && VizardGUISettings.FixedBodyIsSpacecraft &&
             indexOfRelativeBody == SpacecraftIndex))
        {
            projection.kind = ProjectionKind.Hidden;
            return true;
        }

        int row = MessageList.CurrentIndex - MessageList.FirstMessageIndexOfPlottedMessages;
        if (lastFrameTruePathLineMode != 1 && (row < 0 || row >= count)) return false;

        double scale = CelestialBodyStateUtilities.GetCurrentScale();
        projection.scale = CelestialBodyStateUtilities.ViewIsSpacecraftLocal ? scale : 1 / scale;
        switch (lastFrameTruePathLineMode)
        {
            case 1:
                if (!CelestialBodyStateUtilities.ViewIsLocal)
                {
                    projection.kind = ProjectionKind.SolarInertial;
                    return true;
                }
                projection.kind = ProjectionKind.LocalInertial;
                projection.offset = MainCameraUtilities.ViewOriginPositionBSK();
                break;
            case 2 when lastFrameSpacecraftRelMode == 3:
            case 3:
                GetRelativeProjection(row, ref projection);
                return true;
            case 2:
            case 4:
            case 5:
                // Fixed frames use the live reference body. Rotating frames use the plotted origin history.
                bool fixedFrame = lastFrameTruePathLineMode == 5;
                var frameOrigin = fixedFrame
                    ? OrbitState.BodyOrigin(MessageList.CurrentMessage, indexOfRelativeBody, VizardGUISettings.FixedBodyIsSpacecraft)
                    : new double3(rotatingFramePositions[row, 0], rotatingFramePositions[row, 1], rotatingFramePositions[row, 2]);
                var target = CelestialBodyStateUtilities.ViewIsLocal
                    ? MainCameraUtilities.ViewOriginPositionBSK()
                    : double3.zero;
                projection.kind = ProjectionKind.Rotated;
                projection.offset = frameOrigin - target;
                projection.rotation = OrbitVectorMath.FrameToInertial(fixedFrame ? fixedFrameDCMs : rotatingFrameDCMs, row);
                break;
            default:
                return false;
        }

        if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
        {
            int parent = SpacecraftObject.GetComponent<SpacecraftController>().spacecraftParentBodyIndex;
            projection.origin = OrbitLineProjection.ProjectOrigin(parent, double3.zero, ref projection.scale);
            projection.depth = OrbitLineProjection.GetDepthProjection(parent);
        }
        return true;
    }

    private void GetRelativeProjection(int row, ref Projection projection)
    {
        bool spacecraft = lastFrameTruePathLineMode == 2;
        int index = spacecraft ? indexOfRelativeSpacecraft : indexOfRelativeBody;
        if (CelestialBodyStateUtilities.ViewIsLocal && !CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
        {
            projection.kind = ProjectionKind.LocalRelative;
            projection.origin = MainCameraUtilities.ScaledOrbitOffset(index, spacecraft);
            return;
        }

        if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
        {
            projection.anchorRow = row;
            // The depth correction must pin the current sample to C even when the camera follows B.
            var vehicle = SpacecraftObject.GetComponent<SpacecraftController>();
            projection.anchor = ProjectedCenter(SpacecraftObject, SpacecraftIndex, vehicle.GetDesiredSpacecraftScale());
            int parentIndex = vehicle.spacecraftParentBodyIndex;
            var parent = CelestialBodyStateUtilities.GetCelestialBodyObject(parentIndex);
            if (OrbitLineProjection.ParentProjectionRatio(parentIndex, parent) > 1)
            {
                // A nearby chief and a distant arc can lie on opposite sides of the wall.
                // Reconstruct the line from the physical reference before projecting it once.
                projection.kind = ProjectionKind.LocalRelative;
                var origin = MainCameraUtilities.ScaledOrbitOffset(index, spacecraft);
                projection.origin = OrbitLineProjection.ProjectOrigin(parentIndex, origin, ref projection.scale);
                projection.depth = OrbitLineProjection.GetDepthProjection(parentIndex);
                return;
            }
        }

        var body = spacecraft
            ? SpacecraftStateUtilities.GetSpacecraftObject(index)
            : CelestialBodyStateUtilities.GetCelestialBodyObject(index);
        projection.kind = ProjectionKind.SolarRelative;
        if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
        {
            double ratio = spacecraft
                ? body.GetComponent<SpacecraftController>().GetRatioProjectionToTrueDistanceFromCam()
                : OrbitLineProjection.ParentProjectionRatio(index, body);
            projection.kind = ProjectionKind.SpacecraftRelative;
            projection.scale = (float)ratio * (float)projection.scale;
        }
        projection.center = spacecraft ? ProjectedCenter(body, index, projection.scale) : body.transform.position;
    }

    private static Vector3 ProjectedCenter(GameObject body, int index, double scale)
    {
        var center = body.transform.position;
        if (OrbitState.TryOffset(MessageList.CurrentMessage.Spacecraft[index], out var delta))
            center += (Vector3)(float3)(OrbitVectorMath.TransformFromBSKCStoUnity(delta) * scale);
        return center;
    }

    private void ProjectPoints(in Projection projection, Vector3[] points, int firstRow, int count)
    {
        double scale = projection.scale;
        var origin = projection.origin;
        var offset = projection.offset;
        var center = projection.center;
        var positions = mySpacecraftPositionHistoryBSK;
        var offsets = relativeToBodyPositionsUnity;
        switch (projection.kind)
        {
            case ProjectionKind.Hidden:
                return;
            case ProjectionKind.SolarInertial:
                for (int i = firstRow; i < count; i++)
                {
                    ref var point = ref points[i];
                    point.x = (float)(scale * positions[i, 1]);
                    point.y = (float)(scale * positions[i, 2]);
                    point.z = (float)(-scale * positions[i, 0]);
                }
                return;
            case ProjectionKind.LocalInertial:
                // Subtract in double precision before converting Basilisk axes to Unity (y, z, -x).
                for (int i = firstRow; i < count; i++)
                {
                    ref var point = ref points[i];
                    point.x = (float)(origin.x + scale * (positions[i, 1] - offset.y));
                    point.y = (float)(origin.y + scale * (positions[i, 2] - offset.z));
                    point.z = (float)(origin.z - scale * (positions[i, 0] - offset.x));
                }
                break;
            case ProjectionKind.Rotated:
                var toInertial = projection.rotation;
                positions = lastFrameTruePathLineMode == 5
                    ? scRelativeToFixedBodyPositionsFixedBSK : relativeToRotatingFrameBodyPositionsBSK;
                for (int i = firstRow; i < count; i++)
                {
                    var inertial = OrbitVectorMath.InertialPosition(in toInertial, positions, i);
                    ref var point = ref points[i];
                    point.x = (float)(origin.x + (inertial.y + offset.y) * scale);
                    point.y = (float)(origin.y + (inertial.z + offset.z) * scale);
                    point.z = (float)(origin.z - (inertial.x + offset.x) * scale);
                }
                break;
            case ProjectionKind.LocalRelative:
                // Keep both terms in double precision until the large distances cancel.
                for (int i = firstRow; i < count; i++)
                {
                    ref var point = ref points[i];
                    point.x = (float)(origin.x + offsets[i, 0] * scale);
                    point.y = (float)(origin.y + offsets[i, 1] * scale);
                    point.z = (float)(origin.z + offsets[i, 2] * scale);
                }
                break;
            case ProjectionKind.SpacecraftRelative:
                float factor = (float)scale;
                for (int i = firstRow; i < count; i++)
                {
                    var relative = new Vector3((float)offsets[i, 0], (float)offsets[i, 1], (float)offsets[i, 2]);
                    points[i] = center + relative * factor;
                }
                break;
            case ProjectionKind.SolarRelative:
                for (int i = firstRow; i < count; i++)
                {
                    points[i] = center + new Vector3((float)(offsets[i, 0] * scale),
                        (float)(offsets[i, 1] * scale), (float)(offsets[i, 2] * scale));
                }
                return;
        }

        OrbitLineProjection.ProjectDistantVertices(projection.depth, points, count, firstRow);
        if (projection.anchorRow >= 0) points[projection.anchorRow] = projection.anchor;
    }

    // Unit Test Support (see TestTruePathTrajectory.cs)

    public void CallTruePathUpdate()
    {
        UpdateHistoriesAndPointsToDraw();
    }
    public int GetIndexOfRelativeSpacecraft()
    {
        return indexOfRelativeSpacecraft;
    }
    public int GetIndexOfRelativeBody()
    {
        return indexOfRelativeBody;
    }
    public int GetLastFrameTruePathLineMode()
    {
        return lastFrameTruePathLineMode;
    }
    public int GetLastFrameSpacecraftRelMode()
    {
        return lastFrameSpacecraftRelMode;
    }

    public int GetCount_pointsToDrawOnscreen()
    {
        return truePathLinePlotter.PointCount;
    }
    public List<Vector3> Sample_pointsToDrawOnscreen(int startingIndex, int sizeOfSample)
    {
        UpdatePointsToDraw();
        List<Vector3> sampleForTest = new List<Vector3>();
        for (int i = startingIndex; i < sizeOfSample+startingIndex; i++)
        {
            sampleForTest.Add(truePathLinePlotter.pointsToDrawOnscreen[i]);
        }
        return sampleForTest;
    }

    public Vector3 Sample_pointToDrawOnscreen(int index)
    {
        UpdatePointsToDraw();
        return truePathLinePlotter.pointsToDrawOnscreen[index];
    }
    
    private List<double[]> Sample_Array_AsList(int startingIndex, int sizeOfSample, double[,] arrayToSample)
    {
        List<double[]> resultsList = new List<double[]>();
        
        for (int i = startingIndex; i < startingIndex + sizeOfSample; i++)
        {
            double[] result = new double[arrayToSample.GetLength(1)];
            for (int j = 0; j < result.Length; j++)
            {
                result[j] = arrayToSample[i, j];
            }
            resultsList.Add(result);
        }
        return resultsList;
    }

    private double[] SampleArray(int desiredIndex, double[,] arrayToSample)
    {
        double[] result = new double[arrayToSample.GetLength(1)];
        for (int j = 0; j < result.Length; j++)
        {
            result[j] = arrayToSample[desiredIndex, j];
        }

        return result;
    }
    public List<double[]> Sample_mySpacecraftPositionHistoryBSK(int startingIndex, int sizeOfSample)
    {
        return Sample_Array_AsList(startingIndex, sizeOfSample, mySpacecraftPositionHistoryBSK);
    }
    public List<double[]> Sample_relativeToBodyPositions_Unity(int startingIndex, int sizeOfSample)
    {
        return Sample_Array_AsList(startingIndex, sizeOfSample, relativeToBodyPositionsUnity);
    }
    public double[] Sample_relativeToRotatingFrameBodyPositions_BSK(int desiredIndex)
    {
        return SampleArray(desiredIndex,relativeToRotatingFrameBodyPositionsBSK);
    }
    public double[] Sample_rotatingFramePositions(int desiredIndex)
    {
        return SampleArray(desiredIndex,rotatingFramePositions);
    }
    public double[] Sample_rotatingFrameDCMs(int desiredIndex)
    {
        return SampleArray(desiredIndex,rotatingFrameDCMs);
    }
    public double[] Sample_scRelativeToFixedBodyPositions_fixedBSK(int desiredIndex)
    {
        return SampleArray(desiredIndex,scRelativeToFixedBodyPositionsFixedBSK);
    }
    public double[] Sample_fixedFrameDCMs(int desiredIndex)
    {
        return SampleArray(desiredIndex,fixedFrameDCMs);
    }
    
    public string GetCurrentTruePathSettings()
    {
        return $"My SC: {SpacecraftIndex} Visible: ?,Mode: {lastFrameTruePathLineMode}, SCMode: {lastFrameSpacecraftRelMode}, chiefSCindex{indexOfRelativeSpacecraft}, relBodyIndex{indexOfRelativeBody}, rotatingFrame1: ?, rotatingFrame2: ?, fixedBodyIndex ? fixedIsSC: ?";
    }

}
