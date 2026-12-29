/*
 ISC License

 Copyright (c) 2026, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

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
#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using UnityEngine;
using VizProtobufferMessage;

/// <summary>Exercise the receive-only dialog manager with SIM_UPDATE and optional SYNC_SETTINGS messages.</summary>
public class BroadcastEventDialogTests : PlaybackTestFixture
{
    private const string DialogId = "Maneuver";
    private EventDialogManager manager;
    private EventDialogManager previousManager;
    private (bool live, bool receiveOnly, bool mostRecent) previousStream;
    private (bool forceSync, bool firstSync) previousSync;

    [SetUp]
    public void SetUpBroadcast()
    {
        previousStream = (DataManager.IsLiveSim, DataManager.SocketIsReceiveOnly, DataManager.DisplayMostRecentMessage);
        previousSync = (VizInputUtilities.ForceBroadcastSyncSettings, VizInputUtilities.FirstSync);
        previousManager = VizInputUtilities.eventDialogManager;
        DataManager.IsLiveSim = true;
        DataManager.SocketIsReceiveOnly = true;
        VizInputUtilities.ResetVizInputUtilities();

        // Awake reads frame zero. Deliver dialogs on subsequent frames through Update.
        MessageList.AddLiveMessage(Frame());
        var root = new GameObject("Broadcast dialogs", typeof(RectTransform));
        manager = root.AddComponent<EventDialogManager>();
        manager.eventDialogPanels = root;
        var tray = Resources.Load<GameObject>("Prefabs/GUIPanels/AlertIconTray");
        manager.alertIconMgr = Object.Instantiate(tray, root.transform).GetComponent<AlertIconManager>();
    }

    [TearDown]
    public void TearDownBroadcast()
    {
        if (manager != null)
        {
            Object.DestroyImmediate(manager.gameObject);
        }
        VizInputUtilities.eventDialogManager = previousManager;
        (VizInputUtilities.ForceBroadcastSyncSettings, VizInputUtilities.FirstSync) = previousSync;
        (DataManager.IsLiveSim, DataManager.SocketIsReceiveOnly, DataManager.DisplayMostRecentMessage) = previousStream;
    }

    private static VizMessage Frame()
    {
        return new VizMessage
        {
            CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = MessageList.TimestepsTotal + 1 }
        };
    }

    private static VizEventDialog Dialog(string text)
    {
        return new VizEventDialog { EventHandlerID = DialogId, DisplayString = text, UserOptions = { "Acknowledge" } };
    }

    private void Advance(string text = null, VizBroadcastSyncSettings sync = null)
    {
        var frame = Frame();
        if (text != null)
        {
            frame.VizEventDialogs.Add(Dialog(text));
        }
        MessageList.AddLiveMessage(frame);
        MessageList.LatestBroadcastSyncSettings = sync;
        MessageList.SetNextIndex(MessageList.TimestepsTotal - 1);

        // Dispatch one Unity update synchronously, without a socket or a running simulation.
        manager.SendMessage("Update", SendMessageOptions.RequireReceiver);
    }

    private EventDialogHandler SinglePanel(string text)
    {
        var panels = manager.GetComponentsInChildren<EventDialogHandler>(true);
        Assert.That(panels, Has.Length.EqualTo(1));
        Assert.AreEqual(DialogId, panels[0].eventHandlerID);
        Assert.AreEqual(text, panels[0].dialogText.text);
        Assert.AreEqual(text, manager.CurrentEventDialogs[DialogId].DisplayString);
        return panels[0];
    }

    [Test]
    public void LegendUpdatesInPlaceWhileMinimizedAndRestoresCurrentText()
    {
        void Send(string text, bool close = false)
        {
            var frame = Frame();
            var legend = new VizEventDialog
            {
                EventHandlerID = DialogId, DisplayString = text, IsLegend = true,
                DurationOfDisplay = close ? -1 : 0
            };
            frame.VizEventDialogs.Add(VizEventDialog.Parser.ParseFrom(Google.Protobuf.MessageExtensions.ToByteArray(legend)));
            MessageList.AddLiveMessage(frame);
            MessageList.SetNextIndex(MessageList.TimestepsTotal - 1);
            manager.SendMessage("Update");
        }

        Send("Aligning");
        var panel = SinglePanel("Aligning");
        Assert.IsTrue(panel.IsLegend);
        var rect = (RectTransform)panel.eventDialogPanel.transform;
        Assert.AreEqual(Vector2.up, rect.anchorMin);
        Assert.AreEqual(Vector2.up, rect.pivot);
        var dragged = new Vector2(30, -60); // [display px]
        ((RectTransform)panel.transform).anchoredPosition = dragged;
        panel.exitButton.onClick.Invoke();
        Assert.IsFalse(panel.eventDialogPanel.activeSelf);
        Assert.IsTrue(manager.alertIconMgr.notificationButton.gameObject.activeSelf);
        const string updated = "<color=#ff66c4>Scanning</color>";
        Send(updated);
        Assert.AreSame(panel, SinglePanel(updated));
        Assert.IsFalse(panel.eventDialogPanel.activeSelf);
        manager.alertIconMgr.DisplayAvailablePanels();
        Assert.IsTrue(panel.eventDialogPanel.activeSelf);
        Assert.AreEqual(dragged, ((RectTransform)panel.transform).anchoredPosition);
        Assert.IsFalse(manager.alertIconMgr.notificationButton.gameObject.activeSelf);
        Send("", true);
        Assert.IsEmpty(manager.CurrentEventDialogs);
    }

    [Test]
    public void BroadcastWithoutTrainerOpensSimulationDialog()
    {
        Advance("Ready");
        Assert.IsTrue(SinglePanel("Ready").eventDialogPanel.activeInHierarchy);
    }

    [Test]
    public void BroadcastUpdatesExistingPanelInPlace()
    {
        Advance("Ready");
        var panel = SinglePanel("Ready");
        Advance("Executing");
        Assert.AreSame(panel, SinglePanel("Executing"));
    }

    [Test]
    public void MissingSettingsKeepFirstSyncPending()
    {
        Advance();
        Advance();
        Assert.IsTrue(VizInputUtilities.FirstSync);
        Assert.IsTrue(VizInputUtilities.ForceBroadcastSyncSettings);
    }

    [Test]
    public void LateTrainerSettingsTakePrecedenceOverSimulationDialog()
    {
        Advance("Ready");
        var panel = SinglePanel("Ready");
        var sync = new VizBroadcastSyncSettings
        {
            ForceTrainerSettings = true,
            CurrentEventDialogs = { Dialog("Trainer command") }
        };
        Advance("Simulation command", sync);
        Assert.AreSame(panel, SinglePanel("Trainer command"));
        Assert.IsFalse(VizInputUtilities.FirstSync);
        Assert.IsTrue(manager.alertIconMgr.alertIconTrayButtonBlocker.activeSelf);
    }

    [Test]
    public void RepeatedTrainerReplyReopensPanelOnlyOnce()
    {
        var sync = new VizBroadcastSyncSettings
        {
            ForceTrainerSettings = true,
            CurrentEventDialogs = { Dialog("Ready") }
        };
        Advance(sync: sync);
        var panel = SinglePanel("Ready");
        panel.PanelMinimizeButtonWasClicked();
        Assert.IsFalse(panel.eventDialogPanel.activeSelf);

        var reopen = sync.Clone();
        reopen.DialogEvents.Add(new VizEventReply { EventHandlerID = DialogId, Reply = "VizBroadcastReopenPanel" });
        Advance(sync: reopen);
        Assert.IsTrue(panel.eventDialogPanel.activeSelf);

        // A repeated reply is a separate protobuf instance with the same contents.
        panel.PanelMinimizeButtonWasClicked();
        Advance(sync: reopen.Clone());
        Assert.AreSame(panel, SinglePanel("Ready"));
        Assert.IsFalse(panel.eventDialogPanel.activeSelf);

        // Once the reply leaves the trainer's list, issuing it again is a new action.
        Advance(sync: sync);
        Assert.IsFalse(panel.eventDialogPanel.activeSelf);
        Advance(sync: reopen.Clone());
        Assert.IsTrue(panel.eventDialogPanel.activeSelf);
    }

    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void RestartDropsOnlyStaleTrainerDialogs(bool restart, bool fresh)
    {
        var old = new VizBroadcastSyncSettings { ForceTrainerSettings = true, CurrentEventDialogs = { Dialog("Previous") } };
        Advance(sync: old);
        var obj = new GameObject("Controller");
        try
        {
            obj.AddComponent<VizInputAccumulator>();
            var ctrl = obj.AddComponent<DirectCommunicationController>();
            ctrl.ConnectEventDialogManager(manager);
            void Send(VizMessage msg)
            {
                var req = new NetMQ.NetMQMessage();
                req.Append("SIM_UPDATE");
                req.Append(Google.Protobuf.MessageExtensions.ToByteArray(msg));
                ctrl.ReceiveVizMessageSubSocket(req);
            }
            var f = Frame();
            // Frame zero loaded with inherited lighting.
            f.Settings = new VizMessage.Types.VizSettingsPb { Ambient = -1, SpacecraftShadowBrightness = -1 };
            f.CurrentTime.FrameNumber = 8;
            Send(f);
            f.CurrentTime.FrameNumber = restart ? 1 : 9;
            f.VizEventDialogs.Add(Dialog("Current"));
            Send(f);
            MessageList.CurrentIndex = MessageList.TimestepsTotal - 1;
            if (fresh)
                MessageList.LatestBroadcastSyncSettings = new VizBroadcastSyncSettings
                    { ForceTrainerSettings = true, CurrentEventDialogs = { Dialog("Fresh") } };
            ctrl.Update();
            manager.SendMessage("Update");
            Assert.AreEqual(fresh ? "Fresh" : restart ? "Current" : "Previous", manager.CurrentEventDialogs[DialogId].DisplayString);
        }
        finally { Object.DestroyImmediate(obj); }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void NewCommandIsProcessedWhenCompressionReusesIndices(bool compress)
    {
        Advance();
        Advance();
        Advance();
        if (compress) MessageList.CompressLiveMessages(1, 2);
        Advance("New command");
        Assert.IsTrue(SinglePanel("New command").eventDialogPanel.activeInHierarchy);
    }

    [Test]
    public void CompressionPreservesPendingDialogAndDoesNotRepeatConsumedCommands()
    {
        Advance("First");
        Advance();
        Advance(); // A discardable sample between the two retained commands.
        Advance();
        var pending = Frame();
        pending.VizEventDialogs.Add(Dialog("Pending"));
        MessageList.AddLiveMessage(pending);
        MessageList.CompressLiveMessages(1, 2);
        MessageList.SetNextIndex(MessageList.TimestepsTotal - 1);
        manager.SendMessage("Update");
        SinglePanel("Pending");
        Assert.AreEqual(5, MessageList.TimestepsTotal);
        Assert.AreEqual("First", MessageList.GetMessageAtIndex(1).VizEventDialogs[0].DisplayString);
    }

    [Test]
    public void OpeningTrainerDialogIsDisplayedAndSentExactlyOnce()
    {
        DataManager.SocketIsReceiveOnly = false;
        MessageList.FirstMessage.VizEventDialogs.Add(Dialog("Initial"));
        MessageList.CurrentMessage.VizEventDialogs.Add(Dialog("Initial"));
        var go = new GameObject("Trainer", typeof(RectTransform));
        go.SetActive(false);
        try
        {
            var trainer = go.AddComponent<EventDialogManager>();
            trainer.eventDialogPanels = go;
            trainer.alertIconMgr = manager.alertIconMgr;
            var accumulator = new GameObject("Input");
            accumulator.transform.SetParent(go.transform);
            var input = accumulator.AddComponent<VizInputAccumulator>();
            input.eventDialogManager = trainer;
            go.SetActive(true);
            trainer.SendMessage("Update");
            Assert.AreEqual(1, go.GetComponentsInChildren<EventDialogHandler>(true).Length);
            var sent = input.GetInputResponseMessage().BroadcastSyncSettings.CurrentEventDialogs;
            Assert.AreEqual(1, sent.Count);
            Assert.AreEqual(DialogId, sent[0].EventHandlerID);
            Assert.AreEqual("Initial", sent[0].DisplayString);
            Assert.AreNotSame(MessageList.FirstMessage.VizEventDialogs[0], trainer.CurrentEventDialogs[DialogId]);
        }
        finally { Object.DestroyImmediate(go); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TrainerDialogChangesDoNotRequireAnotherSimulationFrame(bool advance)
    {
        Advance("Original");
        var sync = new VizBroadcastSyncSettings { ForceTrainerSettings = true, CurrentEventDialogs = { Dialog("Last command") } };
        if (advance) Advance(sync: sync);
        else
        {
            MessageList.LatestBroadcastSyncSettings = sync;
            manager.SendMessage("Update");
        }
        var panel = SinglePanel("Last command");
        panel.PanelMinimizeButtonWasClicked();
        manager.SendMessage("Update");
        Assert.IsFalse(panel.eventDialogPanel.activeSelf);
        Assert.AreSame(panel, SinglePanel("Last command"));
    }

    [Test]
    public void RestartReleasesTrayUntilNewTrainerForcesSync()
    {
        Advance(sync: new VizBroadcastSyncSettings { ForceTrainerSettings = true, CurrentEventDialogs = { Dialog("Old") } });
        Assert.IsTrue(manager.alertIconMgr.alertIconTrayButtonBlocker.activeSelf);
        MessageList.LatestBroadcastSyncSettings = null;
        manager.StartRun(MessageList.TimestepsTotal);
        Advance("Current");
        Assert.AreEqual("Current", manager.CurrentEventDialogs[DialogId].DisplayString);
        Assert.IsFalse(manager.alertIconMgr.alertIconTrayButtonBlocker.activeSelf);
        Advance(sync: new VizBroadcastSyncSettings { ForceTrainerSettings = true, CurrentEventDialogs = { Dialog("New trainer") } });
        Assert.IsTrue(manager.alertIconMgr.alertIconTrayButtonBlocker.activeSelf);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TimedDialogExpiresOnce(bool simulationClock)
    {
        DataManager.SocketIsReceiveOnly = false;
        var timed = Dialog("Timeout");
        timed.DurationOfDisplay = 1e9; // [ns]
        timed.UseSimElapsedTimeForDuration = simulationClock;
        var frame = Frame();
        frame.VizEventDialogs.Add(timed);
        MessageList.AddLiveMessage(frame);
        MessageList.SetNextIndex(1);
        manager.SendMessage("Update");
        var panel = SinglePanel("Timeout");
        if (simulationClock) MessageList.CurrentMessage.CurrentTime.SimTimeElapsed = 2e9; // [ns]
        else SetExpiredWallTime(panel);
        panel.SendMessage("Update");
        var input = manager.gameObject.AddComponent<VizInputAccumulator>();
        input.eventDialogManager = manager;
        var replies = input.GetInputResponseMessage().Replies;
        Assert.AreEqual(1, replies.Count);
        Assert.AreEqual(DialogId, replies[0].EventHandlerID);
        Assert.IsTrue(replies[0].EventHandlerDestroyed);
        Assert.IsEmpty(input.GetInputResponseMessage().Replies);
    }

    private static void SetExpiredWallTime(EventDialogHandler panel)
    {
        typeof(EventDialogHandler).GetField("displayStartTime",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .SetValue(panel, System.DateTime.Now.AddSeconds(-2)); // [s]
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OpeningDialogUsesSelectedClockWhileFirstFrameIsHeld(bool simulationClock)
    {
        var timed = Dialog("Timeout");
        timed.DurationOfDisplay = 1e9; // [ns]
        timed.UseSimElapsedTimeForDuration = simulationClock;
        MessageList.LatestBroadcastSyncSettings = new VizBroadcastSyncSettings
            { ForceTrainerSettings = true, CurrentEventDialogs = { timed } };
        manager.SendMessage("Update");
        var panel = SinglePanel("Timeout");
        Assert.AreEqual(0, MessageList.CurrentIndex);
        panel.SendMessage("Update");
        SetExpiredWallTime(panel);
        panel.SendMessage("Update");
        Assert.AreEqual(simulationClock, panel.eventDialogPanel.activeSelf);
        Assert.AreEqual(simulationClock ? 0 : 1, manager.CurrentReplies.Count);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ClosedDialogIsAbsentFromTrainerSnapshot(bool previouslyOpen)
    {
        DataManager.SocketIsReceiveOnly = false;
        if (previouslyOpen) Advance("Choose");
        var close = Frame();
        var command = Dialog("Close");
        command.DurationOfDisplay = -1;
        close.VizEventDialogs.Add(command);
        MessageList.AddLiveMessage(close);
        MessageList.SetNextIndex(MessageList.TimestepsTotal - 1);
        manager.SendMessage("Update");
        Assert.IsEmpty(manager.CurrentEventDialogs);
        var child = new GameObject("Trainer input");
        child.transform.SetParent(manager.transform);
        var input = child.AddComponent<VizInputAccumulator>();
        input.eventDialogManager = manager;
        var response = input.GetInputResponseMessage();
        Assert.IsEmpty(response.BroadcastSyncSettings.CurrentEventDialogs);
        Assert.AreEqual(previouslyOpen ? 1 : 0, response.Replies.Count);
        if (previouslyOpen) Assert.IsTrue(response.Replies[0].EventHandlerDestroyed);
        Advance("Reopened");
        Assert.AreEqual("Reopened", manager.CurrentEventDialogs[DialogId].DisplayString);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ForcedViewerLocksNewPanelsAndTray(bool late)
    {
        if (late) Advance(sync: new VizBroadcastSyncSettings { ForceTrainerSettings = true });
        Advance(sync: new VizBroadcastSyncSettings { ForceTrainerSettings = true, CurrentEventDialogs = { Dialog("Trainer") } });
        var panel = SinglePanel("Trainer");
        Assert.IsTrue(panel.eventDialogButtonBlocker.activeSelf, "input locked");
        Assert.IsTrue(manager.alertIconMgr.alertIconTrayButtonBlocker.activeSelf, "tray locked");
        Assert.IsTrue(panel.confirmationDialogButtonBlocker.activeSelf);
        manager.ReleaseButtonsOnAllEventDialogs();
        Assert.IsFalse(panel.eventDialogButtonBlocker.activeSelf);
        Assert.IsFalse(panel.confirmationDialogButtonBlocker.activeSelf);
        Assert.IsFalse(manager.alertIconMgr.alertIconTrayButtonBlocker.activeSelf);
    }

    [Test]
    public void EmptyTrainerSnapshotRetiresAbsentPanels()
    {
        Advance(sync: new VizBroadcastSyncSettings { ForceTrainerSettings = true, CurrentEventDialogs = { Dialog("Trainer") } });
        var panel = SinglePanel("Trainer");
        MessageList.LatestBroadcastSyncSettings = new VizBroadcastSyncSettings { ForceTrainerSettings = true };
        manager.SendMessage("Update");
        Assert.IsEmpty(manager.CurrentEventDialogs);
        Assert.IsTrue(!panel || !panel.eventDialogPanel.activeInHierarchy, "stale trainer dialog still visible");
        Assert.IsEmpty(manager.CurrentReplies);
        Assert.IsFalse(manager.alertIconMgr.alertIconTrayButtonBlocker.activeSelf);
    }

    [Test]
    public void TrainerSnapshotRetainsMinimizedPanelAndIgnoresPriorDestruction()
    {
        var sync = new VizBroadcastSyncSettings { ForceTrainerSettings = true, CurrentEventDialogs = { Dialog("Current") } };
        Advance(sync: sync);
        var panel = SinglePanel("Current");
        panel.PanelMinimizeButtonWasClicked();
        var next = sync.Clone();
        next.DialogEvents.Add(new VizEventReply { EventHandlerID = DialogId, EventHandlerDestroyed = true });
        Advance(sync: next);
        Assert.AreSame(panel, SinglePanel("Current"));
        Assert.IsFalse(panel.eventDialogPanel.activeSelf);
        Advance(sync: new VizBroadcastSyncSettings { ForceTrainerSettings = true });
        Assert.IsFalse(panel.gameObject.activeSelf);
    }

    [Test]
    public void RecordedLegendRewindsTextAndKeepsLayoutOnlyWithinTheRun()
    {
        DataManager.IsLiveSim = false;
        DataManager.SocketIsReceiveOnly = false;
        MessageList.ResetForTests();
        var file = System.IO.Path.GetTempFileName();
        try
        {
            using (var stream = System.IO.File.Create(file))
            {
                for (int i = 0; i < 5; i++)
                {
                    var frame = Frame();
                    if (i == 0 || i == 4) frame.Settings = new VizMessage.Types.VizSettingsPb();
                    frame.CurrentTime.FrameNumber = i == 4 ? 1 : i + 1;
                    if (i > 0)
                        frame.VizEventDialogs.Add(new VizEventDialog
                        {
                            EventHandlerID = DialogId, IsLegend = true, DisplayString = $"Phase {i}"
                        });
                    Google.Protobuf.MessageExtensions.WriteDelimitedTo(frame, stream);
                }
            }
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(file, 100000));

            EventDialogHandler Seek(int index)
            {
                MessageList.SetNextIndex(index);
                manager.SendMessage("Update");
                var handler = manager.GetComponentInChildren<EventDialogHandler>();
                Assert.AreEqual($"Phase {index}", handler.dialogText.text);
                return handler;
            }

            var panel = Seek(3);
            var dragged = new Vector2(35, -55); // [display px]
            ((RectTransform)panel.transform).anchoredPosition = dragged;
            panel.exitButton.onClick.Invoke();
            var earlier = Seek(1);
            Assert.IsFalse(earlier.eventDialogPanel.activeSelf);
            Assert.AreEqual(dragged, ((RectTransform)earlier.transform).anchoredPosition);
            var restart = Seek(4);
            Assert.IsTrue(restart.eventDialogPanel.activeSelf);
            Assert.AreNotEqual(dragged, ((RectTransform)restart.transform).anchoredPosition);
        }
        finally { System.IO.File.Delete(file); }
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void RecordedRestartRetiresPreviousRunPanels(bool restart, bool jump)
    {
        DataManager.IsLiveSim = false;
        DataManager.SocketIsReceiveOnly = false;
        MessageList.ResetForTests();
        var file = System.IO.Path.GetTempFileName();
        try
        {
            using (var stream = System.IO.File.Create(file))
            {
                for (int i = 1; i <= 100; i++)
                {
                    var frame = Frame();
                    if (i == 1 || i == 3) frame.Settings = new VizMessage.Types.VizSettingsPb();
                    frame.CurrentTime.FrameNumber = restart && i == 3 ? 1 : i;
                    if (i == 2) frame.VizEventDialogs.Add(Dialog("Old run"));
                    if (jump && i == 3) frame.VizEventDialogs.Add(Dialog("New run"));
                    Google.Protobuf.MessageExtensions.WriteDelimitedTo(frame, stream);
                }
            }
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(file, jump ? 100 : 100000));
            MessageList.SetNextIndex(1);
            manager.SendMessage("Update");
            var panel = SinglePanel("Old run");
            MessageList.SetNextIndex(jump ? 85 : 2);
            if (MessageList.DesiredNextIndex != -1) MessageList.SetNextIndex(85);
            Assert.AreEqual(restart, MessageList.IsRunStart(2));
            manager.SendMessage("Update");
            Assert.AreEqual(!restart, panel && panel.eventDialogPanel.activeInHierarchy);
            Assert.IsEmpty(manager.CurrentReplies);
            if (jump)
            {
                Assert.AreEqual("New run", manager.CurrentEventDialogs[DialogId].DisplayString);
                MessageList.SetNextIndex(1);
                if (MessageList.DesiredNextIndex != -1) MessageList.SetNextIndex(1);
                manager.SendMessage("Update");
                Assert.AreEqual("Old run", manager.CurrentEventDialogs[DialogId].DisplayString);
            }
        }
        finally { System.IO.File.Delete(file); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CompressionPreservesConsumedDialogClosure(bool compress)
    {
        Advance();
        Advance("Warning");
        var close = Frame();
        var cmd = Dialog("Warning");
        cmd.DurationOfDisplay = -1;
        close.VizEventDialogs.Add(cmd);
        MessageList.AddLiveMessage(close);
        Advance();
        Assert.IsEmpty(manager.CurrentEventDialogs);
        if (compress) MessageList.CompressLiveMessages(1, 2);
        bool active = false;
        for (int i = 0; i < MessageList.TimestepsTotal; i++)
            foreach (var d in MessageList.MessageForRecording(i, 0).VizEventDialogs)
                active = d.DurationOfDisplay != -1;
        Assert.IsFalse(active, "Compressed recording reopens an already closed warning");
    }

    [Test]
    public void CompressionPreservesDisplayedDialogOpening()
    {
        Advance("Warning");
        Advance();
        Advance();
        MessageList.CompressLiveMessages(1, 2);
        Assert.AreEqual(1, MessageList.MessageForRecording(1, 0).VizEventDialogs.Count);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TrimCarriesOnlyUnclosedWarnings(bool close)
    {
        Advance("Warning");
        var frame = Frame();
        if (close)
        {
            var command = Dialog("Warning");
            command.DurationOfDisplay = -1;
            frame.VizEventDialogs.Add(command);
        }
        MessageList.AddLiveMessage(frame);
        Advance();
        Assert.AreEqual(close ? 0 : 1, MessageList.MessageForRecording(3, 3).VizEventDialogs.Count);
        Assert.IsEmpty(MessageList.GetMessageAtIndex(3).VizEventDialogs);
    }

    [TestCase(2, 3)]
    [TestCase(5, 0)]
    [TestCase(7, 0)]
    public void TrimRetainsOnlyRemainingSimulationDuration(int elapsed, int remaining)
    {
        var frame = Frame();
        var warning = Dialog("Countdown");
        warning.DurationOfDisplay = 5e9; // [ns]
        warning.UseSimElapsedTimeForDuration = true;
        frame.VizEventDialogs.Add(warning);
        MessageList.AddLiveMessage(frame);
        var cut = Frame();
        cut.CurrentTime.SimTimeElapsed = elapsed * 1e9; // [ns]
        MessageList.AddLiveMessage(cut);
        var commands = MessageList.MessageForRecording(2, 2).VizEventDialogs;
        Assert.AreEqual(remaining > 0 ? 1 : 0, commands.Count);
        if (remaining > 0) Assert.AreEqual(remaining * 1e9, commands[0].DurationOfDisplay);
        Assert.AreEqual(5e9, warning.DurationOfDisplay);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(25)]
    public void TrimIgnoresRejectedDialogReplacement(int followingFrames)
    {
        var old = (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit);
        try
        {
            Advance("Accepted");
            var invalid = Dialog("Duplicate");
            invalid.UserOptions.Add("Acknowledge");
            var frame = Frame();
            frame.VizEventDialogs.Add(invalid);
            MessageList.AddLiveMessage(frame);
            MessageList.SetNextIndex(2);
            manager.SendMessage("Update");
            SinglePanel("Accepted");

            // Cover the command on the cut, before the cut and outside the rolling window.
            if (followingFrames > 20)
            {
                DataManager.InNoDisplayMode = true;
                DataManager.SaveMsgFileOnQuit = false;
            }
            for (int i = 0; i < followingFrames; i++) MessageList.AddLiveMessage(Frame());
            if (followingFrames > 20) Assert.Greater(MessageList.FirstMessageIndexOfPlottedMessages, 2);
            int cut = MessageList.TimestepsTotal - 1;
            var commands = MessageList.MessageForRecording(cut, cut).VizEventDialogs;
            Assert.AreEqual(1, commands.Count);
            Assert.AreEqual("Accepted", commands[0].DisplayString);
            Assert.AreEqual("Duplicate", frame.VizEventDialogs[0].DisplayString);
        }
        finally { (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit) = old; }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TrimFiltersInvalidOptionsWithoutDroppingValidCommands(bool close)
    {
        Advance("First");
        var invalid = Dialog("Invalid");
        invalid.UserOptions.Add("Acknowledge");
        var valid = Dialog("Next");
        if (close)
        {
            valid.DurationOfDisplay = -1; // Explicit close ignores option labels.
            valid.UserOptions.Add("Acknowledge");
        }
        var frame = Frame();
        frame.VizEventDialogs.Add(invalid);
        frame.VizEventDialogs.Add(valid);
        frame.VizEventDialogs.Add(invalid);
        MessageList.AddLiveMessage(frame);
        var commands = MessageList.MessageForRecording(2, 2).VizEventDialogs;
        Assert.AreEqual(1, commands.Count);
        Assert.AreEqual(valid, commands[0]);
        Assert.AreEqual(3, frame.VizEventDialogs.Count);
    }

    [Test]
    public void TrimKeepsOnlyCurrentRunAndHonorsCommandsAtTheCut()
    {
        Advance("First");
        Advance("Replacement");
        var atUpdate = MessageList.MessageForRecording(2, 2);
        Assert.AreEqual(1, atUpdate.VizEventDialogs.Count);
        Assert.AreEqual("Replacement", atUpdate.VizEventDialogs[0].DisplayString);
        var reset = Frame();
        reset.CurrentTime.FrameNumber = 1;
        reset.Settings = new VizMessage.Types.VizSettingsPb();
        MessageList.AddLiveMessage(reset);
        MessageList.AddLiveMessage(Frame());
        Assert.IsEmpty(MessageList.MessageForRecording(4, 4).VizEventDialogs);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RollingExportForgetsOldWarningsOnRestart(bool restart)
    {
        var old = (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit);
        try
        {
            DataManager.InNoDisplayMode = true;
            DataManager.SaveMsgFileOnQuit = false;
            var opening = Frame();
            opening.VizEventDialogs.Add(Dialog("Warning"));
            MessageList.AddLiveMessage(opening);
            for (int i = 0; i < 25; i++)
            {
                var frame = Frame();
                if (i == 0 && restart)
                {
                    frame.Settings = new VizMessage.Types.VizSettingsPb();
                    frame.CurrentTime.FrameNumber = 1;
                }
                MessageList.AddLiveMessage(frame);
            }
            int first = MessageList.FirstMessageIndexOfPlottedMessages;
            Assert.Greater(first, 2);
            Assert.AreEqual(restart ? 0 : 1, MessageList.MessageForRecording(first, first).VizEventDialogs.Count);
        }
        finally { (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit) = old; }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TrainerSnapshotMinimizesExistingAndNewPanels(bool first)
    {
        var sync =
            new VizBroadcastSyncSettings { ForceTrainerSettings = true, CurrentEventDialogs = { Dialog("Command") } };
        if (!first) Advance(sync: sync);
        var next = sync.Clone();
        next.CurrentEventDialogs[0].HideOnSelection = -100;
        Advance(sync: next);
        var panel = SinglePanel("Command");
        Assert.IsFalse(panel.eventDialogPanel.activeSelf,
            "Explicit trainer state -100 with transient minimize event lost");
        Assert.IsTrue(manager.alertIconMgr.notificationButton.gameObject.activeSelf);
        next = next.Clone();
        next.CurrentEventDialogs[0].HideOnSelection = -101;
        Advance(sync: next);
        Assert.IsTrue(panel.eventDialogPanel.activeSelf);
        Assert.IsFalse(manager.alertIconMgr.notificationButton.gameObject.activeSelf);
        Assert.IsEmpty(manager.CurrentReplies, "Snapshots must not echo a viewer action");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DialogUpdateRespectsForceMaximize(bool force)
    {
        Advance("Old");
        var panel = SinglePanel("Old");
        panel.PanelMinimizeButtonWasClicked();
        var update = Frame();
        var command = Dialog("Replacement");
        command.ForceEventDialogMaximize = force;
        update.VizEventDialogs.Add(command);
        MessageList.AddLiveMessage(update);
        Advance();
        SinglePanel("Replacement");
        Assert.AreEqual(force, panel.eventDialogPanel.activeSelf, "ForceEventDialogMaximize");
        Assert.AreEqual(!force, manager.alertIconMgr.notificationButton.gameObject.activeSelf);
    }

    private EventDialogHandler SendOptionUpdate(int hide, string option)
    {
        var frame = Frame();
        var command = Dialog(option);
        command.HideOnSelection = hide;
        command.UserOptions.Clear();
        command.UserOptions.Add(option);
        frame.VizEventDialogs.Add(command);
        MessageList.AddLiveMessage(frame);
        Advance();
        return SinglePanel(option);
    }

    [TestCase("Abort")]
    [TestCase("Continue")]
    public void ConfirmationOnlySubmitsAnAvailableOption(string replacement)
    {
        var panel = SendOptionUpdate(0, "Abort");
        panel.SendMessage("OptionButtonWasClicked", "Abort");
        Assert.IsTrue(panel.confirmationPanel.activeSelf);
        SendOptionUpdate(0, replacement);
        if (replacement == "Abort")
        {
            panel.confirmButton.onClick.Invoke();
            Assert.AreEqual("Abort", manager.CurrentReplies[0].Reply);
        }
        else
        {
            Assert.IsFalse(panel.confirmationPanel.activeSelf);
            Assert.IsTrue(panel.eventDialogPanel.activeSelf);
            panel.confirmButton.onClick.Invoke();
            Assert.IsEmpty(manager.CurrentReplies);
        }
    }

    [Test]
    public void SameOptionOnNewQuestionRequiresFreshConfirmation()
    {
        Advance("First request");
        var panel = SinglePanel("First request");
        panel.SendMessage("OptionButtonWasClicked", "Acknowledge");
        Assert.IsTrue(panel.confirmationPanel.activeSelf);
        Advance("Second request");
        Assert.IsFalse(panel.confirmationPanel.activeSelf);
        panel.confirmButton.onClick.Invoke();
        Assert.IsEmpty(manager.CurrentReplies);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TrainerVisibilityOverridesOlderRetries(bool oldReply)
    {
        var msg = Dialog("Training");
        msg.HideOnSelection = -100;
        var sync = new VizBroadcastSyncSettings { ForceTrainerSettings = true, CurrentEventDialogs = { msg } };
        if (oldReply)
        {
            sync.DialogEvents.Add(
                new VizEventReply { EventHandlerID = DialogId, Reply = "VizBroadcastReopenPanel" });
            sync.DialogEvents.Add(new VizEventReply { EventHandlerID = DialogId, Reply = "" });
        }
        Advance(sync: sync);
        Assert.IsFalse(SinglePanel("Training").eventDialogPanel.activeSelf,
                       "Latest trainer state is minimized, even if a retry records the previous reopen.");
    }

    [Test]
    public void TrainerMinimizeIsAppliedBeforeTheNextSnapshot()
    {
        var sync = new VizBroadcastSyncSettings { ForceTrainerSettings = true,
                                                  CurrentEventDialogs = { Dialog("Training") } };
        Advance(sync: sync);
        var panel = SinglePanel("Training");
        sync.DialogEvents.Add(new VizEventReply { EventHandlerID = DialogId, Reply = "" });
        Advance(sync: sync.Clone());
        Assert.IsFalse(panel.eventDialogPanel.activeSelf);
        sync.CurrentEventDialogs[0].HideOnSelection = -101;
        Advance(sync: sync.Clone());
        Assert.IsTrue(panel.eventDialogPanel.activeSelf);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void MinimizeButtonTracksUpdatedDialogPolicy(bool allow)
    {
        var panel = SendOptionUpdate(allow ? -1 : 0, "One");
        SendOptionUpdate(allow ? 0 : -1, "Two");
        Assert.AreEqual(allow, panel.exitButton.gameObject.activeSelf);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ExpiredSimulationWarningsLeaveRollingHistory(bool explicitClose)
    {
        var old = (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit);
        try
        {
            DataManager.InNoDisplayMode = true;
            DataManager.SaveMsgFileOnQuit = false;
            for (int i = 0; i < 1024; i++)
            {
                var frame = Frame();
                frame.CurrentTime.SimTimeElapsed = i * 1e9; // [ns]
                var d = Dialog("Timed warning");
                d.EventHandlerID = "Warning" + i;
                d.UseSimElapsedTimeForDuration = true;
                d.DurationOfDisplay = 5e8; // [ns]
                frame.VizEventDialogs.Add(d);
                if (explicitClose && i > 0)
                    frame.VizEventDialogs.Add(
                        new VizEventDialog { EventHandlerID = "Warning" + (i - 1), DurationOfDisplay = -1 });
                MessageList.AddLiveMessage(frame);
            }
            Assert.AreEqual(20, MessageList.NumberOfMessagesInBuffer());
            var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var cache = (System.Collections.IDictionary)typeof(MessageList)
                            .GetField("evictedDialogs", flags)
                            .GetValue(null);
            Assert.LessOrEqual(cache.Count, 1, "Expired commands still retained outside the rolling window.");
        }
        finally
        {
            (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit) = old;
        }
    }

    [Test]
    public void ReplayingLiveHistoryDoesNotSendAnotherClose()
    {
        DataManager.SocketIsReceiveOnly = false;
        DataManager.DisplayMostRecentMessage = false;
        Advance("Old");
        var close = Frame();
        var dialog = Dialog("Old");
        dialog.DurationOfDisplay = -1;
        close.VizEventDialogs.Add(dialog);
        MessageList.AddLiveMessage(close);
        MessageList.SetNextIndex(2);
        manager.SendMessage("Update");
        Assert.IsEmpty(manager.CurrentEventDialogs);
        int count = manager.CurrentReplies.Count;
        foreach (int i in new[] { 0, 1, 2 })
        {
            MessageList.SetNextIndex(i, true);
            Assert.AreEqual(i, MessageList.CurrentIndex);
            manager.SendMessage("Update");
        }
        Assert.AreEqual(1, count);
        Assert.AreEqual(count, manager.CurrentReplies.Count, "Must not send a second close to the simulator");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ExistingDialogFollowsSeverityWithoutSendingAClose(bool trainer)
    {
        EventDialogHandler Show(string format)
        {
            var command = Dialog("Check");
            command.DialogFormat = format;
            if (trainer)
                Advance(sync: new VizBroadcastSyncSettings { ForceTrainerSettings = true,
                                                              CurrentEventDialogs = { command } });
            else
            {
                var frame = Frame();
                frame.VizEventDialogs.Add(command);
                MessageList.AddLiveMessage(frame);
                MessageList.SetNextIndex(MessageList.TimestepsTotal - 1);
                manager.SendMessage("Update");
            }
            var active = manager.GetComponentsInChildren<EventDialogHandler>();
            Assert.AreEqual(1, active.Length);
            active[0].SendMessage("Update");
            return active[0];
        }
        var original = Show("");
        var slot = original.GetGridLayoutStartingPositionIndices();
        var warning = Show("warning");
        Assert.AreEqual("WARNING", warning.GetDialogType());
        CollectionAssert.AreEqual(slot, warning.GetGridLayoutStartingPositionIndices());
        Assert.AreEqual("CAUTION", Show("CAUTION").GetDialogType());
        Assert.AreEqual("", Show("NONE").GetDialogType());
        Assert.IsEmpty(manager.CurrentReplies);
    }

    [TestCase("Withdrawn")]
    [TestCase("Acknowledge")]
    public void MinimizedTrainerSnapshotOverridesOptionRetries(string choice)
    {
        var msg = Dialog("Training");
        msg.HideOnSelection = -100;
        var sync = new VizBroadcastSyncSettings { ForceTrainerSettings = true, CurrentEventDialogs = { msg } };
        sync.DialogEvents.Add(new VizEventReply { EventHandlerID = DialogId, Reply = choice });
        Advance(sync: sync);
        Assert.IsFalse(SinglePanel("Training").eventDialogPanel.activeSelf);
    }

    [Test]
    public void RemovedOptionCannotReopenMinimizedPanel()
    {
        Advance("Training");
        var panel = SinglePanel("Training");
        panel.ApplyPanelVisibility(false);
        panel.ApplyBroadcastPanelChoice("Withdrawn");
        Assert.IsFalse(panel.eventDialogPanel.activeSelf);
        Assert.IsTrue(manager.alertIconMgr.notificationButton.gameObject.activeSelf);
        panel.ApplyBroadcastPanelChoice("Acknowledge");
        Assert.IsTrue(panel.eventDialogPanel.activeSelf);
    }

    [TestCase(999999999, 1)]
    [TestCase(1000000000, 0)]
    [TestCase(1000000001, 0)]
    public void LiveAndSubsetDialogsAgreeAtExpiration(double now, int remaining)
    {
        DataManager.SocketIsReceiveOnly = false;
        var start = Frame();
        var dialog = Dialog("Timed");
        dialog.DurationOfDisplay = 1e9; // [ns]
        dialog.UseSimElapsedTimeForDuration = true;
        start.VizEventDialogs.Add(dialog);
        MessageList.AddLiveMessage(start);
        MessageList.SetNextIndex(1);
        manager.SendMessage("Update");
        var panel = SinglePanel("Timed");
        var end = Frame();
        end.CurrentTime.SimTimeElapsed = now; // [ns]
        MessageList.AddLiveMessage(end);
        MessageList.SetNextIndex(2);
        manager.SendMessage("Update");
        panel.SendMessage("Update");
        Assert.AreEqual(remaining, manager.CurrentEventDialogs.Count);
        Assert.AreEqual(remaining, MessageList.MessageForRecording(2, 2).VizEventDialogs.Count);
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void DuplicateChoicesDoNotReplaceValidControlsOrBlockLaterCommands(bool existing, bool trainer)
    {
        void SendDialog(VizEventDialog command)
        {
            if (trainer)
                Advance(sync: new VizBroadcastSyncSettings { ForceTrainerSettings = true,
                                                              CurrentEventDialogs = { command } });
            else
            {
                var frame = Frame();
                frame.VizEventDialogs.Add(command);
                MessageList.AddLiveMessage(frame);
                MessageList.SetNextIndex(MessageList.TimestepsTotal - 1);
                manager.SendMessage("Update");
            }
        }

        if (existing) SendDialog(Dialog("Current"));
        var bad = Dialog("Invalid");
        bad.UserOptions.Add("Acknowledge");
        SendDialog(bad);
        if (existing) SinglePanel("Current");
        else Assert.IsEmpty(manager.CurrentEventDialogs);
        SendDialog(Dialog("Recovered"));
        SinglePanel("Recovered");
        Assert.IsEmpty(manager.CurrentReplies);
    }
}
#endif
