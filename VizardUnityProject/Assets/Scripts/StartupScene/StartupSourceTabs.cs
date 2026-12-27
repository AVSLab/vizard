// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Presentation and keyboard navigation for the two sources in VizardStartupScene.</summary>
public sealed class StartupSourceTabs : MonoBehaviour
{
    public Toggle playbackTab, liveTab;
    public RectTransform playback, live;
    public Button fileField, startButton;
    public TextMeshProUGUI filename, actionLabel, version;
    public GameObject quitConfirmation;

    private StartUpScreenManager screen;
    private Selectable[] tabOrder;
    private Outline keyboardFocus;
    private string displayedPath;
    private bool hasStatus;

    internal void Initialize(StartUpScreenManager manager)
    {
        screen = manager;
        version.text = Application.version;
        tabOrder = new Selectable[] { playbackTab, liveTab, screen.selectFileButton, screen.socketAddressInput,
            screen.rxOnlyToggle, screen.rxTxToggle, screen.liveStreamingToggle, screen.noDisplayToggle, startButton };
        fileField.onClick.AddListener(screen.SelectFileButtonClicked);
        liveTab.onValueChanged.AddListener(ShowSource);
        screen.socketAddressInput.onValueChanged.AddListener(_ => screen.errorText.text = "");
        ShowSource(liveTab.isOn);
    }

    private void ShowSource(bool streaming)
    {
        playback.gameObject.SetActive(!streaming);
        live.gameObject.SetActive(streaming);
        actionLabel.text = streaming ? "Connect" : "Start visualization";
        ((RectTransform)startButton.transform).SetSizeWithCurrentAnchors(
            RectTransform.Axis.Horizontal, streaming ? 110 : 169);
        screen.errorText.text = "";
        Resize();
    }

    private void Resize()
    {
        hasStatus = !string.IsNullOrEmpty(screen.errorText.text);
        RectTransform body = liveTab.isOn ? live : playback;
        var panel = (RectTransform)transform;
        const float footerAndGap = 79;
        float height = -body.anchoredPosition.y + body.rect.height + footerAndGap;
        if (hasStatus) height += screen.errorText.rectTransform.rect.height;
        panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        Fit(((RectTransform)panel.parent).rect.size);
    }

    internal void Fit(Vector2 available)
    {
        var panel = (RectTransform)transform;
        DesktopLayout.Fit(panel, available);
        // Hold the tabs still as the body expands. Center the two layouts around the same header.
        float middle = (playback.rect.height + live.rect.height) / 2;
        float delta = middle - (liveTab.isOn ? live : playback).rect.height;
        if (hasStatus) delta -= screen.errorText.rectTransform.rect.height;
        float room = Mathf.Max(0, available.y - panel.rect.height * panel.localScale.y);
        panel.anchoredPosition = Vector2.up * (Mathf.Clamp(delta * panel.localScale.y, -room, room) / 2);
    }

    internal void SetBusy(bool busy)
    {
        playbackTab.interactable = liveTab.interactable = fileField.interactable = startButton.interactable = !busy;
    }

    // The native picker, in-app browser and -loadFile all write the original path field.
    // Keep that exact string for opening the file and displaying the hover hint.
    private void LateUpdate() => Refresh();

    internal void Refresh()
    {
        string path = screen.filepathText.text;
        if (displayedPath != path)
        {
            displayedPath = path;
            filename.text = string.IsNullOrEmpty(path) ? "No file selected" : Path.GetFileName(path);
        }
        bool showStatus = !string.IsNullOrEmpty(screen.errorText.text);
        if (hasStatus != showStatus) Resize();
    }

    private void Update()
    {
        var events = EventSystem.current;
        if (!events) return;
        var selected = events.currentSelectedGameObject;
        if (keyboardFocus && keyboardFocus.gameObject != selected)
        {
            keyboardFocus.enabled = false;
            keyboardFocus = null;
        }
        if (!startButton.interactable || quitConfirmation.activeInHierarchy ||
            screen.VizardFileBrowser.fileBrowserPanel.activeInHierarchy) return;

        if (Input.GetKeyDown(KeyCode.Tab))
        {
            bool reverse = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            SelectNext(selected, reverse ? -1 : 1);
        }
        // The event system already submits a button or toggle focused with Tab.
        else if ((!selected || selected == screen.socketAddressInput.gameObject) &&
                 (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
        {
            screen.StartVisualizationButtonClicked();
        }
    }

    private void SelectNext(GameObject selected, int step)
    {
        int index = selected ? Array.IndexOf(tabOrder, selected.GetComponent<Selectable>()) : -1;
        if (index < 0 && step < 0) index = 0;
        for (int i = 0; i < tabOrder.Length; i++)
        {
            index = (index + step + tabOrder.Length) % tabOrder.Length;
            var next = tabOrder[index];
            if (!next.IsActive() || !next.IsInteractable()) continue;
            if (keyboardFocus) keyboardFocus.enabled = false;
            next.Select();
            if (!next.TryGetComponent(out keyboardFocus))
            {
                keyboardFocus = next.gameObject.AddComponent<Outline>();
                keyboardFocus.effectColor = new Color32(147, 204, 255, 255);
                keyboardFocus.effectDistance = new Vector2(1.5f, 1.5f);
            }
            keyboardFocus.enabled = true;
            if (next == screen.socketAddressInput) screen.socketAddressInput.ActivateInputField();
            return;
        }
    }
}
