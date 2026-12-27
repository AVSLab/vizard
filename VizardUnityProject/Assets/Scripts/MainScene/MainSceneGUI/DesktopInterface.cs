// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Follow display density on both canvases. Apply user zoom only in the simulation.</summary>
[DefaultExecutionOrder(-200)]
internal sealed class DesktopInterface : MonoBehaviour
{
    internal static readonly int[] Percentages = { 80, 90, 100, 110, 125, 150, 200 };
    private const string Preference = "Vizard.InterfacePercent";
    private CanvasScaler scaler;
    private int percent;
    private double scriptHeight;
    private bool useScript;
    private Vector2 lastSize;
    private DesktopMenu menu;
    private RectTransform root, panels, playback, labels, watermark;
    private StartupSourceTabs startupPanel;
    private TMP_Dropdown picker;
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
    private bool minimumSet;
#endif

    internal static int Normalize(int value) => System.Array.IndexOf(Percentages, value) >= 0 ? value : 100;

    internal static int Step(int percent, int direction)
    {
        int index = System.Array.IndexOf(Percentages, Normalize(percent));
        return Percentages[Mathf.Clamp(index + direction, 0, Percentages.Length - 1)];
    }

    private static bool ValidHeight(double height) => height > 300 && double.IsFinite(height);

    internal static float Scale(float display, int percent, float height, double referenceHeight)
    {
        // An explicit legacy recording can request the former window-relative behavior.
        if (ValidHeight(referenceHeight) && height > 0)
            return (float)(height / referenceHeight);
        return display * Normalize(percent) / 100f;
    }

    internal static void Install(CanvasScaler canvas, double referenceHeight = 0)
    {
        if (!canvas || Application.isBatchMode || DataManager.UseVR) return;
        if (!canvas.TryGetComponent(out DesktopInterface ui))
            ui = canvas.gameObject.AddComponent<DesktopInterface>();
        ui.Configure(canvas, PlayerPrefs.GetInt(Preference, 100), referenceHeight);
    }

    internal void Configure(CanvasScaler canvas, int preference, double referenceHeight)
    {
        if (!scaler)
        {
            scaler = canvas;
            root = (RectTransform)canvas.transform;
            canvas.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            panels = root.Find("PanelLayoutCanvas") as RectTransform;
            playback = root.Find("PlaybackControlsBar") as RectTransform;
            labels = root.Find("ScenarioObjectLabels") as RectTransform;
            watermark = root.Find("VizardWatermark") as RectTransform;
            startupPanel = root.GetComponentInChildren<StartupSourceTabs>(true);
            if (root.Find("MenuBar") is RectTransform bar)
                menu = new DesktopMenu(bar);
        }
        percent = startupPanel ? 100 : Normalize(preference);
        scriptHeight = referenceHeight;
        useScript = !startupPanel && ValidHeight(scriptHeight);
        ApplyPreference();
    }

    internal void Bind(TMP_Dropdown dropdown)
    {
        picker = dropdown;
        picker.ClearOptions();
        foreach (int value in Percentages)
            picker.options.Add(new TMP_Dropdown.OptionData(value == 100 ? "100% (Default)" : value + "%"));
        if (ValidHeight(scriptHeight))
            picker.options.Add(new TMP_Dropdown.OptionData($"Script ({scriptHeight:G5} px)"));
        picker.onValueChanged.AddListener(index =>
        {
            if (index < Percentages.Length) Choose(Percentages[index]);
            else
            {
                useScript = true;
                ApplyPreference();
            }
        });
        RefreshPicker();
    }

    private void RefreshPicker()
    {
        if (!picker) return;
        picker.SetValueWithoutNotify(useScript ? Percentages.Length : System.Array.IndexOf(Percentages, percent));
        picker.RefreshShownValue();
    }

    internal void Choose(int value)
    {
        if (startupPanel) return;
        useScript = false;
        percent = Normalize(value);
        PlayerPrefs.SetInt(Preference, percent);
        ApplyPreference();
        RefreshPicker();
    }

    // Scene labels have their own size control. Cancel only the interface zoom,
    // keeping the display density and the old recording behavior intact.
    internal static float LabelScale(int percent, bool legacy) => legacy ? 1 : 100f / Normalize(percent);

    private void ApplyPreference()
    {
        ApplyScale();
        Vector3 zoom = Vector3.one * LabelScale(percent, useScript);
        if (labels) labels.localScale = zoom;
        if (watermark) watermark.localScale = zoom;
    }

    private void ApplyScale()
    {
        float factor = Scale(DesktopDisplay.Scale, percent, Screen.height, useScript ? scriptHeight : 0);
        if (factor > 0 && scaler.scaleFactor != factor) scaler.scaleFactor = factor;
    }

    private void Update()
    {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        if (!minimumSet) minimumSet = DesktopDisplay.SetMinimumSize();
#endif
        if (!startupPanel && Shortcut(out int direction))
            Choose(direction == 0 ? 100 : Step(percent, direction));
        ApplyScale();
    }

    private static bool Shortcut(out int direction)
    {
        direction = 0;
#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
        if (!Input.GetKey(KeyCode.LeftCommand) && !Input.GetKey(KeyCode.RightCommand)) return false;
#else
        if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) return false;
#endif
        var selected = EventSystem.current?.currentSelectedGameObject;
        if (selected && selected.TryGetComponent<TMP_InputField>(out var field) && field.isFocused) return false;
        if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.Plus) || Input.GetKeyDown(KeyCode.KeypadPlus))
            direction = 1;
        else if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus))
            direction = -1;
        else return Input.GetKeyDown(KeyCode.Alpha0) || Input.GetKeyDown(KeyCode.Keypad0);
        return true;
    }

    internal void PanelOpened(RectTransform panel)
    {
        var selected = EventSystem.current?.currentSelectedGameObject;
        if (panel.parent == panels && selected)
            menu?.PanelOpened(panel, selected.transform as RectTransform);
    }

    private void LateUpdate()
    {
        Vector2 size = root.rect.size;
        if (size != lastSize && size.x > 0 && size.y > 0)
        {
            lastSize = size;
            if (startupPanel) startupPanel.Fit(size);
            if (playback && panels)
            {
                DesktopLayout.Playback(playback, panels, size.x);
                size.y -= playback.rect.height;
            }
            menu?.Resize(size);
            if (panels) DesktopLayout.KeepPanelsVisible(panels);
        }
        menu?.UpdateOpenMenu();
    }
}
