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
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using VizProtobufferMessage;
using Settings = VizardGUISettings;

/// <summary>Exercise actual file imports without relying on an external model library or a running scene.</summary>
public class ModelPathTests
{
    private string folder;
    private GameObject root;
    private ModelDirectoryPanelMethods inventory;
    private (string path, string last, bool live) previousSource;
    private (int startup, string status, string messages, GameObject console, bool specular) previousUI;
    private Material previousMaterial;
    private List<GameObject> previousSpacecraft;

    [SetUp]
    public void SetUp()
    {
        previousSource = (DataManager.FilePath, DataManager.LastDirectory, DataManager.IsLiveSim);
        previousUI = (Settings.StartupCount, Settings.StatusText, Settings.ConsoleMsgText,
            Settings.ConsoleLog, Settings.UseDefaultSpecularShader);
        previousMaterial = CelestialBodyStateUtilities.DefaultModelImportMtl;
        previousSpacecraft = SpacecraftStateUtilities.SpacecraftList;

        folder = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "runs", "nested"));
        Directory.CreateDirectory(Path.Combine(folder, "model files"));
        DataManager.FilePath = Path.Combine(folder, "runs", "nested", "scenario.bin");
        DataManager.IsLiveSim = false;
        Settings.StartupCount = 0;
        Settings.ConsoleLog = null;
        SpacecraftStateUtilities.SpacecraftList = new List<GameObject>();
        CelestialBodyStateUtilities.DefaultModelImportMtl =
            Object.Instantiate(Resources.Load<Material>("Materials/ImportModelDefault"));

        // Keep UI callbacks inactive while exercising the importer and its inventory entry.
        root = new GameObject("Model import test", typeof(RectTransform));
        root.SetActive(false);
        inventory = root.AddComponent<ModelDirectoryPanelMethods>();
        inventory.modelInventory = inventory.ImportModelButton = inventory.RevertToDefaultButton = root;
        inventory.adjustModelPanel = root;
        inventory.modelImporter = root.AddComponent<ImportModelMethods>();
        inventory.modelImporter.errorText = root.AddComponent<TextMeshProUGUI>();
        inventory.modelImporter.modelInventoryMethods = inventory;
    }

    [TearDown]
    public void TearDown()
    {
        DataManager.FilePath = previousSource.path;
        DataManager.LastDirectory = previousSource.last;
        DataManager.IsLiveSim = previousSource.live;
        (Settings.StartupCount, Settings.StatusText, Settings.ConsoleMsgText,
            Settings.ConsoleLog, Settings.UseDefaultSpecularShader) = previousUI;
        SpacecraftStateUtilities.SpacecraftList = previousSpacecraft;
        foreach (var entry in root.GetComponentsInChildren<InventoryToggle>(true))
        {
            if (!entry.myGUIObject) continue;
            foreach (var filter in entry.myGUIObject.GetComponentsInChildren<MeshFilter>(true))
                Object.DestroyImmediate(filter.sharedMesh);
            Object.DestroyImmediate(entry.myGUIObject);
        }
        Object.DestroyImmediate(root);
        Object.DestroyImmediate(CelestialBodyStateUtilities.DefaultModelImportMtl);
        CelestialBodyStateUtilities.DefaultModelImportMtl = previousMaterial;
        Directory.Delete(folder, true);
    }

    [TestCase(@"..\..\model files\sat.obj")]
    [TestCase(@".\..\../model files\sat.obj")]
    [TestCase("../../model files/sat.obj")]
    [TestCase(@"model files\sat.obj")]
    [TestCase(@".\model files\sat.obj")]
    public void PlaybackImportsRelativeObj(string path)
    {
        if (!path.Contains("..")) DataManager.FilePath = Path.Combine(folder, "scenario.bin");
        CheckImport(path, Path.Combine(folder, "model files", "sat.obj"));
    }

    [Test]
    public void AbsoluteModelPathStillWorks()
    {
        string path = Path.Combine(folder, "model files", "sat.obj");
        CheckImport(path, path);
    }

    [TestCase("CUBE")]
    [TestCase(@"C:\models\sat.obj")]
    [TestCase(@"\\server\share\sat.glb")]
    public void PlaybackLeavesModelKeysAndAbsoluteWindowsPathsAlone(string path)
    {
        Assert.AreEqual(path, ImportModelMethods.ResolveAssetPath(path));
    }

    [Test]
    public void LiveImportIgnoresPreviousRecordingDirectory()
    {
        DataManager.IsLiveSim = true;
        const string path = @"..\models\sat.glb";
        Assert.AreEqual(path, ImportModelMethods.ResolveAssetPath(path));
    }

    [Test]
    public void PlaybackPreservesAnExistingNativeFileName()
    {
        const string path = @"./model files\sat.obj";
        DataManager.FilePath = Path.Combine(folder, "scenario.bin");
        string native = Path.Combine(folder, @"model files\sat.obj");
        File.WriteAllText(native, "native");
        Assert.AreEqual(Path.GetFullPath(native), ImportModelMethods.ResolveAssetPath(path));
    }

    [TestCase("sat")]
    [TestCase("Cube")]
    public void PlaybackRestoresImportedModelFromInventory(string name)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(ModelDirectoryPanelMethods).GetMethod("AddResourceModels", flags).Invoke(inventory, null);
        string file = Path.Combine(folder, "model files", name + ".obj");
        var settings = CheckImport(@"..\..\model files\" + name + ".obj", file);
        File.Delete(file);
        Settings.StatusText = "";

        inventory.ApplyCustomModelMessageSettings(settings);

        Assert.AreEqual(settings.ModelPath + " asset loaded successfully.", Settings.StatusText);
    }

    [Test]
    public void PlaybackDoesNotReuseModelFromAnotherDirectory()
    {
        var settings = CheckImport(@"..\..\model files\sat.obj", Path.Combine(folder, "model files", "sat.obj"));
        settings.ModelPath = @".\missing\sat.obj";
        Settings.StatusText = "";

        inventory.ApplyCustomModelMessageSettings(settings);

        StringAssert.Contains(settings.ModelPath + " asset load failed.", Settings.StatusText);
    }

    private VizMessage.Types.CustomModel CheckImport(string recorded, string actual)
    {
        File.WriteAllText(actual, "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");
        var settings = new VizMessage.Types.CustomModel
        {
            ModelPath = recorded, SimBodiesToModify = { "ALL_SPACECRAFT" },
            Scale = { 1, 1, 1 }, Offset = { 0, 0, 0 }, Rotation = { 0, 0, 0 }
        };

        inventory.ApplyCustomModelMessageSettings(settings, true);

        Assert.AreEqual(recorded, settings.ModelPath, "Keep the original asset loading key.");
        var entry = System.Array.Find(root.GetComponentsInChildren<InventoryToggle>(true),
            item => item.myGUIObject != null);
        Assert.IsNotNull(entry, "No inventory entry for " + recorded);
        Assert.AreEqual(Path.GetFileNameWithoutExtension(actual), entry.myGUIObject.name);
        Assert.AreEqual(3, entry.myGUIObject.GetComponentInChildren<MeshFilter>(true).sharedMesh.vertexCount);
        return settings;
    }

    [TestCase(@"..\..\model files\skin.png", "_MainTex")]
    [TestCase(@"../../model files\skin.png", "_BumpMap")]
    public void PlaybackLoadsModelMaterialImages(string path, string property)
    {
        var png = new Texture2D(4, 3);
        var file = Path.Combine(folder, "model files", "skin.png");
        File.WriteAllBytes(file, png.EncodeToPNG());
        Object.DestroyImmediate(png);

        var template = Resources.Load<Material>("Materials/CustomModel");
        var material = property == "_MainTex"
            ? inventory.CreateCustomMaterial(path, "")
            : inventory.CreateCustomMaterial(file, path);
        try
        {
            Texture image = material.GetTexture(property);
            Assert.AreNotSame(template.GetTexture(property), image, "Still using the default " + property);
            Assert.IsNotNull(image);
            Assert.AreEqual(4, image.width);
            Assert.AreEqual(3, image.height);
        }
        finally
        {
            foreach (var key in new[] { "_MainTex", "_BumpMap" })
            {
                var texture = material.GetTexture(key);
                if (texture && texture != template.GetTexture(key)) Object.DestroyImmediate(texture);
            }
            Object.DestroyImmediate(material);
        }
    }
}
#endif
