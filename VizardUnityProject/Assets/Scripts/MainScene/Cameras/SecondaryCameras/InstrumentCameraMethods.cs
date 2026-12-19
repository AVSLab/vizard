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
	
	public int cameraID;
	public GameObject myAttachedBody;
	public SecondaryCameraHUDMethods secondaryCameraHUD;

	public float fov;
	public int reqWidth;
	public int reqHeight;

	private Vector3 cameraPosition;
	private Quaternion cameraOrientation;

	private double renderRate;

	public Camera myCamera;
	public GameObject myPanelTexture;
	public GameObject myOutputTexture;
	public bool usingCustomSkyboxForCamera;
	private int maxTextureDimension = 8192; //Update this if larger max texture is required
	private readonly int minTextureDimension = 1;
	
	private AsyncOperationHandle<Material> skyboxHandle;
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
		else if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
		{
			CameraMessageUtilities.SetLocalColorClippingPlanes(myCamera);
		}
		else if (MainCameraUtilities.MainCamera)
		{
			// Restore the main camera range even if the view changed without a zoom step.
			myCamera.farClipPlane = MainCameraUtilities.MainCamera.farClipPlane;
			myCamera.nearClipPlane = MainCameraUtilities.MainCamera.nearClipPlane;
		}
	}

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
				var live = DataManager.IsLiveSim ? MessageList.GetLiveCameraSettings(cameraID) : null;
				var config = live ?? CameraMessageUtilities.GetCurrentCameraMessage(cameraID);
				if (config != null && config != appliedConfig && (live != null || config.UpdateCameraParameters))
				{
					ConfigureInstrumentCamera(config);
				}
			}

			if (takeTestImage)
			{

				CaptureImageFromOutputTexture(true, true); //Time to take a picture
				takeTestImage = false;
			}

			if (!DataManager.InNoDisplayMode)
			{
				//Don't use the render rate in op-nav mode, even if it's set - this may need to be readdressed later
				if (renderRate > 0)
				{
					if (MessageList.CurrentMessage.CurrentTime.SimTimeElapsed % renderRate == 0)
					{
						CaptureImageFromOutputTexture(true); //Time to take a picture
						takeTestImage = false;
					}
				}
			}

		}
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
			cameraID = (int) thisConfigMessage.CameraID;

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
			reqWidth = Mathf.Clamp((int) thisConfigMessage.Resolution[0], minTextureDimension, maxTextureDimension);
			reqHeight = Mathf.Clamp((int) thisConfigMessage.Resolution[1], minTextureDimension, maxTextureDimension);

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

			if (thisConfigMessage.ParentName == "")
			{
				string errMsg = $"No parent body name was provided for Custom Camera {thisConfigMessage.CameraID}.Check the CameraConfig message";
				VizardGUISettings.UpdateErrorMessages(errMsg, true);

			}
			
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
		if (spacecraftName == "")
		{
			spacecraftName = MessageList.CurrentMessage.Spacecraft[0].SpacecraftName;
		}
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
	}

	private void ReleaseSkybox()
	{
		if (skyboxHandle.IsValid())
		{
			skyboxHandle.Completed -= SkyboxHandleLoaded;
			Addressables.Release(skyboxHandle);
			skyboxHandle = default;
		}
		if (importedSkybox) Destroy(importedSkybox);
		if (importedTexture) Destroy(importedTexture);
		importedSkybox = null;
		importedTexture = null;
	}

	private void OnDestroy() => ReleaseSkybox();

	private void ApplyPostProcessingSettings(VizProtobufferMessage.VizMessage.Types.CameraConfig thisConfigMessage)
	{
		// double ppFocusDistance = 12; // (Optional) Distance to the point of focus, minimum value of 0.1, Value of 0 to leave this option off
		// double ppAperture = 13; //  (Optional) Ratio of the aperture (known as f-stop or f-number). The smaller the value is, the shallower the depth of field is. Valid Setting Range: 0.05 to 32. Value of 0 to leave this option off.
		// double ppFocalLength = 14; // [mm] (Optional) Value of -1 to calculate the focal length automatically from the field-of-view value set on the camera, otherwise provide positive non-zero value in range. Valid setting range: 1mm to 300mm. Value of 0 to leave this option off.
		// int64 ppMaxBlurSize = 15; //(Optional) Convolution kernel size of the bokeh filter, which determines the maximum radius of bokeh. It also affects the performance (the larger the kernel is, the longer the GPU time is required). Depth textures Value of 1 for Small, 2 for Medium, 3 for Large, 4 for Extra Large. Value of 0 to leave this option off.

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
			//dof.focusDistance.overrideState = true;
			
			if (thisConfigMessage.PpFocusDistance < 0.1)
			{
				dof.focusDistance.value = 10;
				dof.focusDistance.overrideState = false;
			}
			else
			{
				dof.focusDistance.overrideState = true;
				dof.focusDistance.value = (float) thisConfigMessage.PpFocusDistance;
			}
			

			if (thisConfigMessage.PpAperture < 0.05)
			{
				dof.aperture.value = 5.6f;
				dof.aperture.overrideState = false;
			}
			else
			{
				dof.aperture.overrideState = true;
				dof.aperture.value = (float) thisConfigMessage.PpAperture;
			}

			if (thisConfigMessage.PpFocalLength < 1)
			{
				dof.focalLength.value = 50f;
				dof.focalLength.overrideState = false;
			}
			else
			{
				dof.focalLength.overrideState = true;
				dof.focalLength.value = (float) thisConfigMessage.PpFocalLength;
			}

			int blurSize = (int) thisConfigMessage.PpMaxBlurSize;
			if (blurSize <= 0)
			{
				dof.kernelSize.value = KernelSize.Medium;
				dof.kernelSize.overrideState = false;
			}
			else
			{
				dof.kernelSize.overrideState = true;
				if (blurSize == 1)
				{
					dof.kernelSize.value = KernelSize.Small;
				}
				else if (blurSize == 3)
				{
					dof.kernelSize.value = KernelSize.Large;
				}
				else if (blurSize == 4)
				{
					dof.kernelSize.value = KernelSize.VeryLarge;
				}
				else
				{
					dof.kernelSize.value = KernelSize.Medium;
				}
			}
			// Multiply focal distance and focal length by this value,
			// aperture (f-stop) is ratio of focal length/lens diameter and is unitless and need not be scaled
			dof.focalLength.value *= scLocalScaleInUse;
			dof.focusDistance.value *= scLocalScaleInUse;

		}
	}

	public void UpdateCameraParametersForScaleChange()
	{
		float scale = (float)CelestialBodyStateUtilities.SpacecraftLocalViewScale;
		if (dof && scale != scLocalScaleInUse)
		{
			float ratio = scale / scLocalScaleInUse;
			dof.focalLength.value *= ratio;
			dof.focusDistance.value *= ratio;
		}
		scLocalScaleInUse = scale;
	}
}
