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
using UnityEngine.Rendering.PostProcessing;
using VizProtobufferMessage;
/// <summary>
/// Static class providing methods to load textures, normal maps, and the camera configuration for
/// a given camera ID (not necessarily the message index of the camera)
/// </summary>
public static class CameraMessageUtilities{
	
	public static readonly int MinTextureDimension = 1; // [pixels]
	public static readonly int MaxTextureDimension = 8192; // [pixels]
	public static readonly int DefaultCameraDepth = 24;

	// Called on the socket thread before a live configuration is published.
	internal static bool SupportsResolution(VizMessage.Types.CameraConfig config)
	{
		var size = config.Resolution;
		return size.Count == 2 && size[0] >= MinTextureDimension && size[0] <= MaxTextureDimension &&
		       size[1] >= MinTextureDimension && size[1] <= MaxTextureDimension;
	}

	internal static (int width, int height) OutputResolution(VizMessage.Types.CameraConfig config)
	{
		var size = config.Resolution;
		if (SupportsResolution(config)) return ((int)size[0], (int)size[1]);

		// Keep older recordings playable. Clamp the 64-bit values before narrowing.
		int Dimension(int axis) => axis < size.Count
			? (int)System.Math.Clamp(size[axis], MinTextureDimension, MaxTextureDimension)
			: MinTextureDimension;
		int width = Dimension(0), height = Dimension(1);
		VizardGUISettings.UpdateErrorMessages(
			$"Camera {config.CameraID} has an unsupported resolution {size}. Using {width} x {height} pixels.");
		return (width, height);
	}

	// Unity's post-processing shader uses f² / (N * (focus - f) * filmHeight).
	// Film height stays fixed when we rescale the scene. Compensate the
	// shader's aperture parameter too, keeping the blur radius in pixels fixed.
	internal static void ConfigureDepthOfField(DepthOfField dof, VizMessage.Types.CameraConfig config)
	{
		float scale = (float)CelestialBodyStateUtilities.SpacecraftLocalViewScale;
		bool focus = config.PpFocusDistance >= 0.1; // [m]
		bool lens = config.PpFocalLength >= 1; // [mm]
		bool aperture = config.PpAperture >= 0.05;
		dof.focusDistance.overrideState = focus || scale != 1;
		dof.focusDistance.value = (focus ? (float)config.PpFocusDistance : 10f) * scale; // [Unity units]
		dof.focalLength.overrideState = lens || scale != 1;
		dof.focalLength.value = (lens ? (float)config.PpFocalLength : 50f) * scale; // [scaled mm]
		dof.aperture.overrideState = aperture || scale != 1;
		dof.aperture.value = (aperture ? (float)config.PpAperture : 5.6f) * scale;
		dof.kernelSize.overrideState = config.PpMaxBlurSize > 0;
		dof.kernelSize.value = config.PpMaxBlurSize switch
		{
			1 => KernelSize.Small,
			3 => KernelSize.Large,
			4 => KernelSize.VeryLarge,
			_ => KernelSize.Medium
		};
	}

	// A viewer focus change can rescale the scene. Keep the sensor near limit
	// fixed in meters, independently of the configurable depth pass.
	internal static void SetLocalColorClippingPlanes(Camera camera)
	{
		float far = Mathf.Max(1e6f, 4f * (float)MainCameraUtilities.DistanceToProjectionWallUnityUnits); // [Unity units]
		const float nearMeters = 0.001f; // [m]
		float near = nearMeters * (float)CelestialBodyStateUtilities.SpacecraftLocalViewScale;
		if (camera.farClipPlane != far) camera.farClipPlane = far;
		if (camera.nearClipPlane != near) camera.nearClipPlane = near;
	}

	internal static (float near, float far) DepthRange(VizMessage.Types.CameraConfig config)
	{
		var planes = config.DepthMapClippingPlanes;
		if (planes.Count >= 2)
		{
			float near = (float)planes[0], far = (float)planes[1]; // [m]
			if (near > 0 && far > near && float.IsFinite(far)) return (near, far);
			VizardGUISettings.UpdateErrorMessages(
				$"Camera {config.CameraID} requires positive, increasing depth planes. Using the default range.");
		}
		return (0.1f, 100f); // [m]
	}

	internal static void SetDepthClippingPlanes(Camera camera, float near, float far)
	{
		float scale = (float)CelestialBodyStateUtilities.SpacecraftLocalViewScale;
		camera.farClipPlane = far * scale;
		camera.nearClipPlane = near * scale;
	}

	public static VizMessage.Types.CameraConfig GetCurrentCameraMessage(long cameraID)
	{
		foreach (VizMessage.Types.CameraConfig thisConfig in MessageList.CurrentMessage.Cameras)
		{
			if (thisConfig.CameraID == cameraID){
				return thisConfig;
			}
		}
		return null;
	}

	public static VizMessage.Types.CameraConfig GetCameraSetup(long cameraID){
		foreach (VizMessage.Types.CameraConfig thisConfig in MessageList.CurrentMessage.Cameras)
		{
			if (thisConfig.CameraID == cameraID){
				return thisConfig;
			}
		}
		//If can't find a configuration message in the current message, try the first message
		if (DataManager.InNoDisplayMode)
		{
			var latest = MessageList.GetLiveCameraSettings(cameraID);
			if (latest != null) return latest;
		}

		foreach (VizMessage.Types.CameraConfig thisConfig in MessageList.FirstMessage.Cameras)
		{
			if (thisConfig.CameraID == cameraID){
				VizardGUISettings.UpdateErrorMessages(
					$"Requested vizMessage camera message with ID: {cameraID} could not be found in Message: {MessageList.CurrentIndex}, but was found in the first message.");

				return thisConfig;
			}
		}
		
		VizardGUISettings.UpdateErrorMessages(
			$"Requested vizMessage camera message with ID: {cameraID} could not be found in messages.");
		return null;
	}

	public static string GetCameraParentName(long cameraID){
		VizMessage.Types.CameraConfig desiredCamConfig = GetCameraSetup(cameraID);
		if (desiredCamConfig.ParentName.Length != 0) return desiredCamConfig.ParentName;
		return SpacecraftFactory.SceneName(MessageList.FirstMessage.Spacecraft[0].SpacecraftName, 0);
	}

	public static Texture2D LoadTextureImage(string filePath) {

		try
		{
			byte[] data = File.ReadAllBytes(filePath);
			var texture = new Texture2D(2, 2);
			if (texture.LoadImage(data)) return texture;
			UnityEngine.Object.Destroy(texture);
			VizardGUISettings.UpdateErrorMessages($"Could not decode custom texture {filePath}.");
		}
		catch (System.Exception error) when (error is IOException || error is System.UnauthorizedAccessException ||
		                                    error is System.ArgumentException || error is System.NotSupportedException)
		{
			VizardGUISettings.UpdateErrorMessages($"Could not read custom texture {filePath}. {error.Message}");
		}
		return null;
	}

	public static Texture2D LoadNormalMap(string filePath){
		//First load in the normal map as a regular texture:
		Texture2D loadedTexture = LoadTextureImage(filePath);

		//Now convert to Unity format Normal map
		Texture2D normalMap = loadedTexture ? NormalMapToUnityFormat(loadedTexture) : null;

		return normalMap;
	}

	private static Texture2D NormalMapToUnityFormat(Texture2D aTexture) {
		// This method from: https://orbcreation.com/cgi-bin/orbcreation/page.pl?1180
		// which is based on: https://answers.unity.com/questions/47121/runtime-normal-map-import.html
		Texture2D normalTexture = new Texture2D(aTexture.width, aTexture.height, TextureFormat.ARGB32, aTexture.mipmapCount > 1);
		Color[] pixels = aTexture.GetPixels(0);
		Color[] nPixels = new Color[pixels.Length];
		for (int y=0; y<aTexture.height; y++) {
			for (int x=0; x<aTexture.width; x++) {
				Color p = pixels[y * aTexture.width + x];
				p.b = p.g;
				p.a = p.r;  
				p.r = p.g;
				nPixels[(y * aTexture.width) + x] = p;
			}
		}
		normalTexture.SetPixels(nPixels, 0);
		normalTexture.Apply(true);
		return normalTexture;
	}
	
}

/// <summary>Hold the first requested image while the selected HD materials are still loading.</summary>
internal sealed class CameraAtmosphereWait
{
    private const double TimeoutSeconds = 5; // [s] from the first pending exposure
    private double? start;
    private bool ready;

    internal bool Ready(double now)
    {
        if (ready || !VizardGUISettings.UseAtmosphereShaderIfAvailable) return true;
        start ??= now;
        ready = SelectedAtmospheresReady(now - start.Value >= TimeoutSeconds);
        return ready;
    }

    internal static bool SelectedAtmospheresReady(bool timedOut)
    {
        foreach (var body in CelestialBodyStateUtilities.CelestialBodiesList)
        {
            if (body && body.TryGetComponent<PlanetController>(out var planet) &&
                planet.WaitForCameraAtmosphere(timedOut)) return false;
        }
        return true;
    }
}
