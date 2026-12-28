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
using System.Collections;
using System.IO;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VizProtobufferMessage;

/// <summary>Run the real startup UI and coroutine without opening a socket or replacing the test scene.</summary>
public class LiveSimulationStartupTests : PlaybackTestFixture
{
    private sealed class StartupScreen : StartUpScreenManager
    {
        private IEnumerator startup;
        private double now = 100; // [s] Start well after Unity launched.
        public bool CanConnect = true;
        public int Starts;
        public int Stops;
        public int Loads;

        internal override double RealtimeSeconds => now;

        internal override void RunStartupCoroutine(IEnumerator routine)
        {
            Assert.IsTrue(DataManager.IsLiveSim, "File playback must bypass the live wait.");
            Assert.IsNull(startup, "A second startup coroutine was scheduled.");
            startup = routine;
            Advance(0); // StartCoroutine runs synchronously until the first yield.
        }

        public void Advance(double seconds)
        {
            now += seconds;
            if (startup == null) return;
            if (startup.MoveNext())
            {
                Assert.IsNull(startup.Current, "Startup must yield until the next frame.");
            }
            else
            {
                startup = null;
            }
        }

        internal override bool StartLiveConnection()
        {
            Starts++;
            return CanConnect;
        }

        internal override void StopLiveConnection() => Stops++;
        internal override void LoadMainScene() => Loads++;
        public override void SaveUserData() { } // Never overwrite the user's preferences.
    }

    private StartupScreen screen;
    private (bool live, bool receiveOnly, bool noDisplay, bool mostRecent) previousStream;
    private (string file, string directory, string socketAddress) previousPaths;
    private (GameObject log, string text) previousConsole;
    private float previousTimeScale;

    [SetUp]
    public void SetUpStartup()
    {
        previousStream = (DataManager.IsLiveSim, DataManager.SocketIsReceiveOnly,
            DataManager.InNoDisplayMode, DataManager.DisplayMostRecentMessage);
        previousPaths = (DataManager.FilePath, DataManager.LastDirectory, DataManager.SocketAddress);
        previousConsole = (VizardGUISettings.ConsoleLog, VizardGUISettings.ConsoleMsgText);
        previousTimeScale = Time.timeScale;
        VizardGUISettings.ConsoleLog = null;
        VizardGUISettings.ConsoleMsgText = "";

        var root = new GameObject("Startup", typeof(RectTransform));
        screen = root.AddComponent<StartupScreen>();
        screen.enabled = false; // Skip Start's command-line parsing and global resets.
        screen.filepathText = Control<TextMeshProUGUI>();
        screen.errorText = Control<TextMeshProUGUI>();
        screen.connectionText = Control<TextMeshProUGUI>();
        screen.modeText = Control<TextMeshProUGUI>();
        screen.selectFileButton = Control<Button>();
        screen.socketAddressInput = Control<TMP_InputField>();
        screen.socketAddressInput.textComponent = Control<TextMeshProUGUI>();
        screen.socketAddressInput.text = "test";
        screen.rxOnlyToggle = Control<Toggle>();
        screen.rxTxToggle = Control<Toggle>();
        screen.liveStreamingToggle = Control<Toggle>();
        screen.noDisplayToggle = Control<Toggle>();
        screen.rxOnlyToggle.isOn = false;
    }

    private T Control<T>() where T : Component
    {
        var child = new GameObject(typeof(T).Name, typeof(RectTransform));
        child.transform.SetParent(screen.transform, false);
        var control = child.AddComponent<T>();
        if (control is Toggle) child.AddComponent<TextMeshProUGUI>();
        return control;
    }

    [TearDown]
    public void TearDownStartup()
    {
        if (screen != null) Object.DestroyImmediate(screen.gameObject);
        Time.timeScale = previousTimeScale;
        (DataManager.IsLiveSim, DataManager.SocketIsReceiveOnly,
            DataManager.InNoDisplayMode, DataManager.DisplayMostRecentMessage) = previousStream;
        // Setting FilePath also changes LastDirectory.
        DataManager.FilePath = previousPaths.file;
        DataManager.LastDirectory = previousPaths.directory;
        DataManager.SocketAddress = previousPaths.socketAddress;
        (VizardGUISettings.ConsoleLog, VizardGUISettings.ConsoleMsgText) = previousConsole;
    }

    private void CheckControls(bool enabled)
    {
        Assert.AreEqual(enabled, screen.socketAddressInput.interactable);
        Assert.AreEqual(enabled, screen.selectFileButton.interactable);
        Assert.AreEqual(enabled, screen.rxOnlyToggle.interactable);
        Assert.AreEqual(enabled, screen.rxTxToggle.interactable);
        Assert.AreEqual(enabled, screen.liveStreamingToggle.interactable);
        Assert.AreEqual(enabled, screen.noDisplayToggle.interactable);
    }

    [Test]
    public void DelayedFirstFrameStartsTwoWayStreaming()
    {
        screen.StartVisualizationButtonClicked();
        screen.Advance(0.75); // [s] Past the old half-second deadline.
        Assert.Zero(screen.Stops);
        Assert.Zero(screen.Loads);

        screen.Advance(8.75); // [s] Still within the ten-second window.
        Assert.Zero(screen.Stops);
        Assert.Zero(screen.Loads);
        MessageList.AddLiveMessage(new VizMessage());
        screen.Advance(0);
        Assert.AreEqual(1, screen.Loads);
        Assert.Zero(screen.Stops);
        Assert.IsFalse(MessageList.SettingsMessageReceived);
    }

    [Test]
    public void RepeatedStartWhileWaitingKeepsOneListener()
    {
        screen.StartVisualizationButtonClicked();
        screen.StartVisualizationButtonClicked();
        Assert.AreEqual(1, screen.Starts);
        CheckControls(false);

        MessageList.AddLiveMessage(new VizMessage());
        screen.Advance(0);
        Assert.AreEqual(1, screen.Loads);
    }

    [TestCase("-opNavMode", true)]
    [TestCase("-opNav", true)]
    [TestCase("-noDisplay", true)]
    [TestCase("-directComm", false)]
    public void CommandLineKeepsOneListenerUntilTheFirstFrame(string mode, bool noDisplay)
    {
        const string address = "tcp://127.0.0.1:5556";
        screen.ConfigureStartupScreen(new[] { "Vizard", "-batchmode", mode, address });
        Assert.AreEqual(address, DataManager.SocketAddress);
        Assert.AreEqual(noDisplay, DataManager.InNoDisplayMode);
        Assert.IsFalse(DataManager.SocketIsReceiveOnly);

        screen.Advance(10); // [s] GUI deadline.
        Assert.Zero(screen.Stops);
        screen.StartVisualizationButtonClicked(); // Repeated clicks cannot replace the listener.
        screen.Advance(86400); // [s] A day without a simulation.
        Assert.AreEqual(1, screen.Starts);
        Assert.Zero(screen.Stops);
        Assert.Zero(screen.Loads);
        CheckControls(false);

        MessageList.AddLiveMessage(new VizMessage());
        screen.Advance(0);
        Assert.AreEqual(1, screen.Loads);
        Assert.Zero(screen.Stops);
    }

    [Test]
    public void GuiRetryAfterCommandLineFailureUsesCorrectedAddressAndGuiDeadline()
    {
        screen.CanConnect = false;
        screen.ConfigureStartupScreen(new[] { "-directComm", "bad-address" });
        Assert.AreEqual(1, screen.Starts);
        Assert.AreEqual(Color.red, screen.errorText.color);
        CheckControls(true);

        screen.socketAddressInput.text = "";
        Assert.IsFalse(screen.rxTxToggle.interactable);
        const string corrected = "tcp://127.0.0.1:5556";
        screen.socketAddressInput.text = corrected;
        CheckControls(true);
        screen.CanConnect = true;
        screen.StartVisualizationButtonClicked();
        Assert.AreEqual(corrected, DataManager.SocketAddress);
        screen.Advance(10); // [s]
        Assert.AreEqual(2, screen.Starts);
        Assert.AreEqual(1, screen.Stops);
        CheckControls(true);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void GuiTimeoutAtTenSecondsRestoresControlsAndAllowsRetryWhilePaused(bool noDisplay)
    {
        Time.timeScale = 0;
        screen.noDisplayToggle.isOn = noDisplay;
        screen.StartVisualizationButtonClicked();
        screen.Advance(9.999); // [s]
        Assert.Zero(screen.Stops);
        CheckControls(false);
        screen.Advance(0.001); // [s]
        Assert.AreEqual(1, screen.Stops);
        Assert.Zero(screen.Loads);
        CheckControls(true);
        Assert.AreEqual(Color.red, screen.errorText.color);
        StringAssert.Contains("Timed out", screen.errorText.text);

        screen.StartVisualizationButtonClicked();
        Assert.AreEqual(2, screen.Starts);
        screen.Advance(0.75); // [s] A retry gets its own deadline.
        CheckControls(false);
        Assert.Zero(screen.Loads);
        MessageList.AddLiveMessage(new VizMessage());
        screen.Advance(0);
        Assert.AreEqual(1, screen.Loads);
        Assert.AreEqual(1, screen.Stops);
    }

    [Test]
    public void BroadcastStartsWhenSettingsArriveAfterFirstFrame()
    {
        screen.rxOnlyToggle.isOn = true;
        screen.StartVisualizationButtonClicked();
        MessageList.AddLiveMessage(new VizMessage());
        screen.Advance(0.125); // [s]
        Assert.Zero(screen.Loads);
        Assert.IsFalse(MessageList.SettingsMessageReceived);

        var settings = new VizMessage { Settings = new VizMessage.Types.VizSettingsPb() };
        MessageList.AddSettingsMessageToFirstMessage(settings);
        screen.Advance(0.125); // [s]
        Assert.AreEqual(1, screen.Loads);
        Assert.IsEmpty(VizardGUISettings.ConsoleMsgText);
    }

    [Test]
    public void MissingBroadcastSettingsExpireWithoutReportingReceipt()
    {
        screen.rxOnlyToggle.isOn = true;
        screen.StartVisualizationButtonClicked();
        screen.Advance(0.25); // [s]
        MessageList.AddLiveMessage(new VizMessage());
        screen.Advance(0.25); // [s] First observed frame.
        Assert.Zero(screen.Loads);
        Assert.IsFalse(MessageList.SettingsMessageReceived);

        screen.Advance(3.0); // [s]
        Assert.AreEqual(1, screen.Loads);
        Assert.IsFalse(MessageList.SettingsMessageReceived);
        var late = new VizMessage { Settings = new VizMessage.Types.VizSettingsPb() };
        MessageList.AddSettingsMessageToFirstMessage(late);
        Assert.IsFalse(MessageList.SettingsMessageReceived);
        Assert.IsNull(MessageList.FirstMessage.Settings);
        StringAssert.Contains("Broadcast settings", VizardGUISettings.ConsoleMsgText);
        Assert.Zero(screen.Stops);
    }

    [Test]
    public void FailedConnectionLeavesControlsAvailable()
    {
        screen.CanConnect = false;
        screen.StartVisualizationButtonClicked();
        Assert.AreEqual(1, screen.Starts);
        Assert.Zero(screen.Loads);
        Assert.Zero(screen.Stops);
        Assert.AreEqual(Color.red, screen.errorText.color);
        CheckControls(true);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RecordingLoadsImmediatelyWithoutOpeningASocket(bool commandLine)
    {
        screen.socketAddressInput.text = "";
        string path = Path.Combine(Application.dataPath, "Tests", "TestMessageFiles", BufferRecording);
        if (commandLine)
        {
            screen.ConfigureStartupScreen(new[] { "-loadFile", path });
        }
        else
        {
            screen.filepathText.text = path;
            screen.StartVisualizationButtonClicked();
        }
        Assert.AreEqual(595, MessageList.TimestepsTotal);
        Assert.Zero(screen.Starts);
        Assert.AreEqual(1, screen.Loads);
    }

    [TestCase(0.75)]
    [TestCase(9.75)]
    public void DelayedBroadcastAllowsAFullSettingsInterval(double delaySeconds)
    {
        screen.rxOnlyToggle.isOn = true;
        screen.StartVisualizationButtonClicked();
        screen.Advance(delaySeconds);
        MessageList.AddLiveMessage(new VizMessage());
        screen.Advance(0);
        Assert.Zero(screen.Loads);
        screen.Advance(2.0); // [s] Default publisher interval.
        Assert.Zero(screen.Loads);

        var settings = new VizMessage { Settings = new VizMessage.Types.VizSettingsPb() };
        MessageList.AddSettingsMessageToFirstMessage(settings);
        screen.Advance(0.1); // [s]
        Assert.AreEqual(1, screen.Loads);
        Assert.IsTrue(MessageList.SettingsMessageReceived);
        Assert.AreSame(settings.Settings, MessageList.FirstMessage.Settings);
        Assert.IsEmpty(VizardGUISettings.ConsoleMsgText);
    }
}
#endif
