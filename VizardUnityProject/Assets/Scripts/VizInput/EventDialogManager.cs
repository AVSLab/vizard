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
using VizProtobufferMessage;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Checks every message for EventDialogs that need
/// to be created or updated. Creates new dialogs as needed.
/// Processes updates to EventDialogs.
/// </summary>
public class EventDialogManager : MonoBehaviour
{
    public AlertIconManager alertIconMgr;
    public GameObject eventDialogPanels;
    public GameObject singleConfirmationPanel; //Used in VR
    public InputField testMessageInputField;
    public List<VizEventReply> CurrentReplies = new List<VizEventReply>();

    private Dictionary<string, GameObject> existingPanels = new Dictionary<string, GameObject>();
    private readonly Dictionary<string, (Vector2 position, bool minimized)> legendLayout = new();
    private int lastProcessedIndex;
    private System.Action<VizMessage> replayDialog;
    private VizBroadcastSyncSettings appliedSync;
    private List<VizEventReply> lastSyncSettings = new List<VizEventReply>();
    public Dictionary<string, VizEventDialog> CurrentEventDialogs = new Dictionary<string, VizEventDialog>();
    private List<int[]> panelInGridPosition = new List<int[]>();

    private List<Vector2> gridLocations = new List<Vector2>()
    {
        new(0f, 0.25f), new(0f, 0f), new(0f, -0.25f),
        new(0.25f, 0.25f), new(0.25f, 0f), new(0.25f, -0.25f),
        new(-0.25f, 0.25f), new(-0.25f, 0f), new(-0.25f, -0.25f)
    };

    void Awake()
    {
        VizInputUtilities.eventDialogManager = this;
        if (testMessageInputField != null)
        {
            testMessageInputField.onSubmit.AddListener(SendTestMessage);
        }

        panelInGridPosition.Add(new int[9]);
        // Frame zero is already consumed when Update begins. Register its
        // dialogs in the trainer snapshot as well as creating the panels.
        ProcessEventDialogs(MessageList.FirstMessage);
    }

    internal int NextUnreadIndex => lastProcessedIndex + 1;

    internal void RemapAfterCompression(int nextUnreadIndex)
    {
        lastProcessedIndex = nextUnreadIndex - 1;
    }

    internal void StartRun(int index, bool keepLegendLayout = false)
    {
        if (!keepLegendLayout) legendLayout.Clear();
        foreach (var panel in existingPanels.Values)
        {
            if (!panel) continue;
            if (keepLegendLayout && panel.TryGetComponent<EventDialogHandler>(out var handler) && handler.IsLegend)
            {
                legendLayout[handler.eventHandlerID] = (((RectTransform)panel.transform).anchoredPosition,
                    !handler.eventDialogPanel.activeSelf);
            }
            panel.SetActive(false);
            alertIconMgr.RemoveButtonAndPanelFromInventory(panel);
            Destroy(panel);
        }
        existingPanels.Clear();
        // A run without a trainer will never receive an explicit sync-off packet.
        if (alertIconMgr) alertIconMgr.BlockButtonAccess(false);
        panelInGridPosition.Clear();
        panelInGridPosition.Add(new int[9]);
        VizInputUtilities.FirstSync = true;
        lastSyncSettings.Clear();
        appliedSync = null;
        CurrentReplies.Clear();
        CurrentEventDialogs.Clear();
        lastProcessedIndex = index - 1;
    }

    void Update()
    {
        if (!DataManager.IsLiveSim)
        {
            int current = MessageList.CurrentIndex;
            if (current == lastProcessedIndex || MessageList.DesiredNextIndex != -1) return;
            int start = MessageList.RunStartAt(current);
            if (current < lastProcessedIndex || lastProcessedIndex < start)
            {
                // Replay the text at the new time, preserving the user's legend layout within this run.
                StartRun(start, current < lastProcessedIndex && MessageList.RunStartAt(lastProcessedIndex) == start);
            }
            MessageList.ReplayDialogs(lastProcessedIndex + 1, current, replayDialog ??= ProcessEventDialogs);
            lastProcessedIndex = current;
            return;
        }

        // Sync packets are independent of SIM_UPDATE and can arrive while paused.
        // The listener publishes a new snapshot for each packet.
        var sync = MessageList.LatestBroadcastSyncSettings;
        if (DataManager.SocketIsReceiveOnly &&
            VizInputUtilities.ForceBroadcastSyncSettings && sync != null)
        {
            if (!ReferenceEquals(appliedSync, sync) || VizInputUtilities.FirstSync)
            {
                ApplyBroadcastSyncSettings(sync);
                appliedSync = sync;
            }
        }
        else
        {
            appliedSync = null;
            for (int desiredIndex = lastProcessedIndex + 1;
                 desiredIndex <= MessageList.CurrentIndex;
                 desiredIndex++)
            {
                VizMessage messageToProcess = MessageList.GetMessageAtIndex(desiredIndex);
                if (messageToProcess != null)
                {
                    ProcessEventDialogs(messageToProcess);
                }
                else
                {
                    desiredIndex = MessageList.SkipMissingSample(desiredIndex);
                }
            }
        }

        // Seeking the display backward must never reissue live commands.
        // StartRun and compression separately rebase this consumption cursor.
        lastProcessedIndex = System.Math.Max(lastProcessedIndex, MessageList.CurrentIndex);
    }

    internal static bool HasUniqueOptions(VizEventDialog dialog)
    {
        // Replies carry text, so two buttons with the same label cannot be
        // distinguished. Validate before touching the panel or its snapshot.
        if (dialog.DurationOfDisplay == -1) return true;
        var options = dialog.UserOptions;
        for (int i = 1; i < options.Count; ++i)
            for (int j = 0; j < i; ++j)
                if (options[i] == options[j]) return false;
        return true;
    }

    private static bool ValidateOptions(VizEventDialog dialog)
    {
        if (HasUniqueOptions(dialog)) return true;
        VizardGUISettings.UpdateErrorMessages(
            $"Ignoring dialog {dialog.EventHandlerID} because option labels must be unique.");
        return false;
    }

    private void ProcessEventDialogs(VizMessage currentMessage)
    {
        foreach (VizEventDialog dialog in currentMessage.VizEventDialogs)
        {
            if (!ValidateOptions(dialog)) continue;
            if (existingPanels.ContainsKey(dialog.EventHandlerID))
            {
                UpdatePanel(existingPanels[dialog.EventHandlerID], dialog, currentMessage.CurrentTime.SimTimeElapsed);
            }
            else
            {
                if (dialog.DurationOfDisplay != -1)
                {
                    BuildEventDialogPanel(dialog, currentMessage.CurrentTime.SimTimeElapsed);
                }
            }

            // A close is a command, never a member of the open-panel snapshot.
            lock (CurrentReplies)
            {
                if (dialog.DurationOfDisplay == -1) CurrentEventDialogs.Remove(dialog.EventHandlerID);
                else CurrentEventDialogs[dialog.EventHandlerID] = dialog.Clone();
            }
        }
    }

    private void ApplyBroadcastSyncSettings(VizBroadcastSyncSettings syncSettings)
    {
        if (syncSettings.ForceTrainerSettings || VizInputUtilities.FirstSync)
        {
            var previous = CurrentEventDialogs;
            CurrentEventDialogs = new Dictionary<string, VizEventDialog>();
            foreach (var dialog in syncSettings.CurrentEventDialogs)
            {
                if (dialog.DurationOfDisplay == -1) continue;
                string id = dialog.EventHandlerID;
                if (ValidateOptions(dialog)) CurrentEventDialogs[id] = dialog.Clone();
                else if (previous.TryGetValue(id, out var valid)) CurrentEventDialogs[id] = valid;
            }

            // The snapshot is authoritative even after every transient close
            // reply has been lost. Retire missing panels without echoing input.
            List<string> removed = null;
            foreach (var id in existingPanels.Keys)
                if (!CurrentEventDialogs.ContainsKey(id)) (removed ??= new List<string>()).Add(id);
            if (removed != null)
                foreach (var id in removed) RetirePanel(id);

            foreach (var vizEventDialogMsg in CurrentEventDialogs.Values)
            {
                string id = vizEventDialogMsg.EventHandlerID;
                if (!existingPanels.TryGetValue(id, out var existing))
                    BuildEventDialogPanel(vizEventDialogMsg, MessageList.CurrentMessage.CurrentTime.SimTimeElapsed);
                else if (!previous.TryGetValue(id, out var last) || !last.Equals(vizEventDialogMsg))
                    UpdatePanel(existing, vizEventDialogMsg, MessageList.CurrentMessage.CurrentTime.SimTimeElapsed);

                if (!existingPanels.TryGetValue(vizEventDialogMsg.EventHandlerID, out var panel)) continue;
                var handler = panel.GetComponent<EventDialogHandler>();
                // The trainer can open a dialog long after the first snapshot.
                // Apply access control independently of its initial visibility.
                handler.BlockButtonAccess(syncSettings.ForceTrainerSettings);
                // Visibility commands in a complete snapshot survive a dropped
                // transient reply. A default value only sets initial visibility.
                int status = vizEventDialogMsg.HideOnSelection;
                if (status == -100) handler.ApplyPanelVisibility(false);
                else if (status == -101 || (VizInputUtilities.FirstSync && status == 0))
                    handler.ApplyPanelVisibility(true);
            }

            alertIconMgr.BlockButtonAccess(syncSettings.ForceTrainerSettings && existingPanels.Count > 0);
            VizInputUtilities.FirstSync = false;

            List<VizEventReply> currentSyncSettings = new List<VizEventReply>();
            foreach (VizEventReply reply in syncSettings.DialogEvents)
            {
                // A retried destruction can refer to a previous use of this ID.
                if (!reply.EventHandlerDestroyed && !lastSyncSettings.Contains(reply))
                {
                    if (existingPanels.TryGetValue(reply.EventHandlerID, out var panel))
                    {
                        int status = CurrentEventDialogs[reply.EventHandlerID].HideOnSelection;
                        bool visibility = reply.Reply == "" || reply.Reply == "VizBroadcastReopenPanel";
                        // A minimized snapshot also supersedes older option presses.
                        if (status != -100 && (!visibility || status != -101))
                            panel.GetComponent<EventDialogHandler>().ApplyBroadcastPanelChoice(reply.Reply);
                    }
                }

                currentSyncSettings.Add(reply);
            }

            lastSyncSettings = currentSyncSettings;
        }
    }

    private static bool UseLegend(VizEventDialog dialog) =>
        dialog.IsLegend && !DataManager.UseVR && dialog.UserOptions.Count == 0;

    private static string PanelFormat(VizEventDialog dialog) =>
        string.Equals(dialog.DialogFormat, "NONE", System.StringComparison.OrdinalIgnoreCase)
            ? "" : dialog.DialogFormat.ToUpperInvariant();

    private void UpdatePanel(GameObject panel, VizEventDialog dialog, double time)
    {
        var old = panel.GetComponent<EventDialogHandler>();
        if (dialog.DurationOfDisplay == -1 ||
            (old.GetDialogType() == PanelFormat(dialog) && old.IsLegend == UseLegend(dialog)))
        {
            old.UpdateEventDialogPanel(dialog, time);
            return;
        }

        // Each severity has its own prefab. Retire the old controls without
        // emitting a close reply or carrying over a pending confirmation.
        var slot = old.GetGridLayoutStartingPositionIndices();
        var position = old.eventDialogPanel.GetComponent<RectTransform>().anchoredPosition;
        bool minimized = !old.eventDialogPanel.activeSelf && !old.confirmationPanel.activeSelf;
        RetirePanel(dialog.EventHandlerID);
        BuildEventDialogPanel(dialog, time);
        var replacement = existingPanels[dialog.EventHandlerID].GetComponent<EventDialogHandler>();
        if (slot[1] >= 0 && !replacement.IsLegend)
        {
            panelInGridPosition[slot[1]][slot[0]] = 1;
            replacement.SetGridLayoutStartingPositionIndices(slot[0], slot[1]);
            replacement.eventDialogPanel.GetComponent<RectTransform>().anchoredPosition = position;
            replacement.confirmationPanel.GetComponent<RectTransform>().anchoredPosition = position;
        }
        if (minimized && !dialog.ForceEventDialogMaximize && dialog.HideOnSelection != -100)
            replacement.ApplyPanelVisibility(false);
    }

    private void BuildEventDialogPanel(VizEventDialog dialogMsg, double simTimeAtDialogMsg)
    {
        string prefabPathToUse = "Prefabs/GUIPanels/EventDialogParent";

        if (DataManager.UseVR)
        {
            prefabPathToUse = "Prefabs/VR/VizardVR_EventDialogParent";
        }

        string formatToUse = PanelFormat(dialogMsg);
        prefabPathToUse += formatToUse;

        GameObject newPanel;

        try
        {
            newPanel = Instantiate(Resources.Load(prefabPathToUse) as GameObject,
                eventDialogPanels.transform);
        }
        catch
        {
            VizardGUISettings.UpdateErrorMessages(
                $"{dialogMsg.EventHandlerID} EventDialog requested format: {dialogMsg.DialogFormat}. This panel format is not supported.");
            if (VizardGUISettings.ConsoleLog) VizardGUISettings.ConsoleLog.SetActive(true);
            formatToUse = "";
            if (DataManager.UseVR)
            {
                newPanel = Instantiate(Resources.Load("Prefabs/VR/VizardVR_EventDialogParent") as GameObject,
                    eventDialogPanels.transform);
            }
            else
            {
                newPanel = Instantiate(Resources.Load("Prefabs/GUIPanels/EventDialogParent") as GameObject,
                    eventDialogPanels.transform);
            }
        }


        var handler = newPanel.GetComponent<EventDialogHandler>();
        handler.InitializePanel(dialogMsg, simTimeAtDialogMsg, this, formatToUse);
        if (UseLegend(dialogMsg))
        {
            var occupied = new HashSet<int>();
            foreach (var existing in existingPanels.Values)
                occupied.Add(existing.GetComponent<EventDialogHandler>().LegendSlot);
            int slot = 0;
            while (occupied.Contains(slot)) slot++;
            handler.ConfigureLegend(slot);
            if (legendLayout.Remove(dialogMsg.EventHandlerID, out var saved))
            {
                ((RectTransform)handler.transform).anchoredPosition = saved.position;
                if (saved.minimized && !dialogMsg.ForceEventDialogMaximize) handler.ApplyPanelVisibility(false);
            }
        }

        try
        {
            existingPanels.Add(dialogMsg.EventHandlerID, newPanel);
        }
        catch
        {
            Destroy(newPanel);
            VizardGUISettings.UpdateErrorMessages(
                $"Multiple EventDialog messages with EventHandlerID {dialogMsg.EventHandlerID} were sent in Frame Number {MessageList.CurrentMessage.CurrentTime.FrameNumber}.",
                true);
        }
    }
    
    public void ReceiveEventReply(VizEventReply reply, GameObject sender = null)
    {
        lock (CurrentReplies)
        {
            CurrentReplies.Add(reply);
            if (reply.EventHandlerDestroyed) CurrentEventDialogs.Remove(reply.EventHandlerID);
        }

        if (reply.EventHandlerDestroyed) RetirePanel(reply.EventHandlerID);
    }

    private void RetirePanel(string id)
    {
        if (!existingPanels.TryGetValue(id, out var panel)) return;
        existingPanels.Remove(id);
        if (!panel) return;
        panel.SetActive(false);
        var slot = panel.GetComponent<EventDialogHandler>().GetGridLayoutStartingPositionIndices();
        if (slot[1] >= 0) MakeSpaceInGridAvailable(slot[0], slot[1]);
        alertIconMgr.RemoveButtonAndPanelFromInventory(panel);
        Destroy(panel);
    }

    public void SendTestMessage(string testString)
    {
        VizEventReply testReply = new VizEventReply()
        {
            EventHandlerID = testString
        };

        ReceiveEventReply(testReply);
    }

    public void EventDialogMinimized(GameObject eventDialog, string panelType)
    {
        alertIconMgr.AddMinimizedPanel(eventDialog, panelType);
    }


    public void RemoveButtonAndPanelFromInventory(GameObject panel)
    {
        alertIconMgr.RemoveButtonAndPanelFromInventory(panel);
    }

    public void ShowEventConfirmationPanel(string eventReplyString)
    {
#if VIZARD_OPENXR
        singleConfirmationPanel.SetActive(true);
        singleConfirmationPanel.GetComponent<VizardVR_ConfirmationOnly>().ShowEventToConfirm(eventReplyString);
#endif
    }

    public void SetPanelRelayCurrentStatus(string eventHandlerID, int currentStatus)
    {
        if (CurrentEventDialogs.TryGetValue(eventHandlerID, out var dialog))
        {
            dialog.HideOnSelection = currentStatus;
        }
    }

    public void ReleaseButtonsOnAllEventDialogs()
    {
        foreach (string panelKey in existingPanels.Keys)
        {
            existingPanels[panelKey].GetComponent<EventDialogHandler>().BlockButtonAccess(false);
        }

        alertIconMgr.BlockButtonAccess(false);
    }

    public void SetPanelPosition(GameObject eventDialogParent)
    {
        RectTransform eventDialogPanelRect =
            eventDialogParent.GetComponent<EventDialogHandler>().eventDialogPanel.GetComponent<RectTransform>();
        RectTransform confPanelRect = eventDialogParent.GetComponent<EventDialogHandler>().confirmationPanel
            .GetComponent<RectTransform>();
        int loopCount = 0;
        int gridPositionIndex = 0;
        int offsetMultiplier = 0;
        bool foundPosition = false;
        while (!foundPosition)
        {
            int[] currentGridPositions = panelInGridPosition[loopCount];
            for (int i = 0; i < 9; i++)
            {
                if (currentGridPositions[i] == 0)
                {
                    gridPositionIndex = i;
                    offsetMultiplier = loopCount;
                    currentGridPositions[i] = 1;
                    panelInGridPosition[loopCount] = currentGridPositions;
                    foundPosition = true;
                    break;
                }
            }

            loopCount++;
            if (loopCount > panelInGridPosition.Count - 1)
            {
                panelInGridPosition.Add(new int[9]);
            }
        }

        Vector2 canvasDims = new Vector2(Mathf.Abs(eventDialogPanelRect.sizeDelta.x),
            Mathf.Abs(eventDialogPanelRect.sizeDelta.y));
        Vector2 panelPosition = gridLocations[gridPositionIndex];
        panelPosition.x *= canvasDims.x;
        panelPosition.y *= canvasDims.y;

        if (offsetMultiplier > 0)
        {
            panelPosition.x += 50f * offsetMultiplier;
            panelPosition.y -= 50f * offsetMultiplier;
        }

        eventDialogPanelRect.anchoredPosition = panelPosition;
        confPanelRect.anchoredPosition = panelPosition;
        eventDialogParent.GetComponent<EventDialogHandler>()
            .SetGridLayoutStartingPositionIndices(gridPositionIndex, offsetMultiplier);
    }

    private void MakeSpaceInGridAvailable(int gridPositionIndex, int gridLayerIndex)
    {
        int[] layerToChange = panelInGridPosition[gridLayerIndex];
        layerToChange[gridPositionIndex] = 0;
        panelInGridPosition[gridLayerIndex] = layerToChange;
    }
}
