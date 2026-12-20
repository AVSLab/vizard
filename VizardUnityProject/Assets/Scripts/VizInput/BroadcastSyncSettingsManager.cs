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
using UnityEngine;
using TMPro;
using VizProtobufferMessage;
/// <summary>
/// Handles applying trainer updates on user settings and panel inputs
/// to subscribed broadcast (receive-only) Vizard instances. Also triggers
/// fading status alert if trainer broadcast sync forcing is turned on or off. 
/// </summary>
public class BroadcastSyncSettingsManager : MonoBehaviour
{
	public ViewMenuMethods viewMenuMethods;

	public GameObject forceSyncSettingsAlert;
    // Start is called before the first frame update

	void FixedUpdate()
	{
		if (DataManager.SocketIsReceiveOnly)
		{
			if (MessageList.LatestBroadcastSyncSettings is { } trainer)
			{
				if (trainer.ForceTrainerSettings)
				{
					if (!VizInputUtilities.ForceBroadcastSyncSettings)
					{
						if (DataManager.UseVR)
						{
#if VIZARD_OPENXR
							MainCameraUtilities.MainCamera.GetComponent<VizardVR_MainCameraMovementController>().SetStatusPanelText("Live Settings Sync Resumed");
#endif
						}
						else{

							forceSyncSettingsAlert.SetActive(true);
							forceSyncSettingsAlert.GetComponentInChildren<TextMeshProUGUI>().text =
								"Live Settings Sync Resumed";
						}

						viewMenuMethods.BroadcastSyncToggleMode(true);
						VizInputUtilities.FirstSync = true;
					}
					VizInputUtilities.ForceBroadcastSyncSettings = true;
					ApplyBroadcastSyncSettings(trainer);
				}
				else
				{
					if (VizInputUtilities.ForceBroadcastSyncSettings)
					{

						if (DataManager.UseVR)
						{
#if VIZARD_OPENXR
							MainCameraUtilities.MainCamera.GetComponent<VizardVR_MainCameraMovementController>().SetStatusPanelText("Live Settings Sync Ended");
#endif
						}
						else
						{
							forceSyncSettingsAlert.SetActive(true);
							forceSyncSettingsAlert.GetComponentInChildren<TextMeshProUGUI>().text =
								"Live Settings Sync Ended";
						}

						viewMenuMethods.BroadcastSyncToggleMode(false);
						VizInputUtilities.eventDialogManager.ReleaseButtonsOnAllEventDialogs();
					}
					VizInputUtilities.ForceBroadcastSyncSettings = false;
				}
			}
		}
	}


	private void ApplyBroadcastSyncSettings(VizBroadcastSyncSettings syncSettings)
	{

		if (syncSettings.OrbitLinesOn >= 0)
		{
			VizardGUISettings.OsculatingOrbitLinesVisible = true;
			VizardGUISettings.SpacecraftRelativeOsculatingOrbits = (syncSettings.OrbitLinesOn == 2);
		}
		else
		{
			VizardGUISettings.OsculatingOrbitLinesVisible = false;
		}

		int mode = syncSettings.TrueTrajectoryLinesOn;
		var indices = syncSettings.TruePathBodySetting;
		int requested = indices.Count >= 2 ? indices[1] : -2;
		int spacecraftCount = SpacecraftStateUtilities.SpacecraftList.Count;
		int bodyCount = CelestialBodyStateUtilities.CelestialBodiesList.Count;
		// Older trainers only send a chief in mode 2. Never interpret a
		// body-fixed spacecraft or a rotating pair as an osculating chief.
		int prefix = mode switch { <= 1 => 0, 3 or 5 => 2, 4 => 3, _ => -1 };
		bool hasSeparateChief = syncSettings.OrbitLinesOn == 2 && prefix >= 0 &&
			indices.Count == prefix + 2 && indices[prefix] == 1;
		int selection = hasSeparateChief ? indices[prefix + 1] : requested;
		int chief = selection;
		if (selection == -1)
		{
			// Planet and spacecraft indices belong to different lists.
			chief = MainCameraUtilities.CameraTargetIsSpacecraftOrEffector
				? MainCameraUtilities.CameraTargetIndex : VizardGUISettings.ChiefSpacecraftIndex;
			if (chief < 0 || chief >= spacecraftCount) chief = 0;
		}

		// Keep the last good selection if a trainer sends an incomplete frame.
		bool valid = mode switch
		{
			4 => indices.Count >= 3 && CelestialBodyStateUtilities.ValidRotatingPair(indices[1], indices[2]),
			2 => chief >= 0 && chief < spacecraftCount,
			3 => bodyCount > 0 && requested >= -1 && requested < bodyCount,
			5 => indices.Count >= 2 && (indices[0] == 1
				? requested >= 0 && requested < spacecraftCount
				: indices[0] == -1 && bodyCount > 0 && requested >= -1 && requested < bodyCount),
			_ => mode <= 1
		};
		if (valid)
		{
			if ((mode == 2 || hasSeparateChief) && chief >= 0 && chief < spacecraftCount)
			{
				VizardGUISettings.SetChiefToCamTgt = selection == -1;
				VizardGUISettings.ChiefSpacecraftIndex = chief;
			}
			switch (mode)
			{
				case 3:
					VizardGUISettings.UseSpacecraftParentBodyForRelativeTraj = indices[1] == -1;
					VizardGUISettings.RelativeBodyIndex = indices[1];
					break;
				case 4:
					if (VizardGUISettings.RotatingFrameBody1Index != indices[1] ||
					    VizardGUISettings.RotatingFrameBody2Index != indices[2])
					{
						VizardGUISettings.RotatingFrameBody1Index = indices[1];
						VizardGUISettings.RotatingFrameBody2Index = indices[2];
						VizardGUISettings.RelativeTruePathChangeCount++;
					}
					break;
				case 5:
					VizardGUISettings.FixedBodyIsSpacecraft = indices[0] == 1;
					VizardGUISettings.UseSpacecraftParentBodyForFixedFrameTraj = indices[1] == -1;
					VizardGUISettings.FixedBodyIndex = indices[1];
					break;
			}
			if (mode > 0) VizardGUISettings.TruePathLineMode = mode;
			VizardGUISettings.TruePathLinesVisible = mode > 0;
		}
		foreach (GameObject line in SpacecraftStateUtilities.SpacecraftOrbitLinesList)
		{
			line.GetComponent<OsculatingOrbitLine>().ToggleTruePathLineGameObject(VizardGUISettings.TruePathLinesVisible);
		}

		if (DataManager.FirstMessageDisplayed)
		{
			viewMenuMethods.ToggleSpacecraftCS(syncSettings.SpacecraftCSon > 0);
			viewMenuMethods.TogglePlanetsCS(syncSettings.PlanetCSon > 0);
			viewMenuMethods.ToggleHillFrameCS(syncSettings.ShowHillFrame > 0);
			viewMenuMethods.ToggleVelFrameCS(syncSettings.ShowVelocityFrame > 0);
		}
	}
}
