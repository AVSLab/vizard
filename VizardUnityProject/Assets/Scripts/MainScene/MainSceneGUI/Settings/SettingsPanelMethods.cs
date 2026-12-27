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
using TMPro;
using UnityEngine;
using UnityEngine.UI;
/// <summary>
/// Handles user input to the File>Settings panel
/// </summary>
public class SettingsPanelMethods : MonoBehaviour
{
	[Header ("General Settings Tab Components")]
	//Lighting
	public Slider ambientLightingSlider;
	public TextMeshProUGUI ambientText;
	public Slider emissiveSlider;
	public TextMeshProUGUI emissiveText;
	private Slider planetshineSlider;
	private TextMeshProUGUI planetshineLabel;
	private TextMeshProUGUI planetshineHoverText;
	public TMP_InputField sunIntensity;
	public Toggle attenuateSunWithDistanceToggle;
	[Header (" ")]
	//GUI Sizing
	public TMP_InputField GUIReferenceResolutionHeight;
	public Button resetGUIReferenceResolution;
	private readonly int defaultGUIResolutionWidth = 1366;
	private readonly int defaultGUIResolutionHeight = 768;
	public GameObject mainCanvas;
	[Header (" ")]
	// Object Scaling
	public TMP_InputField spacecraftScale;
	public TMP_InputField spacecraftHelioScale;
	public TMP_InputField celestialBodyHelioScale;
	public TextMeshProUGUI currentSCPlanetScaleText;
	public TextMeshProUGUI currentSCHelioScaleText;
	public TextMeshProUGUI currentCBHelioScaleText;
	private System.Action refreshSizeFields;

	[Header (" ")]
	[Header ("Main Camera Tab GUI Components")]
	public TMP_InputField cameraAngularKeyboardRate;
	public TMP_InputField cameraZoomKeyboardRate;
	private TMP_Dropdown reflectionQuality;
	private TMP_Dropdown solarShadowLimit;
	
	[Header ("Lines Tab GUI Components")]
	//Orbit Lines
	public TMP_InputField orbitLineSegments;
	public TMP_InputField osculatingOrbitRangeStart;
	public TMP_InputField osculatingOrbitRangeEnd;

	public Toggle useOpenGLOrbitLines;
	public Toggle useLineRendererLines;
	public TMP_InputField spacecraftOrbitLineWidth;
	public TMP_InputField celestialBodyOrbitLineWidth;
	[Header (" ")]
	//Ground Tracks
	public TMP_InputField osculatingGroundTrackRangeStart;
	public TMP_InputField osculatingGroundTrackRangeEnd;
	[Header (" ")]
	//Target Lines, Pointing Lines, Coordinate Frames
	public Toggle useLineRendererOnLinesAndFrames;
	public TMP_InputField linesAndFramesLineWidth;
	public AddPointingVectorPanelMethods pointingVectorPanel;
	
	[Header("Actuator Tab GUI Components")]
	//Actuators
	public Image defaultThrusterColor;
	public Button thrusterColorChooserButton;
	public TMP_InputField particleLifeScalar;
	public GameObject thrustersSettings;
	
	//Devices - none so far
	
	[Header("Broadcast Tab GUI Components")]
	//Broadcast
	public Toggle syncBroadcastViewersWithCommandVizardToggle;

	internal void CreatePlanetshineControl()
	{
		if (planetshineSlider) return;
		// Insert a matching row below the spacecraft shadow slider in General > Lighting.
		var shadows = (RectTransform)emissiveSlider.transform.parent;
		var spacing = Vector2.down * shadows.rect.height;
		foreach (RectTransform row in shadows.parent)
			if (row.anchoredPosition.y < shadows.anchoredPosition.y)
				row.anchoredPosition += spacing;

		var glow = Instantiate((RectTransform)ambientLightingSlider.transform.parent, shadows.parent);
		glow.name = "Planet Glow";
		glow.SetSiblingIndex(shadows.GetSiblingIndex() + 1);
		glow.anchoredPosition = shadows.anchoredPosition + spacing;
		planetshineLabel = glow.GetComponent<TextMeshProUGUI>();
		planetshineSlider = glow.GetComponentInChildren<Slider>(true);
		planetshineSlider.name = "PlanetshineSlider";
		planetshineSlider.maxValue = PersistentUserSettings.MaxPlanetshineMultiplier;
		planetshineHoverText = planetshineSlider.GetComponentInChildren<TextMeshProUGUI>(true);
		planetshineHoverText.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 22);
		planetshineSlider.onValueChanged.AddListener(value =>
		{
			PersistentUserSettings.PlanetshineMultiplier = value;
			ShowPlanetshineValue(value);
		});
		RefreshPlanetshineControl();
	}

	internal void RefreshPlanetshineControl()
	{
		if (!planetshineSlider) return;
		float value = PersistentUserSettings.PlanetshineMultiplier;
		planetshineSlider.SetValueWithoutNotify(value);
		ShowPlanetshineValue(value);
	}

	private void ShowPlanetshineValue(float value)
	{
		string number = value.ToString("0.00");
		planetshineLabel.text = $"Planet Glow    {number}";
		planetshineHoverText.text = number;
	}

	internal void CreateReflectionControl()
	{
		reflectionQuality = CreateCameraDropdown("Spacecraft Reflections", 1);
		foreach (var level in System.Enum.GetNames(typeof(SpacecraftReflectionQuality)))
			reflectionQuality.options.Add(new TMP_Dropdown.OptionData(level));
		reflectionQuality.onValueChanged.AddListener(value =>
			PersistentUserSettings.ReflectionQuality = (SpacecraftReflectionQuality)value);

		solarShadowLimit = CreateCameraDropdown("Heliocentric Shadow Limit", 2);
		foreach (int limit in PersistentUserSettings.SolarShadowLimits)
			solarShadowLimit.options.Add(new TMP_Dropdown.OptionData(limit == 0 ? "Off" : limit.ToString()));
		solarShadowLimit.onValueChanged.AddListener(value =>
			PersistentUserSettings.SolarShadowLimit = PersistentUserSettings.SolarShadowLimits[value]);
		RefreshReflectionControl();
	}

	private TMP_Dropdown CreateCameraDropdown(string title, int row)
	{
		var rate = cameraAngularKeyboardRate.transform.parent.GetComponent<TextMeshProUGUI>();
		var label = new GameObject(title, typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
		label.gameObject.layer = rate.gameObject.layer;
		label.rectTransform.SetParent(rate.transform.parent, false);
		label.rectTransform.anchorMin = label.rectTransform.anchorMax = label.rectTransform.pivot = Vector2.up;
		label.rectTransform.anchoredPosition = rate.rectTransform.anchoredPosition + Vector2.down * (30 * row);
		label.rectTransform.sizeDelta = new Vector2(205, 24);
		label.font = rate.font;
		label.fontSize = rate.fontSize;
		label.color = rate.color;
		label.alignment = TextAlignmentOptions.MidlineLeft;
		label.text = title;
		label.enableAutoSizing = true;
		label.fontSizeMax = rate.fontSize;
		label.fontSizeMin = 10;
		label.raycastTarget = false;

		var prefab = Resources.Load<TMP_Dropdown>("Prefabs/GUIGenerics/GenericDropdown");
		var dropdown = Instantiate(prefab, label.transform, false);
		var rect = (RectTransform)dropdown.transform;
		rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
		rect.anchoredPosition = new Vector2(205, 0);
		rect.sizeDelta = new Vector2(145, 24);
		dropdown.ClearOptions();
		return dropdown;
	}

	internal void RefreshReflectionControl()
	{
		if (!reflectionQuality) return;
		solarShadowLimit.SetValueWithoutNotify(System.Array.IndexOf(
			PersistentUserSettings.SolarShadowLimits, PersistentUserSettings.SolarShadowLimit));
		solarShadowLimit.RefreshShownValue();
		reflectionQuality.interactable = QualitySettings.realtimeReflectionProbes;
		reflectionQuality.SetValueWithoutNotify(reflectionQuality.interactable
			? (int)PersistentUserSettings.ReflectionQuality : (int)SpacecraftReflectionQuality.Off);
		reflectionQuality.RefreshShownValue();
	}

	void Awake(){
		CreatePlanetshineControl();
		CreateReflectionControl();
		CreateSizeControls();
		if (RenderSettings.ambientIntensity>ambientLightingSlider.maxValue){
			ambientLightingSlider.maxValue = RenderSettings.ambientIntensity;
		}
		ambientLightingSlider.value = RenderSettings.ambientIntensity;
	}

	void Start()
	{
		ambientLightingSlider.onValueChanged.AddListener(UpdateBrightness);
		emissiveSlider.onValueChanged.AddListener(UpdateSpacecraftShaderEmissive);

		if (GetComponentInParent<DesktopInterface>() is { } desktop)
			CreateInterfaceSizeControl(desktop);
		else
		{
			GUIReferenceResolutionHeight.onEndEdit.AddListener(ChangeGUIReferenceResolution);
			resetGUIReferenceResolution.onClick.AddListener(ResetGUIReferenceResolution);
		}
		
		sunIntensity.onEndEdit.AddListener(UpdateSunOrMainLightIntensitySetting);
		attenuateSunWithDistanceToggle.onValueChanged.AddListener(UpdateLightAttenuation);

		cameraAngularKeyboardRate.onEndEdit.AddListener(SetKeyboardPanRate);
		cameraZoomKeyboardRate.onEndEdit.AddListener(SetKeyboardZoomMultiplier);
		
		orbitLineSegments.onEndEdit.AddListener(ChangeOrbitLineSegmentCount);
		osculatingOrbitRangeStart.onEndEdit.AddListener(ChangeOsculatingOrbitRangeSetting);
		osculatingOrbitRangeEnd.onEndEdit.AddListener(ChangeOsculatingOrbitRangeSetting);
		useLineRendererLines.onValueChanged.AddListener(UpdateOrbitLinePlotterSettings);
		useOpenGLOrbitLines.onValueChanged.AddListener(UpdateOrbitLinePlotterSettings);
		spacecraftOrbitLineWidth.onEndEdit.AddListener(ChangeSpacecraftOrbitLineWidth);
		celestialBodyOrbitLineWidth.onEndEdit.AddListener(ChangeCelestialBodyOrbitLineWidth);
		
		osculatingGroundTrackRangeStart.onEndEdit.AddListener(ChangeOsculatingGroundTrackRangeSetting);
		osculatingGroundTrackRangeEnd.onEndEdit.AddListener(ChangeOsculatingGroundTrackRangeSetting);
		
		useLineRendererOnLinesAndFrames.onValueChanged.AddListener(ToggleLineRendererUseOnLinesAndFrames);
		linesAndFramesLineWidth.onEndEdit.AddListener(ChangeLineWidthOnLinesAndFrames);
		
		syncBroadcastViewersWithCommandVizardToggle.onValueChanged.AddListener(ToggleForceBroadcastSyncSettings);

		particleLifeScalar.onEndEdit.AddListener(SetThrusterParticleLifeTimeFromSettingPanel);
		thrusterColorChooserButton.onClick.AddListener(EnableThrusterPlumeColorChooser);
	}

    // Start is called before the first frame update
    public void OnEnable()
    {
	    if (pointingVectorPanel == null)
	    {
		    pointingVectorPanel =
			    VizardGUISettings.GUICanvas.GetComponent<UserGUISettings>().addPointingVector;
	    }
	    ApplyUserSettingsToPanel();
    }
    public void ApplyUserSettingsToPanel(){
		RefreshPlanetshineControl();
		RefreshReflectionControl();

		transform.SetAsLastSibling();
		
		AdjustSettingsOptionsForScenarioObjects(); 
		
		//General
		ambientLightingSlider.value = RenderSettings.ambientIntensity;
		emissiveSlider.value = (float) PersistentUserSettings.persistentSettingsFromLastSave.SpacecraftShadowBrightness;
		
		if (!GetComponentInParent<DesktopInterface>()) ShowCurrentGUIReferenceResolution();
		refreshSizeFields?.Invoke();
		UpdateScalesText();
		
		//Main Camera
		cameraAngularKeyboardRate.text = $"{MainCameraUtilities.KeyPanRate}";
		cameraZoomKeyboardRate.text = $"{MainCameraUtilities.KeyZoomMultiplier}";
		
		//Orbit Lines
		RestoreLastOrbitSegmentSetting();
		RestoreLastOrbitRangeSetting();
		spacecraftOrbitLineWidth.text = $"{PersistentUserSettings.persistentSettingsFromLastSave.SpacecraftOrbitLineWidth}";
		celestialBodyOrbitLineWidth.text = $"{PersistentUserSettings.persistentSettingsFromLastSave.CelestialBodyOrbitLineWidth}";
		
		//Ground Tracks
		RestoreLastOsculatingGroundTrackSetting();
		
		//Target Lines, Pointing Vectors, Coordinate Axes
		useLineRendererOnLinesAndFrames.isOn =
			PersistentUserSettings.persistentSettingsFromLastSave.UseLineRenderersForTargetLinesAndFrames == 1;
		linesAndFramesLineWidth.text = $"{PersistentUserSettings.persistentSettingsFromLastSave.LinesAndFramesLineWidth}";
		
		//Actuators
		defaultThrusterColor.color = ThrusterUtilities.GetDefaultThrusterColor();
		particleLifeScalar.text = $"{ThrusterUtilities.GetParticleLifeUserSettingScalar()}";
		
		//Broadcast
		syncBroadcastViewersWithCommandVizardToggle.isOn = VizInputUtilities.ForceBroadcastSyncSettings;
		syncBroadcastViewersWithCommandVizardToggle.interactable = (DataManager.IsLiveSim && !DataManager.SocketIsReceiveOnly);
	}


	private void RestoreLastOrbitSegmentSetting(){
		orbitLineSegments.text = (PersistentUserSettings.persistentSettingsFromLastSave.OrbitLineSegments).ToString();
	}

	private void ChangeOrbitLineSegmentCount(string newValue){
		int newSegmentCount = int.Parse(newValue);
		if (newSegmentCount >= 4)
		{
			PersistentUserSettings.SetOrbitLineSegmentsPer360(newSegmentCount, true);
		}else{
			RestoreLastOrbitSegmentSetting();
		}
	}

	private void RestoreLastOrbitRangeSetting(){
		osculatingOrbitRangeStart.text = (PersistentUserSettings.persistentSettingsFromLastSave.OsculatingOrbitLineRange[0]).ToString();
		osculatingOrbitRangeEnd.text = (PersistentUserSettings.persistentSettingsFromLastSave.OsculatingOrbitLineRange[1]).ToString();
	}

	private void RestoreLastOsculatingGroundTrackSetting()
	{
		if (PersistentUserSettings.persistentSettingsFromLastSave.OsculatingGroundTrackRange.Count < 2)
		{
			PersistentUserSettings.SetOsculatingGroundTrackDegreeRange(-180,180, false);
		}
		osculatingGroundTrackRangeStart.text = (PersistentUserSettings.persistentSettingsFromLastSave.OsculatingGroundTrackRange[0]).ToString();
		osculatingGroundTrackRangeEnd.text = (PersistentUserSettings.persistentSettingsFromLastSave.OsculatingGroundTrackRange[1]).ToString();
	}

	private void ChangeOsculatingOrbitRangeSetting(string value)
	{
		int startRange = int.Parse(osculatingOrbitRangeStart.text);
		int endRange = int.Parse(osculatingOrbitRangeEnd.text);
		if (endRange > startRange)
		{
			PersistentUserSettings.SetOsculatingOrbitDegreeRange(startRange, endRange, true);
		}
	}

	private void ChangeOsculatingGroundTrackRangeSetting(string value)
	{
		int startRange = int.Parse(osculatingGroundTrackRangeStart.text);
		int endRange = int.Parse(osculatingGroundTrackRangeEnd.text);
		if (endRange > startRange)
		{
			Debug.Log($"Trying to set {startRange} and {endRange}");
			PersistentUserSettings.SetOsculatingGroundTrackDegreeRange(startRange, endRange, true);
		}
	}

	private void UpdateBrightness(float newValue){
		RenderSettings.ambientIntensity = newValue;
		PersistentUserSettings.persistentSettingsFromLastSave.Ambient=newValue;
		PersistentUserSettings.currentSessionUserAppliedSettings.Ambient = newValue;

		ambientText.text = newValue.ToString("#.00");
	}

	private void UpdateSpacecraftShaderEmissive(float newValue){
		
		emissiveText.text = newValue.ToString("#.00");
		PersistentUserSettings.SetSpacecraftShaderEmissive(newValue, true);
		if (PersistentUserSettings.persistentSettingsFromLastSave.SpacecraftShadowBrightness <0.01){
			emissiveText.text = "0";
		}
	}

	private void AdjustSettingsOptionsForScenarioObjects(){
		//Is there a sun?
			if (CelestialBodyStateUtilities.SunMsgAvailable){
				sunIntensity.text = $"{PersistentUserSettings.persistentSettingsFromLastSave.SunIntensity}";
				attenuateSunWithDistanceToggle.gameObject.transform.parent.gameObject.SetActive(true);
				attenuateSunWithDistanceToggle.isOn = PersistentUserSettings.persistentSettingsFromLastSave.AttenuateSunLightWithDistance==1;
				sunIntensity.gameObject.transform.parent.gameObject.GetComponent<TextMeshProUGUI>().text = "Sun Intensity at 1 AU";
				sunIntensity.transform.GetComponent<RectTransform>().anchoredPosition = new Vector2( 125,0);

			}else{
				sunIntensity.text = $"{PersistentUserSettings.persistentSettingsFromLastSave.SunIntensity}";
				attenuateSunWithDistanceToggle.gameObject.transform.parent.gameObject.SetActive(false);
				sunIntensity.gameObject.transform.parent.gameObject.GetComponent<TextMeshProUGUI>().text = "Main Light Intensity:";
				sunIntensity.transform.GetComponent<RectTransform>().anchoredPosition = new Vector2( 115,0);
			}
			
		//Are there thrusters?
		if (!SpacecraftStateUtilities.ActuatorsList.Contains("Thruster")){
			foreach(Transform child in thrustersSettings.transform){
				foreach(TextMeshProUGUI childText in child.GetComponentsInChildren<TextMeshProUGUI>()){
					childText.color = new Color(.686f, .686f, .686f, 1f);
				}
				foreach(Button childButton in child.GetComponentsInChildren<Button>()){
					childButton.interactable = false;
				}
				foreach(TMP_InputField childInput in child.GetComponentsInChildren<TMP_InputField>()){
					childInput.interactable = false;
				}
			}
		}
	}

	internal void CreateSizeControls()
	{
		if (refreshSizeFields != null) return;
		BindSizeField(spacecraftScale, currentSCPlanetScaleText, ModelSize.SpacecraftPlanet,
			() => SpacecraftStateUtilities.DefaultLocalViewSpacecraftScale, scale =>
			{
				SpacecraftStateUtilities.DefaultLocalViewSpacecraftScale = scale;
				PersistentUserSettings.persistentSettingsFromLastSave.SpacecraftSizeMultiplier = scale;
				PersistentUserSettings.currentSessionUserAppliedSettings.SpacecraftSizeMultiplier = scale;
			});
		BindSizeField(spacecraftHelioScale, currentSCHelioScaleText, ModelSize.SpacecraftHelio,
			() => SpacecraftStateUtilities.DefaultHelioViewSpacecraftScale, scale =>
			{
				SpacecraftStateUtilities.DefaultHelioViewSpacecraftScale = scale;
				PersistentUserSettings.persistentSettingsFromLastSave.SpacecraftHelioViewSizeMultiplier = scale;
				PersistentUserSettings.currentSessionUserAppliedSettings.SpacecraftHelioViewSizeMultiplier = scale;
			});
		BindSizeField(celestialBodyHelioScale, currentCBHelioScaleText, ModelSize.CelestialBodyHelio,
			() => CelestialBodyStateUtilities.DefaultHelioPlanetScale, scale =>
			{
				CelestialBodyStateUtilities.DefaultHelioPlanetScale = scale;
				PersistentUserSettings.persistentSettingsFromLastSave.CelestialBodyHelioViewSizeMultiplier = scale;
				PersistentUserSettings.currentSessionUserAppliedSettings.CelestialBodyHelioViewSizeMultiplier = scale;
			});
		refreshSizeFields();
		UpdateScalesText();
	}

	private void BindSizeField(TMP_InputField field, TextMeshProUGUI suffix, float factory,
		System.Func<float> read, System.Action<float> save)
	{
		// Align the same three columns in each row, using the panel's own button and tooltip styles.
		var input = (RectTransform)field.transform;
		input.anchoredPosition = new Vector2(210, 0);
		input.sizeDelta = new Vector2(60, 20);
		field.contentType = TMP_InputField.ContentType.Standard;
		var hover = CreateSizeTooltip(suffix);
		var reset = CreateSizeResetButton(input.parent);

		void Refresh()
		{
			field.SetTextWithoutNotify(ModelSize.FactorText(read(), factory));
			hover.labelTextImage.SetActive(false);
		}
		refreshSizeFields += Refresh;
		field.onEndEdit.AddListener(text =>
		{
			// Tabbing through a scenario override must not save it as a user preference.
			if (text != ModelSize.FactorText(read(), factory) && ModelSize.TryParseFactor(text, factory, out var scale))
				save(scale);
			Refresh();
		});
		reset.onClick.AddListener(() =>
		{
			save(factory);
			Refresh();
		});
	}

	private HoveringLabel CreateSizeTooltip(TextMeshProUGUI suffix)
	{
		suffix.rectTransform.anchoredPosition = new Vector2(276, 0);
		suffix.rectTransform.sizeDelta = new Vector2(62, 20);
		suffix.text = "× default";
		suffix.raycastTarget = true;
		var hover = suffix.gameObject.AddComponent<HoveringLabel>();
		var template = ambientLightingSlider.GetComponentInChildren<HoveringLabel>(true);
		hover.labelTextImage = Instantiate(template.labelTextImage, suffix.transform);
		hover.labelText = hover.labelTextImage.GetComponentInChildren<TextMeshProUGUI>(true);
		var box = (RectTransform)hover.labelTextImage.transform;
		box.pivot = new Vector2(1, 0);
		box.sizeDelta = new Vector2(165, 20);
		hover.labelText.rectTransform.sizeDelta = new Vector2(160, 20);
		foreach (var graphic in box.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
		return hover;
	}

	private Button CreateSizeResetButton(Transform row)
	{
		var reset = Instantiate(resetGUIReferenceResolution, row);
		reset.name = "ResetModelSize";
		var button = (RectTransform)reset.transform;
		button.anchorMin = button.anchorMax = button.pivot = new Vector2(0, .5f);
		button.anchoredPosition = new Vector2(340, 0);
		button.sizeDelta = new Vector2(54, 21);
		reset.GetComponentInChildren<TextMeshProUGUI>(true).text = "Reset";
		return reset;
	}

	public void UpdateScalesText()
	{
		if (refreshSizeFields == null) return;
		string planet = $"1 scene unit = {CelestialBodyStateUtilities.LocalPlanetViewScale:E2} m";
		string solar = $"1 scene unit = {CelestialBodyStateUtilities.HelioCenteredViewScale:E2} m";
		currentSCPlanetScaleText.GetComponent<HoveringLabel>().labelText.text = planet;
		currentSCHelioScaleText.GetComponent<HoveringLabel>().labelText.text = solar;
		currentCBHelioScaleText.GetComponent<HoveringLabel>().labelText.text = solar;
	}

	private void UpdateLightAttenuation(bool isOn){
		if (CelestialBodyStateUtilities.SunMsgAvailable){
			PersistentUserSettings.SetAttenuateSunLightWithDistance(isOn, true);
		}
	}

	private void UpdateSunOrMainLightIntensitySetting(string newValue){
		try{
			float newIntensity = float.Parse(newValue);
			if (newIntensity >0f)
			{
				PersistentUserSettings.SetSunOrMainLightIntensity(newIntensity, true);
			}
		}
		catch{
			Debug.Log("Incorrect input string format for main light intensity value.");
		}
	}

	private void ToggleForceBroadcastSyncSettings(bool isOn)
	{
		if (!DataManager.SocketIsReceiveOnly)
		{
			VizInputUtilities.ForceBroadcastSyncSettings = isOn;
		}
	}

	internal void CreateInterfaceSizeControl(DesktopInterface desktop)
	{
		var row = GUIReferenceResolutionHeight.transform.parent;
		row.parent.Find("GUIScalingText").GetComponent<TextMeshProUGUI>().text = "Interface";
		row.GetComponent<TextMeshProUGUI>().text = "Menu and panel size";
		GUIReferenceResolutionHeight.gameObject.SetActive(false);
		var dropdown = Instantiate(Resources.Load<TMP_Dropdown>("Prefabs/GUIGenerics/GenericDropdown"), row);
		dropdown.name = "InterfaceSize";
		var background = dropdown.template.GetComponent<Image>();
		background.color = new Color32(55, 57, 71, 246);
		var box = (RectTransform)dropdown.transform;
		box.anchorMin = box.anchorMax = box.pivot = new Vector2(0, .5f);
		box.anchoredPosition = new Vector2(155, 0);
		box.sizeDelta = new Vector2(160, 24);
		desktop.Bind(dropdown);

		var reset = (RectTransform)resetGUIReferenceResolution.transform;
		reset.anchorMin = reset.anchorMax = reset.pivot = new Vector2(0, .5f);
		reset.anchoredPosition = new Vector2(340, 0);
		reset.sizeDelta = new Vector2(54, 21);
		reset.GetComponentInChildren<TextMeshProUGUI>(true).text = "Reset";
		resetGUIReferenceResolution.onClick.AddListener(() => desktop.Choose(100));
	}

	private void ShowCurrentGUIReferenceResolution()
	{
		Vector2 currentResolution = mainCanvas.GetComponent<CanvasScaler>().referenceResolution;
		GUIReferenceResolutionHeight.text = $"{currentResolution.y}";
	}

	private void ResetGUIReferenceResolution()
	{
		GUIReferenceResolutionHeight.text = defaultGUIResolutionHeight.ToString();
		
		mainCanvas.GetComponent<CanvasScaler>().referenceResolution = new Vector2(defaultGUIResolutionWidth, defaultGUIResolutionHeight);
	}

	private void ChangeGUIReferenceResolution(string newValue)
	{
		try
		{
			int newHeight = int.Parse(newValue);
			if (newHeight < 300)
			{
				newHeight = 300;
			}

			mainCanvas.GetComponent<CanvasScaler>().referenceResolution =
				new Vector2(defaultGUIResolutionWidth, newHeight);
			PersistentUserSettings.persistentSettingsFromLastSave.CustomGUIReferenceHeight = newHeight;
			PersistentUserSettings.currentSessionUserAppliedSettings.CustomGUIReferenceHeight = newHeight;
			ShowCurrentGUIReferenceResolution();
		}
		catch
		{
			Debug.Log("Invalid reference resolution height entered.");
		}
	}

	private void SetKeyboardZoomMultiplier(string value){
		try
		{
			float newValue = Mathf.Abs(float.Parse(value));
			MainCameraUtilities.KeyZoomMultiplier=newValue;
			PersistentUserSettings.persistentSettingsFromLastSave.KeyboardZoomRate = newValue;
			PersistentUserSettings.currentSessionUserAppliedSettings.KeyboardZoomRate = newValue;
		}catch{
			Debug.Log("Incorrect input string format for zoom rate.");
		}
	}

	private void SetKeyboardPanRate(string value){
		try{
			float newValue = Mathf.Abs(float.Parse(value));
			MainCameraUtilities.KeyPanRate = newValue;
			PersistentUserSettings.persistentSettingsFromLastSave.KeyboardAngularRate = newValue;
			PersistentUserSettings.currentSessionUserAppliedSettings.KeyboardAngularRate = newValue;
		}catch{
			Debug.Log("Incorrect input string format for pan rate.");
		}
	}

	private void ChangeSpacecraftOrbitLineWidth(string value)
	{
		try
		{
			float newMultiplier = float.Parse(value);
			if (newMultiplier > 0f)
			{
				PersistentUserSettings.persistentSettingsFromLastSave.SpacecraftOrbitLineWidth = newMultiplier;
				PersistentUserSettings.currentSessionUserAppliedSettings.SpacecraftOrbitLineWidth = newMultiplier;
				SpacecraftStateUtilities.UpdateSpacecraftOrbitLineWidth();
			}
			else
			{
				spacecraftOrbitLineWidth.text =
					$"{PersistentUserSettings.persistentSettingsFromLastSave.SpacecraftOrbitLineWidth}";
			}
		}
		catch
		{
			Debug.Log("Incorrect input string format for spacecraft orbit line scale value.");
		}
	}

	private void ChangeCelestialBodyOrbitLineWidth(string value)
	{
		try
		{
			float newMultiplier = float.Parse(value);
			if (newMultiplier > 0f)
			{
				PersistentUserSettings.persistentSettingsFromLastSave.CelestialBodyOrbitLineWidth = newMultiplier;
				PersistentUserSettings.currentSessionUserAppliedSettings.CelestialBodyOrbitLineWidth = newMultiplier;
				CelestialBodyStateUtilities.UpdateCelestialBodyOrbitLineWidth();
			}
			else
			{
				celestialBodyOrbitLineWidth.text =
					$"{PersistentUserSettings.persistentSettingsFromLastSave.CelestialBodyOrbitLineWidth}";
			}
		}
		catch
		{
			Debug.Log("Incorrect input string format for celestial body orbit line scale value.");
		}
	}

	private void UpdateOrbitLinePlotterSettings(bool isOn)
	{
		bool lineRenderersOn = useLineRendererLines.isOn;
		bool openGLLinesOn = useOpenGLOrbitLines.isOn; 
		foreach (GameObject line in SpacecraftStateUtilities.SpacecraftOrbitLinesList)
		{
			line.GetComponent<OsculatingOrbitLinePlotter>().UpdateLinePlotters(openGLLinesOn, lineRenderersOn, true);
		}
		foreach (GameObject line in CelestialBodyStateUtilities.CelestialBodyOrbitLines)
		{
			line.GetComponent<OsculatingOrbitLinePlotter>().UpdateLinePlotters(openGLLinesOn, lineRenderersOn);
		}

		spacecraftOrbitLineWidth.interactable = lineRenderersOn;
		celestialBodyOrbitLineWidth.interactable = lineRenderersOn;
		Color textColor = lineRenderersOn ? Color.white : Color.gray;
		
		Transform spacecraftOrbitLineWidthParent = spacecraftOrbitLineWidth.transform.parent;
		spacecraftOrbitLineWidthParent.GetComponent<TextMeshProUGUI>().color = textColor;
		spacecraftOrbitLineWidthParent.GetChild(1).GetComponent<TextMeshProUGUI>().color = textColor;
		
		Transform celestialBodyOrbitLineWidthParent = celestialBodyOrbitLineWidth.transform.parent;
		celestialBodyOrbitLineWidthParent.GetComponent<TextMeshProUGUI>().color = textColor;
		celestialBodyOrbitLineWidthParent.GetChild(1).GetComponent<TextMeshProUGUI>().color = textColor;
	}
	
	private void ToggleLineRendererUseOnLinesAndFrames(bool isOn)
	{
		int value = isOn ? 1 : -1;
		PersistentUserSettings.persistentSettingsFromLastSave.UseLineRenderersForTargetLinesAndFrames = value;
		PersistentUserSettings.currentSessionUserAppliedSettings.UseLineRenderersForTargetLinesAndFrames = value;
		UpdateTargetLinesPointingLinesAndCoordinateFrames();
	}

	private void ChangeLineWidthOnLinesAndFrames(string newValue)
	{
		try
		{
			float newMultiplier = float.Parse(newValue);
			if (newMultiplier > 0f)
			{
				PersistentUserSettings.persistentSettingsFromLastSave.LinesAndFramesLineWidth = newMultiplier;
				PersistentUserSettings.currentSessionUserAppliedSettings.LinesAndFramesLineWidth = newMultiplier;
				UpdateTargetLinesPointingLinesAndCoordinateFrames();
			}
			else
			{
				linesAndFramesLineWidth.text=$"{PersistentUserSettings.persistentSettingsFromLastSave.LinesAndFramesLineWidth}";
			}
		}
		catch
		{
			Debug.Log("Incorrect input string format for lines and coordinate frames line scalar.");
		}
	}

	public void UpdateTargetLinesPointingLinesAndCoordinateFrames()
	{
		bool linesOn = PersistentUserSettings.persistentSettingsFromLastSave.UseLineRenderersForTargetLinesAndFrames == 1;
		//Talk to DrawTargetLines
		VizardGUISettings.PlaybackManager.transform.GetComponent<DrawTargetLines>().UpdateLineRendererSettings(linesOn);
		
		//Talk to PointingVectorPanel to change all Pointing Vectors width
		pointingVectorPanel.UpdateAllPointingLineLineRenderers(linesOn);
		
		//Talk to all full Locations about the communication lines' width
		if (!VizardGUISettings.UseSimpleMarkersForLocations)
		{
			foreach (DrawLocationMarker location in CelestialBodyStateUtilities.LocationsDictionary.Values)
			{
				location.UpdateLineRendererSettings(PersistentUserSettings.persistentSettingsFromLastSave.UseLineRenderersForTargetLinesAndFrames==1);
			}
		}
		
		//Update any active coordinate frames using their "DrawAxes" script
		foreach (GameObject sc in SpacecraftStateUtilities.SpacecraftList)
		{
			DrawAxes[] allCS = sc.GetComponentsInChildren<DrawAxes>();
			foreach (DrawAxes da in allCS)
			{
				da.UpdateLineRendererSettings(linesOn);
			}
		}
		foreach (GameObject cb in CelestialBodyStateUtilities.CelestialBodiesList)
		{
			DrawAxes[] allCS = cb.GetComponentsInChildren<DrawAxes>();
			foreach (DrawAxes da in allCS)
			{
				da.UpdateLineRendererSettings(linesOn);
			}
		}
	}

	private void EnableThrusterPlumeColorChooser () 
	{
		VizardGUISettings.ColorWheelPanel.SetActive (true);
		VizardGUISettings.ColorWheelPanel.GetComponent<ColorWheelMethods> ().SetCallerName("thrusterSettingsPanel");
	}

	private void SetThrusterParticleLifeTimeFromSettingPanel(string newValue){ 
		try{
			ThrusterUtilities.SetParticleLifeUserSettingScalar(Mathf.Abs( float.Parse(newValue)));
			float valueToSet = ThrusterUtilities.GetParticleLifeUserSettingScalar();
			PersistentUserSettings.persistentSettingsFromLastSave.DefaultThrusterPlumeLifeScalar = valueToSet;
			PersistentUserSettings.currentSessionUserAppliedSettings.DefaultThrusterPlumeLifeScalar = valueToSet;
		}catch{
			Debug.Log("Incorrect input string format for particle life setting.");
		}
	}
}
