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
    private int indexOfRelativeSpacecraft = -1;
    private int indexOfRelativeBody = -1;

    private int lastFrameTruePathLineMode;
    private int lastFrameSpacecraftRelMode;
    private int visibleHistoryUpdateCount = -1; //Tracks message buffer updates
    private int relativeTruePathChangeCount = -1; //Tracks changes in true path trajectory settings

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
    }

    void FixedUpdate()
    {
        UpdateHistoriesAndPointsToDraw();
    }

    private void UpdateHistoriesAndPointsToDraw()
    {
        if (!VizardGUISettings.TruePathLinesVisible || MessageList.InBufferLoad) return;

        // A broadcast can add messages while we draw. Use one range for every array on this line.
        int firstMessage = MessageList.FirstMessageIndexOfPlottedMessages;
        int count = MessageList.LastMessageIndexOfPlottedMessages - firstMessage + 1;
        int previousCount = mySpacecraftPositionHistoryBSK?.GetLength(0) ?? 0;
        bool rebuild = visibleHistoryUpdateCount != MessageList.VisibleHistoryUpdateCount || count < previousCount;
        bool append = !rebuild && DataManager.IsLiveSim && count > previousCount;
        int referenceBody = GetReferenceBodyIndex();
        bool changeFrame = referenceBody != indexOfRelativeBody ||
                           lastFrameTruePathLineMode != VizardGUISettings.TruePathLineMode ||
                           (VizardGUISettings.TruePathLineMode == 2 &&
                            indexOfRelativeSpacecraft != VizardGUISettings.ChiefSpacecraftIndex) ||
                           relativeTruePathChangeCount != VizardGUISettings.RelativeTruePathChangeCount ||
                           lastFrameSpacecraftRelMode != VizardGUISettings.SpacecraftRelativeOrbitMode;

        if (rebuild || append)
        {
            mySpacecraftPositionHistoryBSK = ReadPositions(true, SpacecraftIndex, firstMessage, count,
                mySpacecraftPositionHistoryBSK, rebuild ? 0 : previousCount);
            if (rebuild) truePathLinePlotter.BuildTrajectoryColorHistory(SpacecraftIndex);
        }

        if (rebuild || append || changeFrame)
        {
            indexOfRelativeSpacecraft = VizardGUISettings.ChiefSpacecraftIndex;
            indexOfRelativeBody = referenceBody;
            // Reuse transformed samples only while the reference frame stays the same.
            BuildRelativePositionHistory(firstMessage, rebuild || changeFrame ? 0 : previousCount);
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

    private static double[,] ResizeHistory(double[,] previous, int count, int columns, int firstRow)
    {
        var history = new double[count, columns];
        if (firstRow > 0) System.Array.Copy(previous, history, firstRow * columns);
        return history;
    }

    private static double[,] ReadPositions(bool spacecraft, int index, int firstMessage, int count,
        double[,] previous, int firstRow)
    {
        var positions = ResizeHistory(previous, count, 3, firstRow);
        if (index == -1) return positions;

        for (int i = firstRow; i < count; i++)
        {
            var message = MessageList.GetMessageAtIndex(firstMessage + i);
            var position = spacecraft ? message.Spacecraft[index].Position : message.CelestialBodies[index].Position;
            for (int j = 0; j < 3; j++) positions[i, j] = position[j];
        }
        return positions;
    }

    private void BuildRelativePositionHistory(int firstMessage, int firstRow)
    {
        int count = mySpacecraftPositionHistoryBSK.GetLength(0);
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
                        firstMessage, count);
                    BuildRotationFrameData(SpacecraftStateUtilities.ChiefPositions,
                        SpacecraftStateUtilities.ChiefDCMs, firstRow);
                }
                break;
            case 3:
                BuildRelativeBodyData(false, indexOfRelativeBody, firstMessage, firstRow);
                break;
            case 4:
                if (DataManager.IsLiveSim) CelestialBodyStateUtilities.AppendCOMData(count);
                // A replaced or shortened buffer requires a fresh two-body history.
                if (CelestialBodyStateUtilities.CenterOfMassPositions.GetLength(0) != count)
                {
                    CelestialBodyStateUtilities.CalculateRotatingFramePositionAndVelocityHistories();
                }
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
        int count = mySpacecraftPositionHistoryBSK.GetLength(0);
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
        relativeToRotatingFrameBodyPositionsBSK = ResizeHistory(relativeToRotatingFrameBodyPositionsBSK,
            mySpacecraftPositionHistoryBSK.GetLength(0), 3, firstRow);
        TransformRelativePositions(origins, rotations, relativeToRotatingFrameBodyPositionsBSK, firstRow);
    }

    private void BuildFixedFrameData(int firstMessage, int firstRow)
    {
        int count = mySpacecraftPositionHistoryBSK.GetLength(0);
        bool spacecraft = VizardGUISettings.FixedBodyIsSpacecraft;
        scRelativeToFixedBodyPositionsFixedBSK = ReadPositions(spacecraft, indexOfRelativeBody, firstMessage,
            count, scRelativeToFixedBodyPositionsFixedBSK, firstRow);
        fixedFrameDCMs = ResizeHistory(fixedFrameDCMs, count, 9, firstRow);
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
        for (int i = firstRow; i < positions.GetLength(0); i++)
        {
            // In a fixed frame the output replaces the origin, so read all three components first.
            double x = mySpacecraftPositionHistoryBSK[i, 0] - origins[i, 0];
            double y = mySpacecraftPositionHistoryBSK[i, 1] - origins[i, 1];
            double z = mySpacecraftPositionHistoryBSK[i, 2] - origins[i, 2];
            OrbitVectorMath.StoreFramePosition(rotations, i, x, y, z, positions);
        }
    }

    private void UpdatePointsToDraw()
    {
        // The reference spacecraft has no visible trajectory in its own frame.
        bool hidden = (lastFrameTruePathLineMode == 2 && indexOfRelativeSpacecraft == SpacecraftIndex) ||
                      (lastFrameTruePathLineMode == 5 && VizardGUISettings.FixedBodyIsSpacecraft &&
                       indexOfRelativeBody == SpacecraftIndex);
        if (hidden)
        {
            truePathLinePlotter.pointsToDrawOnscreen = System.Array.Empty<Vector3>();
            truePathLinePlotter.PlotPointsTruePathLineRenderers();
            return;
        }

        int count = mySpacecraftPositionHistoryBSK.GetLength(0);
        if (truePathLinePlotter.pointsToDrawOnscreen.Length != count)
        {
            truePathLinePlotter.pointsToDrawOnscreen = new Vector3[count];
        }

        switch (lastFrameTruePathLineMode)
        {
            case 1:
                CalculateInertialPoints();
                break;
            case 2 when lastFrameSpacecraftRelMode == 3:
            case 3:
                CalculateBodyRelativePoints();
                break;
            case 2:
            case 4:
                CalculateFramePoints(relativeToRotatingFrameBodyPositionsBSK, rotatingFrameDCMs, false);
                break;
            case 5:
                CalculateFramePoints(scRelativeToFixedBodyPositionsFixedBSK, fixedFrameDCMs, true);
                break;
        }
        truePathLinePlotter.PlotPointsTruePathLineRenderers();
    }

    private double3 ProjectCameraTarget(ref double unitsPerMeter, out int parentBodyIndex)
    {
        parentBodyIndex = SpacecraftObject.GetComponent<SpacecraftController>().spacecraftParentBodyIndex;
        return OrbitLineProjection.ProjectOrigin(parentBodyIndex, double3.zero, ref unitsPerMeter);
    }

    private void CalculateInertialPoints()
    {
        double scale = CelestialBodyStateUtilities.GetCurrentScale();
        if (!CelestialBodyStateUtilities.ViewIsSpacecraftLocal) scale = 1 / scale;
        var points = truePathLinePlotter.pointsToDrawOnscreen;
        var positions = mySpacecraftPositionHistoryBSK;
        if (!CelestialBodyStateUtilities.ViewIsLocal)
        {
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = new Vector3((float)(scale * positions[i, 1]), (float)(scale * positions[i, 2]),
                    (float)(-scale * positions[i, 0]));
            }
            return;
        }

        var origin = ProjectCameraTarget(ref scale, out int parentBodyIndex);
        var target = MainCameraUtilities.CameraTargetPositionBSK();
        for (int i = 0; i < points.Length; i++)
        {
            // Subtract in double precision before converting Basilisk axes to Unity (y, z, -x).
            points[i] = new Vector3(
                (float)(origin.x + scale * (positions[i, 1] - target.y)),
                (float)(origin.y + scale * (positions[i, 2] - target.z)),
                (float)(origin.z - scale * (positions[i, 0] - target.x)));
        }
        OrbitLineProjection.ProjectDistantVertices(parentBodyIndex, points);
    }

    private void CalculateFramePoints(double[,] positions, double[,] rotations, bool fixedFrame)
    {
        int row = MessageList.CurrentIndex - MessageList.FirstMessageIndexOfPlottedMessages;
        var points = truePathLinePlotter.pointsToDrawOnscreen;
        if (row < 0 || row >= points.Length) return;

        double scale = CelestialBodyStateUtilities.GetCurrentScale();
        if (!CelestialBodyStateUtilities.ViewIsSpacecraftLocal) scale = 1 / scale;

        // Fixed frames use the live reference body. Rotating frames use the plotted origin history.
        var frameOrigin = fixedFrame
            ? MainCameraUtilities.ObjectPositionBSK(indexOfRelativeBody, VizardGUISettings.FixedBodyIsSpacecraft)
            : new double3(rotatingFramePositions[row, 0], rotatingFramePositions[row, 1], rotatingFramePositions[row, 2]);
        var target = fixedFrame || CelestialBodyStateUtilities.ViewIsLocal
            ? MainCameraUtilities.CameraTargetPositionBSK()
            : double3.zero;
        var offset = frameOrigin - target;
        var origin = ProjectCameraTarget(ref scale, out int parentBodyIndex);
        var toInertial = OrbitVectorMath.FrameToInertial(rotations, row);
        for (int i = 0; i < points.Length; i++)
        {
            var inertial = OrbitVectorMath.InertialPosition(in toInertial, positions, i);
            points[i] = new Vector3(
                (float)(origin.x + (inertial.y + offset.y) * scale),
                (float)(origin.y + (inertial.z + offset.z) * scale),
                (float)(origin.z - (inertial.x + offset.x) * scale));
        }
        OrbitLineProjection.ProjectDistantVertices(parentBodyIndex, points);
    }

    private void CalculateBodyRelativePoints()
    {
        int row = MessageList.CurrentIndex - MessageList.FirstMessageIndexOfPlottedMessages;
        var points = truePathLinePlotter.pointsToDrawOnscreen;
        if (row < 0 || row >= points.Length) return;

        bool spacecraft = lastFrameTruePathLineMode == 2;
        int index = spacecraft ? indexOfRelativeSpacecraft : indexOfRelativeBody;
        var offsets = relativeToBodyPositionsUnity;
        double scale = CelestialBodyStateUtilities.GetCurrentScale();
        if (CelestialBodyStateUtilities.ViewIsLocal && !CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
        {
            WriteRelativePoints(MainCameraUtilities.ScaledObjectOffset(index, spacecraft), 1 / scale);
            return;
        }

        if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
        {
            int parentIndex = SpacecraftObject.GetComponent<SpacecraftController>().spacecraftParentBodyIndex;
            var parent = CelestialBodyStateUtilities.GetCelestialBodyObject(parentIndex);
            if (OrbitLineProjection.ParentProjectionRatio(parentIndex, parent) > 1)
            {
                // A nearby chief and a distant arc can lie on opposite sides of the wall.
                // Reconstruct the line from the physical reference before projecting it once.
                var origin = MainCameraUtilities.ScaledObjectOffset(index, spacecraft);
                origin = OrbitLineProjection.ProjectOrigin(parentIndex, origin, ref scale);
                WriteRelativePoints(origin, scale);
                OrbitLineProjection.ProjectDistantVertices(parentIndex, points);
                points[row] = SpacecraftObject.transform.position;
                return;
            }
        }

        var body = spacecraft
            ? SpacecraftStateUtilities.GetSpacecraftObject(index)
            : CelestialBodyStateUtilities.GetCelestialBodyObject(index);
        Vector3 center = body.transform.position;
        if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
        {
            double ratio = spacecraft
                ? body.GetComponent<SpacecraftController>().GetRatioProjectionToTrueDistanceFromCam()
                : OrbitLineProjection.ParentProjectionRatio(index, body);
            float factor = (float)ratio * (float)scale;
            for (int i = 0; i < points.Length; i++)
            {
                var offset = new Vector3((float)offsets[i, 0], (float)offsets[i, 1], (float)offsets[i, 2]);
                points[i] = center + offset * factor;
            }
            points[row] = SpacecraftObject.transform.position;
        }
        else
        {
            double unitsPerMeter = 1 / scale;
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = center + new Vector3((float)(offsets[i, 0] * unitsPerMeter),
                    (float)(offsets[i, 1] * unitsPerMeter), (float)(offsets[i, 2] * unitsPerMeter));
            }
        }
    }

    private void WriteRelativePoints(double3 origin, double unitsPerMeter)
    {
        // Keep the origin and offset in double precision until the large terms cancel.
        var points = truePathLinePlotter.pointsToDrawOnscreen;
        var offsets = relativeToBodyPositionsUnity;
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = new Vector3((float)(origin.x + offsets[i, 0] * unitsPerMeter),
                (float)(origin.y + offsets[i, 1] * unitsPerMeter),
                (float)(origin.z + offsets[i, 2] * unitsPerMeter));
        }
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
        return truePathLinePlotter.pointsToDrawOnscreen.Length;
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
