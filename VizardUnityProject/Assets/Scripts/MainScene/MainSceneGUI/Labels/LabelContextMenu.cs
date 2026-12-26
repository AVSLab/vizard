// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Desktop controls share the camera's sprite picking and never consume a double-click.
internal sealed class LabelContextMenu
{
    private DynamicLabel hovered;
    private RectTransform panel;
    private Vector2 lastPointer;
    private float nextCheck;
    private readonly List<DynamicLabel> choices = new();
    private int selected;
    private TextMeshProUGUI heading;
    private readonly TextMeshProUGUI[] rows = new TextMeshProUGUI[4];
    private static readonly string[] Titles = { "Use script", "Always show", "Always hide", "Follow group" };

    internal void Close()
    {
        if (hovered != null) hovered.Hovered = false;
        hovered = null;
        choices.Clear();
        if (panel) Object.Destroy(panel.gameObject);
        panel = null;
    }

    internal void Tick(MainCameraMovementController camera, bool transitioning)
    {
        if (transitioning || !DataManager.FirstMessageDisplayed || DataManager.InNoDisplayMode ||
            !VizardGUISettings.GUICanvas || !VizardGUISettings.GUICanvas.activeInHierarchy)
        {
            Close();
            return;
        }
        Vector2 pointer = Input.mousePosition;
        bool open = Input.GetMouseButtonDown(1);
        if (panel)
        {
            if (!choices[selected].Target || Input.GetKeyDown(KeyCode.Escape) || open ||
                (Input.GetMouseButtonDown(0) && !RectTransformUtility.RectangleContainsScreenPoint(panel, pointer)))
                Close();
            if (!open) return;
        }

        // No scene scan during camera drags or while traversing the window.
        if (EventSystem.current.IsPointerOverGameObject() || Input.GetMouseButton(0) ||
            (!open && (pointer - lastPointer).sqrMagnitude > 16f))
        {
            Close();
            lastPointer = pointer;
            nextCheck = Time.unscaledTime + 0.25f;
            return;
        }
        if (!open && Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + 0.15f;
        var label = Pick(camera, pointer);
        if (hovered != null) hovered.Hovered = false;
        hovered = label;
        if (label == null) return;
        label.Hovered = true;
        if (open) Open(label, pointer);
    }

    internal static DynamicLabel Pick(MainCameraMovementController controller, Vector2 pointer)
    {
        var camera = MainCameraUtilities.MainCamera;
        if (!camera.pixelRect.Contains(pointer)) return null;
        var obj = controller.FindDesktopTarget(pointer);
        if (obj && obj.TryGetComponent<SpacecraftController>(out var craft)) return craft.NameLabel;
        var ray = camera.ScreenPointToRay(pointer);
        if (Physics.Raycast(ray, out var hit, camera.farClipPlane, DrawLocationMarker.VisibilityLayers))
            return hit.collider.GetComponentInParent<DrawLocationMarker>()?.MarkerLabel;
        return null;
    }

    internal void Open(DynamicLabel label, Vector2 pointer)
    {
        if (panel) Close();
        choices.Add(label);
        if (label.Target.TryGetComponent<SpacecraftController>(out var craft))
        {
            foreach (var sensor in craft.GetComponentsInChildren<GenericSensorHUDMethods>(true))
                if (sensor.SensorLabel != null && sensor.GetComponentInParent<SpacecraftController>() == craft)
                    choices.Add(sensor.SensorLabel);
        }
        selected = 0;
        var canvas = VizardGUISettings.GUICanvas.GetComponent<RectTransform>();
        RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, pointer, null, out var local);
        panel = new GameObject("Object label", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        panel.SetParent(canvas, false);
        panel.GetComponent<Image>().color = new Color32(34, 35, 43, 255);
        panel.pivot = new Vector2(0, 1);
        panel.sizeDelta = new Vector2(212, 158);
        panel.localPosition = new Vector3(
            Mathf.Clamp(local.x, canvas.rect.xMin, canvas.rect.xMax - panel.rect.width),
            Mathf.Clamp(local.y, canvas.rect.yMin + panel.rect.height, canvas.rect.yMax));
        heading = Row(0, () => { selected = (selected + 1) % choices.Count; Refresh(); });
        for (int i = 0; i < rows.Length; i++)
        {
            int index = i;
            rows[i] = Row(i + 1, () =>
            {
                choices[selected].ViewerRule = (DynamicLabel.Rule)index;
                Close();
            });
        }
        Refresh();
    }

    private void Refresh()
    {
        var label = choices[selected];
        heading.text = choices.Count > 1 ? $"Label  {selected + 1}/{choices.Count}   {label.Name}   >" : $"Label   {label.Name}";
        heading.color = new Color32(142, 210, 255, 255);
        for (int i = 0; i < rows.Length; i++)
            rows[i].text = (i == (int)label.ViewerRule ? "  •  " : "     ") + Titles[i];
    }

    private TextMeshProUGUI Row(int index, UnityEngine.Events.UnityAction action)
    {
        var rect = new GameObject("Label option", typeof(RectTransform), typeof(Image), typeof(Button))
            .GetComponent<RectTransform>();
        rect.SetParent(panel, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(4, -4 - index * 30);
        rect.sizeDelta = new Vector2(204, 29);
        var button = rect.GetComponent<Button>();
        var image = rect.GetComponent<Image>();
        button.targetGraphic = image;
        image.color = Color.white;
        var colors = button.colors;
        colors.normalColor = colors.selectedColor = new Color32(56, 57, 69, 255);
        colors.highlightedColor = new Color32(80, 87, 110, 255);
        colors.pressedColor = new Color32(42, 105, 143, 255);
        button.colors = colors;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(action);
        var text = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        text.rectTransform.SetParent(rect, false);
        text.rectTransform.sizeDelta = new Vector2(192, 29);
        text.alignment = index == 0 ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
        text.richText = false;
        text.raycastTarget = false;
        text.fontSize = 14;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return text;
    }
}
