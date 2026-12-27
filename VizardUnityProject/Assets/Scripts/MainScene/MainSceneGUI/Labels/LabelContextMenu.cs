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
    private TextMeshProUGUI spriteName;
    private RectTransform panel;
    private Vector2 lastPointer;
    private float nextCheck;
    private readonly List<DynamicLabel> choices = new();
    private int selected;
    private TextMeshProUGUI heading;
    private OrbitLineVisibility lines;
    private OrbitLineVisibility.Kind? editing;
    private bool atRoot;
    private readonly TextMeshProUGUI[] rows = new TextMeshProUGUI[5];
    private static readonly string[] Titles = { "Use script", "Always show", "Always hide", "Follow group" };
    private static readonly string[] LineTitles =
        { "Osculating orbit", "True trajectory", "Osculating ground track", "True ground track" };
    private static readonly string[] LineRules = { "Use script", "Show", "Hide", "Follow fleet" };

    private void ClearHover()
    {
        if (hovered != null) hovered.Hovered = false;
        hovered = null;
        if (spriteName) spriteName.transform.parent.gameObject.SetActive(false);
    }

    internal void Close()
    {
        ClearHover();
        choices.Clear();
        lines = null;
        if (panel) Object.Destroy(panel.gameObject);
        panel = null;
    }

    internal void Dispose()
    {
        Close();
        if (spriteName) Object.Destroy(spriteName.transform.parent.gameObject);
        spriteName = null;
    }

    internal void Tick(MainCameraMovementController camera, bool transitioning, bool open)
    {
        if (transitioning || !DataManager.FirstMessageDisplayed || DataManager.InNoDisplayMode ||
            !VizardGUISettings.GUICanvas || !VizardGUISettings.GUICanvas.activeInHierarchy)
        {
            Close();
            return;
        }
        Vector2 pointer = MainCameraMovementController.DesktopPointer;
        if (panel)
        {
            if (!choices[selected].Target || Input.GetKeyDown(KeyCode.Escape) || open ||
                (Input.GetMouseButtonDown(0) && !RectTransformUtility.RectangleContainsScreenPoint(panel, pointer)))
                Close();
            else if (panel.parent is RectTransform container && container.TryGetComponent<DesktopInterface>(out _))
                DesktopLayout.KeepVisible(panel, container);
            if (!open) return;
        }

        // No scene scan during camera drags or while traversing the window.
        if (EventSystem.current.IsPointerOverGameObject() || (!open && Input.GetMouseButton(0)) ||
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
        if (open && label != null) Open(label, pointer);
        else Preview(label, pointer);
    }

    internal void Preview(DynamicLabel label, Vector2 pointer)
    {
        if (hovered != label) ClearHover();
        hovered = label;
        if (label == null) return;
        if (!label.Target.TryGetComponent<SpacecraftController>(out var craft) || !craft.GetSpriteOnLastFrame())
        {
            if (spriteName) spriteName.transform.parent.gameObject.SetActive(false);
            label.Hovered = true;
            return;
        }

        // Show the menu's exact target name, independent of scripted label and status visibility.
        label.Hovered = false;
        var canvas = VizardGUISettings.GUICanvas.GetComponent<RectTransform>();
        if (!spriteName)
        {
            var background = new GameObject("Sprite hover", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            background.transform.SetParent(canvas, false);
            background.color = new Color32(34, 35, 43, 245);
            background.raycastTarget = false;
            spriteName = Text(background.rectTransform);
            spriteName.alignment = TextAlignmentOptions.Center;
        }
        var box = (RectTransform)spriteName.transform.parent;
        if (spriteName.text != label.Name) spriteName.text = label.Name;
        float width = Mathf.Min(spriteName.preferredWidth + 20, canvas.rect.width);
        box.sizeDelta = new Vector2(width, 26);
        spriteName.rectTransform.sizeDelta = new Vector2(width - 12, 26);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, pointer, null, out var local);
        float x = local.x + 14 + width / 2;
        if (x + width / 2 > canvas.rect.xMax) x = local.x - 14 - width / 2;
        box.localPosition = new Vector3(
            Mathf.Clamp(x, canvas.rect.xMin + width / 2, canvas.rect.xMax - width / 2),
            Mathf.Clamp(local.y + 22, canvas.rect.yMin + 13, canvas.rect.yMax - 13));
        box.gameObject.SetActive(true);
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
        Close();
        choices.Add(label);
        if (label.Target.TryGetComponent<SpacecraftController>(out var craft))
        {
            if (craft.orbitLine) lines = craft.orbitLine.GetComponent<OsculatingOrbitLine>().Visibility;
            foreach (var sensor in craft.GetComponentsInChildren<GenericSensorHUDMethods>(true))
                if (sensor.SensorLabel != null && sensor.GetComponentInParent<SpacecraftController>() == craft)
                    choices.Add(sensor.SensorLabel);
        }
        selected = 0;
        editing = null;
        atRoot = lines != null;
        var canvas = VizardGUISettings.GUICanvas.GetComponent<RectTransform>();
        RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, pointer, null, out var local);
        panel = new GameObject("Object label", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        panel.SetParent(canvas, false);
        // Match the View menu's background opacity. Keep the text fully opaque.
        panel.GetComponent<Image>().color = new Color32(34, 35, 43, 200);
        panel.pivot = new Vector2(0, 1);
        int count = lines == null ? Titles.Length : rows.Length;
        panel.sizeDelta = new Vector2(lines == null ? 212 : 244, 8 + (count + 1) * 30);
        panel.localPosition = new Vector3(
            Mathf.Clamp(local.x, canvas.rect.xMin, canvas.rect.xMax - panel.rect.width),
            Mathf.Clamp(local.y, canvas.rect.yMin + panel.rect.height, canvas.rect.yMax));
        heading = Row(0, () =>
        {
            if (atRoot || editing.HasValue) return;
            selected = (selected + 1) % choices.Count;
            Refresh();
        });
        for (int i = 0; i < count; i++)
        {
            int index = i;
            rows[i] = Row(i + 1, () => Choose(index));
        }
        Refresh();
    }

    private void Choose(int index)
    {
        if (atRoot)
        {
            atRoot = false;
            editing = index == 0 ? null : (OrbitLineVisibility.Kind)(index - 1);
            Refresh();
            return;
        }
        if (index == Titles.Length)
        {
            atRoot = true;
            selected = 0;
            Refresh();
            return;
        }
        if (editing is { } kind) lines[kind] = (OrbitLineVisibility.Rule)index;
        else choices[selected].ViewerRule = (DynamicLabel.Rule)index;
        Close();
    }

    private void Refresh()
    {
        var label = choices[selected];
        heading.color = new Color32(166, 223, 255, 255);
        if (atRoot)
        {
            heading.text = label.Name;
            rows[0].text = "   Label   >";
            for (int i = 0; i < LineTitles.Length; i++) rows[i + 1].text = $"   {LineTitles[i]}   >";
            return;
        }
        if (lines != null) rows[Titles.Length].text = "   <   Back";
        int active;
        if (editing is { } kind)
        {
            heading.text = LineTitles[(int)kind];
            active = (int)lines[kind];
        }
        else
        {
            heading.text = choices.Count > 1 ? $"Label  {selected + 1}/{choices.Count}   {label.Name}   >" : $"Label   {label.Name}";
            active = (int)label.ViewerRule;
        }
        var titles = editing.HasValue ? LineRules : Titles;
        for (int i = 0; i < titles.Length; i++)
            rows[i].text = (i == active ? "  •  " : "     ") + titles[i];
        if (editing is { } line && OrbitLineVisibility.ShowRequiresView(line))
            rows[(int)OrbitLineVisibility.Rule.Show].text += " (turn on in View)";
    }

    private TextMeshProUGUI Row(int index, UnityEngine.Events.UnityAction action)
    {
        var rect = new GameObject("Label option", typeof(RectTransform), typeof(Image), typeof(Button))
            .GetComponent<RectTransform>();
        rect.SetParent(panel, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(4, -4 - index * 30);
        rect.sizeDelta = new Vector2(panel.rect.width - 8, 29);
        var button = rect.GetComponent<Button>();
        var image = rect.GetComponent<Image>();
        button.targetGraphic = image;
        image.color = Color.white;
        var colors = button.colors;
        // Tint the panel lightly so the scene remains visible through each row.
        colors.normalColor = colors.selectedColor = new Color32(120, 123, 150, 68);
        colors.highlightedColor = new Color32(110, 120, 152, 160);
        colors.pressedColor = new Color32(42, 105, 143, 220);
        button.colors = colors;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(action);
        var text = Text(rect);
        text.rectTransform.sizeDelta = new Vector2(rect.rect.width - 12, 29);
        text.alignment = index == 0 ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
        return text;
    }

    private static TextMeshProUGUI Text(RectTransform parent)
    {
        var text = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        text.rectTransform.SetParent(parent, false);
        text.richText = false;
        text.raycastTarget = false;
        text.fontSize = 14;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return text;
    }
}
