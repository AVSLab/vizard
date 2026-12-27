// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using Messages = MessageList;

public sealed partial class AcceptanceProbe
{
    IEnumerator Subscribe()
    {
        float deadline = Time.realtimeSinceStartup + 20;
        StartUpScreenManager startup;
        while (!(startup = All<StartUpScreenManager>().FirstOrDefault(x => x.isActiveAndEnabled)))
        {
            if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException("No startup controls");
            yield return null;
        }
        yield return Wait();
        string[] args = Environment.GetCommandLineArgs();
        startup.sourceTabs.liveTab.isOn = true;
        startup.socketAddressInput.text = args[Array.IndexOf(args, "-acceptPublisher") + 1];
        startup.rxOnlyToggle.isOn = true;
        startup.noDisplayToggle.isOn = false;
        startup.StartVisualizationButtonClicked();
        Check(DataManager.IsLiveSim && DataManager.SocketIsReceiveOnly && !DataManager.InNoDisplayMode,
              "receive-only startup");
    }

    IEnumerator Broadcast()
    {
        const string id = "event-43";
        var manager = All<EventDialogManager>().Single(x => x.isActiveAndEnabled);
        Check(Messages.TimestepsTotal == 2 && Messages.FirstMessage.Settings?.MainCameraTarget == "Chaser" &&
              Messages.FirstMessage.CurrentTime.FrameNumber == 41, "sparse broadcast bound to setup " + Messages.TimestepsTotal);
        if (Messages.PlaybackPaused) VizardGUISettings.PlaybackManager.TogglePlaybackPause();

        IEnumerator Receive(string stage, Func<bool> received)
        {
            Debug.Log("ACCEPT REQUEST " + stage);
            float deadline = Time.realtimeSinceStartup + 8;
            while (!received() && Time.realtimeSinceStartup < deadline) yield return null;
            yield return Wait();
            Check(received(), "received " + stage + " frame " + Messages.CurrentMessage.CurrentTime.FrameNumber);
        }

        EventDialogHandler Panel(string text, bool locked)
        {
            var panels = manager.eventDialogPanels.GetComponentsInChildren<EventDialogHandler>(true);
            var panel = panels.Length == 1 ? panels[0] : null;
            Check(panel && panel.eventHandlerID == id && panel.eventDialogPanel.activeInHierarchy &&
                  panel.dialogText.text == text && manager.CurrentEventDialogs.Count == 1 &&
                  manager.CurrentEventDialogs[id].UserOptions.SequenceEqual(new[] { text + " option" }) &&
                  panel.optionButtonContainer.GetComponentsInChildren<UnityEngine.UI.Button>()
                      .Select(x => x.name).SequenceEqual(new[] { text + " option" }),
                  "single dialog " + text + " panels " + panels.Length);
            Check(panel && panel.eventDialogButtonBlocker.activeSelf == locked &&
                  manager.alertIconMgr.alertIconTrayButtonBlocker.activeSelf == locked, "trainer lock " + text);
            return panel;
        }

        yield return Receive("event", () => Messages.CurrentMessage.CurrentTime.FrameNumber == 43);
        Check(Messages.TimestepsTotal == 3 && Messages.CurrentMessage.VizEventDialogs.Count == 1 &&
              Messages.LatestBroadcastSyncSettings == null && VizInputUtilities.FirstSync, "single event without a trainer");
        var original = Panel("Event 43", false);
        if (!Messages.PlaybackPaused) VizardGUISettings.PlaybackManager.TogglePlaybackPause();
        foreach (string text in new[] { "Trainer", "Revised" })
        {
            yield return Receive(text, () => manager.CurrentEventDialogs.TryGetValue(id, out var d) &&
                                 d.DisplayString == text);
            Check(Panel(text, true) == original && original && Messages.TimestepsTotal == 3 && Messages.PlaybackPaused,
                  "paused in-place update " + text);
        }
        yield return Receive("close", () => manager.CurrentEventDialogs.Count == 0);
        Check(manager.eventDialogPanels.GetComponentsInChildren<EventDialogHandler>(true).Length == 0 &&
              !manager.alertIconMgr.alertIconTrayButtonBlocker.activeSelf, "empty snapshot retired panel");
        yield return Receive("Old", () => manager.CurrentEventDialogs.ContainsKey(id));
        Panel("Old", true);
        if (Messages.PlaybackPaused) VizardGUISettings.PlaybackManager.TogglePlaybackPause();
        yield return Receive("restart", () => Messages.CurrentMessage.CurrentTime.FrameNumber == 1);
        Panel("Restart", false);
        Check(Messages.LatestBroadcastSyncSettings == null && manager.CurrentReplies.Count == 0 &&
              VizInputUtilities.FirstSync, "new run cleared trainer state");
    }
}
