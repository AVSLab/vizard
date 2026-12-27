// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class DesktopInterfaceTests
{
    [TestCase(80)]
    [TestCase(100)]
    [TestCase(125)]
    [TestCase(200)]
    public void ResizeAndMonitorChangesPreserveApparentSize(int percent)
    {
        float scale = 0;
        foreach (float measured in new[] { 1f, 2f, 0f, 1.5f, 1f })
        {
            scale = DesktopDisplay.Resolve(measured, scale);
            if (measured == 0) Assert.That(scale, Is.EqualTo(2), "Lost focus on Retina");
            foreach (int height in new[] { 480, 768, 2160 })
            {
                float factor = DesktopInterface.Scale(scale, percent, height, 0);
                Assert.That(factor / scale, Is.EqualTo(percent / 100f).Within(1e-5));
                Assert.That(factor * DesktopInterface.LabelScale(percent, false),
                    Is.EqualTo(scale).Within(1e-5), "Scene label zoom is separate");
            }
        }
    }

    [Test]
    public void EstimatedDisplayScaleSurvivesMissingDpiAndRecoversOnAnotherMonitor()
    {
        float scale = DesktopDisplay.Resolve(DesktopDisplay.EstimateScale(192), 0);
        Assert.AreEqual(2, scale);
        scale = DesktopDisplay.Resolve(DesktopDisplay.EstimateScale(0), scale);
        Assert.AreEqual(2, scale);
        Assert.AreEqual(1.25f, DesktopDisplay.Resolve(DesktopDisplay.EstimateScale(120), scale));
    }

    [Test]
    public void OnlyValidExplicitScriptHeightUsesLegacyScaling()
    {
        foreach (double invalid in new[] { -1d, 0, 300, double.NaN, double.PositiveInfinity })
            Assert.That(DesktopInterface.Scale(2, 125, 800, invalid), Is.EqualTo(2.5f));
        Assert.That(DesktopInterface.Scale(2, 125, 600, 800), Is.EqualTo(.75f));
        Assert.That(DesktopInterface.Scale(2, 125, 1200, 800), Is.EqualTo(1.5f));
        Assert.That(DesktopInterface.LabelScale(125, true), Is.EqualTo(1));
    }

    [TestCase(0, 0, 100)]
    [TestCase(100, 1, 110)]
    [TestCase(125, -1, 110)]
    [TestCase(80, -1, 80)]
    [TestCase(200, 1, 200)]
    public void KeyboardStepsUseTheSameLimitsAsSettings(int from, int direction, int expected)
    {
        Assert.That(DesktopInterface.Step(from, direction), Is.EqualTo(expected));
    }

    [TestCase(1f, 480, 1f, 640, 640)]
    [TestCase(1f, 960, 2f, 1280, 1280)]
    [TestCase(4f / 3f, 960, 2f, 1280, 960)]
    [TestCase(16f / 9f, 1080, 2f, 1920, 1080)]
    [TestCase(1f, 480, 0f, 480, 480)]
    public void AspectRatioAccountsForWindowMinimum(float aspect, int height, float scale, int w, int h)
    {
        Assert.That(AspectRatioMethods.WindowSize(aspect, height, scale), Is.EqualTo(new Vector2Int(w, h)));
    }

    private static RectTransform Box(string name, Transform parent = null)
    {
        var box = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        box.SetParent(parent, false);
        return box;
    }

    [TestCase(0, "125%")]
    [TestCase(768, "Script (768 px)")]
    public void SettingsPrefabReflectsActiveSizeWithoutWritingPreferences(int height, string caption)
    {
        var root = Box("GUIObjects");
        root.gameObject.SetActive(false);
        try
        {
            var scaler = root.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            var labels = Box("ScenarioObjectLabels", root);
            var watermark = Box("VizardWatermark", root);
            var desktop = root.gameObject.AddComponent<DesktopInterface>();
            desktop.Configure(scaler, 125, height);
            Assert.That(scaler.uiScaleMode, Is.EqualTo(CanvasScaler.ScaleMode.ConstantPixelSize));
            Assert.That(labels.localScale.x, Is.EqualTo(height > 0 ? 1f : .8f));
            Assert.That(watermark.localScale, Is.EqualTo(labels.localScale));

            var prefab = Resources.Load<GameObject>("Prefabs/GUIPanels/SettingsPanel");
            var panel = Object.Instantiate(prefab, root).GetComponentInChildren<SettingsPanelMethods>(true);
            panel.CreateInterfaceSizeControl(desktop);
            var oldInput = panel.GUIReferenceResolutionHeight;
            var dropdown = oldInput.transform.parent.Find("InterfaceSize").GetComponent<TMP_Dropdown>();
            Assert.That(oldInput.gameObject.activeSelf, Is.False);
            Assert.That(dropdown.options[dropdown.value].text, Is.EqualTo(caption));
            Assert.That(dropdown.options.Count, Is.EqualTo(DesktopInterface.Percentages.Length + (height > 0 ? 1 : 0)));
            Assert.That(panel.resetGUIReferenceResolution.GetComponentInChildren<TextMeshProUGUI>(true).text, Is.EqualTo("Reset"));
        }
        finally { Object.DestroyImmediate(root.gameObject); }
    }

    [TestCase(212, 3)]
    [TestCase(211, 2)]
    [TestCase(171, 1)]
    [TestCase(110, 0)]
    public void OverflowReservesRoomForMoreOnlyWhenNeeded(int width, int visible)
    {
        Assert.That(DesktopMenu.VisibleCount(width, new[] { 40f, 60f, 112f }), Is.EqualTo(visible));
    }

    [Test]
    public void SkyboxUnderMoreSurvivesPointerExitAndAcceptsASelection()
    {
        var root = Box("Canvas");
        try
        {
            root.gameObject.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var bar = Box("MenuBar", root);
            bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            var item = Box("View", bar);
            var image = item.gameObject.AddComponent<Image>();
            item.gameObject.AddComponent<Button>().targetGraphic = image;
            Box("Text", item).gameObject.AddComponent<TextMeshProUGUI>().text = "View";
            var sky = Object.Instantiate(Resources.Load<TMP_Dropdown>("Prefabs/GUIGenerics/GenericDropdown"), bar);
            sky.ClearOptions();
            sky.options.Add(new TMP_Dropdown.OptionData("Skybox"));
            sky.options.Add(new TMP_Dropdown.OptionData("Black"));
            // This synchronous test opens the dropdown before Unity's first Start pass.
            sky.SendMessage("Start");
            sky.alphaFadeSpeed = 0;
            var menu = new DesktopMenu(bar);
            menu.Resize(new Vector2(140, 240));
            var more = bar.Find("More").GetComponent<Button>();
            more.onClick.Invoke();
            var overflow = more.transform.Find("Overflow").gameObject;
            Assert.That(sky.transform.parent, Is.EqualTo(overflow.transform));
            sky.Show();
            menu.UpdateOpenMenu();

            // The full-screen TMP blocker takes focus even before the pointer moves.
            var exit = new PointerEventData(EventSystem.current);
            ExecuteEvents.Execute(overflow, exit, ExecuteEvents.pointerExitHandler);
            Assert.That(sky.IsExpanded && overflow.activeSelf, Is.True);
            var options = sky.transform.Find("Dropdown List").GetComponentsInChildren<Toggle>();
            options[1].isOn = true;
            Assert.That(sky.value, Is.EqualTo(1));
            // Release the temporary TMP list synchronously for this single-frame test.
            sky.enabled = false;
            sky.enabled = true;
            menu.UpdateOpenMenu();
            Assert.That(overflow.activeSelf, Is.False);

            more.onClick.Invoke();
            ExecuteEvents.Execute(overflow, exit, ExecuteEvents.pointerExitHandler);
            Assert.That(overflow.activeSelf, Is.False, "Normal dismissal resumes on reopening More");
        }
        finally { Object.DestroyImmediate(root.gameObject); }
    }

    [TestCase(640, 49, 192, 100, 241, true)]
    [TestCase(640, 162, 205, 170, 367, true)]
    [TestCase(640, 430, 205, 170, 260, true)]
    [TestCase(320, 115, 205, 170, 115, false)]
    public void SubmenuUsesRenderedEdgesAndScrolledRow(int width, int x, int menuWidth,
        int panelWidth, int expectedX, bool fits)
    {
        var root = Box("Canvas");
        try
        {
            root.localScale = Vector3.one * 2.5f;
            var container = Box("Panels", root);
            container.pivot = Vector2.up;
            container.sizeDelta = new Vector2(width, 400);
            container.localPosition = new Vector2(0, -25);
            var menu = Box("Menu viewport", root);
            menu.pivot = Vector2.up;
            menu.sizeDelta = new Vector2(menuWidth, 400);
            menu.localPosition = new Vector2(x, -25);
            var content = Box("Commands", menu);
            content.localPosition = new Vector2(0, 90);
            var row = Box("Selected command", content);
            row.pivot = Vector2.up;
            row.localPosition = new Vector2(0, -215);
            var panel = Box("Submenu", container);
            panel.pivot = Vector2.up;
            panel.sizeDelta = new Vector2(panelWidth, 60);
            Assert.That(DesktopLayout.PlaceBeside(panel, menu, row), Is.EqualTo(fits));
            Assert.That(panel.localPosition.x, Is.EqualTo(expectedX).Within(.01));
            Assert.That(panel.localPosition.y, Is.EqualTo(-125).Within(.01));
            content.localPosition = new Vector2(0, -170);
            DesktopLayout.PlaceBeside(panel, menu, row);
            Assert.That(panel.localPosition.y, Is.EqualTo(-340).Within(.01), "Keep clear of playback");
        }
        finally { Object.DestroyImmediate(root.gameObject); }
    }

    [Test]
    public void PointerCanMoveIntoTheFrameSelectorAndDismissBothMenus()
    {
        var root = Box("Canvas");
        try
        {
            var menu = Box("View", root).gameObject.AddComponent<ClosePanelOnExit>();
            var child = Box("Frame", root).gameObject.AddComponent<ClosePanelOnExit>();
            var option = Box("Hill", child.transform);
            menu.SetSubmenu(child);
            menu.OnPointerExit(new PointerEventData(EventSystem.current)
                { pointerCurrentRaycast = new RaycastResult { gameObject = option.gameObject } });
            Assert.That(menu.gameObject.activeSelf && child.gameObject.activeSelf, Is.True);
            child.OnPointerExit(new PointerEventData(EventSystem.current));
            Assert.That(menu.gameObject.activeSelf || child.gameObject.activeSelf, Is.False);
            menu.gameObject.SetActive(true);
            child.gameObject.SetActive(true);
            menu.SetSubmenu(child);
            menu.gameObject.SetActive(false);
            Assert.That(child.gameObject.activeSelf, Is.False, "Changing menus closes any transient submenu");
        }
        finally { Object.DestroyImmediate(root.gameObject); }
    }

    [Test]
    public void FrameArrowUsesItsFullRowAndCameraPickerReplacesMenuWhenTooNarrow()
    {
        var root = Box("Canvas");
        try
        {
            root.pivot = Vector2.up;
            root.sizeDelta = new Vector2(640, 480);
            var bar = Box("MenuBar", root);
            bar.anchorMin = bar.anchorMax = bar.pivot = Vector2.up;
            bar.anchoredPosition = Vector2.zero;
            bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            var button = Box("View", bar);
            var image = button.gameObject.AddComponent<Image>();
            var heading = button.gameObject.AddComponent<Button>();
            heading.targetGraphic = image;
            Box("Text", button).gameObject.AddComponent<TextMeshProUGUI>().text = "View";
            var popup = Box("ViewSubpanel", button);
            popup.anchorMin = popup.anchorMax = popup.pivot = Vector2.up;
            popup.sizeDelta = new Vector2(192, 590);
            popup.gameObject.AddComponent<ClosePanelOnExit>();
            var row = Box("Spacecraft Relative", popup);
            row.anchorMin = row.anchorMax = row.pivot = Vector2.up;
            row.sizeDelta = new Vector2(192, 20);
            row.anchoredPosition = new Vector2(0, -200);
            var arrow = Box("Arrow", row);
            arrow.sizeDelta = new Vector2(12, 12);
            var menu = new DesktopMenu(bar);
            menu.Resize(root.rect.size);
            heading.onClick.Invoke();
            menu.UpdateOpenMenu();
            var frame = Box("Frame", root);
            frame.gameObject.AddComponent<ClosePanelOnExit>();
            frame.anchorMin = frame.anchorMax = frame.pivot = Vector2.up;
            frame.sizeDelta = new Vector2(100, 60);
            menu.PanelOpened(frame, arrow);
            Assert.That(frame.localPosition, Is.EqualTo(new Vector3(192, -225)));
            popup.anchoredPosition = Vector2.up * 50;
            menu.UpdateOpenMenu();
            Assert.That(frame.localPosition, Is.EqualTo(new Vector3(192, -175)));

            root.sizeDelta = new Vector2(320, 240);
            menu.Resize(root.rect.size);
            menu.UpdateOpenMenu();
            var picker = Box("Camera target", root);
            picker.gameObject.AddComponent<SubpanelMethods>();
            picker.anchorMin = picker.anchorMax = picker.pivot = Vector2.up;
            picker.sizeDelta = new Vector2(170, 60);
            menu.PanelOpened(picker, row);
            Assert.That(popup.gameObject.activeSelf || frame.gameObject.activeSelf, Is.False);
            Assert.That(picker.gameObject.activeInHierarchy, Is.True);
            Assert.That(picker.localPosition.y, Is.InRange(-180f, 0f));
        }
        finally { Object.DestroyImmediate(root.gameObject); }
    }

    [Test]
    public void NarrowMenuRetainsActionsAndScrollsUntilItFitsAgain()
    {
        var bar = Box("MenuBar");
        try
        {
            bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            var item = Box("View", bar);
            var image = item.gameObject.AddComponent<Image>();
            var button = item.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            Box("Text", item).gameObject.AddComponent<TextMeshProUGUI>().text = "View";
            var popup = Box("ViewSubpanel", item);
            popup.gameObject.AddComponent<ClosePanelOnExit>();
            popup.anchorMin = popup.anchorMax = popup.pivot = Vector2.up;
            popup.sizeDelta = new Vector2(192, 590);
            // View can grow beyond the authored background when more commands are available.
            var layout = popup.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childControlHeight = false;
            Box("Commands", popup).sizeDelta = new Vector2(192, 592);
            Box("Model Inventory", popup).sizeDelta = new Vector2(192, 20);
            popup.gameObject.SetActive(false);
            int calls = 0;
            button.onClick.AddListener(() => { ++calls; popup.gameObject.SetActive(true); });
            var sky = Box("Skybox", bar);
            sky.sizeDelta = new Vector2(140, 25);
            sky.gameObject.AddComponent<TMP_Dropdown>();
            var menu = new DesktopMenu(bar);
            menu.Resize(new Vector2(95, 480 - 70));
            var more = bar.Find("More").GetComponent<Button>();
            more.onClick.Invoke();
            Assert.That(item.parent, Is.EqualTo(more.transform.Find("Overflow")));
            Assert.That(item.gameObject.activeInHierarchy, Is.True);
            button.onClick.Invoke();
            menu.UpdateOpenMenu();
            var scroll = popup.GetComponentInParent<ScrollRect>();
            Assert.That(scroll.enabled, Is.True);
            Assert.That(scroll.content.rect.height, Is.EqualTo(612));
            Assert.That(scroll.viewport.rect.height, Is.EqualTo(385));
            var thumb = scroll.viewport.Find("Scroll indicator");
            Assert.That(thumb.gameObject.activeSelf, Is.True);
            popup.anchoredPosition = new Vector2(0, 100);
            menu.Resize(new Vector2(900, 800));
            menu.UpdateOpenMenu();
            Assert.That(more.gameObject.activeSelf, Is.False);
            Assert.That(item.parent, Is.EqualTo(bar));
            Assert.That(sky.parent, Is.EqualTo(bar));
            Assert.That(scroll.enabled, Is.False);
            Assert.That(thumb.gameObject.activeSelf, Is.False);
            Assert.That(popup.anchoredPosition, Is.EqualTo(Vector2.zero));
            button.onClick.Invoke();
            Assert.That(calls, Is.EqualTo(2));
        }
        finally { Object.DestroyImmediate(bar.gameObject); }
    }

    [Test]
    public void CompactPlaybackLeavesRoomForLogoAndRestoresSingleRow()
    {
        var root = Box("GUIObjects");
        try
        {
            var logo = Box("VizardWatermark", root);
            var bar = Box("PlaybackControlsBar", root);
            var panels = Box("PanelLayoutCanvas", root);
            logo.SetAsLastSibling();
            var pause = Box("PlaybackPauseButton", bar);
            var range = Box("RangeToTargetGroup", pause);
            var rate = Box("DataRateGroup", bar);
            var fps = Box("FPSDisplay", bar);
            Box("BarOrganizer", bar);
            var time = Box("SimTimeElapsed", Box("CenterObjects", bar));
            time.gameObject.AddComponent<TextMeshProUGUI>();
            foreach (int width in new[] { 900, 599, 320, 600 })
            {
                DesktopLayout.Playback(bar, panels, width);
                Assert.That(bar.sizeDelta.y, Is.EqualTo(width < 600 ? 70 : 36));
                Assert.That(panels.offsetMin.y, Is.EqualTo(bar.sizeDelta.y));
                Assert.That(logo.anchoredPosition.y, Is.GreaterThan(bar.sizeDelta.y));
                Assert.That(logo.GetSiblingIndex(), Is.LessThan(bar.GetSiblingIndex()));
                Assert.That(time.rect.width, Is.Positive);
                Assert.That(time.GetComponent<TextMeshProUGUI>().textWrappingMode, Is.EqualTo(TextWrappingModes.Normal));
                Assert.That(range.anchoredPosition.x + pause.anchoredPosition.x, Is.InRange(100f, width - 100f));
                Assert.That(rate.anchoredPosition.y, Is.EqualTo(bar.sizeDelta.y));
                Assert.That(fps.anchoredPosition.y, Is.GreaterThan(rate.anchoredPosition.y));
                Assert.That(pause.anchoredPosition.y > time.anchoredPosition.y, Is.EqualTo(width < 600));
            }
        }
        finally { Object.DestroyImmediate(root.gameObject); }
    }

    [Test]
    public void OversizedDialogFitsAndRecoversAtRequestedZoom()
    {
        var container = Box("Panels");
        try
        {
            container.sizeDelta = new Vector2(320, 200);
            var panel = Box("Settings", container);
            panel.pivot = Vector2.up;
            panel.sizeDelta = new Vector2(460, 320);
            panel.gameObject.AddComponent<FocusPanel>();
            panel.localPosition = new Vector3(800, -600, 0);
            DesktopLayout.KeepPanelsVisible(container);
            Assert.That(panel.localScale.x, Is.EqualTo(.625f));
            Assert.That(panel.localPosition.y, Is.EqualTo(100));
            Assert.That(panel.localPosition.x + panel.rect.width * panel.localScale.x, Is.LessThanOrEqualTo(160));
            container.sizeDelta = new Vector2(1000, 800);
            DesktopLayout.KeepPanelsVisible(container);
            Assert.That(panel.localScale, Is.EqualTo(Vector3.one));
        }
        finally { Object.DestroyImmediate(container.gameObject); }
    }
}
#endif
