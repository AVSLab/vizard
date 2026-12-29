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
using System.Diagnostics.CodeAnalysis;
using System.IO;
using Unity.Profiling;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using VizProtobufferMessage;

/// <summary>
/// Initializes and updates the state of its assigned
/// spacecraft object from the current scenario
/// <remarks>Builds all attached instruments and actuators,
/// turns on/off sprite mode, labels,and HUD elements
/// </remarks>
/// </summary>
[SuppressMessage("ReSharper", "InconsistentNaming")]
public class SpacecraftController : MonoBehaviour {
    public int spacecraftIndex;
    public string spacecraftName;
    public string parentSpacecraftName;
    public bool isEffector;
    private int parentSpacecraftIndex=-1;
    private GameObject parentSpacecraft;
	
    public int spacecraftParentBodyIndex;
    public int spacecraftNearbySmallBodyIndex;
    public GameObject orbitLine;
	
    public GameObject spacecraftModel;
    private Renderer[] modelRenderers;
    internal Renderer[] ModelRenderers => modelRenderers ??= spacecraftModel.GetComponentsInChildren<Renderer>(true);
    public GameObject clickableCollider;
    public GameObject inertialCoordinateAxes;
    public GameObject hillFrameCoordinateAxes;
    public GameObject velocityFrameCoordinateAxes;
    public GameObject spacecraftSprite;
    public GameObject antennaCollider;
    public List<Vector3> hillFrameAxes = new List<Vector3>();

    private Dictionary<string, GameObject> HUDcontainers = new Dictionary<string, GameObject>();

    private static readonly ProfilerMarker LabelVisibilityMarker = new ProfilerMarker("Vizard.SpacecraftLabelVisibility");
    internal const int VisibilityLayers = (1 << 7) | (1 << 9) | (1 << 11); // Unlit spacecraft, bodies, lit spacecraft
    private bool? labelsVisible;
    private Camera cameraToUse;
#if !VIZARD_OPENXR
    private Vector3 lastLabelEye;
#else
    private int labelFrame;
    private readonly Plane[] labelPlanes = new Plane[6];
    private Collider labelCollider;
#endif

    private double ratioProjectionToTrueDistanceFromCam=1f;
	
    public float meshDimension;
    public float minDimension;

    private Vector3 meshCenter;
    private Vector3 meshExtents;
    private VizMessage.Types.ActuatorSettings myGUIActuatorSettings;
    private VizMessage.Types.InstrumentSettings myGUIInstrumentSettings;
    private bool spriteWasOnLastFrame;
    private bool automaticSprite;
    private bool usingDefaultSprite = true;
    private SpriteAppearance appearance;
    private bool userSprite;
    internal int ManualSpriteSize { get; set; }
    private int scriptedSpriteSize;
    internal DynamicLabel NameLabel { get; private set; }
    private Vector2 originalNameOffset;
    private SpriteRenderer spriteRenderer;
    private Sprite measuredSprite;
    private float spriteSpan;

    internal int CurrentSpriteSize => ManualSpriteSize > 0 ? ManualSpriteSize :
        SpriteSizing.Resolve(VizardGUISettings.SpacecraftSpriteSize, scriptedSpriteSize);

    private Sprite scriptSprite;
    private Color scriptColor;

    private SpriteRenderer SpriteRenderer => spriteRenderer
        ? spriteRenderer : spriteRenderer = spacecraftSprite.GetComponent<SpriteRenderer>();

    internal void OverrideSprite(Sprite shape, Color fill, VizMessage.Types.SpriteStyle style)
    {
        appearance?.Restore();
        var target = SpriteRenderer;
        if (!userSprite)
        {
            scriptSprite = target.sprite;
            scriptColor = target.color;
        }
        userSprite = true;
        target.sprite = shape;
        target.color = fill;
        appearance = new SpriteAppearance(target);
        appearance.Apply(style);
    }

    internal void FollowSpriteScript(string defaultSprite = null)
    {
        ManualSpriteSize = 0;
        if (userSprite)
        {
            appearance.Restore();
            SpriteRenderer.sprite = scriptSprite;
            SpriteRenderer.color = scriptColor;
            userSprite = false;
            appearance = null;
        }
        if (!string.IsNullOrEmpty(defaultSprite)) UpdateDefaultSprite(defaultSprite);
        RefreshSpriteStyle();
    }

    // A model may be visible for the entire run, without creating a sprite renderer style.
    internal VizMessage.Types.SpriteStyle CurrentEdgeStyle => userSprite
        ? appearance?.Applied : MessageList.CurrentSpriteStyle(spacecraftIndex, usingDefaultSprite);

    internal void RefreshSpriteStyle()
    {
        if (isEffector) return;
        var style = MessageList.CurrentSpriteStyle(spacecraftIndex, usingDefaultSprite);
        scriptedSpriteSize = style?.Size ?? 0;
        if (userSprite || (style == null && appearance == null)) return;
        appearance ??= new SpriteAppearance(SpriteRenderer);
        appearance.Apply(style);
    }


    private string modelKey;
    private bool useLocalModel = true;
    private VizProtobufferMessage.VizMessage.Types.CustomModel myModelSettings;

    private AsyncOperationHandle<GameObject> modelHandle;

    private bool hasEllipsoids;

    private bool inNoDisplayMode;
    private bool visibilityPending;

    private bool needRemoteModel;
    private bool inLoad;
    private bool askForCameraUpdate;
	

    public string InitializeSpacecraft(int index, bool inTestMode = false)
    {
        spacecraftIndex = index;
        VizMessage.Types.Spacecraft myMsg = MessageList.FirstMessage.Spacecraft[index];
        parentSpacecraftName = myMsg.ParentSpacecraftName;
		
        if (!String.IsNullOrEmpty(parentSpacecraftName))
        {
            spacecraftSprite.GetComponent<SpriteRenderer> ().color = new Color(0,0,0,0 ); //Make the sprite transparent because effectors should not show sprites
            parentSpacecraftIndex = SpacecraftStateUtilities.GetSpacecraftIndex(parentSpacecraftName);
            parentSpacecraft = SpacecraftStateUtilities.GetSpacecraftObject(parentSpacecraftIndex);
            isEffector = true;
        }
        else
        {
            gameObject.tag = "Spacecraft";
        }

        inNoDisplayMode = DataManager.InNoDisplayMode;
        PrepareModelForReflections();
        spacecraftName = this.name; 
        modelKey = myMsg.ModelDictionaryKey;

        if (modelKey == "")
        {
            modelKey = "bskSat";
        }

        if (spacecraftName == "inertial")
        {
            modelKey = "EMM";
        }

        if (spacecraftName == "MAX")
        {
            modelKey = "MAX";
        }
        if (modelKey!="bskSat")
        {
            ApplyModelKeySetting(modelKey);
        }
        myModelSettings = new VizProtobufferMessage.VizMessage.Types.CustomModel
        {
            ModelPath = modelKey,
            SimBodiesToModify = {spacecraftName},
            Offset = {0, 0, 0},
            Rotation = {0, 0, 0},
            Scale = {1, 1, 1},
        };
		
        UpdatePrimaryBodies();

        cameraToUse = Camera.main;

        // Name the collider that allows the user to double-click and select planet
        clickableCollider.name = spacecraftName + "ClickableCollider";

        // Name the spacecraftMesh 
        spacecraftModel.name = spacecraftName + "SpacecraftModel";
		
        myGUIActuatorSettings = VizardGUISettings.GetActuatorSettings(spacecraftName);
        myGUIInstrumentSettings = VizardGUISettings.GetInstrumentSettings(spacecraftName);

        CalculateMeshDimension();
        if (!inTestMode)
        {
            AddActuators();
            AddInstruments();
            AddLights();
            AddEllipsoids();
            AddMultiShapes();

            CreateLabels();

            hillFrameCoordinateAxes.GetComponent<DrawAxes>().localFrame = false;
            velocityFrameCoordinateAxes.GetComponent<DrawAxes>().localFrame = false;

            string texturePath = myMsg.LogoTexture;
            Texture2D myLogo = null;
            if (!String.IsNullOrEmpty(texturePath))
            {
                if ((!DataManager.IsLiveSim)&&(texturePath.StartsWith(".")))
                {
                    texturePath = Path.GetFullPath(texturePath, Path.GetDirectoryName(DataManager.FilePath));
                }
                myLogo = LoadAndApplyLogoTexture(texturePath);
            }

            SetSpacecraftSpecificSprite(myMsg.SpacecraftSprite, myLogo);
            ApplyCurrentEmissionSetting();
            clickableCollider.SetActive(true);
        }

        return parentSpacecraftName;
    }

    private void FixedUpdate()
    {
        if (needRemoteModel && GoodEnoughAddressables.AllRemoteCatalogsLoaded && !inLoad)
        {
            ApplyModelKeySetting(modelKey);
        }

        if (askForCameraUpdate)
        {
            MainCameraUtilities.MainCamera.GetComponent<MainCameraViewManager>()
                .SetupChangeOfMainCameraTarget(MainCameraUtilities.CameraTarget);
            askForCameraUpdate = false;
        }

        if (inNoDisplayMode) return;

        if (isEffector) UpdateEffector();
        else UpdateSpacecraftPose();
        visibilityPending = true;
    }

    // The physics step has synchronized all spacecraft and planets by Update. Raycasting
    // between pose writes would repeatedly flush moved colliders and mix two timesteps.
    private void Update()
    {
        if (!visibilityPending) return;
        visibilityPending = false;
        if (!isEffector) UpdateSpacecraftVisibility();
        RefreshNameLabel();
    }

    private void RefreshNameLabel()
    {
        if (NameLabel == null) return;
        var sample = MessageList.CurrentMessage.Spacecraft[spacecraftIndex];
        bool groupOn = isEffector ? VizardGUISettings.ShowEffectorLabels : VizardGUISettings.ShowSpacecraftLabels;
        if (NameLabel.Requested(sample.ShowLabel, groupOn))
        {
            string title = sample.DisplayLabel.Length == 0 ? spacecraftName : sample.DisplayLabel;
            NameLabel.Offset = sample.StatusText.Length == 0 ? originalNameOffset :
                originalNameOffset + Vector2.down * (LabelMaker.FontSize * SpriteSizing.DisplayScale * 0.55f);
            NameLabel.Display(title, sample.StatusText, sample.StatusColor);
        }
        else NameLabel.Release();
    }

    private void UpdatePrimaryBodies()
    {
        (spacecraftParentBodyIndex, spacecraftNearbySmallBodyIndex) =
            OrbitVectorMath.PrimaryBodies(spacecraftIndex, true);
    }

    private double3 CalculatePosition(out bool beyondSpriteThreshold)
    {
        ratioProjectionToTrueDistanceFromCam = 1;
        beyondSpriteThreshold = true;
        var position = MainCameraUtilities.ObjectPositionBSK(spacecraftIndex, true);
        if (!CelestialBodyStateUtilities.ViewIsLocal)
        {
            return OrbitVectorMath.TransformFromBSKCStoUnity(position) *
                   (1 / CelestialBodyStateUtilities.HelioCenteredViewScale);
        }

        // Subtract the target in double precision before converting to Unity coordinates.
        bool isTarget = MainCameraUtilities.CameraTarget == gameObject;
        var offset = MainCameraUtilities.ViewRelativePosition(position);
        if (!CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
        {
            beyondSpriteThreshold = !isTarget;
            return offset * (1 / CelestialBodyStateUtilities.LocalPlanetViewScale);
        }

        double scale = CelestialBodyStateUtilities.SpacecraftLocalViewScale;
        var eyeMeters = MainCameraUtilities.CameraPositionMeters();
        var fromCamera = offset - eyeMeters; // [m]
        // The target and its effectors share the projection scale at the tracked point.
        double distance = math.length(isTarget ? eyeMeters : fromCamera); // [m]
        beyondSpriteThreshold = distance > 1000f * scale;
        if (isTarget)
        {
            double displayedDistance = MainCameraUtilities.MainCamera.transform.position.magnitude / scale; // [m]
            ratioProjectionToTrueDistanceFromCam = distance > 0 ? displayedDistance / distance : 1;
            return offset * (scale * ratioProjectionToTrueDistanceFromCam);
        }

        double wall = MainCameraUtilities.DistanceToProjectionWallUnityUnits / scale; // [m]
        if (distance > wall)
        {
            ratioProjectionToTrueDistanceFromCam =
                MainCameraUtilities.ProjectedDistanceMeters(distance, wall) / distance;
            double3 eye = (float3)MainCameraUtilities.MainCamera.transform.position; // [Unity units]
            return eye + fromCamera * ratioProjectionToTrueDistanceFromCam * scale;
        }
        return offset * scale;
    }

    public void UpdateSpacecraft()
    {
        UpdateSpacecraftPose();
        UpdateSpacecraftVisibility();
    }

    internal void UpdateSpacecraftPose()
    {
        labelsVisible = null;
        Vector3 proposedPosition = (float3)CalculatePosition(out bool scBeyondThresholdForSprites);
        float scaleToUse = GetDesiredSpacecraftScale();

        if (!SpacecraftStateUtilities.SpacecraftMsgOnly) UpdatePrimaryBodies();
        UpdateHillFrame();
        UpdateVelocityFrame();

        if (!math.isfinite(proposedPosition.sqrMagnitude)) proposedPosition = Vector3.zero;
        transform.SetPositionAndRotation(proposedPosition,
            SpacecraftStateUtilities.GetSpacecraftOrientationUnityCS(spacecraftIndex));

        UpdateSprite(scBeyondThresholdForSprites, scaleToUse);
			
        SetScale (scaleToUse);
    }

    private void UpdateEffector()
    {
        labelsVisible = null;
        var offset = MainCameraUtilities.ObjectPositionBSK(spacecraftIndex, true) -
                     MainCameraUtilities.ObjectPositionBSK(parentSpacecraftIndex, true);
        var parentController = parentSpacecraft.GetComponent<SpacecraftController>();
        Vector3 myOffset = (float3)OrbitVectorMath.TransformFromBSKCStoUnity(offset);
        ratioProjectionToTrueDistanceFromCam = 1;
        if (CelestialBodyStateUtilities.ViewIsLocal)
        {
            if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
            {
                ratioProjectionToTrueDistanceFromCam = parentController.ratioProjectionToTrueDistanceFromCam;
                myOffset *= (float) ratioProjectionToTrueDistanceFromCam *
                            (float) CelestialBodyStateUtilities.SpacecraftLocalViewScale;
            }
            else
            {
                myOffset *= SpacecraftStateUtilities.DefaultLocalViewSpacecraftScale;
            }
        }
        else
        {
            myOffset *= SpacecraftStateUtilities.DefaultHelioViewSpacecraftScale;
        }

        transform.position = parentSpacecraft.transform.position + myOffset;
        float scaleToUse = GetDesiredSpacecraftScale();

        if (!SpacecraftStateUtilities.SpacecraftMsgOnly) UpdatePrimaryBodies();
        UpdateHillFrame();
        UpdateVelocityFrame();
		
        //Update spacecraft orientation
        transform.rotation = SpacecraftStateUtilities.GetSpacecraftOrientationUnityCS(spacecraftIndex);

        UpdateSprite(parentController.automaticSprite, scaleToUse);
			
        SetScale (scaleToUse);
    }

    internal void UpdateSpacecraftVisibility()
    {
        if (CelestialBodyStateUtilities.ViewIsLocal) CheckForEclipsed();
    }

    public float GetDesiredSpacecraftScale()
    {
        if (CelestialBodyStateUtilities.ViewIsLocal)
        {
            if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
            {
                return (float) (CelestialBodyStateUtilities.GetCurrentScale() * ratioProjectionToTrueDistanceFromCam);
            }

            return SpacecraftStateUtilities.DefaultLocalViewSpacecraftScale;
        }

        return SpacecraftStateUtilities.DefaultHelioViewSpacecraftScale;
    }

    private void SetScale(float newRadius){
        if (newRadius > 0)
        {
            transform.localScale = newRadius*Vector3.one;
        }

        if (!CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
        {
            Vector3 localScale = transform.localScale;
            antennaCollider.transform.localScale = new Vector3(0.01f/localScale.x, 0.01f/localScale.y, 0.01f/localScale.z);
        }else{
            if (spriteWasOnLastFrame){
                Vector3 localScale = transform.localScale;
                antennaCollider.transform.localScale = new Vector3(0.01f/localScale.x, 0.01f/localScale.y, 0.01f/localScale.z);
            }else{
                antennaCollider.transform.localScale = Vector3.one;
            }
        }
    }

    private void UpdateClickableCollider()
    {
        ModelBounds myBounds = spacecraftModel.GetComponent<ModelBounds>();
        if (myBounds == null){
            myBounds = spacecraftModel.AddComponent<ModelBounds>();
			
        }

        clickableCollider.SetActive(true);
        if (myBounds.useBoxCollider){
            if (clickableCollider.GetComponent<BoxCollider>()==null){
                clickableCollider.AddComponent<BoxCollider>();
                clickableCollider.GetComponent<BoxCollider>().isTrigger = true;
                Destroy(clickableCollider.GetComponent<SphereCollider>());
            }

            clickableCollider.GetComponent<BoxCollider>().size = 2f * myBounds.modelExtents;
            clickableCollider.GetComponent<BoxCollider>().center = myBounds.modelCenter;

        }else{
            if (clickableCollider.GetComponent<SphereCollider>()==null){
                clickableCollider.AddComponent<SphereCollider>();
                clickableCollider.GetComponent<SphereCollider>().isTrigger = true;
                Destroy(clickableCollider.GetComponent<BoxCollider>());
            }
            clickableCollider.GetComponent<SphereCollider>().radius = myBounds.modelExtents.sqrMagnitude;
            clickableCollider.GetComponent<SphereCollider>().center = myBounds.modelCenter;
        }
    }

    // An old recording or a late broadcast setup can lack a device mount.
    // Leave the telemetry indices unchanged for the other devices and panels.
    private bool SkipInvalidMount(bool valid, string device, int index)
    {
        if (valid) return false;
        VizardGUISettings.UpdateErrorMessages(
            $"Skipping {device} {index} on {spacecraftName} because its mount geometry is invalid.");
        return true;
    }

    private void AddActuators(){
        if (MessageList.FirstMessage.Spacecraft[spacecraftIndex].ReactionWheels.Count > 0)
        {
            CreateReactionWheelsHUD ();
        }
        if (MessageList.FirstMessage.Spacecraft[spacecraftIndex].Thrusters.Count > 0)
        {
            CreateThrustersHUD ();
        }

    }

    private void CreateReactionWheelsHUD(){
		
        bool HUDon = false; //default behavior
        bool labelsOn = false; //default behavior
        if (myGUIActuatorSettings != null){
            if (myGUIActuatorSettings.ViewRWHUD == 1){
                HUDon = true;
            }
            if (myGUIActuatorSettings.ShowRWLabels ==1){
                VizardGUISettings.ShowRWLabels = true;
                labelsOn = true;
            }
        }
        //Build and add the reaction wheel heads up displays
        int wheelCount = MessageList.FirstMessage.Spacecraft[spacecraftIndex].ReactionWheels.Count;
        if (wheelCount > 0)
        {
            string HUDtype = "ReactionWheelGroup";
            GameObject reactionWheelGroup = new GameObject
            {
                name = HUDtype
            };
            reactionWheelGroup.transform.SetParent (transform);
            HUDcontainers[HUDtype] = reactionWheelGroup;
            
            for (int i = 0; i < wheelCount; i++) {
                var mount = MessageList.FirstMessage.Spacecraft[spacecraftIndex].ReactionWheels[i];
                if (SkipInvalidMount(HudGeometry.ValidDirection(mount.SpinAxisVector), "reaction wheel", i)) continue;
                GameObject rwHUDUnit = Instantiate(Resources.Load("Prefabs/SpacecraftHUD/ReactionWheelHUD")as GameObject, reactionWheelGroup.transform, true);
                rwHUDUnit.GetComponent<ReactionWheelHUDMethods>().InitializeReactionWheelHUDUnit(spacecraftIndex, i, meshDimension);
                rwHUDUnit.name = "ReactionWheelHUD_" + i;

                string rwName = $"RW{i}";
                Vector2 rwScreenOffset = new Vector2(10,-20);
                GameObject rwLabel=LabelMaker.CreateLabel(rwName, spacecraftName, rwHUDUnit, rwScreenOffset, "ReactionWheels");
                RegisterLabel(rwLabel);
                rwHUDUnit.GetComponent<ReactionWheelHUDMethods>().rwLabel = rwLabel;
                if ((!labelsOn)||(!HUDon)){
                    rwLabel.SetActive(false);
                }
            }
            if (reactionWheelGroup.transform.childCount == 0) return;
            reactionWheelGroup.transform.localScale = new Vector3 (1f, 1f, 1f);
            reactionWheelGroup.SetActive(HUDon);
            VizardGUISettings.PanelViewMgr.AddHUDToggle (spacecraftName, "Reaction Wheels", "HUD", reactionWheelGroup, true, HUDon, parentSpacecraftName);
        }
    }

    private void CreateThrustersHUD(){

        bool HUDon = true; //default behavior
        bool labelsOn = false; //default behavior
        if (myGUIActuatorSettings != null)
        {
            if (myGUIActuatorSettings.ViewThrusterHUD == -1)
            {
                HUDon = false;
            }

            if (myGUIActuatorSettings.ShowThrusterLabels == 1)
            {
                VizardGUISettings.ShowThrusterLabels = true;
                labelsOn = true;
            }
        }

        //Build and add the thrusters
        Dictionary<string, List<int>> thrusterGroups = ThrusterUtilities.GetThrusterGroups(spacecraftIndex);
        string HUDtype = "Thrusters";
        GameObject allThrustersContainer = new GameObject
        {
            name = HUDtype
        };
        allThrustersContainer.transform.SetParent(transform);
        HUDcontainers[HUDtype] = allThrustersContainer;

        foreach (string groupName in thrusterGroups.Keys)
        {
            List<int> thrusterGroup = thrusterGroups[groupName];
            double currentMaxThrust = 0;
				
            float particleScaleFactor = 0.05f;
            
            GameObject thrusterGroupContainer = null;
            foreach (int i in thrusterGroup)
            {
                float geomScaleFactor = 0.002f;
                var setup = MessageList.FirstMessage.Spacecraft[spacecraftIndex].Thrusters[i];
                if (SkipInvalidMount(HudGeometry.ValidMount(setup.Position, setup.ThrustVector), "thruster", i)) continue;
                if (!thrusterGroupContainer)
                {
                    thrusterGroupContainer = new GameObject();
                    thrusterGroupContainer.transform.SetParent(allThrustersContainer.transform);
                    currentMaxThrust = setup.MaxThrust;
                    var currentThrusterTag = setup.ThrusterTag;
                    if ((currentThrusterTag == null) || (currentThrusterTag == ""))
                    {
                        thrusterGroupContainer.name = $"Thruster Group:{currentMaxThrust}";
                    }
                    else
                    {
                        thrusterGroupContainer.name = $"Thruster Group {currentThrusterTag}:{currentMaxThrust}";
                    }
                }

                GameObject thrusterHUDUnit =
                    Instantiate(Resources.Load("Prefabs/SpacecraftHUD/ThrusterHUD") as GameObject, thrusterGroupContainer.transform);
                thrusterHUDUnit.GetComponent<ThrusterHUDMethods>()
                    .InitializeThrusterHUDUnit(spacecraftIndex, i, gameObject);
                thrusterHUDUnit.name = "Thruster_" + i;
                //thrusterHUDUnit.transform.SetParent(thrusterGroupContainer.transform);
                if (currentMaxThrust > 0)
                {
                    geomScaleFactor *= (float) currentMaxThrust;
                }

                thrusterHUDUnit.transform.GetChild(1).gameObject.transform.localScale = geomScaleFactor * Vector3.one;
                thrusterHUDUnit.transform.GetChild(0).gameObject.transform.localScale = particleScaleFactor * Vector3.one;

                string thrusterName = $"Th{i}";
                GameObject thrusterLabel = LabelMaker.CreateLabel(thrusterName, spacecraftName, thrusterHUDUnit,
                    Vector2.zero, "Thrusters");
                RegisterLabel(thrusterLabel);
                thrusterHUDUnit.GetComponent<ThrusterHUDMethods>().thrusterLabel = thrusterLabel;
                if ((!labelsOn) || (!HUDon))
                {
                    thrusterLabel.SetActive(false);
                }
            }

            if (thrusterGroupContainer) thrusterGroupContainer.transform.localScale = Vector3.one;
        }

        if (allThrustersContainer.transform.childCount == 0) return;
        allThrustersContainer.transform.localScale = new Vector3(1f, 1f, 1f);
        //thrusters HUD is on by default,
        allThrustersContainer.SetActive(HUDon);

        VizardGUISettings.PanelViewMgr.AddHUDToggle(spacecraftName, "Thrusters", "HUD", allThrustersContainer, true, HUDon, parentSpacecraftName);
    }

    private void CreateLabels(){
        //Spacecraft Name
        Vector2 screenOffset = new Vector2(15,-15);
        string labelType = "Spacecraft";
        if (parentSpacecraftName != "")
        {
            labelType = "Effectors";
        }
        NameLabel = new DynamicLabel(spacecraftName, gameObject, labelType, screenOffset, this);
        originalNameOffset = screenOffset;
        RefreshNameLabel();
        //Inertial Coordinate System
        char prefix = '\u0062';
        string xLabel = $"{prefix.ToString()}{LabelMaker.Circumflex.ToString()}<sub>1</sub>";
        string yLabel = $"{prefix.ToString()}{LabelMaker.Circumflex.ToString()}<sub>2</sub>";
        string zLabel = $"{prefix.ToString()}{LabelMaker.Circumflex.ToString()}<sub>3</sub>";
        GameObject x = LabelMaker.CreateLabel(xLabel, spacecraftName, inertialCoordinateAxes.transform.GetChild(0).gameObject, Vector2.zero, "CoordinateSystems");
        GameObject y = LabelMaker.CreateLabel(yLabel, spacecraftName, inertialCoordinateAxes.transform.GetChild(1).gameObject, Vector2.zero, "CoordinateSystems");
        GameObject z = LabelMaker.CreateLabel(zLabel, spacecraftName, inertialCoordinateAxes.transform.GetChild(2).gameObject, Vector2.zero, "CoordinateSystems");
        inertialCoordinateAxes.GetComponent<DrawAxes>().AttachCSLabels(x,y,z);
        RegisterLabel(x);
        RegisterLabel(y);
        RegisterLabel(z);

        //Hill Frame Coordinate System
        xLabel = "i<sub>r</sub>";
        yLabel = "i<sub>\u0275</sub>";
        zLabel = "i<sub>h</sub>";
        x = LabelMaker.CreateLabel(xLabel, spacecraftName, hillFrameCoordinateAxes.transform.GetChild(0).gameObject, Vector2.zero, "CoordinateSystems");
        y = LabelMaker.CreateLabel(yLabel, spacecraftName, hillFrameCoordinateAxes.transform.GetChild(1).gameObject, Vector2.zero, "CoordinateSystems");
        z = LabelMaker.CreateLabel(zLabel, spacecraftName, hillFrameCoordinateAxes.transform.GetChild(2).gameObject, Vector2.zero, "CoordinateSystems");
        hillFrameCoordinateAxes.GetComponent<DrawAxes>().AttachCSLabels(x,y,z);
        RegisterLabel(x);
        RegisterLabel(y);
        RegisterLabel(z);

        //Velocity Frame Coordinate System
        xLabel = "i<sub>n</sub>";
        yLabel = "i<sub>v</sub>";
        zLabel = "i<sub>h</sub>";
        x = LabelMaker.CreateLabel(xLabel, spacecraftName, velocityFrameCoordinateAxes.transform.GetChild(0).gameObject, Vector2.zero, "CoordinateSystems");
        y = LabelMaker.CreateLabel(yLabel, spacecraftName, velocityFrameCoordinateAxes.transform.GetChild(1).gameObject, Vector2.zero, "CoordinateSystems");
        z = LabelMaker.CreateLabel(zLabel, spacecraftName, velocityFrameCoordinateAxes.transform.GetChild(2).gameObject, Vector2.zero, "CoordinateSystems");
        velocityFrameCoordinateAxes.GetComponent<DrawAxes>().AttachCSLabels(x,y,z);
        RegisterLabel(x);
        RegisterLabel(y);
        RegisterLabel(z);
    }
	
    private void RegisterLabel(GameObject label)
    {
        label.GetComponent<ObjectLabel>().spacecraft = this;
    }

    // Only active, on-screen labels request a check. Share it until the next pose write,
    // allowing the camera to move between physics ticks.
    internal bool LabelsVisible()
    {
#if VIZARD_OPENXR
        if (labelsVisible.HasValue && labelFrame == Time.frameCount) return labelsVisible.Value;
        labelFrame = Time.frameCount;
#else
        Vector3 origin = cameraToUse.transform.position;
        if (labelsVisible.HasValue && lastLabelEye.Equals(origin)) return labelsVisible.Value;
        lastLabelEye = origin;
#endif
        using (LabelVisibilityMarker.Auto())
        {
#if VIZARD_OPENXR
            if (!labelCollider) labelCollider = clickableCollider.GetComponent<Collider>();
            GeometryUtility.CalculateFrustumPlanes(cameraToUse, labelPlanes);
            labelsVisible = GeometryUtility.TestPlanesAABB(labelPlanes, labelCollider.bounds);
#else
            Vector3 direction = transform.position - origin;
            // A hit on any part of this spacecraft's model is not an obstruction.
            labelsVisible = !Physics.Raycast(origin, direction, out var hit, direction.magnitude, VisibilityLayers)
                            || hit.collider.transform.IsChildOf(transform);
#endif
            return labelsVisible.Value;
        }
    }

    private void CalculateMeshDimension()
    {
        var bounds = spacecraftModel.GetComponent<ModelBounds>();
        Vector3 size = bounds.unitModelExtents;
        minDimension = Mathf.Min(size.x, Mathf.Min(size.y, size.z)) * 2f;
        meshDimension = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        meshCenter = bounds.unitModelCenter;
        meshExtents = size;

        // Initialization frames the camera after all models have been registered.
        // Only a later change to the target or its scale reference requires reframing.
        if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal && MainCameraUtilities.CameraTarget &&
            (MainCameraUtilities.CameraTarget == gameObject || CelestialBodyStateUtilities.SpacecraftScaleReference() == this))
        {
            askForCameraUpdate = true;
        }

        BroadcastMessage("ApplyMeshDimUpdate", meshDimension, SendMessageOptions.DontRequireReceiver);

        inertialCoordinateAxes.GetComponent<DrawAxes>().CalculateLineScale();
        hillFrameCoordinateAxes.GetComponent<DrawAxes>().CalculateLineScale();
        velocityFrameCoordinateAxes.GetComponent<DrawAxes>().CalculateLineScale();
    }

    private void UpdateFrameAxes(bool hill)
    {
        var (position, velocity) = OrbitState.RelativeToParent(MessageList.CurrentMessage,
            spacecraftIndex, spacecraftParentBodyIndex);

        // RelativeFrame stores the frame axes as rows in Basilisk inertial coordinates.
        var axes = math.transpose(OrbitVectorMath.RelativeFrame(position, velocity, hill));
        Vector3 first = (float3)OrbitVectorMath.TransformFromBSKCStoUnity(axes.c0);
        Vector3 second = (float3)OrbitVectorMath.TransformFromBSKCStoUnity(axes.c1);
        Vector3 third = (float3)OrbitVectorMath.TransformFromBSKCStoUnity(axes.c2);
        if (hill)
        {
            // Ellipsoid HUDs also read these axes when the frame itself is hidden.
            hillFrameAxes.Clear();
            hillFrameAxes.Add(first);
            hillFrameAxes.Add(second);
            hillFrameAxes.Add(third);
        }
        var display = hill ? hillFrameCoordinateAxes : velocityFrameCoordinateAxes;
        display.GetComponent<DrawAxes>().ChangeAxes(first, second, third);
    }

    private void AddInstruments(){
        if (MessageList.FirstMessage.Spacecraft[spacecraftIndex].CSS.Count>0) {
            CreateCoarseSunSensorsHUD();
        }
        if (MessageList.FirstMessage.Spacecraft[spacecraftIndex].GenericSensors.Count>0){
            CreateGenericSensorsHUD();
        }
        if (MessageList.FirstMessage.Spacecraft[spacecraftIndex].Transceivers.Count>0){
            CreateTransceiversHUD();
        }
    }

    private void CreateCoarseSunSensorsHUD(){
        bool coverageOn = false; //default behavior
        bool boresightOn = false; //default behavior
        bool labelsOn = false; //default behavior
        if (myGUIInstrumentSettings != null){
            if (myGUIInstrumentSettings.ViewCSSCoverage==1){
                coverageOn = true;
            }
            if (myGUIInstrumentSettings.ViewCSSBoresight==1){
                boresightOn = true;
            }
            if(myGUIInstrumentSettings.ShowCSSLabels == 1){
                labelsOn = true;
                if (MessageList.CurrentMessage.Spacecraft.Count<=1){
                    VizardGUISettings.ShowCSSLabels = true;
                }
            }
        }
        //Build and add the CSS heads up displays
        int cssCount = MessageList.FirstMessage.Spacecraft[spacecraftIndex].CSS.Count;
        if (cssCount >0){
            string HUDtype = "CSSGroup";
            GameObject cssGroup = new GameObject
            {
                name = HUDtype
            };
            cssGroup.transform.SetParent(transform);
            cssGroup.transform.localScale = Vector3.one;
            HUDcontainers[HUDtype] = cssGroup;

            bool allCSSPositionsZeroed = CSSUtilities.CheckAllCSSPositionsZero(spacecraftIndex);

            for (int i = 0; i < cssCount; i++){
                var mount = MessageList.FirstMessage.Spacecraft[spacecraftIndex].CSS[i];
                if (SkipInvalidMount(HudGeometry.ValidMount(mount.Position, mount.NormalVector), "sun sensor", i)) continue;
                GameObject cssHUDUnit = Instantiate(Resources.Load("Prefabs/SpacecraftHUD/CoarseSunSensorHUD")as GameObject, cssGroup.transform, true);
                cssHUDUnit.GetComponent<CSSHUDMethods>().InitializeCSSHUDUnit(spacecraftIndex, i, meshDimension, boresightOn, coverageOn, allCSSPositionsZeroed);
                cssHUDUnit.name = "CSS_HUD_"+i;

                string cssName = "CSS "+i;
                Vector2 cssScreenOffset = new Vector2(10,-10);
                GameObject cssLabel=LabelMaker.CreateLabel(cssName, spacecraftName, cssHUDUnit.transform.GetChild(1).GetChild(0).GetChild(0).gameObject, cssScreenOffset, "CoarseSunSensors");
                RegisterLabel(cssLabel);
                cssHUDUnit.GetComponent<CSSHUDMethods>().cssLabel = cssLabel;
                if ((!labelsOn)||(!boresightOn)){
                    cssLabel.SetActive(false);
                }
            }
	
            if (cssGroup.transform.childCount == 0) return;
            VizardGUISettings.PanelViewMgr.AddHUDToggle(spacecraftName, "Coarse Sun Sensors", "Coverage", cssGroup, false, coverageOn, parentSpacecraftName);
            VizardGUISettings.PanelViewMgr.AddHUDToggle(spacecraftName, "Coarse Sun Sensors", "Boresight", cssGroup, false, boresightOn, parentSpacecraftName);
        }
    }

    private void CreateGenericSensorsHUD()
    {
        bool labelsOn = false; //default behavior
        if ((myGUIInstrumentSettings != null)&& (myGUIInstrumentSettings.ShowGenericSensorLabels == 1)){
            labelsOn = true;
            if (MessageList.CurrentMessage.Spacecraft.Count<=1){
                VizardGUISettings.ShowGenericSensorLabels = true;
            }
        }
        int gsCount = MessageList.FirstMessage.Spacecraft[spacecraftIndex].GenericSensors.Count;
        if (gsCount>0){
            string HUDtype = "GSGroup";
            GameObject gsGroup = new GameObject
            {
                name = HUDtype
            };
            gsGroup.transform.SetParent(transform);
            gsGroup.transform.localScale = new Vector3(1f,1f,1f);
            HUDcontainers[HUDtype] = gsGroup;

            for (int i = 0; i < gsCount; i++){
                GameObject gsHUDUnit = Instantiate(Resources.Load("Prefabs/SpacecraftHUD/GenericSensorHUD")as GameObject, gsGroup.transform, true);
                var sensor = gsHUDUnit.GetComponent<GenericSensorHUDMethods>();
                if (sensor.InitializeGenericSensorHUDUnit(spacecraftIndex, i, meshDimension, labelsOn) == null)
                    Destroy(gsHUDUnit);
            }

            VizardGUISettings.PanelViewMgr.AddHUDToggle(spacecraftName, "Generic Sensors", "HUD", gsGroup, false, true, parentSpacecraftName);
        }
    }

    private void CreateTransceiversHUD(){
        bool labelsOn = false; //default behavior
        bool frustumOn = false; //default behavior;
        if (myGUIInstrumentSettings != null){
            if(myGUIInstrumentSettings.ShowTransceiverLabels == 1){
                labelsOn = true;
                if (MessageList.CurrentMessage.Spacecraft.Count<=1){
                    VizardGUISettings.ShowTransceiverLabels = true;
                }
            }
            if(myGUIInstrumentSettings.ShowTransceiverFrustum == 1){
                frustumOn = true;
            }
        }

        int txCount = MessageList.FirstMessage.Spacecraft[spacecraftIndex].Transceivers.Count;
        if (txCount>0)
        {
            string HUDtype = "TransceiverGroup";
            GameObject txGroup = new GameObject
            {
                name = HUDtype
            };
            txGroup.transform.SetParent(transform);
            txGroup.transform.localScale = new Vector3(1f,1f,1f);
            HUDcontainers[HUDtype] = txGroup;

            for (int i = 0; i < txCount; i++){
                //VizProtobufferMessage.VizMessage.Types.Transceiver txMsg = TransceiverUtilities.getTransceiverMsg(spacecraftIndex,i);
                var mount = MessageList.FirstMessage.Spacecraft[spacecraftIndex].Transceivers[i];
                if (SkipInvalidMount(HudGeometry.ValidMount(mount.Position, mount.NormalVector), "transceiver", i)) continue;
                GameObject txHUDUnit = Instantiate(Resources.Load("Prefabs/SpacecraftHUD/TransceiverHUD")as GameObject, txGroup.transform, true);
                GameObject txLabel = txHUDUnit.GetComponent<TransceiverHUDMethods>().InitializeTransceiverHUDUnit(spacecraftIndex, spacecraftName, i, meshDimension, frustumOn,labelsOn);

                RegisterLabel(txLabel);
            }

            if (txGroup.transform.childCount == 0) return;
            VizardGUISettings.PanelViewMgr.AddHUDToggle(spacecraftName, "Transceivers", "Comm", txGroup, false, true, parentSpacecraftName);
            VizardGUISettings.PanelViewMgr.AddHUDToggle(spacecraftName, "Transceivers", "Frustum", txGroup, false, frustumOn, parentSpacecraftName);
        }
    }

    private void AddLights(){
        LightPanelMethods lightsPanel = VizardGUISettings.PanelViewMgr.lightPanel.GetComponent<LightPanelMethods>();
        VizMessage.Types.Spacecraft scMsg = MessageList.FirstMessage.Spacecraft[spacecraftIndex];
        int lightCount = scMsg.Lights.Count;
        if (lightCount>0){
            for (int i = 0; i < lightCount; i++){
                VizProtobufferMessage.VizMessage.Types.Light lightMsg = scMsg.Lights[i];
                if (SkipInvalidMount(HudGeometry.ValidMount(lightMsg.Position, lightMsg.NormalVector), "light", i)) continue;
                lightsPanel.AddLightFromMessage(lightMsg, this.gameObject, spacecraftIndex, i);
            }
        }
    }

    private void AddEllipsoids()
    {
        var shapes = MessageList.FirstMessage.Spacecraft[spacecraftIndex].Ellipsoids;
        hasEllipsoids = shapes.Count != 0;
        if (!hasEllipsoids) return;

        // Any shape can switch to lit during playback. Prepare shell lighting once for this set.
        VizardGUISettings.SetShellLighting(true);
        var prefab = Resources.Load<EllipsoidHUDMethods>("Prefabs/SpacecraftHUD/EllipsoidHUD");
        for (int i = 0; i < shapes.Count; i++)
        {
            var shape = shapes[i];
            Instantiate(prefab).InitializeEllipsoid(i, gameObject, spacecraftIndex, shape.ShowGridLines, shape.Unlit);
        }
    }

    private void AddMultiShapes()
    {
        bool labelsOn = false; //default behavior
        if ((myGUIInstrumentSettings != null) &&(myGUIInstrumentSettings.ShowMultiShapeLabels == 1)){
            labelsOn = true;
            if (MessageList.CurrentMessage.Spacecraft.Count<=1){
                VizardGUISettings.ShowMSMLabels = true;
            }
            
        }
		
        VizMessage myMsg = MessageList.FirstMessage;
        int msmCount = myMsg.Spacecraft[spacecraftIndex].MultiShapes.Count;
        if (msmCount > 0)
        {
            string HUDtype = "MultiShapes";
            GameObject msmGroup = new GameObject
            {
                name = HUDtype
            };
            msmGroup.transform.SetParent(transform);
            msmGroup.transform.localScale = Vector3.one;
            HUDcontainers[HUDtype] = msmGroup;
            
            for (int i = 0; i < msmCount; i++)
            {
                GameObject newMSM =
                    Instantiate(Resources.Load("Prefabs/SpacecraftHUD/MultiShapeHUD") as GameObject);
                newMSM.GetComponent<MultiShapeHUDMethods>().InitializeMSM(i, msmGroup, spacecraftIndex);
                VizardGUISettings.SetShellLighting(true);
				
                newMSM.name = "MultiShape " + i;
                GameObject msmLabel = LabelMaker.CreateLabel("MSM "+i, spacecraftName,
                    newMSM.transform.GetChild(0).gameObject, Vector2.zero, "MultiShapes");
                newMSM.GetComponent<MultiShapeHUDMethods>().SetLabelAndLabelState(msmLabel, labelsOn);
            }
			
            VizardGUISettings.PanelViewMgr.AddHUDToggle(spacecraftName, "MultiShapes", "", msmGroup, false, true, parentSpacecraftName);
        }
    }

    public void ReplaceSpacecraftModelAndUpdate(GameObject modelToUse)
    {
        inLoad = false;
        needRemoteModel = false;
        FinalizeAppliedModel(modelToUse);
        CalculateMeshDimension();
        UpdateClickableCollider();
        UpdateAntennaCollider();
        ApplyCurrentEmissionSetting();
        // A model can finish loading after the spacecraft has switched to a sprite.
        spacecraftModel.SetActive(!spriteWasOnLastFrame);
    }

    private void UpdateAntennaCollider()
    {
        // Unit model bounds are stored in spacecraft coordinates, in meters.
        antennaCollider.transform.localPosition = meshCenter;
        antennaCollider.GetComponent<SphereCollider>().radius = minDimension/2f;
    }

    public void ApplyCurrentEmissionSetting()
    {
        float value = (float)PersistentUserSettings.persistentSettingsFromLastSave.SpacecraftShadowBrightness;
        // Include hidden parts so changing the slider in sprite view also affects the next close-up.
        foreach (var renderer in ModelRenderers)
        {
            if (!renderer || renderer.CompareTag("ReflectiveSolarPanel")) continue;
            foreach (var material in renderer.materials)
                if (material) SetShadowBrightness(material, value);
        }
    }

    internal static void SetShadowBrightness(Material material, float value)
    {
        // The thermal blanket already uses the shadow-aware forward pass. For imported
        // surfaces, switch only the instance and return to its original shader at zero.
        bool active = material.HasProperty("_ShadowBrightness");
        if (!active)
        {
            string key = material.shader.name switch
            {
                "Standard" => "StandardMetallic",
                "Standard (Specular setup)" => "StandardSpecular",
                "glTF/PbrMetallicRoughness" => "GltfMetallic",
                "glTF/PbrSpecularGlossiness" => "GltfSpecular",
                _ => null
            };
            if (key == null) return;
            if (material.HasProperty("emissiveFactor") && material.IsKeywordEnabled("_EMISSION")) return;
            if (MTLLoader.HasAuthoredEmission(material)) return;
            // OBJ's legacy Ka approximation must not light the sunlit side either.
            if (material.HasProperty("_EmissionColor")) material.DisableKeyword("_EMISSION");
            if (value <= 0) return;
            var shader = Resources.Load<Shader>("Materials/Spacecraft/Shadow" + key);
            if (!shader || !shader.isSupported) return;
            SwitchShader(material, shader);
        }
        material.SetFloat("_ShadowBrightness", Mathf.Clamp01(value));
        if (value > 0) return;
        string original = material.GetTag("VizardSource", false);
        if (original.Length > 0) SwitchShader(material, Shader.Find(original));
    }

    private static void SwitchShader(Material material, Shader shader)
    {
        // Unity resets custom render queues when changing shaders. Keep alpha mode,
        // PBR maps and texture transform keywords, including those set at runtime.
        int queue = material.rawRenderQueue; // -1 keeps the shader's automatic queue.
        var keywords = material.shaderKeywords;
        material.shader = shader;
        material.shaderKeywords = keywords;
        material.renderQueue = queue;
    }

    public bool GetSpriteOnLastFrame(){
        return spriteWasOnLastFrame;
    }

    private void ApplyModelKeySetting(string key)
    {
        string keyToTry = key.ToLower();
        if (SpacecraftStateUtilities.SpacecraftModels.TryGetValue(keyToTry, out var modelInfo))
        {
            needRemoteModel = false;
            useLocalModel = true;

            //Model is in resource folder
            GameObject newModel =
                Instantiate(Resources.Load(modelInfo[0]) as GameObject);
            ReplaceSpacecraftModelAndUpdate(newModel);
        }else
        {
            needRemoteModel = true;
            useLocalModel = false;
            if (GoodEnoughAddressables.AllRemoteCatalogsLoaded)
            {
                inLoad = true;
				
                if (CelestialBodyStateUtilities.RemoteModelKeyValid(modelKey)){
                    VizardGUISettings.AddRemoteAssetLoadToList(modelKey);
                    modelHandle = Addressables.LoadAssetAsync<GameObject>(modelKey);
                    modelHandle.Completed += ModelHandleLoaded;
                }
                else
                {
                    string errMsg = $"Spacecraft model key: {modelKey} not found in Addressables bundles.";
                    VizardGUISettings.UpdateErrorMessages(errMsg);
                }
            }
        }
    }

    private void ModelHandleLoaded(AsyncOperationHandle<GameObject> operation)
    {
        if (operation.Status == AsyncOperationStatus.Succeeded)
        {
            GameObject newModel = Instantiate(operation.Result); 
            VizardGUISettings.PopRemoteAssetLoadFromList(modelKey, true);
            ChangeLayerOfAllChildren(newModel.transform, 11);
            ReplaceSpacecraftModelAndUpdate(newModel);
        }
        else
        {
            VizardGUISettings.PopRemoteAssetLoadFromList(modelKey, false);
        }

        inLoad = false;
    }

    private void ChangeLayerOfAllChildren(Transform child, int layerNumber)
    {
        child.gameObject.layer = layerNumber;
        foreach (Transform grandchild in child)
        {
            ChangeLayerOfAllChildren(grandchild, layerNumber);
        }
    }

    internal void PrepareModelForReflections()
    {
        // The camera owns the only capture, even for prefabs with probes on inactive panels.
        modelRenderers = null;
        foreach (var probe in spacecraftModel.GetComponentsInChildren<ReflectionProbe>(true))
            probe.enabled = false;
    }

    private void FinalizeAppliedModel(GameObject newModel)
    {
        if (!newModel.GetComponent<ModelBounds>())
        {
            ModelBounds myBounds = newModel.AddComponent<ModelBounds>();
            myBounds.SetupUnitBoundsForModel(newModel);
            myBounds.SetupModelBoundsWithModel(myBounds.useBoxCollider, newModel);
        }
        GameObject oldModel = spacecraftModel;
        Quaternion incomingRotation = newModel.transform.localRotation;
        Vector3 incomingPosition = newModel.transform.localPosition;
        Vector3 incomingScale = newModel.transform.localScale;
        newModel.transform.SetParent(transform);
        newModel.transform.SetSiblingIndex(0);
	
        spacecraftModel = newModel;
        PrepareModelForReflections();
        spacecraftModel.transform.localPosition = incomingPosition;
        spacecraftModel.transform.localRotation = incomingRotation;
        spacecraftModel.transform.localScale = incomingScale;

        Destroy(oldModel);
    }

    public void SetDefaultModel(VizMessage.Types.CustomModel newSettings){
        myModelSettings = newSettings;
    }

    public VizProtobufferMessage.VizMessage.Types.CustomModel GetDefaultModel(){
        return myModelSettings;
    }
	
    private void OnDisable() => NameLabel?.Release();

    private void OnDestroy()
    {
        appearance?.Release();
        if (modelHandle.IsValid())
        {
            Addressables.Release(modelHandle);
        }
    }

    private Texture2D LoadAndApplyLogoTexture(string texturePath)
    {
        Texture2D customLogo = CameraMessageUtilities.LoadTextureImage(texturePath);
        if (customLogo != null)
        {
            if ((customLogo.width == 8) && (customLogo.height == 8))
            {
                string errMsg = $"Custom texture {texturePath} could not be applied. Textures must be 16384 pixels x 16384 pixels or less.";
                VizardGUISettings.UpdateErrorMessages(errMsg);
            }else{
                foreach (Transform child in spacecraftModel.transform)
                {
                    if (child.name.Contains("Decal_"))
                    {
                        child.GetComponent<MeshRenderer>().material.SetTexture("_MainTex", customLogo);
                    }
                }
            }
        }

        return customLogo;
    }

    public void UpdateDefaultSprite(string spriteSetting)
    {
        if (usingDefaultSprite && !userSprite)
        {
            appearance?.Restore();
            appearance = null;
            VizardGUISettings.ApplySpriteSettingString(spriteSetting, spacecraftSprite);
        }
    }

    private void SetSpacecraftSpecificSprite(string spriteSettings, Texture2D logo = null)
    {
        if (!string.IsNullOrEmpty(spriteSettings))
        {
            VizardGUISettings.ApplySpriteSettingString(spriteSettings, spacecraftSprite);
            usingDefaultSprite = false;
        }
        else if (useLocalModel && logo != null)
        {
            SpriteRenderer.sprite = Sprite.Create(logo, new Rect(0, 0, logo.width, logo.height),
                new Vector2(0.5f, 0.5f));
            usingDefaultSprite = false;
        }
    }

    // Desktop picking and label placement use the same outer edge, including the shader stroke.
    private float SpriteRadius => CurrentSpriteSize * SpriteSizing.PointsPerStep * 0.5f + (appearance?.Outline ?? 0f);

    internal bool HitSprite(Camera camera, Vector2 pointer, out float distanceSquared, out float depth, out bool direct)
    {
        distanceSquared = depth = 0;
        direct = false;
        if (!spriteWasOnLastFrame || !spacecraftSprite || !spacecraftSprite.activeInHierarchy ||
            (camera.cullingMask & (1 << spacecraftSprite.layer)) == 0) return false;
        var marker = SpriteRenderer;
        if (!marker || !marker.enabled || !marker.sprite || marker.forceRenderingOff || marker.color.a == 0) return false;
        if (appearance?.Applied is { } style && style.FillColor[3] == 0 &&
            (style.EdgeColor[3] == 0 || style.EdgeWidth == 0)) return false;
        var center = camera.WorldToScreenPoint(marker.transform.position);
        depth = center.z;
        if (depth < camera.nearClipPlane || depth > camera.farClipPlane) return false;
        Vector2 delta = pointer - (Vector2)center;
        distanceSquared = delta.sqrMagnitude;
        const float minimumDiameter = 12f; // [display points]
        float scale = SpriteSizing.DisplayScale;
        float radius = SpriteRadius * scale;
        if (Mathf.Abs(delta.x) <= radius && Mathf.Abs(delta.y) <= radius)
        {
            // Styled primitives share a quad. Preserve the actual shape for direct hits.
            bool circle = appearance?.IsCircle ?? marker.sprite.name == "circle_primitive";
            direct = !circle || distanceSquared <= radius * radius;
            if (direct) return true;
        }
        float minimumRadius = 0.5f * minimumDiameter * scale;
        return distanceSquared <= minimumRadius * minimumRadius && camera.pixelRect.Contains(center);
    }

    // Project the cached model box once per visible name. A fixed offset from the
    // spacecraft origin puts the name inside the model at larger display scales.
    internal float ModelNameY(Camera camera, float originY, float offset)
    {
        if (spriteWasOnLastFrame || CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
            return originY + offset;

        var clip = camera.projectionMatrix * camera.worldToCameraMatrix * transform.localToWorldMatrix;
        float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
        for (int i = 0; i < 8; ++i)
        {
            var corner = meshCenter + new Vector3(
                (i & 1) == 0 ? -meshExtents.x : meshExtents.x,
                (i & 2) == 0 ? -meshExtents.y : meshExtents.y,
                (i & 4) == 0 ? -meshExtents.z : meshExtents.z);
            var point = clip * new Vector4(corner.x, corner.y, corner.z, 1);
            if (point.w <= 0) return originY + offset;
            float y = point.y / point.w;
            bottom = Mathf.Min(bottom, y);
            top = Mathf.Max(top, y);
        }

        Rect view = camera.pixelRect;
        float below = view.center.y + bottom * view.height * .5f + offset;
        if (below >= view.yMin - offset) return below;
        // A model near the lower edge can have room for its label above it.
        float above = view.center.y + top * view.height * .5f - offset;
        return above <= view.yMax + offset ? above : originY + offset;
    }

    internal void ScaleSprite(Camera camera, float parentScale)
    {
        // Imported logos, icons and primitive textures have different pixels-per-unit values.
        var target = SpriteRenderer;
        if (!target || !target.sprite || parentScale <= 0) return;
        if (target.sprite != measuredSprite)
        {
            measuredSprite = target.sprite;
            var bounds = measuredSprite.bounds.size;
            spriteSpan = Mathf.Max(bounds.x, bounds.y);
        }
        float scale = SpriteSizing.DisplayScale;
        float diameter = CurrentSpriteSize * SpriteSizing.PointsPerStep;
        float worldScale = SpriteSizing.WorldScale(camera, target.transform.position, spriteSpan, diameter * scale);
        target.transform.localScale = Vector3.one * (worldScale / parentScale);
        if (NameLabel != null)
            originalNameOffset = new Vector2(15, -15 - SpriteRadius * scale);
    }

    private bool IsBelowApparentSizeThreshold()
    {
        float distance = Vector3.Distance(transform.position, cameraToUse.transform.position);
        return meshDimension * CelestialBodyStateUtilities.SpacecraftLocalViewScale * 2f / distance
            < VizardGUISettings.SpacecraftApparentSizeThreshold;
    }

    private void UpdateSprite(bool beyondThreshold, float scaleToUse)
    {
        // An effector can run first. Inherit only the parent's automatic size decision
        // and read the explicit override from the current sample in either update order.
        bool displayEnabled = !DataManager.InNoDisplayMode;
        automaticSprite = displayEnabled && VizardGUISettings.ShowSpritesForSpacecraft &&
                          (beyondThreshold || IsBelowApparentSizeThreshold());
        int ownerIndex = isEffector ? parentSpacecraftIndex : spacecraftIndex;
        bool turnSpriteOnThisFrame = automaticSprite || (displayEnabled && !DataManager.UseVR &&
            MessageList.CurrentMessage.Spacecraft[ownerIndex].AlwaysShowAsSprite);
        if (turnSpriteOnThisFrame != spriteWasOnLastFrame){
            BroadcastMessage("ConfigureHUDForSpriteMode", turnSpriteOnThisFrame, SendMessageOptions.DontRequireReceiver);
            spacecraftModel.SetActive(!turnSpriteOnThisFrame);
            spacecraftSprite.SetActive(turnSpriteOnThisFrame&&(!isEffector));
        }

        if (turnSpriteOnThisFrame && !isEffector)
        {
            RefreshSpriteStyle();
            ScaleSprite(cameraToUse, scaleToUse);
        }
        else if (spriteWasOnLastFrame && NameLabel != null)
        {
            originalNameOffset = new Vector2(15, -15);
        }
        spriteWasOnLastFrame = turnSpriteOnThisFrame;
    }

    private void UpdateHillFrame()
    {
        if (SpacecraftStateUtilities.SpacecraftMsgOnly)
        {
            hillFrameCoordinateAxes.SetActive(false);
            return;
        }
#if VIZARD_OPENXR
		bool frameShouldBeOn = VizardGUISettings.ShowHillFrame;
#else
        bool frameShouldBeOn = VizardGUISettings.ShowHillFrame&&(spacecraftName == MainCameraUtilities.CameraTargetName);
#endif
        // The number of ellipsoids belongs to the setup. The reference
        // frame of each ellipsoid can change on any sample or seek.
        bool needsAxes = DataManager.UseVR || frameShouldBeOn;
        if (hasEllipsoids && !needsAxes)
        {
            var ellipsoids = MessageList.CurrentMessage.Spacecraft[spacecraftIndex].Ellipsoids;
            for (int i = 0; !needsAxes && i < ellipsoids.Count; i++)
                needsAxes = ellipsoids[i].UseBodyFrame != 1;
        }
        if (needsAxes)
        {
            UpdateFrameAxes(hill: true);
        }
        hillFrameCoordinateAxes.SetActive(frameShouldBeOn);
    }

    private void UpdateVelocityFrame()
    {
        if (SpacecraftStateUtilities.SpacecraftMsgOnly)
        {
            velocityFrameCoordinateAxes.SetActive(false);
            return;
        }
#if VIZARD_OPENXR
		bool frameShouldBeOn = VizardGUISettings.ShowVelocityFrame;
#else
        bool frameShouldBeOn = VizardGUISettings.ShowVelocityFrame&&(spacecraftName == MainCameraUtilities.CameraTargetName);
#endif
        if ((frameShouldBeOn))
        {
            UpdateFrameAxes(hill: false);
        }
        velocityFrameCoordinateAxes.SetActive(frameShouldBeOn);
    }

    public void UpdateThrusterGeometry()
    {
        ThrusterHUDMethods[] allThrusters = GetComponentsInChildren<ThrusterHUDMethods>();
        foreach (ThrusterHUDMethods thrusterMethods in allThrusters)
        {
            thrusterMethods.UpdateThrusterGeometryCone();
        }
    }
	
    public double GetRatioProjectionToTrueDistanceFromCam()
    {
        return ratioProjectionToTrueDistanceFromCam;
    }

    private void CheckForEclipsed()
    {
        int eclipseLayerMask = (1 << 9); 
        Vector3 direction = new Vector3(1,0,0); //This is toward the direction the no-sun direction light is coming from.
        Vector3 origin = transform.position;
        if (CelestialBodyStateUtilities.SunMsgAvailable)
        {
            direction = CelestialBodyStateUtilities.SunTransform.position - origin;
        }
		
        if (Physics.Raycast(origin,direction, out var hit, MainCameraUtilities.MainCamera.farClipPlane, eclipseLayerMask))
        {
            GameObject hitObject = hit.collider.gameObject.transform.parent.gameObject;
            if (!hitObject.CompareTag("Sun"))
            {
                if (spacecraftModel.layer == 11)
                {
                    SetLayerAllChildren(spacecraftModel.transform, 7);
                }
            }
            else
            {
                if (spacecraftModel.layer == 7)
                {
                    SetLayerAllChildren(spacecraftModel.transform, 11);
                }
            }
        }
        else
        {
            if (spacecraftModel.layer == 7)
            {
                SetLayerAllChildren(spacecraftModel.transform, 11);
            }
        }
    }
	
    void SetLayerAllChildren(Transform root, int layer)
    {
        var children = root.GetComponentsInChildren<Transform>(includeInactive: true);
        foreach (var child in children)
        {
            child.gameObject.layer = layer;
        }
    }

    // The middle axis ignores both a thin panel's thickness and a long boom's length.
    // Keep the minimum dimension for physical colliders.
    internal float ViewDimension
    {
        get
        {
            if (!spacecraftModel || !spacecraftModel.TryGetComponent<ModelBounds>(out var bounds))
                return minDimension;

            var half = bounds.unitModelExtents;
            return 2f * Mathf.Clamp(half.z, Mathf.Min(half.x, half.y), Mathf.Max(half.x, half.y));
        }
    }

    public float GetMeshOffsetForMainCamera()
    {
        float dimension = ViewDimension; // [m]
        return dimension > 0 && dimension < 1 ? meshDimension / dimension : meshDimension;
    }

    public int GetParentSpacecraftIndex()
    {
        return parentSpacecraftIndex;
    }

    public GameObject GetHUDContainer(string HUDtype)
    {
        if (HUDcontainers.ContainsKey(HUDtype))
        {
            return HUDcontainers[HUDtype];
        }
        return null;
    }

}
