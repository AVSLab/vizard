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
using System.IO;
using UnityEngine;
using VizProtobufferMessage;
using UnityEngine.AddressableAssets;
using UnityEngine.Rendering.PostProcessing;
using UnityEngine.ResourceManagement.AsyncOperations;
/// <summary>
/// Controls the attached instrument camera and takes
/// images for screenshots or for streaming on command.
/// </summary>
public class InstrumentCameraMethods : MonoBehaviour {
	
	public long cameraID;
	public GameObject myAttachedBody;
	public SecondaryCameraHUDMethods secondaryCameraHUD;

	public float fov;
	public int reqWidth;
	public int reqHeight;

	private Vector3 cameraPosition;
	private Quaternion cameraOrientation;

	private double renderRate;
	private VizMessage.Types.TimeStamp lastScheduledSample;

	public Camera myCamera;
	public GameObject myPanelTexture;
	public GameObject myOutputTexture;
	public bool usingCustomSkyboxForCamera;

	private AsyncOperationHandle<Material> skyboxHandle;
	private bool skyboxApplied;
	// A completed handle can still be waiting for its main-thread callback.
	internal bool SkyboxReady => takeDepthImage || !skyboxHandle.IsValid() || skyboxApplied;
	private string skyboxSetting;
	private Material importedSkybox;
	private Texture2D importedTexture;

	public PostProcessVolume postProcessVolume;
	private DepthOfField dof;
	public PostProcessResources postProcessResources;
	private bool updateConfig;
	private VizMessage.Types.CameraConfig appliedConfig;
	private float scLocalScaleInUse = 1f;

	private bool takeDepthImage;
	private float nearClipPlane = 0.1f;
	private float farClipPlane = 100.0f;
	private bool isInstrumentCamera;
	private bool firstUpdate = true;

	public bool isTestCamera;
	public bool takeTestImage;

	void Awake()
	{
		secondaryCameraHUD = GetComponent<SecondaryCameraHUDMethods>();
		MainCameraUtilities.SecondaryCameras.Add(myCamera);
		if (isTestCamera)
		{
			reqWidth = 128;
			reqHeight = 128;
			farClipPlane = 10f;
			takeDepthImage = true;
			isInstrumentCamera = true;
		}
		
	}

	// Main camera zoom can change all secondary cameras between Update and a
	// manual capture. Apply the instrument's physical range at render time.
	private void OnPreCull()
	{
		if (!isInstrumentCamera) return;
		if (takeDepthImage)
		{
			CameraMessageUtilities.SetDepthClippingPlanes(myCamera, nearClipPlane, farClipPlane);
		}
		else
		{
			CameraMessageUtilities.SetLocalColorClippingPlanes(myCamera);
			colorProjection.Apply(transform, depth: false);
		}
	}

	private readonly InstrumentSceneProjection colorProjection = new InstrumentSceneProjection();
	private void OnPostRender() => colorProjection.RestoreDisplay();
	private void OnDisable() => colorProjection.RestoreDisplay();

	void Update()
	{
		if (isInstrumentCamera) //otherwise is being used as AdjustModelPanel's camera and does not require update
		{
			if (firstUpdate&&DataManager.UseVR)
			{
				RectTransform myPanelTextureParent = myPanelTexture.transform.parent.GetComponent<RectTransform>();
				Vector3 panelPosition = myPanelTextureParent.localPosition;
				panelPosition.z = 12f;
				myPanelTextureParent.localPosition = panelPosition;

				RectTransform camImage = myPanelTexture.GetComponent<RectTransform>();
				Vector3 imagePos = camImage.localPosition;
				imagePos.z = -1f;
				camImage.localPosition = imagePos;
				firstUpdate = false;
			}

			if (!isTestCamera)
			{
				var setup = MessageList.GetPlaybackCameraSettings(cameraID);
				var config = setup ?? CameraMessageUtilities.GetCurrentCameraMessage(cameraID);
				if (config != null && config != appliedConfig && (setup != null || config.UpdateCameraParameters))
				{
					ConfigureInstrumentCamera(config);
				}
			}

			if (takeTestImage)
			{

				CaptureImageFromOutputTexture(true, true); //Time to take a picture
				takeTestImage = false;
			}

			if (!DataManager.InNoDisplayMode && renderRate > 0 &&
			    ScheduleImage(MessageList.CurrentMessage.CurrentTime, renderRate))
				CaptureImageFromOutputTexture(true);
		}
	}

	// The same sample can remain selected for many render frames. A new
	// run can reuse both the elapsed time and frame number, but not the
	// timestamp object. Retain only the timestamp, never the scene payload.
	internal bool ScheduleImage(VizMessage.Types.TimeStamp sample, double interval)
	{
		if (ReferenceEquals(lastScheduledSample, sample)) return false;
		bool due = sample != null && interval > 0 && sample.SimTimeElapsed % interval == 0;
		if (due && !takeDepthImage && !DataManager.IsLiveSim && VizardGUISettings.PlaybackManager &&
		    !VizardGUISettings.PlaybackManager.ReadyForScheduledImage(sample))
		{
			// Retry this visit after the selected atmosphere is ready.
			lastScheduledSample = null;
			return false;
		}
		lastScheduledSample = sample;
		return due;
	}

	public byte[] CaptureImageFromOutputTexture(bool saveToFile, bool isDepthTestImage = false)
	{
		myOutputTexture.SetActive(true);
		myPanelTexture.SetActive(false);
		try
		{
			var output = myOutputTexture.GetComponent<CameraViewImageMethods>();
			output.CommandSourceCamera();
			if (!saveToFile) return output.RenderImage();
			output.CaptureScreenshot(myCamera.name, "none", isDepthTestImage);
			return null;
		}
		finally
		{
			myPanelTexture.SetActive(true);
			myOutputTexture.SetActive(false);
			myPanelTexture.GetComponent<CameraViewImageMethods>().CommandSourceCamera();
		}
	}

	public void ConfigureInstrumentCamera(VizProtobufferMessage.VizMessage.Types.CameraConfig thisConfigMessage){
		if (thisConfigMessage != null)
		{
			if (!isInstrumentCamera) myCamera.gameObject.AddComponent<SpacecraftCameraShadows>();
			isInstrumentCamera = true;
			cameraID = thisConfigMessage.CameraID;

			transform.gameObject.name = "InstrumentCamera" + cameraID;
			//Set the camera field of view to what was requested, not sure this will end up doing anything if you are using sensor size and focal length, it may be overwritten.
			fov = (float) thisConfigMessage.FieldOfView;
			if (fov < 0.0001)
			{
				fov = 0.0001f;
				Debug.Log("Camera is limited by the visualization's code to a minimum FOV of 0.0001 degrees.");
			}
			else if (fov >= 180)
			{
				fov = 179;
				Debug.Log("Camera is limited by the visualization's code to a maximum FOV of 179.999 degrees.");
			}

			myCamera.fieldOfView = fov;

			int previousWidth = reqWidth, previousHeight = reqHeight;
			(reqWidth, reqHeight) = CameraMessageUtilities.OutputResolution(thisConfigMessage);

			if (myOutputTexture && (previousWidth != reqWidth || previousHeight != reqHeight))
				myOutputTexture.GetComponent<CameraViewImageMethods>().ResizeOutput(reqWidth, reqHeight);

			// The scaled parent converts this mount offset from meters into Unity units.
			cameraPosition = new Vector3((float) thisConfigMessage.CameraPosB[1],
				(float) thisConfigMessage.CameraPosB[2], (float) -thisConfigMessage.CameraPosB[0]);
			//Camera orientation provided in MRP, convert to quaternion in left-handed unity frame
			double[] providedCameraMRP = new double[] {thisConfigMessage.CameraDirB[0],
				thisConfigMessage.CameraDirB[1], thisConfigMessage.CameraDirB[2]};
			
			cameraOrientation = OrbitVectorMath.ConvertRightHandedMRPtoLeftHandedQuaternion(providedCameraMRP);

			renderRate = thisConfigMessage.RenderRate;
			if (skyboxSetting != thisConfigMessage.Skybox)
				ApplySkyboxSetting(thisConfigMessage.Skybox);

			VizardGUISettings.SetSecondaryCameraLayerMask(myCamera, thisConfigMessage.ShowHUDElementsInImage==1);
			PositionCameraRelativeToSpacecraft(thisConfigMessage.ParentName);
			
			if (thisConfigMessage.PostProcessingOn == 1 && thisConfigMessage.RenderMode != 1)
			{
				ApplyPostProcessingSettings(thisConfigMessage);
			}
			else if (postProcessVolume && postProcessVolume.enabled)
			{
				postProcessVolume.enabled = false;
				myCamera.GetComponent<PostProcessLayer>().enabled = false;
			}

			ApplyDepthModeSettings(thisConfigMessage);
			appliedConfig = thisConfigMessage;
		}
	}

	private void ApplySkyboxSetting(string skyboxPath)
	{
		ReleaseSkybox();
		skyboxSetting = skyboxPath;
		usingCustomSkyboxForCamera = skyboxPath.Length != 0;
		if (skyboxPath.Equals("black", System.StringComparison.OrdinalIgnoreCase))
		{
			myCamera.clearFlags = CameraClearFlags.SolidColor;
			myCamera.backgroundColor = Color.black;
			return;
		}

		myCamera.clearFlags = CameraClearFlags.Skybox;
		var sky = myCamera.GetComponent<Skybox>();
		sky.material = Resources.Load<Material>("Materials/Skyboxes/NASA_SVS_StarMap");
		if (skyboxPath.Length == 0 || skyboxPath == "NASA_SVS") return;
		if (skyboxPath == "ESO" || skyboxPath == "ESO Milky Way")
		{
			skyboxHandle = Addressables.LoadAssetAsync<Material>("MilkyWay");
			skyboxHandle.Completed += SkyboxHandleLoaded;
			return;
		}

		if (!DataManager.IsLiveSim && skyboxPath.StartsWith("."))
			skyboxPath = Path.GetFullPath(skyboxPath, Path.GetDirectoryName(DataManager.FilePath));
		importedTexture = CameraMessageUtilities.LoadTextureImage(skyboxPath);
		if (!importedTexture) return;
		importedSkybox = Instantiate(Resources.Load<Material>("Materials/Skyboxes/InstrumentCamera"));
		importedSkybox.mainTexture = importedTexture;
		sky.material = importedSkybox;
	}


	private void ApplyDepthModeSettings(VizMessage.Types.CameraConfig thisConfigMessage)
	{
		takeDepthImage = thisConfigMessage.RenderMode == 1;
		GetComponent<EnableDepthLayer>().enabled = takeDepthImage;
		if (takeDepthImage)
		{
			(nearClipPlane, farClipPlane) = CameraMessageUtilities.DepthRange(thisConfigMessage);
		}
	}

	private void PositionCameraRelativeToSpacecraft(string spacecraftName){
		//Find the spacecraft manager so that the spacecraft GameObject list can be accessed when changing camera target
		if (spacecraftName.Length == 0) spacecraftName = SpacecraftStateUtilities.SpacecraftList[0].name;
		myAttachedBody = SpacecraftStateUtilities.GetSpacecraftObject(spacecraftName);
		if (myAttachedBody == null){
			myAttachedBody = SpacecraftStateUtilities.SpacecraftList[0];
		}
		secondaryCameraHUD.GetAttachedBodyMeshDimensionExtent(myAttachedBody);
		if (!updateConfig)
		{
			//Find the spacecraft manager so that the spacecraft GameObject list can be accessed when changing camera target
			VizardGUISettings.PanelViewMgr.CreateInstrumentCameraToggleAndPanel(myAttachedBody, transform.gameObject);
			updateConfig = true;
		}

		transform.SetParent (myAttachedBody.transform);
		transform.localScale = Vector3.one;
		transform.localPosition = cameraPosition;
		transform.localRotation = cameraOrientation;//Per Thibaud Teil's direction via Slack 6/26/19, apply the custom camera rotation relative to the spacecraft
	}
	

	
	private void SkyboxHandleLoaded(AsyncOperationHandle<Material> operation)
	{
		if (!skyboxHandle.IsValid() || !operation.Equals(skyboxHandle)) return;
		if (operation.Status == AsyncOperationStatus.Succeeded)
			myCamera.GetComponent<Skybox>().material = operation.Result;
		else
			Debug.LogWarning("Failed to load the instrument skybox. Using the NASA star map.");
		skyboxApplied = true;
	}

	private void ReleaseSkybox()
	{
		if (skyboxHandle.IsValid())
		{
			skyboxHandle.Completed -= SkyboxHandleLoaded;
			Addressables.Release(skyboxHandle);
			skyboxHandle = default;
			skyboxApplied = false;
		}
		if (importedSkybox) Destroy(importedSkybox);
		if (importedTexture) Destroy(importedTexture);
		importedSkybox = null;
		importedTexture = null;
	}

	private void OnDestroy()
	{
		colorProjection.Dispose();
		ReleaseSkybox();
	}

	private void ApplyPostProcessingSettings(VizProtobufferMessage.VizMessage.Types.CameraConfig thisConfigMessage)
	{
		GameObject postProcessVolumeObject = postProcessVolume
			? postProcessVolume.gameObject : VizardGUISettings.PostProcessingMgr.GetPostProcessingVolume(cameraID);
		if (postProcessVolumeObject != null)
		{
			scLocalScaleInUse = (float)CelestialBodyStateUtilities.SpacecraftLocalViewScale;
			postProcessVolume = postProcessVolumeObject.GetComponent<PostProcessVolume>();

			postProcessVolume.enabled = true;
			postProcessVolume.profile.TryGetSettings(out dof);
			PostProcessLayer postProcessLayer = myCamera.transform.gameObject.GetComponent<PostProcessLayer>();
			postProcessLayer.enabled = true;
			postProcessLayer.volumeLayer = LayerMask.GetMask(postProcessVolume.name);
			postProcessLayer.Init(postProcessResources);
			CameraMessageUtilities.ConfigureDepthOfField(dof, thisConfigMessage);
		}
	}

	public void UpdateCameraParametersForScaleChange()
	{
		float scale = (float)CelestialBodyStateUtilities.SpacecraftLocalViewScale;
		if (dof && appliedConfig != null && scale != scLocalScaleInUse)
			CameraMessageUtilities.ConfigureDepthOfField(dof, appliedConfig);
		scLocalScaleInUse = scale;
	}
}
