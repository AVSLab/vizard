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
using UnityEngine;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Formatters.Binary;
using UnityEngine.SceneManagement;

/// <summary>Manages file playback or live streaming socket settings needed to persist between scenes.</summary>
public static class DataManager
{
    private static string _filepath;          // Current playback file's path
    public static string LastDirectory;     // Last directory user loaded file from
    public static bool SaveMsgFileOnQuit = false;       // True if user wants messages saved to file on exit
    public static bool SaveFPSMetricsToFile = false;    // True if op nav rendering timing metrics should be saved to file
    private static bool _createMetricsWriteFile = true;  // True if metrics file still needs to be created
    public static bool FirstMessageDisplayed;           // True if the first message in the playback file or data stream has been displayed onscreen
    public static bool DisplayMostRecentMessage = true; // True if live streaming messages are coming in

    public static Transform ScenarioObjectsContainer;   // Scenario specific Main Scene objects are placed in this gameObject to allow for easy deletion when loading a new file


#if VIZARD_OPENXR
	public static readonly string MainSceneToLoad = "VizardVR_MainScene";
	public static readonly bool UseVR = true;
#else
    public static readonly string MainSceneToLoad = "VizardMainScene";
    public static readonly bool UseVR = false;
#endif

    public static string FilePath
    {
        get => _filepath;
        set
        {
            _filepath = value;
            LastDirectory = value;
        }
    }

    public static bool IsLiveSim { get; set; } //True if Vizard instance is connected to a streaming Basilisk scenario

    public static bool SocketIsReceiveOnly { get; set; } //True if Vizard is connected to Basilisk with Subscribe Socket, False if Vizard is connected with Response Socket

    public static string SocketAddress { get; set; } //Socket address Basilisk is streaming to Vizard across

    public static bool InNoDisplayMode { get; set; } //True if rendering to screen is turned off

    public static string SaveMsgFileName { get; set; } = "last_run"; //Desired name to save accumulated lives messages to file
    
/// <summary>
/// Deactivates objects displayed for in-progress playback,
/// loads the newly selected playback file into the message buffer,
/// destroys obsolete objects, and loads a fresh copy of the Vizard Main Scene. 
/// </summary>
    public static void LoadFile()
    {
        Debug.Log($"Filepath to pass: {FilePath}");
        MessageList.PlaybackPaused = true;
        MessageList.CurrentIndex = 0;
        VizardGUISettings.OsculatingOrbitLinesVisible = false;
        VizardGUISettings.TruePathLinesVisible = false;
        VizardGUISettings.OsculatingGroundTrackOn = false;
        VizardGUISettings.TruePathGroundTrackOn = false;
        ScenarioObjectsContainer.gameObject.SetActive(false);
        VizardGUISettings.GUICanvas.SetActive(false);
        MainCameraUtilities.MainCamera.GetComponent<MainCameraMovementController>().enabled = false;
        try
        {
            CreateUserSaveData(_filepath);
            FirstMessageDisplayed = false;
            ResetAllUtilities();
            MessageList.FirstMessageBuffersReadFromFile(_filepath);
            LastDirectory = DataManager._filepath;
            SceneManager.LoadScene(MainSceneToLoad);
        }
        catch
        {
            Debug.Log($"Loading {_filepath} failed.");
        }
    }


/// <summary>
/// Write out op nav rendering timing metrics to file.
/// </summary>
/// <param name="lineToWrite">Line of metric data to append to file</param>
    public static void SaveMetrics(string lineToWrite)
    {
        _filepath = string.Format("{0}/{1}/{2}",
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VizardData",
            "opNavMetrics.txt");
        if (_createMetricsWriteFile)
        {
            if (!Directory.Exists(Path.GetDirectoryName(_filepath)))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_filepath) ?? throw new InvalidOperationException());
            }

            if (File.Exists(_filepath))
            {
                File.Delete(_filepath);
            }

            using (StreamWriter sw = File.CreateText(_filepath))
            {
                sw.WriteLine("Seconds to Render Image, Seconds to Transmit Image");
                sw.WriteLine(lineToWrite);
            }

            _createMetricsWriteFile = false;
        }
        else
        {
            using StreamWriter sw = File.AppendText(_filepath);
            sw.WriteLine(lineToWrite);
        }
    }
/// <summary>
/// Resets all static data structures and variables when loading a different playback file
/// </summary>
    public static void ResetAllUtilities()
    {
        MainCameraUtilities.ResetMainCameraUtilities();
        LabelMaker.ResetLabelMaker();
        SpacecraftStateUtilities.ResetSpacecraftStateUtilities();
        CelestialBodyStateUtilities.ResetCelestialBodyStateUtilities();
        VizardGUISettings.ResetVizardGUISettings();

        ThrusterUtilities.ResetThrusterUtilities();
        ReactionWheelUtilities.ResetReactionWheelUtilities();

        VizInputUtilities.ResetVizInputUtilities();
    }

    private static string UserDataPath => Path.Combine(Application.persistentDataPath, "userData.save");

    /// <summary>Changing recordings in the main scene preserves the user's Live tab preferences.</summary>
    public static void CreateUserSaveData(string path)
    {
        Save previous = LoadUserData();
        CreateUserSaveData(path, previous?.lastCommMode == "RxOnly", previous?.lastDisplayMode == "NoDisplay");
    }

    /// <summary>Save both independent live choices, including the display mode of a broadcast viewer.</summary>
    internal static void CreateUserSaveData(string path, bool receiveOnly, bool noDisplay)
    {
        WriteUserData(UserDataPath, new Save
        {
            lastFilePath = path,
            lastCommMode = receiveOnly ? "RxOnly" : "RxTx",
            lastDisplayMode = noDisplay ? "NoDisplay" : "LiveDisplay"
        });
    }

    // Preferences are optional, including when a command-line launch has already opened a socket.
    internal static void WriteUserData(string path, Save save)
    {
        try
        {
            using var file = File.Create(path);
            new BinaryFormatter().Serialize(file, save);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException)
        {
            Debug.LogWarning($"Could not save startup preferences. {ex.Message}");
        }
    }

    public static Save LoadUserData() => LoadUserData(UserDataPath);

    internal static Save LoadUserData(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var file = File.OpenRead(path);
            return new BinaryFormatter().Deserialize(file) as Save;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException)
        {
            Debug.LogWarning($"Using default startup preferences. {ex.Message}");
            return null;
        }
    }
}
