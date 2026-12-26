// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Inline tracking choices in the main camera menu.</summary>
internal sealed class TrackingPointMenu : MonoBehaviour
{
    private Toggle body, center, marker;
    private TMP_Text centerLabel;

    internal static Toggle AddChoice(Toggle template, string title, int index)
    {
        var item = Instantiate(template, template.transform.parent);
        item.name = title;
        item.onValueChanged = new Toggle.ToggleEvent();
        item.group = null;
        item.transform.SetSiblingIndex(index);
        item.GetComponentInChildren<TMP_Text>(true).text = title;
        return item;
    }

    internal static Toggle AddMarkerToggle(Toggle template, string title, int index)
    {
        var item = AddChoice(template, title, index);
        item.onValueChanged.AddListener(PersistentUserSettings.SetCenterOfMassVisible);
        return item;
    }

    internal static void SyncMarker(Toggle item, bool available)
    {
        item.SetIsOnWithoutNotify(available && VizardGUISettings.ShowCenterOfMass);
        if (item.interactable != available) VizardGUISettings.SetToggleInteractable(available, item);
    }

    internal void Initialize(Toggle template)
    {
        var heading = Instantiate(template.GetComponentInChildren<TMP_Text>(true), transform);
        heading.name = heading.text = "Tracking Point";
        heading.fontStyle = FontStyles.Bold;
        heading.alignment = TextAlignmentOptions.Center;
        heading.rectTransform.sizeDelta = new Vector2(template.GetComponent<RectTransform>().rect.width, 20);
        heading.transform.SetSiblingIndex(1);
        body = AddChoice(template, "Body Origin (B)", 2);
        center = AddChoice(template, "Center of Mass (C)", 3);
        marker = AddMarkerToggle(template, "Show CM Marker", 4);
        centerLabel = center.GetComponentInChildren<TMP_Text>(true);
        body.onValueChanged.AddListener(_ => Select(false));
        center.onValueChanged.AddListener(_ => Select(true));
    }

    private void Select(bool trackCenter)
    {
        PersistentUserSettings.SelectTrackingPoint(trackCenter);
        Refresh();
    }

    private void Update() => Refresh();

    private void Refresh()
    {
        bool vehicle = CelestialBodyStateUtilities.ViewIsSpacecraftLocal &&
                       MainCameraUtilities.CameraTargetIsSpacecraftOrEffector;
        bool available = MainCameraUtilities.TryGetCenterOfMass(out _);
        SyncMarker(marker, available);
        bool tracking = available && VizardGUISettings.TrackCenterOfMass;
        body.SetIsOnWithoutNotify(vehicle && !tracking);
        center.SetIsOnWithoutNotify(tracking);
        if (body.interactable != vehicle) VizardGUISettings.SetToggleInteractable(vehicle, body);
        if (center.interactable != available) VizardGUISettings.SetToggleInteractable(available, center);
        centerLabel.text = vehicle && !available ? "Center of Mass (no data)" : "Center of Mass (C)";
    }
}
