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
using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VizProtobufferMessage;
/// <summary>
/// Sets up, updates, and handles user input for a single EventDialog object
/// </summary>
public class EventDialogHandler : MonoBehaviour
{
    [Header("Event Dialog GUI Components")]
    public string eventHandlerID;
    public GameObject eventDialogPanel;
    public GameObject confirmationPanel;
    public Button confirmButton;
    public Button cancelButton;
    public Button exitButton;
    public TextMeshProUGUI dialogText;
    public TextMeshProUGUI confirmationText;
    public Transform optionButtonContainer;
    public GameObject eventDialogButtonBlocker;
    public GameObject confirmationDialogButtonBlocker;


    private double simTimeToStartDisplay; //nanoseconds
    private double durationOfDisplay; //nanoseconds
    private int hideOnSelection;
    private bool useSimTimeForDisplayDuration;
    private int confirmationPanelBehavior;
    public string panelType;
    internal int LegendSlot { get; private set; } = -1;
    internal bool IsLegend => LegendSlot >= 0;
    private EventDialogManager myManager;
    private readonly Dictionary<string, Button> optionButtonsDictionary = new();
    private readonly List<string> optionOrder = new();

    private string confirmationOptionString = "";

    private bool systemClockStarted;
    private DateTime displayStartTime;
    private GameObject inventoryButton;
    private bool leavePanelOnDisplayUntilClosedByUser;
    private bool autoClickConfirm;
    private bool firstUpdate = true;

    private int gridPositionIndex;
    private int gridLayerIndex = -1; // No slot until the first Update positions this panel.
 
    void Update()
    {
        if (firstUpdate)
        {
            if (!DataManager.UseVR && !IsLegend && gridLayerIndex < 0)
            {
                myManager.SetPanelPosition(this.gameObject);
            }
            firstUpdate = false;
        }

        if (!leavePanelOnDisplayUntilClosedByUser)
        {
            if ((MessageList.CurrentMessage.CurrentTime.SimTimeElapsed >= simTimeToStartDisplay))
            {
                if (useSimTimeForDisplayDuration)
                {
                    // Match subset export and rolling history at the exact deadline.
                    if (MessageList.CurrentMessage.CurrentTime.SimTimeElapsed >=
                        simTimeToStartDisplay + durationOfDisplay)
                    {
                        DestroyPanelOnDurationOfDisplayExpiration();
                    }
                }
                else //using system clock time
                {
                    if (!systemClockStarted)
                    {
                        displayStartTime = DateTime.Now;
                        systemClockStarted = true;
                        eventDialogPanel.SetActive(true);
                    }
                    else
                    {
                        TimeSpan timeInterval = DateTime.Now - displayStartTime;

                        if (timeInterval.TotalMilliseconds * 1000000 >
                            durationOfDisplay) //using TotalMilliseconds because it is a double instead of TotalSeconds which is an int
                        {
                            DestroyPanelOnDurationOfDisplayExpiration();
                        }
                    }
                }
            }
            else
            {
                eventDialogPanel.SetActive(false);
                confirmationPanel.SetActive(false);
                // Rearm only when rewinding before this command, never while
                // paused on the first sample of a recording or live session.
                systemClockStarted = false;
            }
        }

        if ((!DataManager.SocketIsReceiveOnly)&&(ArePanelsActive()==0))
        {
            myManager.SetPanelRelayCurrentStatus(eventHandlerID,-100);
        }
    }

    public void InitializePanel(VizEventDialog dialogMsg, double simTimeAtDialogMsg,
        EventDialogManager eventManager, string prefabType)
    {
        myManager = eventManager;
        this.name = dialogMsg.EventHandlerID;
        eventHandlerID = dialogMsg.EventHandlerID;
        dialogText.text = dialogMsg.DisplayString;
        panelType = prefabType;
        RefreshOptions(dialogMsg);

        confirmButton.onClick.AddListener(ConfirmButtonWasClicked);
        cancelButton.onClick.AddListener(CancelButtonWasClicked);
        if (exitButton != null)
        {
            exitButton.onClick.AddListener(PanelMinimizeButtonWasClicked);
        }

        SetSelectionPolicy(dialogMsg.HideOnSelection);
        confirmationPanelBehavior = dialogMsg.UseConfirmationPanel;

        simTimeToStartDisplay = simTimeAtDialogMsg;
        durationOfDisplay =
            dialogMsg.DurationOfDisplay; //If duration of display = 0, leave this panel open indefinitely, if -1 close immediately
        if (durationOfDisplay >= 0)
        {
            eventDialogPanel.SetActive(true);
            confirmationPanel.SetActive(false);
            displayStartTime = DateTime.Now;
            systemClockStarted = true;
            if (durationOfDisplay == 0)
            {
                leavePanelOnDisplayUntilClosedByUser = true;
            }
        }

        useSimTimeForDisplayDuration = dialogMsg.UseSimElapsedTimeForDuration;

        if (hideOnSelection == -100) ApplyPanelVisibility(false);
    }

    // Reuse the information panel, its drag handler and the notification tray.
    // The upper-left pivot keeps the heading still as the text changes height.
    internal void ConfigureLegend(int slot)
    {
        LegendSlot = slot;
        const float width = 158f;
        var panel = (RectTransform)eventDialogPanel.transform;
        panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.up;
        panel.anchoredPosition = new Vector2(9f, -9f - slot * 100f);
        panel.GetComponent<Image>().color = new Color(.095f, .13f, .19f, .93f);
        var content = (RectTransform)dialogText.transform.parent;
        var border = (RectTransform)content.parent;
        border.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
        content.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
        dialogText.GetComponent<LayoutElement>().preferredWidth = width - 10f;
        dialogText.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width - 10f);
    }

    private void OptionButtonWasClicked(string buttonOption)
    {
        if (confirmationPanelBehavior != -1) //Require confirmation of option choice
        {
            confirmationPanel.SetActive(true);
            myManager.SetPanelRelayCurrentStatus(eventHandlerID, -102);
            confirmationPanel.transform.parent.transform.parent.SetAsLastSibling();
            if (hideOnSelection != -1)
            {
                eventDialogPanel.SetActive(false);
            }
            confirmationOptionString = buttonOption;
            confirmationText.text =
                "Please confirm your choice: " + confirmationOptionString;

            if (autoClickConfirm)
            {
                StartCoroutine(AutoButtonPress(confirmButton));
                autoClickConfirm = false;
            }
        }
        else //Do not show confirmation panel, just send back event
        {
            bool selfDestructOnSelection = (hideOnSelection!= -1);
            SendDialogEvent(buttonOption, selfDestructOnSelection);
        }
    }

    private IEnumerator AutoButtonPress(Button buttonToPress)
    {
        yield return new WaitForSecondsRealtime(0.2f);
        if (!buttonToPress) yield break;
        EventSystem.current.SetSelectedGameObject(buttonToPress.gameObject, new BaseEventData(EventSystem.current));
        yield return new WaitForSecondsRealtime(0.5f);
        if (!buttonToPress) yield break;
        ExecuteEvents.Execute(buttonToPress.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
    }

    private void ConfirmButtonWasClicked()
    {
        if (!confirmationPanel.activeSelf || !optionButtonsDictionary.ContainsKey(confirmationOptionString)) return;
        if (hideOnSelection != -1)
        {
            eventDialogPanel.SetActive(false);
        }
        confirmationPanel.SetActive(false);
        bool selfDestructOnSelection = (hideOnSelection!= -1);
        SendDialogEvent(confirmationOptionString, selfDestructOnSelection);
        
        confirmationOptionString = "";

    }

    private void CancelButtonWasClicked()
    {
        confirmationPanel.SetActive(false);
        eventDialogPanel.SetActive(true);
        if (!DataManager.SocketIsReceiveOnly)
        {
            myManager.SetPanelRelayCurrentStatus(eventHandlerID, -101);
        }
        confirmationOptionString = "";
    }

    // Applying a trainer snapshot is not a local button press. In particular,
    // it must not send a reply or create duplicate minimized-panel buttons.
    internal void ApplyPanelVisibility(bool visible)
    {
        if (!visible)
        {
            // A pending automatic press belongs to the previous trainer state.
            StopAllCoroutines();
            autoClickConfirm = false;
        }
        confirmationOptionString = "";
        confirmationPanel.SetActive(false);
        eventDialogPanel.SetActive(visible);
        if (visible)
        {
            RemovePanelFromInventory();
        }
        else
        {
            myManager.EventDialogMinimized(gameObject, panelType);
        }
    }

    public void PanelMinimizeButtonWasClicked()
    {
        SendDialogEvent("", false);
        confirmationOptionString = "";
        eventDialogPanel.SetActive(false);
        if (!DataManager.SocketIsReceiveOnly)
        {
            myManager.SetPanelRelayCurrentStatus(eventHandlerID, -100);
        }
        myManager.EventDialogMinimized(this.gameObject, panelType);
    }
    
    private void DestroyPanelOnDurationOfDisplayExpiration()
    {
        confirmationPanel.SetActive(false);
        eventDialogPanel.SetActive(false);
        hideOnSelection = 2; //Destroy panel because it has run out of display time
        SendDialogEvent("", true);
    }

    private void SendDialogEvent(string option, bool panelIsDestroyed)
    {
        VizEventReply newReply = new VizEventReply()
        {
            EventHandlerID = eventHandlerID,
            Reply = option,
            EventHandlerDestroyed = panelIsDestroyed
        };

        myManager.ReceiveEventReply(newReply, this.gameObject);
        confirmationPanel.SetActive(false);
        eventDialogPanel.SetActive(hideOnSelection==-1);
    }

    private bool RefreshOptions(VizEventDialog message)
    {
        bool changed = optionOrder.Count != message.UserOptions.Count;
        for (int i = 0; !changed && i < optionOrder.Count; ++i)
            changed = optionOrder[i] != message.UserOptions[i];
        if (!changed) return false;

        foreach (var button in optionButtonsDictionary.Values)
        {
            button.gameObject.SetActive(false);
            button.onClick.RemoveAllListeners();
            Destroy(button.gameObject);
        }
        optionButtonsDictionary.Clear();
        optionOrder.Clear();
        string path = DataManager.UseVR ? "Prefabs/VR/VizardVR_GenericLabeledButtonCentered"
            : "Prefabs/GUIGenerics/TMPLabeledButtonCentered";
        foreach (string option in message.UserOptions)
        {
            var button = Instantiate(Resources.Load<GameObject>(path), optionButtonContainer).GetComponent<Button>();
            button.name = option;
            button.GetComponentInChildren<TextMeshProUGUI>().text = option;
            button.onClick.AddListener(() => OptionButtonWasClicked(option));
            optionButtonsDictionary.Add(option, button);
            optionOrder.Add(option);
        }
        return true;
    }

    public void UpdateEventDialogPanel(VizEventDialog updateMsg, double simTimeAtUpdateMsg)
    {
        durationOfDisplay = updateMsg.DurationOfDisplay;
        if (durationOfDisplay == -1)
        {
            hideOnSelection = 2; //Destroy panel because it has run out of display time
            SendDialogEvent("", true); //Tell Basilisk the panel has been destroyed
        }
        else
        {
            leavePanelOnDisplayUntilClosedByUser = durationOfDisplay == 0;

            // A pending confirmation belongs to the question and options that
            // were on screen when the user selected it.
            bool optionsChanged = RefreshOptions(updateMsg);
            bool changed = optionsChanged || dialogText.text != updateMsg.DisplayString ||
                           confirmationPanelBehavior != updateMsg.UseConfirmationPanel;
            if (changed || updateMsg.ForceEventDialogMaximize)
            {
                StopAllCoroutines();
                autoClickConfirm = false;
                if (confirmationPanel.activeSelf || updateMsg.ForceEventDialogMaximize)
                    ApplyPanelVisibility(true);
            }
            dialogText.text = updateMsg.DisplayString;

            SetSelectionPolicy(updateMsg.HideOnSelection);
            confirmationPanelBehavior = updateMsg.UseConfirmationPanel;

            simTimeToStartDisplay = simTimeAtUpdateMsg;
            
            useSimTimeForDisplayDuration = updateMsg.UseSimElapsedTimeForDuration;
            if (!useSimTimeForDisplayDuration)
            {
                displayStartTime = DateTime.Now;
                systemClockStarted = true;
            }

        }
    }

    private void SetSelectionPolicy(int policy)
    {
        hideOnSelection = policy;
        if (exitButton) exitButton.gameObject.SetActive(policy != -1);
    }

    public string GetDialogType()
    {
        return panelType;
    }

    public void AddInventoryButton(GameObject button)
    {
        inventoryButton = button;
        inventoryButton.GetComponent<Button>().onClick.AddListener(TogglePanelDisplay);
    }

    public GameObject GetInventoryButton()
    {
        return inventoryButton;
    }

    private void RemovePanelFromInventory()
    {
        if (inventoryButton != null)
        {
            inventoryButton.GetComponent<Button>().onClick.RemoveListener(TogglePanelDisplay);
        }

        myManager.RemoveButtonAndPanelFromInventory(this.gameObject);
        inventoryButton = null;
    }

    public void TogglePanelDisplay()
    {
        eventDialogPanel.SetActive(!eventDialogPanel.activeSelf);
        if (eventDialogPanel.activeSelf)
        {
            RemovePanelFromInventory();
            if (DataManager.IsLiveSim && !DataManager.SocketIsReceiveOnly)
            {
                VizEventReply newReply = new VizEventReply()
                {
                    EventHandlerID = eventHandlerID,
                    Reply = "VizBroadcastReopenPanel"
                };

                myManager.ReceiveEventReply(newReply, this.gameObject);
                myManager.SetPanelRelayCurrentStatus(eventHandlerID, -101);
            }
        }else
        {
            myManager.SetPanelRelayCurrentStatus(eventHandlerID, -100);
        }
    }

    private int ArePanelsActive()
    {
        if (confirmationPanel.activeSelf)
        {
            return 2;
        }

        if (eventDialogPanel.activeSelf)
        {
            return 1;
        }

        return 0;
    }

    public void ApplyBroadcastPanelChoice(string option)
    {
        if (option == "")
        {
            // A deferred exit click could undo the next trainer snapshot.
            if (eventDialogPanel.activeSelf) ApplyPanelVisibility(false);
        }
        else if (option == "VizBroadcastReopenPanel")
        {
            ApplyPanelVisibility(true);
        }
        else if (optionButtonsDictionary.TryGetValue(option, out var buttonToClick))
        {
            // A retry may name an option withdrawn by the current snapshot.
            eventDialogPanel.SetActive(true);
            RemovePanelFromInventory();
            autoClickConfirm = true;
            StartCoroutine(AutoButtonPress(buttonToClick));
        }
    }

    public void BlockButtonAccess(bool blockButtons)
    {
        if (!DataManager.UseVR)
        {
            eventDialogButtonBlocker.SetActive(blockButtons);
            confirmationDialogButtonBlocker.SetActive(blockButtons);
        }
    }

    public void SetGridLayoutStartingPositionIndices(int gridPosition, int offsetMultiplier)
    {
        gridPositionIndex = gridPosition;
        gridLayerIndex = offsetMultiplier;
    }

    public int[] GetGridLayoutStartingPositionIndices()
    {
        return new [] {gridPositionIndex, gridLayerIndex};
    }
}
