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
/// Sets up and updates the coarse sun sensor data display panel
/// for a given group of Coarse Sun Sensors on a spacecraft
/// </summary>
public class CSSGroupPanelData : MonoBehaviour
{
	public int spacecraftIndex;
	public int groupID;
	private List<int> cssGroupList = new List<int>();
	private List<GameObject> signalBars = new List<GameObject>();
	private double maxOfAll;
	private List<double> expectedMax = new List<double>();
	private List<double> expectedMin = new List<double>();

	public GameObject expValueBar;
	public TextMeshProUGUI expMaxText;
	public TextMeshProUGUI expMinText;
	public TextMeshProUGUI groupTitle;
	public RectTransform zeroLine;
	public RectTransform maxLine;

	private readonly Color nomOrange = new(1f, 0.757f, 0.102f, 1f);
	private readonly Color alertOrange = new(1f, 0.453f, 0.102f, 1f);

	public void BuildSubpanel(int spacecraftID, List<int> cssIDs){
		cssGroupList =cssIDs;
		spacecraftIndex = spacecraftID;
		groupID = MessageList.FirstMessage.Spacecraft[spacecraftIndex].CSS[cssGroupList[0]].CSSGroupID;
		maxOfAll = 0;
		foreach(int cssID in cssGroupList){
			double currentMax = MessageList.FirstMessage.Spacecraft[spacecraftIndex].CSS[cssID].MaxMsmt;
			double currentMin = MessageList.FirstMessage.Spacecraft[spacecraftIndex].CSS[cssID].MinMsmt;
			if (currentMax > maxOfAll){
				maxOfAll = currentMax;
			}
			expectedMax.Add(currentMax);
			expectedMin.Add(currentMin);
		}

		int xPos = 2;

		int i = 0;
		foreach(int cssID in cssGroupList){
			GameObject cssUnit = Instantiate(Resources.Load("Prefabs/SpacecraftPanels/CSSPanelUnit") as GameObject, expMinText.transform.GetChild(0).transform, true);
			cssUnit.transform.GetChild(1).GetComponent<RectTransform>().anchoredPosition = new Vector2(0, UpdateBarSize(expectedMin[i]));
			cssUnit.transform.GetChild(2).GetComponent<RectTransform>().anchoredPosition = new Vector2(0, UpdateBarSize(expectedMax[i]));
			cssUnit.GetComponent<RectTransform>().anchoredPosition = new Vector2(xPos, 0);
			cssUnit.GetComponentInChildren<TextMeshProUGUI>().text = cssID.ToString();
			signalBars.Add(cssUnit);
			xPos+=17;
			i++;
		}

		groupTitle.text = $"Group {groupID}";
		expMaxText.text = maxOfAll.ToString("#.00");
		expMinText.text = "0.00";
		RefreshMeasurements();
	}

	void FixedUpdate() => RefreshMeasurements();

	private void RefreshMeasurements(){
		if (cssGroupList.Count == 0) return;
		var readings = MessageList.CurrentMessage.Spacecraft[spacecraftIndex].CSS;
		for (int i = 0; i < cssGroupList.Count; i++){
			int cssID = cssGroupList[i];
			// A recording may omit a reading. Do not leave an old value on display.
			bool available = cssID < readings.Count;
			if (signalBars[i].activeSelf != available) signalBars[i].SetActive(available);
			if (!available) continue;
			double currentMeasurement = readings[cssID].CurrentMsmt;
			if (!CSSUtilities.WithinLimits(currentMeasurement, expectedMin[i], expectedMax[i])){
				signalBars[i].transform.GetChild(0).GetComponent<Image>().color = alertOrange;
			}else{
				signalBars[i].transform.GetChild(0).GetComponent<Image>().color = nomOrange;
			}
			int mySize = UpdateBarSize(currentMeasurement);

			signalBars[i].transform.GetChild(0).GetComponent<RectTransform>().sizeDelta = new Vector2(15, mySize);
			signalBars[i].GetComponent<HoveringLabel>().labelText.text = currentMeasurement.ToString("#.000");
		}
	}

	private int UpdateBarSize(double measurement){
		if (maxOfAll <= 0 || !double.IsFinite(maxOfAll) || !double.IsFinite(measurement)) return 0;
		return (int)Mathf.Clamp(35f * (float)(measurement / maxOfAll), 0f, 40f);
	}

	public void SetLinesWidth(int newWidth){
		zeroLine.sizeDelta = new Vector2(newWidth,1);
		maxLine.sizeDelta = new Vector2(newWidth,1);
	}


}
