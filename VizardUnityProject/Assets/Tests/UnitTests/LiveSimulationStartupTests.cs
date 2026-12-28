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
using System.Linq;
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
        screen.selectFileButton = Control<Button>();
        screen.socketAddressInput = Control<TMP_InputField>();
        screen.socketAddressInput.textComponent = Control<TextMeshProUGUI>();
        screen.socketAddressInput.text = "test";
        screen.rxOnlyToggle = Control<Toggle>();
        screen.rxTxToggle = Control<Toggle>();
        screen.liveStreamingToggle = Control<Toggle>();
        screen.noDisplayToggle = Control<Toggle>();
        screen.rxOnlyToggle.isOn = false;

        var tabs = screen.sourceTabs = Control<StartupSourceTabs>();
        tabs.enabled = false;
        tabs.playbackTab = Control<Toggle>();
        tabs.liveTab = Control<Toggle>();
        tabs.playbackTab.group = tabs.liveTab.group = Control<ToggleGroup>();
        tabs.playback = Control<Image>().rectTransform;
        tabs.live = Control<Image>().rectTransform;
        tabs.playback.sizeDelta = new Vector2(358, 56);
        tabs.live.sizeDelta = new Vector2(358, 140);
        tabs.startButton = Control<Button>();
        tabs.fileField = Control<Button>();
        tabs.actionLabel = Control<TextMeshProUGUI>();
        tabs.filename = Control<TextMeshProUGUI>();
        tabs.version = Control<TextMeshProUGUI>();
        tabs.liveTab.isOn = true;
        tabs.Initialize(screen);
    }

    private T Control<T>() where T : Component
    {
        var child = new GameObject(typeof(T).Name, typeof(RectTransform));
        child.transform.SetParent(screen.transform, false);
        var control = child.AddComponent<T>();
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
        Assert.AreEqual(enabled, screen.sourceTabs.playbackTab.interactable);
        Assert.AreEqual(enabled, screen.sourceTabs.liveTab.interactable);
        Assert.AreEqual(enabled, screen.sourceTabs.startButton.interactable);
        Assert.AreEqual(enabled, screen.sourceTabs.fileField.interactable);
    }

    [Test]
    public void DamagedPreferencesAllowCommandLineStartupAndCanBeReplaced()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "truncated");
            var preferences = DataManager.LoadUserData(path);
            Assert.IsNull(preferences);
            screen.RestoreOptions(preferences);
            screen.ConfigureStartupScreen(new[] { "-directComm", "tcp://localhost:5556" });
            Assert.AreEqual(1, screen.Starts);

            var saved = new Save { lastCommMode = "RxOnly", lastDisplayMode = "NoDisplay" };
            DataManager.WriteUserData(path, saved);
            var restored = DataManager.LoadUserData(path);
            Assert.AreEqual(saved.lastCommMode, restored.lastCommMode);
            Assert.AreEqual(saved.lastDisplayMode, restored.lastDisplayMode);
        }
        finally { File.Delete(path); }
    }

    [Test]
    public void UnwritablePreferencesDoNotInterruptStartup()
    {
        string path = Path.GetTempFileName();
        try
        {
            using var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.DoesNotThrow(() => DataManager.WriteUserData(path, new Save()));
            Assert.IsNull(DataManager.LoadUserData(path));
        }
        finally { File.Delete(path); }
    }

    [Test]
    public void PlaybackOpensFirstEvenWithSavedBroadcastAndDisplayChoices()
    {
        screen.RestoreOptions(new Save { lastFilePath = "previous.bin", lastCommMode = "RxOnly",
            lastDisplayMode = "NoDisplay" });
        screen.ConfigureStartupScreen(new[] { "Vizard" });
        var tabs = screen.sourceTabs;
        Assert.IsTrue(tabs.playbackTab.isOn);
        Assert.AreEqual("previous.bin", DataManager.LastDirectory);
        Assert.Zero(screen.Starts);
        Assert.Zero(screen.Loads);
        tabs.liveTab.isOn = true;
        Assert.IsTrue(screen.rxOnlyToggle.isOn);
        Assert.IsTrue(screen.noDisplayToggle.isOn);
        Assert.IsFalse(screen.rxTxToggle.isOn);
        Assert.IsFalse(screen.liveStreamingToggle.isOn);
    }

#if UNITY_EDITOR
    [Test]
    public void StartupSceneUsesExclusiveTabsAndIgnoresSimulationZoom()
    {
        var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene(
            "Assets/Scenes/VizardStartupScene.unity");
        try
        {
            var original = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<StartUpScreenManager>(true)).Single();
            Assert.AreSame(original, original.sourceTabs.startButton.onClick.GetPersistentTarget(0));
            Assert.IsTrue(original.selectFileButton.transform.IsChildOf(original.sourceTabs.playback));
            Assert.IsTrue(original.socketAddressInput.transform.IsChildOf(original.sourceTabs.live));
            Assert.AreSame(original.rxOnlyToggle.group, original.rxTxToggle.group);
            Assert.AreSame(original.noDisplayToggle.group, original.liveStreamingToggle.group);
            Assert.AreNotSame(original.rxOnlyToggle.group, original.noDisplayToggle.group);

            var canvas = Control<CanvasScaler>();
            ((RectTransform)canvas.transform).sizeDelta = new Vector2(640, 480);
            var tabs = Object.Instantiate(original.sourceTabs, canvas.transform);
            tabs.Initialize(screen);
            var desktop = canvas.gameObject.AddComponent<DesktopInterface>();
            desktop.Configure(canvas, 200, 0);
            Assert.AreEqual(DesktopDisplay.Scale, canvas.scaleFactor);
            Assert.IsTrue(tabs.playbackTab.isOn);
            Assert.IsTrue(tabs.playback.gameObject.activeSelf);
            var panel = (RectTransform)tabs.transform;
            float top = panel.anchoredPosition.y + panel.rect.yMax;
            tabs.liveTab.OnSubmit(null);
            Assert.IsTrue(tabs.live.gameObject.activeSelf);
            Assert.IsFalse(tabs.playbackTab.isOn);
            Assert.IsFalse(tabs.playback.gameObject.activeSelf);
            Assert.AreEqual(top, panel.anchoredPosition.y + panel.rect.yMax);
            Assert.AreEqual(Vector3.one, panel.localScale);
            Assert.AreEqual("Connect", tabs.actionLabel.text);
            tabs.playbackTab.OnSubmit(null);
            Assert.AreEqual("Start visualization", tabs.actionLabel.text);
            Assert.IsFalse(tabs.live.gameObject.activeSelf);
        }
        finally
        {
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
        }
    }
#endif

    [Test]
    public void SwitchingSourcesPreservesEntriesAndFitsBothViews()
    {
        var tabs = screen.sourceTabs;
        var panel = (RectTransform)tabs.transform;
        ((RectTransform)screen.transform).sizeDelta = new Vector2(400, 180);
        screen.socketAddressInput.text = "tcp://localhost:5556";
        screen.filepathText.text = Path.Combine("run", "example.bin");
        screen.noDisplayToggle.isOn = true;
        tabs.playbackTab.isOn = true;
        tabs.Refresh();
        Assert.IsTrue(tabs.playback.gameObject.activeSelf);
        Assert.IsFalse(tabs.live.gameObject.activeSelf);
        Assert.AreEqual("Start visualization", tabs.actionLabel.text);
        Assert.AreEqual("example.bin", tabs.filename.text);
        float height = panel.rect.height;
        Assert.AreEqual(1, panel.localScale.y);

        tabs.liveTab.isOn = true;
        Assert.IsFalse(tabs.playback.gameObject.activeSelf);
        Assert.IsTrue(tabs.live.gameObject.activeSelf);
        Assert.AreEqual("Connect", tabs.actionLabel.text);
        Assert.AreEqual("tcp://localhost:5556", screen.socketAddressInput.text);
        Assert.IsTrue(screen.noDisplayToggle.isOn);
        Assert.Greater(panel.rect.height, height);
        Assert.LessOrEqual(panel.rect.height * panel.localScale.y, 180.001f);
        screen.StartVisualizationButtonClicked();
        Assert.AreEqual(1, screen.Starts);
        Assert.IsTrue(DataManager.InNoDisplayMode);
        Assert.AreEqual(Path.Combine("run", "example.bin"), screen.filepathText.text);
    }

    [Test]
    public void EmptySourceDoesNotFallBackToTheOtherTab()
    {
        var tabs = screen.sourceTabs;
        screen.socketAddressInput.text = "   ";
        screen.filepathText.text = Path.Combine(Application.dataPath, "Tests", "TestMessageFiles", BufferRecording);
        screen.StartVisualizationButtonClicked();
        StringAssert.Contains("socket", screen.errorText.text);
        screen.socketAddressInput.text = "tcp://localhost:5556";
        tabs.playbackTab.isOn = true;
        Assert.IsEmpty(screen.errorText.text);
        screen.filepathText.text = "";
        screen.StartVisualizationButtonClicked();
        StringAssert.Contains("file", screen.errorText.text);
        Assert.Zero(screen.Starts);
        Assert.Zero(screen.Loads);
    }

    [Test]
    public void FailedCommandLineFileCanBeReplacedWithoutRestarting()
    {
        var tabs = screen.sourceTabs;
        string missing = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid() + ".bin");
        screen.ConfigureStartupScreen(new[] { "-loadFile", missing });
        tabs.Refresh();
        Assert.IsTrue(tabs.playbackTab.isOn);
        Assert.IsFalse(MessageList.InBufferLoad);
        Assert.Zero(screen.Loads);
        StringAssert.Contains("Cannot open", screen.errorText.text);
        float withError = ((RectTransform)tabs.transform).rect.height;
        tabs.liveTab.isOn = true;
        tabs.playbackTab.isOn = true;
        Assert.IsEmpty(screen.errorText.text);
        Assert.Less(((RectTransform)tabs.transform).rect.height, withError);
        screen.filepathText.text = Path.Combine(Application.dataPath, "Tests", "TestMessageFiles", BufferRecording);
        screen.StartVisualizationButtonClicked();
        Assert.AreEqual(1, screen.Loads);
        Assert.Zero(screen.Starts);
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
        screen.sourceTabs.playbackTab.isOn = true;
        screen.ConfigureStartupScreen(new[] { "Vizard", "-batchmode", mode, address });
        Assert.IsTrue(screen.sourceTabs.liveTab.isOn);
        Assert.AreEqual(!noDisplay, screen.liveStreamingToggle.isOn);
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
        Assert.AreEqual(StartUpScreenManager.ErrorColor, screen.errorText.color);
        CheckControls(true);

        screen.socketAddressInput.text = "";
        Assert.IsTrue(screen.rxTxToggle.interactable);
        Assert.IsEmpty(screen.errorText.text);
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
        Assert.AreEqual(StartUpScreenManager.ErrorColor, screen.errorText.color);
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
    public void CompactBroadcastCanBindAfterLegacyTimeout()
    {
        screen.rxOnlyToggle.isOn = true;
        screen.StartVisualizationButtonClicked();
        screen.Advance(0.25); // [s]
        MessageList.AddLiveMessage(new VizMessage { RequiresSetup = true });
        screen.Advance(0.25); // [s]
        screen.Advance(4.0); // [s]
        Assert.Zero(screen.Loads);
        Assert.Zero(screen.Stops);
        Assert.IsFalse(MessageList.BroadcastSettingsExpired);
        MessageList.AddSettingsMessageToFirstMessage(new VizMessage { Settings = new VizMessage.Types.VizSettingsPb() });
        screen.Advance(0.25); // [s]
        Assert.AreEqual(1, screen.Loads);
    }

    [Test]
    public void IncompleteBroadcastCannotLoadAMissingWheelMount()
    {
        screen.rxOnlyToggle.isOn = true;
        screen.StartVisualizationButtonClicked();
        screen.Advance(0.25); // [s]
        var frame = new VizMessage { CurrentTime = new VizMessage.Types.TimeStamp() };
        frame.Spacecraft.Add(new VizMessage.Types.Spacecraft {
            Position = { 0, 0, 0 }, Velocity = { 0, 0, 0 }, Rotation = { 0, 0, 0 },
            ReactionWheels = { new VizMessage.Types.ReactionWheel() }
        });
        MessageList.AddLiveMessage(frame);
        screen.Advance(0.25); // [s]
        screen.Advance(3.0); // [s]
        Assert.Zero(screen.Loads);
        Assert.Zero(screen.Stops);
        screen.Advance(7.0); // [s]
        Assert.Zero(screen.Loads);
        Assert.AreEqual(1, screen.Stops);
        StringAssert.Contains("scene setup", screen.errorText.text);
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
        Assert.AreEqual(StartUpScreenManager.ErrorColor, screen.errorText.color);
        CheckControls(true);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RecordingLoadsImmediatelyWithoutOpeningASocket(bool commandLine)
    {
        screen.rxOnlyToggle.isOn = true;
        screen.noDisplayToggle.isOn = true;
        string path = Path.Combine(Application.dataPath, "Tests", "TestMessageFiles", BufferRecording);
        if (commandLine)
        {
            screen.ConfigureStartupScreen(new[] { "-loadFile", path });
        }
        else
        {
            screen.sourceTabs.playbackTab.isOn = true;
            screen.filepathText.text = path;
            screen.StartVisualizationButtonClicked();
        }
        Assert.AreEqual(595, MessageList.TimestepsTotal);
        Assert.IsFalse(DataManager.IsLiveSim);
        Assert.IsFalse(DataManager.SocketIsReceiveOnly);
        Assert.IsFalse(DataManager.InNoDisplayMode);
        Assert.IsEmpty(DataManager.SocketAddress);
        Assert.AreEqual("test", screen.socketAddressInput.text);
        Assert.AreEqual(path, DataManager.FilePath);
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
