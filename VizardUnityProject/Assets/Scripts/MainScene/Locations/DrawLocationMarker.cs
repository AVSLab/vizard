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

using System;
using System.Collections.Generic;
using UnityEngine;
using VizProtobufferMessage;
/// <summary>
/// Initializes and updates a single Location per its specific VizMessage
/// <remarks>If Full Location features are turned on, the
/// FullLocationAddOn prefab will be added with its FullLocationMethods.cs
/// script to this Location GameObject</remarks>
/// </summary>
public class DrawLocationMarker : MonoBehaviour
{
    internal DynamicLabel MarkerLabel { get; private set; }
    internal string LabelText { get; private set; }
    private int showLabel;
    internal LocationManager Manager { get; set; }
    private bool checkLabel;
    private Color initialMarkerColor;
    private bool spriteMode;
    private bool hidden;
    private bool beforeCreation;
    private GameObject myMarker;
    private GameObject myStationButton;

    public bool isFullLocation;
    private FullLocationMethods fullLocationMethods;

    public bool updateLocationFromMessages;

    [HideInInspector]public GameObject parentBody;
    internal bool ParentBodyIsSpacecraft { get; private set; }
    internal StationLinkGeometry LinkGeometry { get; set; }
    internal bool AntennaVisible => myMarker && myMarker.activeInHierarchy;
    private int parentBodyIndex;

    internal double[] GetRawAntennaPosition() =>
        OrbitVectorMath.CalculateStationOffsetJ2000_UnityCS(parentBodyIndex, ParentBodyIsSpacecraft, locationOriginBSKCS);
    private double parentBodyRadius;
    private float desiredMarkerScale = 1f;
    [HideInInspector]public double[] locationOriginBSKCS = {0, 0, 0};
    private Vector3 stationNormal;
    private readonly float bodyOffsetFactor = 1.0001f;

    private SortedList<int, VizMessage.Types.Location> myMsgs = new();
    private int firstIndex=-1;
    private int currentAppliedMsgIndex=-1;
    
    private Camera cameraToUse;
    internal const int VisibilityLayers = ((1 << 7) | (1 << 9) | (1 << 11) | (1 << 14)); //7=UnlitSC, 9=TrueBodySizeColliders, 11 = Spacecraft, 14 = Antenna (using this instead of LabelMarkers to get double work out of collider)
    
    

    public bool InitializeLocationMarker(VizMessage.Types.Location myMsg, int msgIndex, bool enableFullLocation)
    {
        myMsgs[msgIndex] = myMsg.Clone();
        myMsgs[msgIndex].FieldOfView = MessageList.StationFieldOfView(myMsg.FieldOfView);
        firstIndex = msgIndex;
        currentAppliedMsgIndex = msgIndex;
        isFullLocation = enableFullLocation;
        
        myMarker = transform.GetChild(0).gameObject;
        cameraToUse = MainCameraUtilities.MainCamera;
        this.name = myMsg.StationName;
        myMarker.name = name + "MarkerSphere";
        if (myMsg.MarkerScale <= 0)
        {
            myMsgs[msgIndex].MarkerScale = 1;
            desiredMarkerScale = 1;
        }
        else
        {
            desiredMarkerScale = (float) myMsg.MarkerScale;
        }
        bool parentFound = SetParentBody(myMsg.ParentBodyName);
        if (parentFound)
        {
            MarkerLabel = new DynamicLabel(name, myMarker, "Locations", new Vector2(10, 0));
            SetLabelText(myMsg);
            if (isFullLocation)
            {
                myMarker.GetComponent<Renderer>().material = Instantiate(Resources.Load("Materials/Spacecraft_HUD/TransparentMat", typeof(Material)) as Material);
            }
            initialMarkerColor = myMarker.GetComponent<Renderer>().sharedMaterial.color;
            SetColor(myMsg);
            SetLocOriginForParentBody(myMsg);
            SetLocNormal(myMsg);
            UpdateMarkerAppearance();
            if (isFullLocation)
            {
                GameObject fullLocation = Instantiate (Resources.Load("Prefabs/FullLocationAddOn")as GameObject, transform);
                fullLocationMethods = fullLocation.GetComponent<FullLocationMethods>();
                fullLocationMethods.InitializeFullLocation(myMsg, (float) parentBodyRadius, myMarker.GetComponent<Renderer>().material.color);
            }
            hidden = myMsg.IsHidden;
            RefreshVisibility();
            return true;
        }

        return false;
    }

    internal void RemapAfterCompression(int[] retainedBefore)
    {
        myMsgs = MessageList.RemapOverlayHistory(myMsgs, retainedBefore, ref firstIndex, ref currentAppliedMsgIndex);
    }

    void FixedUpdate()
    {
        int currentIndex = MessageList.CurrentIndex;
        bool before = currentIndex < firstIndex;
        if (beforeCreation != before)
        {
            beforeCreation = before;
            RefreshVisibility();
        }
        if (before) return;

        int correctIndex = MessageList.OverlayDefinitionAt(myMsgs.Keys, currentIndex);
        if (correctIndex != currentAppliedMsgIndex)
        {
            ApplyLocationSettings(myMsgs[correctIndex]);
            currentAppliedMsgIndex = correctIndex;
        }
        UpdateMarkerAppearance();
    }

    private void RefreshVisibility()
    {
        bool visible = !beforeCreation && !hidden && !spriteMode;
        myMarker.SetActive(visible);
        if (!visible) RequestLabel(false);
        if (fullLocationMethods) fullLocationMethods.gameObject.SetActive(visible);
    }

    public void ProcessLocationMessage(VizMessage.Types.Location locMsg, int msgIndex)
    {
        int previousIndex = MessageList.OverlayDefinitionAt(myMsgs.Keys, msgIndex);
        if (previousIndex < 0) return;
        var previous = myMsgs[previousIndex];
        if (previous.Equals(locMsg)) return;
        var next = MessageList.MergeLocation(previous, locMsg);
        if (!MessageList.ValidStationFields(locMsg) ||
            (next.ParentBodyName != previous.ParentBodyName &&
             !CelestialBodyStateUtilities.GetGameObjectWithBodyName(next.ParentBodyName)))
        {
            VizardGUISettings.UpdateErrorMessages($"Ignoring invalid coordinates, incomplete color or unknown parent for station {name}.");
            return;
        }
        if (previous.Equals(next)) return;
        // Unsaved OpNav runs have no interactive rewind. The merged
        // definition already contains every field needed by the next frame.
        if (MessageList.RollingHeadless)
        {
            myMsgs.Clear();
            firstIndex = msgIndex;
        }
        myMsgs[msgIndex] = next;
        currentAppliedMsgIndex = msgIndex;
        ApplyLocationSettings(next);
    }

    public void ApplyLocationSettings(VizMessage.Types.Location locMsg, bool fromPanel=false){
        if (fromPanel) myMsgs[0] = locMsg.Clone();
        hidden = locMsg.IsHidden;
        if (!hidden)
        {
            UpdateLocationFromMessages(locMsg);
            if (isFullLocation)
                fullLocationMethods.UpdateFullLocationFromMessages(locMsg, (float)parentBodyRadius);
            UpdateMarkerAppearance();
        }
        RefreshVisibility();
    }

    private bool SetParentBody(string parentName)
    {
        var resolved = CelestialBodyStateUtilities.GetGameObjectWithBodyName(parentName);
        if (resolved != null)
        {
            parentBody = resolved;
            gameObject.transform.SetParent(parentBody.transform);
            transform.localScale = Vector3.one;

            if (parentBody.CompareTag("Planet"))
            {
                var planet = parentBody.GetComponent<PlanetController>();
                parentBodyIndex = planet.planetIndex;
                parentBodyRadius = planet.planetRadius;
                spriteMode = planet.planetSprite && planet.planetSprite.activeSelf;
                ParentBodyIsSpacecraft = false;
            }
            else if (parentBody.CompareTag("Spacecraft"))
            {
                var craft = parentBody.GetComponent<SpacecraftController>();
                parentBodyIndex = craft.spacecraftIndex;
                spriteMode = craft.GetSpriteOnLastFrame();
                parentBodyRadius = 1;
                ParentBodyIsSpacecraft = true;
            }
            else if (parentBody.CompareTag("Sun"))
            {
                spriteMode = false;
                parentBodyIndex = CelestialBodyStateUtilities.SunIndex;
                parentBodyRadius = parentBody.GetComponent<SunBuilder>().sunRadius;
                ParentBodyIsSpacecraft = false;
            }

            return true;
        }

        return false;
    }

    private void SetLabelText(VizMessage.Types.Location myMsg)
    {
        string text = string.IsNullOrEmpty(myMsg.Label) ? myMsg.StationName : myMsg.Label;
        LabelText = text == "NOLABEL" ? "" : text;
        showLabel = myMsg.ShowLabel;
    }

    public void SetColor(Color newColor)
    {
        myMarker.GetComponent<MeshRenderer>().material.color = newColor;
        if (isFullLocation)
        {
            fullLocationMethods.SetColor(newColor);
        }
    }

    private void SetColor(VizMessage.Types.Location myMsg)
    {
        if (myMsg.Color.Count >= 3)
        {
            Color newColor = new Color(myMsg.Color[0] / 255f, myMsg.Color[1] / 255f,
                myMsg.Color[2] / 255f, 1f);
            if (isFullLocation)
            {
                if (myMsg.Color.Count > 3)
                {
                    newColor.a = myMsg.Color[3] / 255f;
                }

                if (fullLocationMethods != null)
                {
                    fullLocationMethods.SetColor(newColor);
                }
            }
            // LocationMarkers use the Unlit/Opaque Shader to be as lightweight as possible
            // if (myMsg.Color.Count >= 4)
            // {
            //     newColor.a = (float) myMsg.Color[3] / 255f;
            // }
            myMarker.GetComponent<MeshRenderer>().material.color = newColor;

        }
    }

    private void SetLocOriginForParentBody(VizMessage.Types.Location myMsg)
    {
        locationOriginBSKCS = new[] {myMsg.RGPP[0], myMsg.RGPP[1], myMsg.RGPP[2]};
        if (parentBody.CompareTag("Planet") || parentBody.CompareTag("Sun"))
        {
            Vector3 scaledOrigin = new Vector3((float) (locationOriginBSKCS[1] / parentBodyRadius),
                (float) (locationOriginBSKCS[2] / parentBodyRadius),
                (float) -(locationOriginBSKCS[0] / parentBodyRadius));
            transform.localPosition = bodyOffsetFactor * scaledOrigin;
        }
        else if (parentBody.CompareTag("Spacecraft"))
        {
            transform.localPosition = new Vector3((float) locationOriginBSKCS[1], (float) locationOriginBSKCS[2],
                (float) -locationOriginBSKCS[0]);
        }
    }
    
    private void SetLocNormal(VizMessage.Types.Location myMsg)
    {
        stationNormal = (new Vector3((float) myMsg.GHatP[0], (float) myMsg.GHatP[1], (float) myMsg.GHatP[2]));
        Quaternion directionToPoint =
            Quaternion.LookRotation(new Vector3(stationNormal.y, stationNormal.z,
                -stationNormal.x)); //Converted to Unity CS
        transform.localRotation = directionToPoint;
    }

    private void UpdateMarkerAppearance()
    {
        Vector3 capsuleShape = new Vector3(1f, 1f, 1.2f) * desiredMarkerScale;
        float markerScale = VizardGUISettings.CalculateScaleForLocationMarker(transform);
        Vector3 scale = capsuleShape * (markerScale / parentBody.transform.localScale.x);
        if (!myMarker.transform.localScale.Equals(scale)) myMarker.transform.localScale = scale;
        RequestLabel(!hidden && !beforeCreation && !spriteMode && LabelText.Length != 0 &&
                     MarkerLabel.Requested(showLabel, VizardGUISettings.ShowLocationLabels));
    }

    private void RequestLabel(bool requested)
    {
        if (checkLabel == requested) return;
        checkLabel = requested;
        if (Manager) Manager.TrackLabel(this, requested);
        if (!requested) MarkerLabel?.Release();
    }

    private void OnDisable() => RequestLabel(false);

    internal void RefreshLabel()
    {
        if (CheckLocationMarkerVisibleInCamera()) MarkerLabel.Display(LabelText);
        else MarkerLabel.Release();
    }

    ///<remarks>This is called by a BroadcastMessage from parent body
    /// when the parent body goes into sprite mode. DO NOT DELETE, IT
    /// IS IN USE.
    ///</remarks>
    private void ConfigureHUDForSpriteMode(bool inSpriteMode) //Called by broadcast message
    {
        spriteMode = inSpriteMode;
        RefreshVisibility();
    }

    private bool CheckLocationMarkerVisibleInCamera()
    {
        if (DataManager.FirstMessageDisplayed)
        {
            Vector3 screen = cameraToUse.WorldToViewportPoint(transform.position);
            if (screen.z <= 0 || screen.x < 0 || screen.x > 1 || screen.y < 0 || screen.y > 1) return false;
            Vector3 origin = cameraToUse.transform.position;
            Vector3 direction = transform.position - origin;
            float maxDistance = direction.magnitude * 1.2f;

            if (Physics.Raycast(origin, direction, out var hit, maxDistance, VisibilityLayers))
            {
                if (myMarker == hit.collider.gameObject)
                {
                    return true;
                }
            }

            return false;
        }

        return false;
    }

    private void UpdateLocationFromMessages(VizMessage.Types.Location locMsg)
    {
        SetLabelText(locMsg);
        if (locMsg.Color.Count >= 3) SetColor(locMsg);
        else SetColor(initialMarkerColor);
        string parentName = locMsg.ParentBodyName;
        if ((parentName != "") && (parentName != parentBody.name))
        {
            SetParentBody(parentName);
        }
        SetLocOriginForParentBody(locMsg);
        SetLocNormal(locMsg);
        desiredMarkerScale = (float) (locMsg.MarkerScale > 0 ? locMsg.MarkerScale : desiredMarkerScale);
    }

    void OnDestroy()
    {
        // Unity can destroy the old station after a new run reused its name.
        var stations = CelestialBodyStateUtilities.LocationsDictionary;
        if (stations.TryGetValue(name, out var station) && station == this) stations.Remove(name);
        MarkerLabel?.Release();
    }

    public VizMessage.Types.Location GetCurrentLocationSettings()
    {
        return myMsgs[currentAppliedMsgIndex];
    }

    public Color GetLocationColor()
    {
        return myMarker.GetComponent<Renderer>().material.color;
    }
    
        
    public void SetInventoryButton(GameObject button)
    {
        myStationButton = button;
    }

    public GameObject GetInventoryButton()
    {
        return myStationButton;
    }

    internal void ToggleStationCone(bool isOn)
    {
        // The full station can be inactive during a seek or in sprite mode.
        if (fullLocationMethods) fullLocationMethods.ToggleVisibleConeElements(isOn);
    }

    public void UpdateLineRendererSettings(bool isOn)
    {
        fullLocationMethods.UpdateLineRendererSettings(isOn);
    }

    public void CleanAntennaInViewList()
    {
        if (isFullLocation)
        {
            fullLocationMethods.CleanAntennaInViewList();
        }
    }
}