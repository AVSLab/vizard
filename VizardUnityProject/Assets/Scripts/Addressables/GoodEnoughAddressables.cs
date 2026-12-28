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
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.AddressableAssets;

/// <summary>
/// Manages loading requested models and materials from Unity
/// Addressables bundles located within the CustomModels directory.
/// Location of directory varies by platform:
/// MacOS: ~/Library/Application Support/Vizard/Vizard/Resources/CustomModels
/// Linux: home/your_user_name/.config/unity3d/Vizard/Vizard/Resources/CustomModels
/// Windows: C:/Users/your_user_name/AppData/LocalLow/Vizard/Vizard/Resources/CustomModels
/// <remarks>
/// Build your own remote bundles for distribution with the Vizard Public Content Unity Project
/// provided at: https://avslab.github.io/basilisk/Vizard/vizardAdvanced/vizardCustomModels.html</remarks>
/// </summary>
public static class GoodEnoughAddressables 
{
    public static string pathToSecondaryCatalogs;

    private static readonly List<string> catalogPaths = new List<string>();
    internal static bool CatalogsLoading { get; private set; }
    public static bool AllRemoteCatalogsLoaded = false;
    
    private static void FindAllSecondaryCatalogs()
    {
        DirectoryInfo modDirectory = new DirectoryInfo(pathToSecondaryCatalogs);
        try
        {
            if (modDirectory.Exists)
            {
                bool catalogJsonFound = false;
                foreach (FileInfo file in modDirectory.GetFiles())
                {
                    if (file.Extension == ".json")
                    {
                        catalogPaths.Add(file.FullName);
                        catalogJsonFound = true;
                    }
                }
                if (!catalogJsonFound)
                {
                    string errorString = $"There were no catalog .json files found in the {pathToSecondaryCatalogs}";
                    VizardGUISettings.UpdateErrorMessages(errorString);
                }
            }
            else
            {
                modDirectory.Create();
                VizardGUISettings.UpdateErrorMessages($"The secondary data path directory did not exist and was created: {pathToSecondaryCatalogs}");
            }
        }
        catch (Exception e)
        {
            VizardGUISettings.UpdateErrorMessages($"The process failed: {e}");
        }
    }

    private static async void LoadSecondaryCatalogs()
    {
        CatalogsLoading = true;
        // A catalog can finish before the HD materials it advertises have loaded.
        bool loadedAny = false;
        try
        {
            foreach (string path in catalogPaths)
            {
                try
                {
                    var locator = await Addressables.LoadContentCatalogAsync(path).Task;
                    if (locator != null)
                    {
                        loadedAny = true;
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"Failed to load catalog {path}: {e.Message}");
                }
            }

            AllRemoteCatalogsLoaded = loadedAny;
            CelestialBodyStateUtilities.LoadAllAtmosphereMaterials();
        }
        finally
        {
            CatalogsLoading = false;
        }
    }

    public static void InitializeAddressables()
    {
        if (CatalogsLoading) return;
        catalogPaths.Clear();
        pathToSecondaryCatalogs = Application.persistentDataPath + "/Resources/CustomModels";
        FindAllSecondaryCatalogs();
        LoadSecondaryCatalogs();
    }

}
