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
using System.Linq;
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
            if ((rebuild || changeFrame) && VizardGUISettings.TruePathLineMode == 2 &&
                VizardGUISettings.SpacecraftRelativeOrbitMode != 3)
            {
                SpacecraftStateUtilities.UpdateChiefSpacecraft(indexOfRelativeSpacecraft,
                    referenceBody != indexOfRelativeBody || count < previousCount);
            }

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
                    if (DataManager.IsLiveSim) SpacecraftStateUtilities.AppendChiefSpacecraftData(count);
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
        for (int i = firstRow; i < count; i++)
        {
            var rotation = MessageList.GetRotationDCM_BSK(spacecraft, indexOfRelativeBody, firstMessage + i);
            for (int j = 0; j < 9; j++) fixedFrameDCMs[i, j] = rotation[j];
        }

        TransformRelativePositions(scRelativeToFixedBodyPositionsFixedBSK, fixedFrameDCMs,
            scRelativeToFixedBodyPositionsFixedBSK, firstRow);
    }

    private void TransformRelativePositions(double[,] origins, double[,] rotations, double[,] positions, int firstRow)
    {
        var offset = new double[3];
        var rotation = new double[9];
        for (int i = firstRow; i < positions.GetLength(0); i++)
        {
            for (int j = 0; j < 3; j++) offset[j] = mySpacecraftPositionHistoryBSK[i, j] - origins[i, j];
            for (int j = 0; j < 9; j++) rotation[j] = rotations[i, j];
            var transformed = OrbitVectorMath.ApplyTransformationMatrixToVector(rotation, offset);
            for (int j = 0; j < 3; j++) positions[i, j] = transformed[j];
        }
    }

    private void UpdatePointsToDraw()
    {
        if (truePathLinePlotter.pointsToDrawOnscreen.Length != mySpacecraftPositionHistoryBSK.GetLength(0))
        {
            truePathLinePlotter.pointsToDrawOnscreen = new Vector3[mySpacecraftPositionHistoryBSK.GetLength(0)];
        }
        switch (lastFrameTruePathLineMode)
        {
            case 1:
                CalculatePointsToPlot_CameraTargetCorrectionOnly();
                break;
            case 2:
                if (lastFrameSpacecraftRelMode == 3) //Spacecraft relative inertial
                {
                    CalculatePointsToPlot_BodyRelative();
                }else{ //Hill Frame or Velocity Frame, Spacecraft Relative
                    CalculatePointsToPlot_BodyFrame();
                }
                break;
            case 3: //Celestial body relative
                CalculatePointsToPlot_BodyRelative();
                break;
            case 4: //Rotating frame
                CalculatePointsToPlot_BodyFrame();
                break;
            case 5: //Fixed Frame
                CalculatePointsToPlot_FixedFrame();
                break;
        }
        truePathLinePlotter.PlotPointsTruePathLineRenderers();
    }

    // Inertial, rotating and fixed paths are expressed relative to the camera target.
    // Body-relative paths already use their reference object's projected transform.
    private double[] ProjectCameraTarget(ref double unitsPerMeter, out int parentBodyIndex)
    {
        parentBodyIndex = SpacecraftObject.GetComponent<SpacecraftController>().spacecraftParentBodyIndex;
        double[] origin = { 0, 0, 0 };
        OrbitLineProjection.ProjectOrigin(parentBodyIndex, origin, ref unitsPerMeter);
        return origin;
    }

    private void CalculatePointsToPlot_CameraTargetCorrectionOnly()
    {
        double currentScale = CelestialBodyStateUtilities.GetCurrentScale();
        if (!CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
        {
            currentScale = 1 / currentScale;
        }

        if (CelestialBodyStateUtilities.ViewIsLocal)
        {
            double[] origin = ProjectCameraTarget(ref currentScale, out int parentBodyIndex);
            double[] currentCameraTargetPositionUnityMeters = MainCameraUtilities.GetCameraTargetAbsolutePositionUnityCS();

            double[] scaledRelPosition = {0, 0, 0};
            for (int i = 0; i < mySpacecraftPositionHistoryBSK.GetLength(0); i++)
            {
                // Convert to Unity axes and subtract the camera target before scaling.
                scaledRelPosition[0] = origin[0] + currentScale * (mySpacecraftPositionHistoryBSK[i, 1] - currentCameraTargetPositionUnityMeters[0]);
                scaledRelPosition[1] = origin[1] + currentScale * (mySpacecraftPositionHistoryBSK[i, 2] - currentCameraTargetPositionUnityMeters[1]);
                scaledRelPosition[2] = origin[2] + currentScale * (-mySpacecraftPositionHistoryBSK[i, 0] - currentCameraTargetPositionUnityMeters[2]);
                truePathLinePlotter.pointsToDrawOnscreen[i]=OrbitVectorMath.ReturnVector3(scaledRelPosition);
            }
            OrbitLineProjection.ProjectDistantVertices(parentBodyIndex, truePathLinePlotter.pointsToDrawOnscreen);
        }
        else
        {
            double[] scaledRelPosition = {0, 0, 0};
            for (int i = 0; i < mySpacecraftPositionHistoryBSK.GetLength(0); i++)
            {
                // Scale by current scale and transform to Unity CS from BSK
                scaledRelPosition[0] = currentScale * (mySpacecraftPositionHistoryBSK[i, 1]);
                scaledRelPosition[1] = currentScale * (mySpacecraftPositionHistoryBSK[i, 2]);
                scaledRelPosition[2] = currentScale * (-mySpacecraftPositionHistoryBSK[i, 0]);
                truePathLinePlotter.pointsToDrawOnscreen[i] = OrbitVectorMath.ReturnVector3(scaledRelPosition); 
            }
        }
    }
    
       private void CalculatePointsToPlot_BodyFrame()
    {
        if ((lastFrameTruePathLineMode == 2)&&(indexOfRelativeSpacecraft==SpacecraftIndex))
        {
            truePathLinePlotter.pointsToDrawOnscreen = new Vector3[]{};
        }
        else
        {
            int currentIndex = MessageList.CurrentIndex - MessageList.FirstMessageIndexOfPlottedMessages;
            if ((currentIndex >= 0) && (currentIndex < mySpacecraftPositionHistoryBSK.GetLength(0)))
            {
                double currentScale = CelestialBodyStateUtilities.GetCurrentScale();
                if (!CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
                {
                    currentScale = 1f / currentScale;
                }
                double[] currentCamTargetPosition = {0, 0, 0};
                if (CelestialBodyStateUtilities.ViewIsLocal)
                {
                    currentCamTargetPosition = MainCameraUtilities.GetCameraTargetAbsolutePositionBSK();
                }
                double[] body0pos = new double[3];
                double[] DCM_T0 = {1,0,0,0,1,0,0,0,1};
                try
                {
                    for (int i = 0; i < 3; i++)
                    {
                        body0pos[i] = rotatingFramePositions[currentIndex,i];
                    }

                    for (int i = 0; i < 9; i++)
                    {
                        DCM_T0[i] = rotatingFrameDCMs[currentIndex,i];
                    }
                }
                catch
                {
                    Debug.Log(
                        $"Broken for current Index of {currentIndex} given MessageList.CurrentIndex: {MessageList.CurrentIndex} and FirstIndex of Plotted messages ({MessageList.FirstMessageIndexOfPlottedMessages}");
                }
                double[] DCMTranspose_T0 = OrbitVectorMath.TransposeMatrix(DCM_T0);
                
                double[] origin = ProjectCameraTarget(ref currentScale, out int parentBodyIndex);
                double[] relativeBodyPosToCamTgt = OrbitVectorMath.Subtract(body0pos, currentCamTargetPosition);

                double[] posRelativeToCamTgt = {0, 0, 0};
                for (int i = 0; i < relativeToRotatingFrameBodyPositionsBSK.GetLength(0); i++)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        posRelativeToCamTgt[j] = relativeToRotatingFrameBodyPositionsBSK[i, j];
                    }

                    //Calculate relative position of the deputy to the chief
                    posRelativeToCamTgt =
                        OrbitVectorMath.ApplyTransformationMatrixToVector(DCMTranspose_T0, posRelativeToCamTgt);

                    //add the offset from the camera target to chief and scale it by current scale
                    for (int j = 0; j < 3; j++)
                    {
                        posRelativeToCamTgt[j] += relativeBodyPosToCamTgt[j];
                        posRelativeToCamTgt[j] *= currentScale;
                    }

                    //rotate into Unity frame, and convert to Vector3
                    truePathLinePlotter.pointsToDrawOnscreen[i] = new Vector3(
                        (float)(origin[0] + posRelativeToCamTgt[1]),
                        (float)(origin[1] + posRelativeToCamTgt[2]),
                        (float)(origin[2] - posRelativeToCamTgt[0])
                    );
                }

                OrbitLineProjection.ProjectDistantVertices(parentBodyIndex, truePathLinePlotter.pointsToDrawOnscreen);
            }
        }
    }

    private void CalculatePointsToPlot_BodyRelative()
    {
        bool relativeBodyIsSpacecraft = VizardGUISettings.TruePathLineMode == 2;
        
        if (relativeBodyIsSpacecraft && (indexOfRelativeSpacecraft == SpacecraftIndex))
        {
            truePathLinePlotter.pointsToDrawOnscreen = new Vector3[] {};
        }
        else
        {
            int currentIndex = MessageList.CurrentIndex - MessageList.FirstMessageIndexOfPlottedMessages;
            if ((currentIndex >= 0) && (currentIndex < mySpacecraftPositionHistoryBSK.GetLength(0)))
            {
                if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
                {
                    GameObject bodyObject = relativeBodyIsSpacecraft
                        ? SpacecraftStateUtilities.GetSpacecraftObject(indexOfRelativeSpacecraft)
                        : CelestialBodyStateUtilities.GetCelestialBodyObject(indexOfRelativeBody);

                    float ratioWallDistToTrueDist = 1000f;
                    if (relativeBodyIsSpacecraft)
                    {
                        ratioWallDistToTrueDist = (float)bodyObject.GetComponent<SpacecraftController>()
                            .GetRatioProjectionToTrueDistanceFromCam();
                    }
                    else
                    {
                        if (indexOfRelativeBody != CelestialBodyStateUtilities.SunIndex)
                        {
                            ratioWallDistToTrueDist =
                                (float) bodyObject.GetComponent<PlanetController>()
                                    .GetRatioProjectionToTrueDistanceFromCam();
                        }
                        else
                        {
                            ratioWallDistToTrueDist =
                                (float) bodyObject.GetComponent<SunBuilder>().GetRatioProjectionToTrueDistanceFromCam();
                        }
                        
                    }
                    ratioWallDistToTrueDist*=(float)CelestialBodyStateUtilities.GetCurrentScale();
                    Vector3 asDrawnBodyCenterUnityUnits = bodyObject.transform.position;
                    for (int i = 0; i < (relativeToBodyPositionsUnity.GetLength(0)); i++)
                    {
                        Vector3 relativeToBodyPositionUnity = new Vector3(
                            (float) relativeToBodyPositionsUnity[i, 0],
                            (float) relativeToBodyPositionsUnity[i, 1],
                            (float) relativeToBodyPositionsUnity[i, 2]
                        );
                        truePathLinePlotter.pointsToDrawOnscreen[i]=asDrawnBodyCenterUnityUnits +
                                                                 relativeToBodyPositionUnity * ratioWallDistToTrueDist; 
                    }
                    truePathLinePlotter.pointsToDrawOnscreen[currentIndex] = SpacecraftObject.transform.position;
                }
                else
                {
                    double currentScale = 1/CelestialBodyStateUtilities.GetCurrentScale();
                    if (CelestialBodyStateUtilities.ViewIsLocal)
                    {
                        // Keep the origin and offset in double precision until the large terms cancel.
                        var origin = MainCameraUtilities.GetScaledObjectPositionRelToCamTgt(
                            relativeBodyIsSpacecraft ? indexOfRelativeSpacecraft : indexOfRelativeBody, relativeBodyIsSpacecraft);
                        for (int i = 0; i < relativeToBodyPositionsUnity.GetLength(0); i++)
                        {
                            truePathLinePlotter.pointsToDrawOnscreen[i] = new Vector3(
                                (float)(origin[0] + relativeToBodyPositionsUnity[i, 0] * currentScale),
                                (float)(origin[1] + relativeToBodyPositionsUnity[i, 1] * currentScale),
                                (float)(origin[2] + relativeToBodyPositionsUnity[i, 2] * currentScale));
                        }
                    }
                    else
                    {
                        GameObject bodyObject = relativeBodyIsSpacecraft
                            ? SpacecraftStateUtilities.GetSpacecraftObject(indexOfRelativeSpacecraft)
                            : CelestialBodyStateUtilities.GetCelestialBodyObject(indexOfRelativeBody);
   
                            Vector3 bodyPosition = bodyObject.transform.position;
                            for (int i = 0; i < relativeToBodyPositionsUnity.GetLength(0); i++)
                            {
                                Vector3 relativeToBodyPositionUnity = new Vector3(
                                    (float) (relativeToBodyPositionsUnity[i, 0]*currentScale),
                                    (float) (relativeToBodyPositionsUnity[i, 1]*currentScale),
                                    (float) (relativeToBodyPositionsUnity[i, 2]*currentScale)
                                );
                                truePathLinePlotter.pointsToDrawOnscreen[i]=relativeToBodyPositionUnity+bodyPosition;
                            }
                    }
                }
            }
        }
    }

    private void CalculatePointsToPlot_FixedFrame()
    {
         if ((VizardGUISettings.FixedBodyIsSpacecraft)&&(indexOfRelativeBody==SpacecraftIndex))
         {
             truePathLinePlotter.pointsToDrawOnscreen = new Vector3[] {};
         }
         else
         {
             int currentIndex = MessageList.CurrentIndex - MessageList.FirstMessageIndexOfPlottedMessages;
             if ((currentIndex >= 0) && (currentIndex < mySpacecraftPositionHistoryBSK.GetLength(0)))
             {
                 double currentScale = CelestialBodyStateUtilities.GetCurrentScale();
                 if (!CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
                 {
                     currentScale = 1f / currentScale;
                 }

                 double[] currentCamTargetPositionInertialBSK =
                     MainCameraUtilities.GetCameraTargetAbsolutePositionBSK();

                 double[] fixedBodyCurrentPositionInertialBSK = new double[3];
                 if (VizardGUISettings.FixedBodyIsSpacecraft)
                 {
                     fixedBodyCurrentPositionInertialBSK = MessageList.CurrentMessage.Spacecraft[indexOfRelativeBody].Position.ToArray();
                 }
                 else
                 {
                     fixedBodyCurrentPositionInertialBSK = MessageList.CurrentMessage.CelestialBodies[indexOfRelativeBody].Position.ToArray();
                 }
                
                 double[] DCM_T_CurrentIndex = {1,0,0,0,1,0,0,0,1};
                 try
                 {
                     for (int i = 0; i < 9; i++)
                     {
                         DCM_T_CurrentIndex[i] = fixedFrameDCMs[currentIndex,i];
                     }

                     DCM_T_CurrentIndex = OrbitVectorMath.TransposeMatrix(DCM_T_CurrentIndex);
                 }
                 catch
                 {
                     Debug.Log(
                         $"Broken for current Index of {currentIndex} given MessageList.CurrentIndex: {MessageList.CurrentIndex} and FirstIndex of Plotted messages ({MessageList.FirstMessageIndexOfPlottedMessages}");
                 }
               
                 double[] origin = ProjectCameraTarget(ref currentScale, out int parentBodyIndex);
                 double[] relativeBodyPosToCamTgt = OrbitVectorMath.Subtract(fixedBodyCurrentPositionInertialBSK, currentCamTargetPositionInertialBSK);

                 double[] positionRelativeToCamTgt = {0, 0, 0};
                 for (int i = 0; i < Mathf.Min(scRelativeToFixedBodyPositionsFixedBSK.GetLength(0), mySpacecraftPositionHistoryBSK.GetLength(0)); i++)
                 {
                     //Calculate relative position in the fixed frame at current index
                     for (int j = 0; j < 3; j++)
                     {
                         positionRelativeToCamTgt[j] = scRelativeToFixedBodyPositionsFixedBSK[i, j];
                     }
                     positionRelativeToCamTgt = 
                         OrbitVectorMath.ApplyTransformationMatrixToVector(DCM_T_CurrentIndex, positionRelativeToCamTgt);
                     //add the offset from the camera target to fixed frame body
                     //Scale it by the current world scale,
                     for (int j = 0; j < 3; j++)
                     {
                         positionRelativeToCamTgt[j] += relativeBodyPosToCamTgt[j];
                         positionRelativeToCamTgt[j] *= currentScale;
                     }

                     //rotate into Unity frame, convert to Vector3, and add to list of points to plot
                     Vector3 position = new Vector3(
                         (float)(origin[0] + positionRelativeToCamTgt[1]),
                         (float)(origin[1] + positionRelativeToCamTgt[2]),
                         (float)(origin[2] - positionRelativeToCamTgt[0])
                     );
                     truePathLinePlotter.pointsToDrawOnscreen[i] = position;
                 }

                 OrbitLineProjection.ProjectDistantVertices(parentBodyIndex, truePathLinePlotter.pointsToDrawOnscreen);
             }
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
