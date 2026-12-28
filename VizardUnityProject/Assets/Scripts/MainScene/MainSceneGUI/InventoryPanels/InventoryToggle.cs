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
/// Sets up a toggle in the Model Inventory panel inventories or the Sprite settings
/// panel inventory to toggle their object and to notify that they've been toggled on.
/// </summary>
public class InventoryToggle : MonoBehaviour
{
	public Toggle toggle;
	public TextMeshProUGUI textComponent;
	public GameObject myGUIObject;
	public GameObject parentInventoryPanel;
	public string inventoryType;
	public bool isPrimitive;
	public bool modelIsSphere; //Needed for selecting appropriate collider for celestial body objects
	public string pathToModelResource;
	internal string ImportedModelPath { get; set; }
	public string modelName;

	//Use this to set up toggles for models that are primitives or are available as resources within the application
	public void SetupToggleWithoutGUIObject(string resourceModelPath, string modelname, GameObject toggleInventory, bool isPrimitiveShape, bool isSphere,ToggleGroup toggleGroupToJoin){
		toggle = GetComponent<Toggle>();
		textComponent = GetComponentInChildren<TextMeshProUGUI>();
		modelName = modelname;
		textComponent.text = modelName;
		toggle.onValueChanged.AddListener(ToggleSelected);

		pathToModelResource = resourceModelPath;
		parentInventoryPanel = toggleInventory;
		isPrimitive = isPrimitiveShape;
		modelIsSphere = isSphere;
		toggle.group = toggleGroupToJoin;
		inventoryType = "MODEL";
	}

	//Use this to set up toggles for imported models or objects in scene
	public void SetupToggleWithGUIObject(GameObject guiObject, GameObject toggleInventory, string invType = "MODEL", bool isPrimitiveShape =false, bool isSphere = false, ToggleGroup toggleGroupToJoin= null)
    {
		toggle= GetComponent<Toggle>();
		textComponent = GetComponentInChildren<TextMeshProUGUI>();
		toggle.onValueChanged.AddListener(ToggleSelected);

		myGUIObject = guiObject;
		if (toggleGroupToJoin !=null){
			toggle.group = toggleGroupToJoin;
		}
		textComponent.text = guiObject.name;
		parentInventoryPanel = toggleInventory;
		inventoryType = invType;
		isPrimitive = isPrimitiveShape;
		modelIsSphere = isSphere;
		if ((inventoryType == "MODEL")){
			myGUIObject.SetActive(false);
		}
    }
	 
	private void ToggleSelected(bool isOn){
			switch (inventoryType) {
			case "MODEL":
			{
				parentInventoryPanel.GetComponent<ModelDirectoryPanelMethods>().ModelToggleSelected(transform.gameObject, isOn);
				break;
			}
			case "SIMOBJECT":
			{
				parentInventoryPanel.GetComponent<ModelDirectoryPanelMethods>().ObjectToggleSelected(transform.gameObject, isOn);
				break;
			}
			case "SPRITE":
			{
				parentInventoryPanel.GetComponent<SpritePanelMethods>().ObjectToggleSelected(transform.gameObject, isOn);
				break;
			}
			default:
			Debug.Log ("Invalid GUI Object type provided.");
			break;
		}
	}

}
