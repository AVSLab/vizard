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
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using TMPro;
#if USE_NATIVE_FILE_BROWSER
using Crosstales.FB;
#endif

/// <summary>
/// This class handles inputs to the VizardStartupScene UI, sets up the main scene
/// for streaming, file playback, and/or VR. 
/// </summary>
public class StartUpScreenManager : MonoBehaviour
{
    public StartupSourceTabs sourceTabs;

    [Header("Panel GUI - File Playback")]
    public TextMeshProUGUI filepathText; // Full path, also shown on hover

    public Button selectFileButton; // Enables the file browser to select file

    [Header("Panel GUI - Streaming Options")]
    public TMP_InputField socketAddressInput; // Input field for tcp address for live connection

    public Toggle rxOnlyToggle; // Receive Only (Broadcast) when toggle enabled
    public Toggle rxTxToggle; // Receive and Reply (Two-Way) when toggle enabled
    public Toggle liveStreamingToggle; // Render Vizard Main Scene to screen
    public Toggle noDisplayToggle; // Do not render Vizard Main Scene to screen (reduces rendering cost/time)
    public TextMeshProUGUI errorText; // Display any connection or file errors

    [Header("File Browser")] [Tooltip("The file browser used for Linux builds or when NativeFileBrowser asset is not installed.")]
    public VizardFileBrowser VizardFileBrowser; // Third Party File Browser that works well with Linux platforms

    [Header("Streaming")] [Tooltip("Provides the direct comm streaming connection and message handling.")]
    public DirectCommunicationController directCommController;

    // Allow one normal two-second publisher interval plus scheduling jitter.
    private const double BroadcastSettingsTimeoutSeconds = 3.0; // [s]
    private const double GuiFirstFrameTimeoutSeconds = 10.0; // [s]
    private bool waitingForLiveData;

    internal static readonly Color ErrorColor = new Color32(255, 159, 151, 255);
    private static readonly Color ProgressColor = new Color32(147, 204, 255, 255);

#if VIZARD_OPENXR
    // Sets up use of controllers for input to VizardVR_StartupScene
    // [Header("VR Input")]
    // public InputActionAsset inputActionAsset;
    // public GameObject rightRaycast;
    // public GameObject leftRaycast;
    // public Transform leftEndMarker;
    // public Transform rightEndMarker;
    //
    //
    // private InputAction _rightTrigger;
    // private InputAction _leftTrigger;
#endif
    /// <summary>
    ///  Handle any command line arguments and save data from last use
    ///  </summary>
    void Start()
    {
#if USE_NATIVE_FILE_BROWSER
        // Note: The crosstales FileBrowser prefab must have been moved into Resources>Prefabs for this instantiation to work in Vizard player
        GameObject fileBrowser = Instantiate (Resources.Load ("Prefabs/FileBrowser") as GameObject);
        fileBrowser.GetComponent<FileBrowser>().AllowSyncCalls = true;
#endif
        DataManager.FirstMessageDisplayed = false;
        Debug.Log("Resetting from Startup Scene Manager.");
        DataManager.ResetAllUtilities();
        DesktopInterface.Install(selectFileButton.GetComponentInParent<CanvasScaler>());
        sourceTabs.Initialize(this);
        RestoreOptions(DataManager.LoadUserData());
        GoodEnoughAddressables.InitializeAddressables();


        Debug.Log("My platform is: " + Application.platform);
        string[] args = Environment.GetCommandLineArgs();

        //First check for any command line settings that are NOT the run mode
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "-saveMsgFile")
            {
                DataManager.SaveMsgFileOnQuit = true;
                if (i + 1 < args.Length)
                {
                    string possibleFileName = args[i + 1];
                    if (possibleFileName.Substring(0, 1) != "-")
                    {
                        DataManager.SaveMsgFileName=possibleFileName;
                    }
                }
            }

            if (args[i] == "-saveMetrics")
            {
                DataManager.SaveFPSMetricsToFile = true;
            }
        }

        ConfigureStartupScreen(args);
    }

    internal void ConfigureStartupScreen(string[] args)
    {
        // A failed command-line launch leaves this screen available for a manual retry.
        selectFileButton.onClick.AddListener(SelectFileButtonClicked);

        for (int i = 0; i + 1 < args.Length; i++)
        {
            bool noDisplay = args[i] == "-opNavMode" || args[i] == "-opNav" || args[i] == "-noDisplay";
            if (noDisplay || args[i] == "-directComm")
            {
                string socketAddress = args[i + 1];
                socketAddressInput.SetTextWithoutNotify(socketAddress);
                sourceTabs.liveTab.isOn = true;
                SetLiveOptions(false, noDisplay);
                StartVisualization(waitIndefinitely: true);
                return;
            }

            if (args[i] == "-loadFile")
            {
                sourceTabs.playbackTab.isOn = true;
                filepathText.text = args[i + 1];
                StartVisualization(waitIndefinitely: false);
                return;
            }
        }

        sourceTabs.playbackTab.isOn = true;
    }
#if VIZARD_OPENXR
///<summary>
/// Checks for trigger in progress in each frame to enable/disable raycast
/// </summary>
    // void Update()
    // {
    //     rightRaycast.SetActive(_rightTrigger.inProgress);
    //     leftRaycast.SetActive(_leftTrigger.inProgress);
    // }
#endif
    private void SetLiveOptions(bool receiveOnly, bool noDisplay)
    {
        rxOnlyToggle.isOn = receiveOnly;
        rxTxToggle.isOn = !receiveOnly;
        liveStreamingToggle.isOn = !noDisplay;
        noDisplayToggle.isOn = noDisplay;
    }

    /// <summary>
    /// Enable file browser window
    /// If Linux, use the FileChooser asset
    /// If MacOS or Windows, use the FileBrowser asset
    /// </summary>
    public void SelectFileButtonClicked()
    {
        errorText.text = "";
        #if USE_NATIVE_FILE_BROWSER
        if (Application.platform == RuntimePlatform.LinuxPlayer)
        {
            VizardFileBrowser.OpenFileBrowser(filepathText,"*.bin");
        }
        else
        {
            OpenSingleFileWithFileBrowser();
        }
#else
        VizardFileBrowser.OpenFileBrowser(filepathText,"*.bin");
        #endif
    }
#if USE_NATIVE_FILE_BROWSER
    /// <summary>
    /// Callback method for third party Crosstales Native File Browser
    /// </summary>
    public void OpenSingleFileWithFileBrowser()
    {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        if (!MacPlaybackFileDialog.TryOpen("Choose playback file", out string singleFile))
            return;
#else
        string singleFile = FileBrowser.Instance.OpenSingleFile("Choose playback file", DataManager.LastDirectory,
            string.Empty, "bin");
#endif
        if (string.IsNullOrEmpty(singleFile)) return;
        filepathText.text = singleFile;
        DataManager.LastDirectory = singleFile;
    }
#endif

    // Keep the startup decisions independent of the clock, socket and scene transition.
    internal virtual double RealtimeSeconds => Time.realtimeSinceStartupAsDouble;

    internal virtual void RunStartupCoroutine(IEnumerator routine) => StartCoroutine(routine);

    internal virtual bool StartLiveConnection()
    {
        directCommController.transform.GetComponent<VizInputAccumulator>().enabled = !DataManager.SocketIsReceiveOnly;
        return directCommController.StartCommunication(DataManager.SocketAddress);
    }

    internal virtual void StopLiveConnection() => directCommController.StopSocket();

    internal virtual void LoadMainScene() => SceneManager.LoadScene(DataManager.MainSceneToLoad);

    /// <summary>
    /// Configure DirectCommController and DataManager for user settings and trigger transition to VizardMainScene
    /// </summary>
    public void StartVisualizationButtonClicked() => StartVisualization(waitIndefinitely: false);

    private void StartVisualization(bool waitIndefinitely)
    {
        if (waitingForLiveData)
        {
            return;
        }

        bool live = sourceTabs.liveTab.isOn;
        string address = live ? socketAddressInput.text.Trim() : "";
        if (live ? address.Length == 0 : string.IsNullOrWhiteSpace(filepathText.text))
        {
            ShowError(live ? "Enter a socket address to connect." : "Choose a Basilisk message file to start.");
            return;
        }

        MessageList.ResetFirstMessage();
        DataManager.IsLiveSim = live;
        DataManager.SocketAddress = address;
        DataManager.SocketIsReceiveOnly = live && rxOnlyToggle.isOn;
        DataManager.InNoDisplayMode = live && noDisplayToggle.isOn;
        errorText.color = ProgressColor;

        if (live)
        {
            errorText.text = "Waiting for the first simulation message…";
            if (!StartLiveConnection())
            {
                ShowError("Could not connect. Check the socket address and try again.");
                return;
            }

            SaveUserData();
            RunStartupCoroutine(WaitForLiveData(waitIndefinitely));
            return;
        }

        errorText.text = "Loading recording…";
        try
        {
            if (!MessageList.FirstMessageBuffersReadFromFile(filepathText.text))
            {
                ShowError("No simulation messages found. Choose another recording.");
                return;
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            ShowError("Cannot open the recording. Check the file and its permissions.");
            return;
        }
        DataManager.FilePath = filepathText.text;
        SaveUserData();
        LoadMainScene();
    }

    private void ShowError(string message)
    {
        errorText.color = ErrorColor;
        errorText.text = message;
    }

    private void SetWaitingForLiveData(bool waiting)
    {
        waitingForLiveData = waiting;
        socketAddressInput.interactable = !waiting;
        selectFileButton.interactable = !waiting;
        sourceTabs.SetBusy(waiting);
        rxOnlyToggle.interactable = rxTxToggle.interactable = !waiting;
        liveStreamingToggle.interactable = noDisplayToggle.interactable = !waiting;
    }

    private IEnumerator WaitForLiveData(bool waitIndefinitely)
    {
        SetWaitingForLiveData(true);
        double startTime = RealtimeSeconds;

        // A PONG confirms the socket is open, but the scene needs a SIM_UPDATE.
        Debug.Log("Waiting for messages to load.");
        while (MessageList.TimestepsTotal < 1)
        {
            // A command-line listener can start long before the simulation. Keep the same socket open.
            if (!waitIndefinitely && RealtimeSeconds - startTime >= GuiFirstFrameTimeoutSeconds)
            {
                Debug.Log("Timed out waiting for messages to load.");
                ShowError("Timed out. Check the address and that Basilisk is streaming, then try again.");
                StopLiveConnection();
                SetWaitingForLiveData(false);
                yield break;
            }

            yield return null;
        }

        if (DataManager.SocketIsReceiveOnly)
        {
            double firstFrameTime = RealtimeSeconds;
            while (!MessageList.SettingsMessageReceived)
            {
                double elapsed = RealtimeSeconds - firstFrameTime; // [s]
                if (elapsed >= BroadcastSettingsTimeoutSeconds &&
                    MessageList.TryExpireBroadcastSettings())
                {
                    VizardGUISettings.UpdateErrorMessages(
                        "Broadcast settings did not arrive in time and could not be applied.",
                        true);
                    break;
                }
                if (!waitIndefinitely && elapsed >= GuiFirstFrameTimeoutSeconds && !MessageList.SettingsMessageReceived)
                {
                    ShowError("Received telemetry without scene setup. Check the broadcast settings interval and try again.");
                    StopLiveConnection();
                    SetWaitingForLiveData(false);
                    yield break;
                }

                yield return null;
            }
        }

        LoadMainScene();
    }

    /// <summary>
    /// Save the current user configuration for next use
    /// </summary>
    public virtual void SaveUserData()
    {
        DataManager.CreateUserSaveData(DataManager.LastDirectory, rxOnlyToggle.isOn, noDisplayToggle.isOn);
    }

    /// <summary>
    /// Restore the file browser location and live options without starting a connection.
    /// </summary>
    internal void RestoreOptions(Save lastSave)
    {
        if (lastSave != null)
        {
            SetLiveOptions(lastSave.lastCommMode == "RxOnly", lastSave.lastDisplayMode == "NoDisplay");
            DataManager.LastDirectory = lastSave.lastFilePath;
        }
    }
}
