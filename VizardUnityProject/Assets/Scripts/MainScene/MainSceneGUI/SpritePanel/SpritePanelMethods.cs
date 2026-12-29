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
using TMPro;
using UnityEngine;
using UnityEngine.UI;
/// <summary>
/// Handles inputs to the Sprite Settings tab of the File>Settings panel
/// </summary>
public class SpritePanelMethods : MonoBehaviour
{
	public Button ApplyButton;
	public Button SelectColorButton;
	public Image spriteSample;
	public TMP_Dropdown spritesSelectDropdown;
	public GameObject objectInventory;
	public Slider planetSizeSlider;
	public Slider spacecraftSizeSlider;
	public TextMeshProUGUI planetSizeText;
	public TextMeshProUGUI spacecraftSizeText;
	public Toggle showPlanetSprites;
	public Toggle showSpacecraftSprites;

	public GameObject colorWheelPanel;

	private List<GameObject> objectToggles = new List<GameObject>();
	private List<GameObject> selectedObjects = new List<GameObject>();
	private List<GameObject> allSpacecraftToggles = new List<GameObject>();
	private List<string> spriteList = new List<string>(){"Circle", "Square", "Star", "Triangle","bskSat"};

	private bool firstClick = true;

	private Sprite currentSprite;
	private string currentSpriteName = "Circle";
    private bool editingOutline;
    private Image edgeSample;
    private Button edgeButton;
    private Slider edgeWidth, fillRate, edgeRate;
    private Button followScript;
    private Toggle allowBlinking;
    private Toggle modelOutlines;

    // Use the host panel's fonts, theme and Canvas scaling in desktop and VR scenes.
    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
        rect.localScale = Vector3.one;
    }

    private Button StyleButton(string title, float x, float y, float width)
    {
        var button = Instantiate(SelectColorButton, transform, false);
        button.name = title;
        button.GetComponentInChildren<TMP_Text>().text = title;
        Place((RectTransform)button.transform, x, y, width, 24);
        return button;
    }

    private Slider StyleSlider(string title, string units, int y, float limit)
    {
        var label = Instantiate(spacecraftSizeText, transform, false);
        label.text = title;
        label.alignment = TextAlignmentOptions.Left;
        Place(label.rectTransform, 235, y, 76, 22);
        var slider = Instantiate(spacecraftSizeSlider, transform, false);
        slider.name = title;
        Place((RectTransform)slider.transform, 309, y + 3, 94, 16);
        var readout = slider.GetComponentInChildren<TMP_Text>();
        Place(readout.rectTransform, 94, -3, 52, 22);
        slider.wholeNumbers = false;
        slider.minValue = 0;
        slider.maxValue = limit;
        void Display(float value)
        {
            float step = units == "px" ? 0.5f : 0.25f;
            value = Mathf.Round(value / step) * step;
            slider.SetValueWithoutNotify(value);
            readout.text = $"{value:0.##} {units}";
        }
        slider.onValueChanged.AddListener(Display);
        Display(0);
        return slider;
    }

    private static void SizeRow(Toggle toggle, Slider slider, string name, int top)
    {
        var caption = toggle.GetComponentInChildren<TMP_Text>();
        caption.text = name;
        Place((RectTransform)toggle.transform, 235, top, 122, 22);
        Place(caption.rectTransform, 21, 0, 101, 22);
        var heading = slider.transform.parent.GetComponent<TMP_Text>();
        heading.text = "";
        Place(heading.rectTransform, 357, top, 98, 22);
        Place((RectTransform)slider.transform, 0, 3, 69, 16);
        Place(slider.GetComponentInChildren<TMP_Text>().rectTransform, 69, -3, 29, 22);
    }

    private void BuildStyleControls()
    {
        SelectColorButton.GetComponentInChildren<TMP_Text>().text = "Fill color";
        SizeRow(showPlanetSprites, planetSizeSlider, "Planet sprites", 5);
        SizeRow(showSpacecraftSprites, spacecraftSizeSlider, "Spacecraft sprites", 30);
        edgeSample = Instantiate(spriteSample, transform, false);
        edgeSample.name = "Outline color sample";
        edgeSample.sprite = VizardGUISettings.GetSprite("SQUARE");
        edgeSample.color = new Color32(255, 165, 0, 255);
        Place(edgeSample.rectTransform, 348, 59, 19, 19);
        edgeButton = StyleButton("Outline color", 235, 56, 105);
        edgeButton.onClick.AddListener(() => OpenColorWheel(true));
        followScript = StyleButton("Use script", 361, 173, 89);
        followScript.interactable = false;
        followScript.onClick.AddListener(() => ApplyToSelection(true));
        var template = Resources.Load<GameObject>("Prefabs/GUIGenerics/GenericToggle");
        allowBlinking = Instantiate(template, transform, false).GetComponent<Toggle>();
        allowBlinking.name = "Allow sprite blinking";
        allowBlinking.GetComponentInChildren<TextMeshProUGUI>().text = "Allow blinking";
        Place((RectTransform)allowBlinking.transform, 235, 175, 121, 20);
        allowBlinking.onValueChanged.AddListener(value => SpriteAppearance.Blinking = value);
        modelOutlines = Instantiate(template, transform, false).GetComponent<Toggle>();
        modelOutlines.name = "Show model outlines";
        modelOutlines.GetComponentInChildren<TextMeshProUGUI>().text = "Show 3D model outlines";
        Place((RectTransform)modelOutlines.transform, 235, 204, 214, 20);
        modelOutlines.onValueChanged.AddListener(value => VizardGUISettings.ShowModelOutlines = value);
        modelOutlines.gameObject.SetActive(!DataManager.UseVR);
        edgeWidth = StyleSlider("Outline", "px", 84, 8);
        fillRate = StyleSlider("Fill blink", "Hz", 113, 2);
        edgeRate = StyleSlider("Edge blink", "Hz", 142, 2);
    }


    // Start is called before the first frame update
    void Start()
    {
		ApplyButton.onClick.AddListener (ApplySpriteToObjects);
		SelectColorButton.onClick.AddListener(() => OpenColorWheel(false));
		spritesSelectDropdown.onValueChanged.AddListener (UpdateSampleSprite);
		planetSizeSlider.onValueChanged.AddListener (ChangePlanetSpriteSize);
		spacecraftSizeSlider.onValueChanged.AddListener (ChangeSpacecraftSpriteSize);
		showPlanetSprites.onValueChanged.AddListener(TogglePlanetSprites);
		showSpacecraftSprites.onValueChanged.AddListener(ToggleSpacecraftSprites);
        
    }

	void OnEnable(){
		if (firstClick) {
			BuildStyleControls();
			VizardGUISettings.PopulateList (spritesSelectDropdown, spriteList);

			CreateSimulatedObjectsToggles ();

			currentSprite = VizardGUISettings.GetSprite("CIRCLE");
			firstClick = false;
		}
        RefreshViewSwitches();
        showPlanetSprites.SetIsOnWithoutNotify(VizardGUISettings.ShowSpritesForPlanets);
        ShowSpacecraftSize();
        planetSizeSlider.SetValueWithoutNotify(VizardGUISettings.PlanetSpriteSize / 0.02f);
        planetSizeText.text = planetSizeSlider.value.ToString();
        allowBlinking.SetIsOnWithoutNotify(SpriteAppearance.Blinking);
	}

    // The camera may switch views while this panel stays open.
    private void LateUpdate() => RefreshViewSwitches();

    private void RefreshViewSwitches()
    {
        showSpacecraftSprites.SetIsOnWithoutNotify(VizardGUISettings.ShowSpritesForSpacecraft);
        modelOutlines.SetIsOnWithoutNotify(VizardGUISettings.ShowModelOutlines);
    }

	private void CreateSimulatedObjectsToggles(){
		if (SpacecraftStateUtilities.ParentSpacecraftList.Count>1){
			CreateAllSpacecraftToggle();
		}
		foreach(GameObject sc in SpacecraftStateUtilities.ParentSpacecraftList){
			GameObject newObjectToggle = CreateObjectToggle(sc);
			allSpacecraftToggles.Add(newObjectToggle);
		}
		foreach(GameObject cb in CelestialBodyStateUtilities.CelestialBodiesList){
			CreateObjectToggle(cb);
		}
		if (objectToggles.Count>8){
			float width = objectInventory.GetComponent<RectTransform>().rect.width; 
			objectInventory.GetComponent<RectTransform>().sizeDelta = new Vector2(width, 25*objectToggles.Count);
		}
	}

	private GameObject CreateObjectToggle(GameObject simulatedBody){

		GameObject newObjectToggle = Instantiate(Resources.Load("Prefabs/GUIGenerics/GenericToggle") as GameObject, objectInventory.transform, false);
		newObjectToggle.name = simulatedBody.name;
		newObjectToggle.GetComponent<Toggle>().isOn = false;
		newObjectToggle.AddComponent<InventoryToggle>();
		newObjectToggle.GetComponent<InventoryToggle>().SetupToggleWithGUIObject(simulatedBody, transform.gameObject, "SPRITE");

		objectToggles.Add(newObjectToggle);

		newObjectToggle.GetComponent<RectTransform>().localScale = Vector3.one;
		newObjectToggle.GetComponent<RectTransform>().anchoredPosition = new Vector2(5,-(objectToggles.Count-1)*25-5);

		return newObjectToggle;
	}

	private void CreateAllSpacecraftToggle(){
		GameObject newObjectToggle = Instantiate(Resources.Load("Prefabs/GUIGenerics/GenericToggle") as GameObject, objectInventory.transform, false);
		newObjectToggle.name = "AllSpacecraftToggle";
		newObjectToggle.GetComponentInChildren<TextMeshProUGUI>().text = "Select All Spacecraft";
		newObjectToggle.GetComponent<Toggle>().isOn = false;
		newObjectToggle.GetComponent<Toggle>().onValueChanged.AddListener(SelectAllSpacecraft);
		objectToggles.Add(newObjectToggle);

		newObjectToggle.GetComponent<RectTransform>().localScale = Vector3.one;
		newObjectToggle.GetComponent<RectTransform>().anchoredPosition = new Vector2(5,-(objectToggles.Count-1)*25-5);
	}

	private void SelectAllSpacecraft(bool isOn){
		foreach(GameObject scToggle in allSpacecraftToggles){
			scToggle.GetComponent<Toggle>().isOn = isOn;
		}
	}

	private void ApplySpriteToObjects() => ApplyToSelection(false);

    private void ApplyToSelection(bool restore)
    {
        if (!restore && !currentSprite) return;
        var style = restore || currentSpriteName == "bskSat" || (edgeWidth.value == 0 && fillRate.value == 0)
            ? null
            : SpriteAppearance.Create(spriteSample.color, edgeSample.color, edgeWidth.value, fillRate.value, edgeRate.value);

        foreach (var toggle in objectToggles)
        {
            if (!toggle.GetComponent<Toggle>().isOn) continue;
            if (toggle.name == "AllSpacecraftToggle")
            {
                if (restore) continue;
                Color32 fill = spriteSample.color;
                // Save the next session's default without replacing the scripted
                // shapes that Use script must restore during this session.
                var defaults = PersistentUserSettings.currentSessionUserAppliedSettings;
                defaults.DefaultSpacecraftSprite = $"{currentSpriteName} {fill.r} {fill.g} {fill.b} {fill.a}";
                defaults.DefaultSpriteStyle = style;
                continue;
            }

            var body = toggle.GetComponent<InventoryToggle>().myGUIObject;
            if (body.CompareTag("Spacecraft"))
            {
                var craft = body.GetComponent<SpacecraftController>();
                if (restore) craft.FollowSpriteScript();
                else craft.OverrideSprite(currentSprite, spriteSample.color, style);
            }
            else if (!restore && body.CompareTag("Planet"))
            {
                var planetSprite = body.GetComponent<PlanetController>().planetSprite;
                if (!planetSprite) continue;
                var target = planetSprite.GetComponent<SpriteRenderer>();
                target.sprite = currentSprite;
                target.color = spriteSample.color;
            }
        }
        if (restore) ShowSpacecraftSize();
    }

	private void UpdateSampleSprite(int value){
		currentSpriteName = spriteList [value];
        if (edgeButton)
        {
            edgeWidth.interactable = fillRate.interactable = edgeRate.interactable =
                edgeButton.interactable = currentSpriteName != "bskSat";
        }
		currentSprite = VizardGUISettings.GetSprite(currentSpriteName);
		spriteSample.sprite = currentSprite;		
	}

	public void UpdateSpriteColor(Color newColor){
		if (editingOutline)
        {
            edgeSample.color = newColor;
            if (edgeWidth.value == 0) edgeWidth.value = 2;
        }
        else spriteSample.color = newColor;
		colorWheelPanel.SetActive (false);
	}

	private void OpenColorWheel(bool outline)
	{
        editingOutline = outline;
		colorWheelPanel.SetActive (true);
		colorWheelPanel.GetComponent<ColorWheelMethods> ().SetCallerName("spritePanel");
	}

	public Color GetSpriteColor(){
		return editingOutline ? edgeSample.color : spriteSample.color;
	}

	public void ObjectToggleSelected(GameObject toggleSelected, bool toggledOn)
	{
		if (toggledOn){
			selectedObjects.Add(toggleSelected);
		}else{
			selectedObjects.Remove(toggleSelected);
		}

        ApplyButton.interactable = selectedObjects.Count >= 1;
        if (followScript)
            followScript.interactable = selectedObjects.Exists(item =>
                item.GetComponent<InventoryToggle>().myGUIObject.CompareTag("Spacecraft"));
	}

	private void ChangePlanetSpriteSize(float newValue){
		planetSizeText.text = $"{newValue}";
		VizardGUISettings.PlanetSpriteSize = 0.02f*newValue;
	}

    private void ShowSpacecraftSize()
    {
        int size = VizardGUISettings.SpacecraftSpriteSize;
        foreach (var craft in SpacecraftStateUtilities.ParentSpacecraftList)
        {
            int manual = craft.GetComponent<SpacecraftController>().ManualSpriteSize;
            if (manual == 0) continue;
            size = manual;
            break;
        }
        spacecraftSizeSlider.SetValueWithoutNotify(size);
        spacecraftSizeText.text = size.ToString();
    }

    private void ChangeSpacecraftSpriteSize(float newValue)
    {
        int size = Mathf.RoundToInt(newValue);
        spacecraftSizeText.text = size.ToString();
        PersistentUserSettings.currentSessionUserAppliedSettings.SpacecraftSpriteSize = size;
        foreach (var craft in SpacecraftStateUtilities.ParentSpacecraftList)
            craft.GetComponent<SpacecraftController>().ManualSpriteSize = size;
    }

	private void ToggleSpacecraftSprites(bool isOn){
		VizardGUISettings.ShowSpritesForSpacecraft = isOn;
	}

	private void TogglePlanetSprites(bool isOn){
		VizardGUISettings.ShowSpritesForPlanets = isOn;
	}
}
