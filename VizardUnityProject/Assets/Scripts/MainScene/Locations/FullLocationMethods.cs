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
/// Adds Full Location features to a Location (including
/// line of sight lines and adding antenna collider cone for fov/range
/// and station collider).
/// </summary>
[DefaultExecutionOrder(60)]
public class FullLocationMethods : MonoBehaviour
{
    private DrawLocationMarker parentLocation;
    public GameObject visibleGroup;
    public GameObject visibleCone;
    public GameObject visibleScoop;
    public GameObject invisibleCone;
    

    private float FOV = (float)MessageList.DefaultStationFieldOfView; // [deg]
    private float stationRange = -1f;

    public List<GameObject> antennaInView = new List<GameObject>();
    public List<Vector3> antennasInRangeCoords = new List<Vector3>();
    private Vector3 scaleToGetCorrectFOV;
    private bool userProvidedRange;
    private Mesh scoopMesh;
    private Material scoopMaterial;
    private float scoopRadius;
    private float scoopAngle;

    private void OnDestroy()
    {
        if (scoopMesh) Destroy(scoopMesh);
        if (scoopMaterial) Destroy(scoopMaterial);
        if (stationLineMaterial) Destroy(stationLineMaterial);
        pulses.Dispose();
    }

    public bool entireSpacecraftIsTarget = true;
    
    private readonly int layerMask = ((1 << 7) | (1 << 9) | (1 << 11) | (1 << 14)); //7=UnlitSC, 9=TrueBodySizeColliders, 11 = Spacecraft, 14 = Antenna (using this instead of LabelMarkers to get double work out of collider)

    static Material lineMaterial;

    [HideInInspector] public bool useLineRenderers = true;
    [HideInInspector] public float currentWidth = 0.0625f;
    private readonly List<LineRenderer> lineRenderers = new List<LineRenderer>();
    private int activeLineCount;
    private Material stationLineMaterial;
    private Color lineColor;
    private string stationName;
    private readonly List<Color?> linkColors = new();
    private readonly LinkPulses pulses = new();
    private readonly List<Color?> appliedColors = new();
    private MaterialPropertyBlock linkProperties;
    private static readonly int ColorId = Shader.PropertyToID("_Color");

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

    void FixedUpdate()
    {
        RefreshTriggerScale();

        if (VizardGUISettings.ShowStationCommunicationLines)
        {
            DrawLinesToAntennaInRange();
        }
        else if (antennasInRangeCoords.Count > 0)
        {
            ClearLinks();
        }
        
        if (parentLocation.ParentBodyIsSpacecraft)
        {
            UpdateVisibleConeAppearance();
        }
    }

    private void OnDisable() => ClearLinks();

    private void ClearLinks()
    {
        antennasInRangeCoords.Clear();
        linkColors.Clear();
        pulses.Clear();
        SetActiveLineCount(0);
    }

    // Only the first activeLineCount pooled renderers are in use.
    private void SetActiveLineCount(int count)
    {
        for (int i = count; i < activeLineCount; i++)
            lineRenderers[i].enabled = false;
        for (int i = activeLineCount; i < count; i++)
            lineRenderers[i].enabled = true;
        activeLineCount = count;
    }

    public void UpdateFullLocationFromMessages(VizMessage.Types.Location myMsg, float parentBodyRadius)
    {
        if (!parentLocation.ParentBodyIsSpacecraft) visibleGroup.transform.localScale = Vector3.one;
        if (myMsg.Color.Count >= 3)
        {
            Color newColor = new Color(myMsg.Color[0] / 255f, myMsg.Color[1] / 255f,
                myMsg.Color[2] / 255f, 1f);
            if (myMsg.Color.Count >= 4)
            {
                newColor.a = myMsg.Color[3] / 255f;
            }
        
            SetColor(newColor);
        }
        
        
        float fov = (float)MessageList.StationFieldOfView(myMsg.FieldOfView, FOV);
        SetFieldOfViewAndVisibleConeSize(fov, (float)myMsg.Range, parentBodyRadius);

        ToggleVisibleConeElements(VizardGUISettings.ShowStationCone);
    }

    public void InitializeFullLocation(VizMessage.Types.Location myMsg, float parentBodyRadius, Color stationColor, bool targetAntennasOnly = false)
    {
        stationName = myMsg.StationName;
        entireSpacecraftIsTarget = !targetAntennasOnly;
        parentLocation = transform.parent.GetComponent<DrawLocationMarker>();
        SetColor(stationColor);
        float fov = (float)MessageList.StationFieldOfView(myMsg.FieldOfView);
        SetFieldOfViewAndVisibleConeSize(fov, (float)myMsg.Range, parentBodyRadius);
        

        ToggleVisibleConeElements(VizardGUISettings.ShowStationCone);

        if (!VizardGUISettings.UseShellLighting)
        {
            VizardGUISettings.SetShellLighting(true);
        }
        UpdateLineRendererSettings(PersistentUserSettings.persistentSettingsFromLastSave.UseLineRenderersForTargetLinesAndFrames==1);
    }

    public void SetColor(Color newColor)
    {
        visibleCone.GetComponent<MeshRenderer>().material.color = new Color(newColor.r, newColor.g, newColor.b, 0.2f);
        if (scoopMaterial) scoopMaterial.color = new Color(newColor.r, newColor.g, newColor.b, 0.2f);

        // Links stay opaque even when the marker and cone are translucent.
        newColor.a = 1f;
        if (lineColor.Equals(newColor)) return;
        lineColor = newColor;
        if (stationLineMaterial) stationLineMaterial.color = lineColor;
        for (int i = 0; i < lineRenderers.Count; i++)
            if (!appliedColors[i].HasValue) lineRenderers[i].startColor = lineRenderers[i].endColor = lineColor;
    }

    private void SetFieldOfViewAndVisibleConeSize(float fieldOfView, float range, float parentBodyRadius)
    {
        FOV = fieldOfView;
        stationRange = range>0?range:-1f;
        //stationRange = -1f; //TEST
        float visibleRadius = 0.4f;
        if (parentLocation.ParentBodyIsSpacecraft)
        {
            visibleRadius = 10.0f;
            if (range > 0)
            {
                visibleRadius = range;
            }
        }

        float visibleConeHeight = visibleRadius;
        if (stationRange > 0)
        {
            visibleRadius = stationRange / parentBodyRadius;
            visibleConeHeight = visibleRadius * Mathf.Cos(FOV / 2 * Mathf.PI / 180);
            // Label, position and color updates do not change the cap geometry.
            // Keep one mesh and one private material throughout the station's life.
            if (!scoopMesh || FOV != scoopAngle || visibleRadius != scoopRadius)
            {
                int rings = Mathf.Max(1, (int)FOV / 5);
                CSSUtilities.BuildHemisphereMesh(visibleScoop, rings, 36, FOV, true, true, visibleRadius, scoopMesh);
                if (!scoopMesh)
                {
                    scoopMesh = visibleScoop.GetComponent<MeshFilter>().sharedMesh;
                    scoopMaterial = visibleScoop.GetComponent<MeshRenderer>().material;
                    scoopMaterial.color = visibleCone.GetComponent<MeshRenderer>().material.color;
                }
                scoopAngle = FOV;
                scoopRadius = visibleRadius;
            }
            visibleScoop.SetActive(true);
            userProvidedRange = true;
        }
        else
        {
            userProvidedRange = false;
            visibleScoop.SetActive(false);
        }

        scaleToGetCorrectFOV = new Vector3(Mathf.Tan(FOV / 2 * Mathf.PI / 180), Mathf.Tan(FOV / 2 * Mathf.PI / 180), 1);
        visibleCone.transform.localScale = scaleToGetCorrectFOV * visibleConeHeight;
    }

    private void UpdateVisibleConeAppearance()
    {
        if (userProvidedRange)
        {
            if (CelestialBodyStateUtilities.ViewIsLocal)
            {
                if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
                {
                    visibleGroup.transform.localScale = Vector3.one;
                }
                else
                {
                    visibleGroup.transform.localScale =
                        Vector3.one * (1f / (float) CelestialBodyStateUtilities.LocalPlanetViewScale);
                }
            }
            else
            {
                visibleGroup.transform.localScale =
                    Vector3.one * (1f / (float) CelestialBodyStateUtilities.HelioCenteredViewScale);
            }
        }
        else
        {
            visibleGroup.transform.localScale = Vector3.one;
        }
    }

    // A station's receivers can be other stations or spacecraft antennas.
    // Measure their displayed positions once per physics step, after pose and
    // location updates. A single bounding-box diagonal covers every pair.
    private static readonly Unity.Profiling.ProfilerMarker ReceiverBoundsMarker =
        new Unity.Profiling.ProfilerMarker("Vizard.StationReceiverBounds");
    private static double boundsTime = double.NaN;
    private static int boundsIndex;
    private static float receiverReach;

    private void OnEnable()
    {
        boundsTime = double.NaN;
        if (parentLocation) ToggleVisibleConeElements(VizardGUISettings.ShowStationCone);
    }

    private float DisplayedReceiverReach()
    {
        double now = Time.fixedTimeAsDouble;
        int index = MessageList.CurrentIndex;
        if (boundsTime == now && boundsIndex == index) return receiverReach;

        using var sample = ReceiverBoundsMarker.Auto();
        var bounds = new Bounds(transform.position, Vector3.zero);
        foreach (var spacecraft in SpacecraftStateUtilities.SpacecraftList)
        {
            if (!spacecraft) continue;
            var craft = spacecraft.GetComponent<SpacecraftController>();
            bounds.Encapsulate(craft && craft.antennaCollider
                ? craft.antennaCollider.transform.position : spacecraft.transform.position);
        }
        foreach (var location in CelestialBodyStateUtilities.LocationsDictionary.Values)
            if (location) bounds.Encapsulate(location.transform.position);

        // Leave headroom so small changes in separation do not resize all
        // convex colliders on every step. Shrink after large view changes.
        float diameter = Mathf.Max(1f, bounds.size.magnitude); // [Unity units]
        if (diameter > receiverReach || diameter < receiverReach * 0.5f)
            receiverReach = diameter * 1.25f;
        boundsIndex = index;
        boundsTime = now;
        return receiverReach;
    }

    private void RefreshTriggerScale()
    {
        float parentScale = transform.lossyScale.z;
        if (parentScale <= 0) return;
        bool local = CelestialBodyStateUtilities.ViewIsLocal && CelestialBodyStateUtilities.ViewIsSpacecraftLocal;
        double unitsPerMeter = local ? CelestialBodyStateUtilities.SpacecraftLocalViewScale :
            1 / CelestialBodyStateUtilities.GetCurrentScale();
        double reach = stationRange * unitsPerMeter;
        // A finite range is linear until it crosses the camera projection
        // wall. Beyond it, use the displayed bound for candidate selection.
        // DrawLinesToAntennaInRange still enforces the physical range in meters.
        if (stationRange <= 0 || (local && MainCameraUtilities.MainCamera &&
            Vector3.Distance(transform.position, MainCameraUtilities.MainCamera.transform.position) + reach >=
            MainCameraUtilities.DistanceToProjectionWallUnityUnits))
            reach = DisplayedReceiverReach();

        Vector3 size = scaleToGetCorrectFOV * (float)(reach / parentScale);
        if (!invisibleCone.transform.localScale.Equals(size)) invisibleCone.transform.localScale = size;
    }

    public void AntennaEnteredStationRange(GameObject sc)
    {
        if (sc != parentLocation.gameObject)
        {
            if (!antennaInView.Contains(sc))
            {
                //Debug.Log($"I am {transform.parent.name} and I Added {sc.name}");
                antennaInView.Add(sc);
            }
        }
    }

    public void AntennaExitedStationRange(GameObject sc)
    {
        if (antennaInView.Contains(sc))
        {
            antennaInView.Remove(sc);
            //Debug.Log($"$I am {transform.parent.name} and I Removed {sc.name}");
        }
    }

    // A null color preserves the legacy station material. Activity is scoped to
    // this frame and this exact station, even when multiple cones overlap.
    internal bool TryLinkStyle(SpacecraftController craft, out Color? color, out int pulseState)
    {
        color = null;
        pulseState = 0;
        bool inherit = parentLocation.LinkGeometry?.ShowInherited ?? true;
        if (!craft) return inherit;
        var spacecraft = MessageList.CurrentMessage.Spacecraft;
        if ((uint)craft.spacecraftIndex >= (uint)spacecraft.Count) return false;
        var vehicle = spacecraft[craft.spacecraftIndex];
        int mode = vehicle.ShowLocationCommLines;
        if (mode < 0 || mode > 2 || (mode == 0 && !inherit)) return false;

        for (int i = 0; i < vehicle.LocationLinks.Count; i++)
        {
            var link = vehicle.LocationLinks[i];
            if (link.StationName != stationName || link.State < 1 || link.State > 3) continue;
            var rgba = link.Color;
            if (link.ShowPulses) pulseState = link.State;
            // Like the existing station lines, keep the line opaque.
            color = rgba.Length == 4 ? (Color)new Color32(rgba[0], rgba[1], rgba[2], 255)
                : link.State == 1 ? Color.green : link.State == 2 ? Color.cyan : Color.yellow;
            return true;
        }
        if (mode == 2) return false;
        if (mode == 1) color = new Color(lineColor.r * .45f, lineColor.g * .45f, lineColor.b * .45f);
        return true;
    }

    internal void AddLink(Vector3 position, Color? color, int pulseState)
    {
        antennasInRangeCoords.Add(position);
        linkColors.Add(color);
        if ((pulseState & 1) != 0) pulses.Add(position, transform.position, color ?? lineColor);
        if ((pulseState & 2) != 0) pulses.Add(transform.position, position, color ?? lineColor);
    }

    private void DrawLinesToAntennaInRange()
    {
        antennasInRangeCoords.Clear();
        linkColors.Clear();
        pulses.Clear();
        // Different display scales can change the order of the vehicles or
        // remove a sprite's hull collider. Test those links in physical space.
        var geometry = parentLocation.LinkGeometry;
        if (geometry != null && geometry.AppendLinks(parentLocation, FOV, stationRange, this))
        {
            UpdateLineRenderers();
            return;
        }

        double[] stationPositionInertial = GetRawAntennaPosition();
        foreach (GameObject antBody in antennaInView)
        {
            if (antBody != null)
            {
                if (geometry != null && geometry.IsProjectedReceiver(antBody)) continue;
                antBody.TryGetComponent<SpacecraftController>(out var craft);
                if (!TryLinkStyle(craft, out var color, out int pulseState)) continue;
                var endpoint = craft ? craft.antennaCollider.transform : antBody.transform;
                if (stationRange >= 0)
                {
                    double[] receiver;
                    if (craft)
                    {
                        // Physics uses the displayed endpoint, but range uses telemetry
                        // and the unscaled antenna offset in the same inertial frame.
                        int index = craft.spacecraftIndex;
                        receiver = SpacecraftStateUtilities.GetAbsSpacecraftPositionUnityCS(index);
                        var offset = SpacecraftStateUtilities.GetSpacecraftOrientationUnityCS(index) *
                                     endpoint.localPosition;
                        receiver[0] += offset.x;
                        receiver[1] += offset.y;
                        receiver[2] += offset.z;
                    }
                    else
                    {
                        receiver = antBody.GetComponent<DrawLocationMarker>().GetRawAntennaPosition();
                    }

                    var separation = OrbitVectorMath.Subtract(receiver, stationPositionInertial);
                    if (OrbitVectorMath.Magnitude(separation) > stationRange) continue;
                }
                if (CheckAntennaLineOfSight(antBody, endpoint.position))
                    AddLink(endpoint.position, color, pulseState);
            }
            else
            {
                CleanAntennaInViewList();
            }
        }
      
        UpdateLineRenderers();
        
    }

    private void UpdateLineRenderers()
    {
        if (useLineRenderers)
        {
            while (lineRenderers.Count < antennasInRangeCoords.Count)
            {
                GameObject newLine = Instantiate(Resources.Load("Prefabs/SpacecraftHUD/LineObject") as GameObject, transform);
                LineRenderer newLineRenderer = newLine.GetComponent<LineRenderer>();
                newLineRenderer.startWidth = currentWidth;
                newLineRenderer.endWidth = currentWidth;
                newLineRenderer.startColor = newLineRenderer.endColor = lineColor;
                if (!stationLineMaterial)
                    stationLineMaterial = new Material(newLineRenderer.sharedMaterial) { color = lineColor };
                newLineRenderer.sharedMaterial = stationLineMaterial;
                lineRenderers.Add(newLineRenderer);
                appliedColors.Add(null);
            }

            SetActiveLineCount(antennasInRangeCoords.Count);
            Vector3 myPosition = transform.position;
            for (int i = 0; i < activeLineCount; i++)
            {
                ApplyLinkColor(i, i < linkColors.Count ? linkColors[i] : null);
                lineRenderers[i].SetPosition(0, myPosition);
                lineRenderers[i].SetPosition(1, antennasInRangeCoords[i]);
            }
        }
    }

    private void ApplyLinkColor(int index, Color? color)
    {
        if (appliedColors[index] == color) return;
        appliedColors[index] = color;
        var line = lineRenderers[index];
        line.startColor = line.endColor = color ?? lineColor;
        if (color.HasValue)
        {
            linkProperties ??= new MaterialPropertyBlock();
            linkProperties.SetColor(ColorId, color.Value);
            line.SetPropertyBlock(linkProperties);
        }
        else line.SetPropertyBlock(null);
    }

    public double[] GetRawAntennaPosition() => parentLocation.GetRawAntennaPosition();

    // Will be called after all regular rendering is done
    public void OnRenderObject()
    {
        if (Camera.current && Camera.current.cameraType == CameraType.Reflection) return;
        if (VizardGUISettings.ShowStationCommunicationLines)
        {
            CreateLineMaterial();
            // Apply the line material

            GL.PushMatrix();
            lineMaterial.SetPass(0);

            // Draw lines
            var legacyColor = visibleCone.GetComponent<MeshRenderer>().material.color;
            var previous = legacyColor;
            GL.Begin(GL.LINES);
            GL.Color(legacyColor);
            for (int i = 0; i < antennasInRangeCoords.Count; i++)
            {
                var color = i < linkColors.Count ? linkColors[i] ?? legacyColor : legacyColor;
                if (color != previous)
                {
                    GL.Color(color);
                    previous = color;
                }
                var endPt = antennasInRangeCoords[i];
                // One vertex at transform position
                Vector3 transform1 = transform.position;
                GL.Vertex3(transform1.x, transform1.y, transform1.z);
                // Another vertex at x
                GL.Vertex3(endPt.x, endPt.y, endPt.z);
            }

            GL.End();
            GL.PopMatrix();
            pulses.Draw();
        }
    }

    private RaycastHit[] linkHits = new RaycastHit[4];

    private bool CheckAntennaLineOfSight(GameObject target, Vector3 endpoint)
    {
        if (target == parentLocation.parentBody) return false;
        Vector3 direction = endpoint - transform.position;
        int count;
        // NonAlloc hits are unordered. A full buffer can omit the closest blocker.
        while ((count = Physics.RaycastNonAlloc(transform.position, direction, linkHits,
                    direction.magnitude, layerMask)) == linkHits.Length)
            System.Array.Resize(ref linkHits, linkHits.Length * 2);

        float receiver = float.PositiveInfinity;
        float blocker = float.PositiveInfinity;
        for (int i = 0; i < count; ++i)
        {
            var hit = linkHits[i];
            var collider = hit.collider;
            bool onTarget = collider.transform.parent == target.transform;
            if (collider.gameObject.layer == 14)
            {
                // Other antenna triggers neither confirm nor obstruct this link.
                if (!onTarget) continue;
            }
            else if (!entireSpacecraftIsTarget || !onTarget)
            {
                blocker = Mathf.Min(blocker, hit.distance);
                continue;
            }
            receiver = Mathf.Min(receiver, hit.distance);
        }
        return receiver < blocker;
    }

    public void CleanAntennaInViewList()
    {
        List<GameObject> remainingAntenna = new List<GameObject>();
        foreach (GameObject antBody in antennaInView)
        {
            if (antBody != null)
            {
                remainingAntenna.Add(antBody);
            }
        }
    
        antennaInView = remainingAntenna;
    }
    
    public void UpdateLineRendererSettings(bool isOn)
    {
        
        useLineRenderers = isOn;
        currentWidth = SpacecraftStateUtilities.GetCurrentSpacecraftOrbitLineWidth()
                       * (float) PersistentUserSettings.persistentSettingsFromLastSave.LinesAndFramesLineWidth /
                       (float) PersistentUserSettings.persistentSettingsFromLastSave.SpacecraftOrbitLineWidth;
        if (isOn)
        {
            foreach (LineRenderer line in lineRenderers)
            {
                line.startWidth = currentWidth;
                line.endWidth = currentWidth;
            }
        }
        else
        {
            SetActiveLineCount(0);
        }
    }

    public void ToggleVisibleConeElements(bool isOn)
    {
        visibleCone.SetActive(isOn);
        visibleScoop.SetActive(isOn && userProvidedRange);
    }
}
