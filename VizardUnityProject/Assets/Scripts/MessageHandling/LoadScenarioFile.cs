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
using System.IO;
using TMPro;
using UnityEngine;
#if USE_NATIVE_FILE_BROWSER
using Crosstales.FB;
#endif
/// <summary>
/// Supports loading a new scenario file from the main scene
/// </summary>
public class LoadScenarioFile : MonoBehaviour
{
    public TextMeshProUGUI filepathText;

    public VizardFileBrowser fileChooser;
    
    private void OnEnable()
    {
        transform.SetAsLastSibling();
        PersistentUserSettings.WritePersistentSettings();
    }

    public void SelectFile()
    {
        string fileExtension = "bin";
#if USE_NATIVE_FILE_BROWSER
        if (Application.platform == RuntimePlatform.LinuxPlayer)
        {
            fileChooser.OpenFileBrowser(filepathText, "*."+fileExtension, true);
        }
        else
        {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            if (!MacPlaybackFileDialog.TryOpen("Choose file", out string singleFile))
                return;
            filepathText.text = singleFile;
#else
            filepathText.text =
                FileBrowser.Instance.OpenSingleFile("Choose file", DataManager.LastDirectory, string.Empty, fileExtension);
#endif
        }
#else
        fileChooser.OpenFileBrowser(filepathText, "*."+fileExtension, true);
#endif
        
        if (!String.IsNullOrEmpty(filepathText.text))
        {
            string oldFilePath = DataManager.FilePath;
            DataManager.FilePath = filepathText.text;

            if (File.Exists(DataManager.FilePath))
            {
                DataManager.LoadFile();
            }
            else{
                filepathText.text = "File load failed. Please select a different file.";
                DataManager.FilePath=oldFilePath;
            }

        }
    }

}