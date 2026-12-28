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
using TMPro;
using System.IO;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
/// <summary>
/// Handles user input to the skybox selection dropdown
/// to change the current main camera skybox
/// and importing user supplied skybox textures
/// </summary>
public class SkyboxDropdown : MonoBehaviour {

	public TMP_Dropdown skyboxDropdown;
	public TextMeshProUGUI dropdownTitle;

	private List<string> skyboxNames = new List<string> {"Skybox","NASA SVS Star Map", "ESO Milky Way", "Black"};
	private Dictionary<string, string> skyboxOptions = new Dictionary<string, string>()
	{
		{"NASA SVS Star Map", "Materials/Skyboxes/NASA_SVS_StarMap"},
		{"ESO Milky Way", "MilkyWay"},
		{"Black", "solid"}
	};
	private AsyncOperationHandle<Material> skyboxHandle;
	private FileInfo importedFile;
	private Texture2D importedTexture;
	private Material importedMaterial;
	private bool skyboxApplied;
	// A completed handle can still be waiting for its main-thread callback.
	internal bool SkyboxReady => !skyboxHandle.IsValid() || skyboxApplied;

	void Start(){
		
		VizardGUISettings.PopulateList(skyboxDropdown, skyboxNames, dropdownTitle, "Skybox");
		skyboxDropdown.onValueChanged.AddListener (SkyboxDropdownValueChanged);
		SkyboxDropdownValueChanged(0);
		VizardGUISettings.CurrentSkybox = "NASA SVS Star Map";
		//skyboxList = new List<Material> (){ NASA_svs, milkyWay};
		dropdownTitle.text = "Skybox";

	}

	void SkyboxDropdownValueChanged(int value){
		dropdownTitle.text = "Skybox";
		if (skyboxNames[value] != VizardGUISettings.CurrentSkybox)
		{
			VizardGUISettings.CurrentSkybox = skyboxNames[value];
			switch (value)
			{
				case 0:

					break;
				case 1:

					UseResourcesSkyboxTexture(skyboxOptions[skyboxNames[value]]);
					break;
				case 2:

					UseAddressableSkyboxTexture(skyboxOptions[skyboxNames[value]]);
					break;
				case 3:
					ChangeCameraBackgroundToSolidColor(Color.black);
					break;
				default:
					UseImportedSkyboxTexture(skyboxOptions[skyboxNames[value]]);

					break;
			}
		}
	}

	void AddListOptionToDropdown()
	{
		VizardGUISettings.PopulateList(skyboxDropdown, skyboxNames);
		dropdownTitle.text = "Skybox";
	}

	private static bool UsesSceneBackground(Camera camera)
	{
		return !camera.TryGetComponent<InstrumentCameraMethods>(out var instrument) ||
		       !instrument.usingCustomSkyboxForCamera;
	}

	private static void ApplySceneMaterial(Material material)
	{
		foreach (Camera camera in Camera.allCameras)
		{
			if (!UsesSceneBackground(camera) || !camera.TryGetComponent<Skybox>(out var sky)) continue;
			camera.clearFlags = CameraClearFlags.Skybox;
			sky.material = material;
		}
	}

	private void UseResourcesSkyboxTexture(string location)
	{
		Debug.Log("Trying to load " + location);
		var newMaterial = Resources.Load<Material>(location);

		VizardGUISettings.SkyboxIsTexture = true;
		ApplySceneMaterial(newMaterial);
		ReleaseImportedSkybox();
		VizardGUISettings.CurrentSkybox = skyboxNames[1];

		ReleaseHandle();
	}
	
	private void UseAddressableSkyboxTexture(string address){
		ReleaseHandle();
		VizardGUISettings.SkyboxIsTexture = true;
		skyboxHandle = Addressables.LoadAssetAsync<Material>(address);
		skyboxHandle.Completed += SkyboxHandleLoaded;

	}

	private void SkyboxHandleLoaded(AsyncOperationHandle<Material> operation)
	{
		if (!skyboxHandle.IsValid() || !operation.Equals(skyboxHandle)) return;
		var material = operation.Status == AsyncOperationStatus.Succeeded ? operation.Result : null;
		if (!material)
		{
			Debug.LogWarning("Failed to load the ESO skybox. Using the NASA star map.");
			material = Resources.Load<Material>("Materials/Skyboxes/NASA_SVS_StarMap");
		}
		ApplySceneMaterial(material);
		ReleaseImportedSkybox();
		skyboxApplied = true;
	}

	private void ChangeCameraBackgroundToSolidColor(Color newColor){
		VizardGUISettings.SkyboxIsTexture = false;
		VizardGUISettings.SkyboxColor = newColor;
		foreach (Camera currentCamera in Camera.allCameras){
			if (!UsesSceneBackground(currentCamera)) continue;
			currentCamera.clearFlags = CameraClearFlags.SolidColor;
			currentCamera.backgroundColor = newColor;
		}

		ReleaseImportedSkybox();
		ReleaseHandle();
	}

	private void ReleaseImportedSkybox()
	{
		if (importedMaterial) Destroy(importedMaterial);
		if (importedTexture) Destroy(importedTexture);
		importedMaterial = null;
		importedTexture = null;
		importedFile = null;
	}

	// Cache only the active import. A path, length or modification time
	// change invalidates it even if the dropdown label is unchanged.
	private static FileInfo FileSnapshot(string path)
	{
		try
		{
			var file = new FileInfo(path);
			return file.Exists ? file : null;
		}
		catch (System.Exception error) when (error is IOException || error is System.UnauthorizedAccessException ||
		                                     error is System.ArgumentException || error is System.NotSupportedException)
		{
			// A failed metadata lookup must not suppress the normal import error or fallback.
			return null;
		}
	}

	private bool UseImportedSkyboxTexture(string filepath){
		string skyboxName = Path.GetFileName(filepath);
		string fullPath = filepath;
		if ((!DataManager.IsLiveSim)&&(fullPath.StartsWith(".")))
		{
			fullPath = Path.GetFullPath(fullPath, Path.GetDirectoryName(DataManager.FilePath));
		}
		var file = FileSnapshot(fullPath);
		bool reuse = importedMaterial && importedTexture && importedFile != null && file != null &&
			file.FullName == importedFile.FullName && file.Length == importedFile.Length &&
			file.LastWriteTimeUtc == importedFile.LastWriteTimeUtc;
		if (!reuse)
		{
			ReleaseImportedSkybox();
			importedTexture = CameraMessageUtilities.LoadTextureImage(fullPath);
			if (importedTexture)
			{
				importedFile = file;
				importedMaterial = Instantiate(Resources.Load<Material>("Materials/Skyboxes/InstrumentCamera"));
				importedMaterial.mainTexture = importedTexture;
				importedMaterial.name = skyboxName;
				if (!skyboxOptions.ContainsKey(skyboxName))
				{
					skyboxNames.Add(skyboxName);
					skyboxOptions.Add(skyboxName, filepath);
					AddListOptionToDropdown();
				}
				else if (skyboxNames.IndexOf(skyboxName) > 3)
					skyboxOptions[skyboxName] = filepath;
			}
		}
		if (importedMaterial)
		{
			VizardGUISettings.SkyboxIsTexture = true;
			ApplySceneMaterial(importedMaterial);
			VizardGUISettings.CurrentSkybox = skyboxName;
			ReleaseHandle();
			return true;
		}

		// All OpNav instruments share a single camera. A failed import must
		// replace the previous exposure's background even if NASA is selected.
		UseResourcesSkyboxTexture(skyboxOptions[skyboxNames[1]]);
		skyboxDropdown.SetValueWithoutNotify(1);
		string errorString = $"Could not load skybox from {filepath}. Using the NASA star map.";
		VizardGUISettings.UpdateErrorMessages(errorString);
		return false;
	}

	public  void ApplyUserSkyboxSettings(string skyboxSetting){
		if (skyboxSetting != ""){
			if (skyboxSetting == "black"){
				skyboxDropdown.value = 3;
			}else if (skyboxSetting == "ESO"){
				skyboxDropdown.value = 2;
			}else if (skyboxSetting == "NASA_SVS")
			{
				skyboxDropdown.value = 1;
			}
			else
			{
				if (UseImportedSkyboxTexture(skyboxSetting))
					skyboxDropdown.SetValueWithoutNotify(skyboxNames.IndexOf(Path.GetFileName(skyboxSetting)));
			}
		}
		dropdownTitle.text = "Skybox";
	}

	public void SetSkyboxToBlack() => ChangeCameraBackgroundToSolidColor(Color.black);

	private void ReleaseHandle()
	{
		if (skyboxHandle.IsValid())
		{
			skyboxHandle.Completed -= SkyboxHandleLoaded;
			Addressables.Release(skyboxHandle);
			skyboxHandle = default;
			skyboxApplied = false;
		}
	}
	private void OnDestroy()
	{
		ReleaseImportedSkybox();
		ReleaseHandle();
	}

}
