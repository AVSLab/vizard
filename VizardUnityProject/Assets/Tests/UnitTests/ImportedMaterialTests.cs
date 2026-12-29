// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Dummiesman;
using NUnit.Framework;
using UnityEngine;
using VizProtobufferMessage;
using PassType = UnityEngine.Rendering.PassType;

/// <summary>Runtime OBJ and GLB imports and the lighting properties preserved across camera modes.</summary>
public class ImportedMaterialTests
{
    private string folder;
    private bool previousWorkflow;
    private readonly HashSet<Object> allocated = new HashSet<Object>();

    private T Track<T>(T item) where T : Object
    {
        allocated.Add(item);
        return item;
    }

    [SetUp]
    public void SetUp()
    {
        previousWorkflow = VizardGUISettings.UseDefaultSpecularShader;
        VizardGUISettings.UseDefaultSpecularShader = true;
        folder = Directory.CreateDirectory(Path.Combine(Application.temporaryCachePath,
            Path.GetRandomFileName())).FullName;
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var item in allocated)
            if (item) Object.DestroyImmediate(item);
        allocated.Clear();
        Directory.Delete(folder, true);
        VizardGUISettings.UseDefaultSpecularShader = previousWorkflow;
    }

    private Texture2D Image(string name, params Color[] pixels)
    {
        var texture = Track(new Texture2D(pixels.Length, 1, TextureFormat.RGBA32, false, true));
        texture.SetPixels(pixels);
        texture.Apply();
        File.WriteAllBytes(Path.Combine(folder, name), texture.EncodeToPNG());
        return texture;
    }

    private Material Load(string text)
    {
        string path = Path.Combine(folder, "finishes.mtl");
        File.WriteAllText(path, "newmtl bus\n" + text);
        var material = Track(new MTLLoader().Load(path)["bus"]);
        foreach (var slot in material.GetTexturePropertyNames())
            if (material.GetTexture(slot) is Texture2D texture) Track(texture);
        return material;
    }

    [Test]
    public void ObjUsesTheNamedMaterialFromItsAdjacentLibrary()
    {
        string path = Path.Combine(folder, "panel.obj");
        File.WriteAllText(Path.Combine(folder, "panel.mtl"),
            "newmtl Aluminum\nKd 0.75 0.78 0.80\nPm 0.85\nPr 0.32\n");
        File.WriteAllText(path, "mtllib panel.mtl\nv 0 0 0\nv 1 0 0\nv 0 1 0\nusemtl Aluminum\nf 1 2 3\n");
        var obj = Track(new OBJLoader().Load(path));
        Track(obj.GetComponentInChildren<MeshFilter>().sharedMesh);
        var mat = Track(obj.GetComponentInChildren<MeshRenderer>().sharedMaterial);
        Assert.AreEqual("Aluminum", mat.name);
        Assert.AreEqual(.75f, mat.color.r, .001f);
        Assert.AreEqual(.85f, mat.GetFloat("_Metallic"), .001f);
        Assert.AreEqual(.68f, mat.GetFloat("_Glossiness"), .001f);
    }

    [Test]
    public void LegacyPhongValuesAndSelectedWorkflowSurviveImport()
    {
        const string legacy = "Kd .2 .3 .5\nKa .4 .6 .8\nKs .7 .4 .2\nNs 350\nTr .25";
        var specular = Load(legacy);
        Assert.AreEqual("Standard (Specular setup)", specular.shader.name);
        Assert.AreEqual(.7f, specular.GetColor("_SpecColor").r, .001f);
        Assert.AreEqual(.35f, specular.GetFloat("_Glossiness"), .001f);
        Assert.AreEqual(.03f, specular.GetColor("_EmissionColor").g, .001f);
        Assert.AreEqual(.75f, specular.color.a, .001f);
        VizardGUISettings.UseDefaultSpecularShader = false;
        Assert.AreEqual("Standard", Load(legacy).shader.name);
    }

    [Test]
    public void LegacyAmbientMapRequiresAnAmbientColorAndStaysSeparateFromOcclusion()
    {
        Image("panel.png", Color.gray);
        var plain = Load("map_Ka panel.png");
        Assert.IsNotNull(plain.GetTexture("_EmissionMap"));
        Assert.IsFalse(plain.IsKeywordEnabled("_EMISSION"));
        Assert.IsNull(plain.GetTexture("_OcclusionMap"));
        var tinted = Load("map_Ka panel.png\nKa .2 .6 1");
        Assert.AreEqual(.03f, tinted.GetColor("_EmissionColor").g, .001f);
        Assert.IsFalse(MTLLoader.HasAuthoredEmission(tinted));
    }

    [Test]
    public void TexturePathsAreResolvedRelativeToTheLibrary()
    {
        Directory.CreateDirectory(Path.Combine(folder, "finishes_Textures"));
        Image("finishes_Textures/silver.png", Color.red);
        var fallback = Load("map_Kd silver.png");
        Assert.AreEqual(Color.red, ((Texture2D)fallback.mainTexture).GetPixel(0, 0));
        Image("silver.png", Color.blue);
        var adjacent = Load("map_Kd silver.png  # prefer the file beside the library");
        Assert.AreEqual(Color.blue, ((Texture2D)adjacent.mainTexture).GetPixel(0, 0));
    }

    [Test]
    public void SpecularTintAndShininessUseSeparateMapChannels()
    {
        Image("polished metal.png", new Color(.8f, .5f, .2f));
        Image("gloss.png", Color.black, Color.white);
        var mat = Load("map_Ks polished metal.png\nmap_Ns gloss.png\nNs 750\nKs .5 .6 .8");
        var map = (Texture2D)mat.GetTexture("_SpecGlossMap");
        Assert.IsTrue(mat.IsKeywordEnabled("_SPECGLOSSMAP"));
        Assert.AreEqual(2, map.width);
        Assert.AreEqual(.4f, map.GetPixel(1, 0).r, .01f);
        Assert.AreEqual(.3f, map.GetPixel(1, 0).g, .01f);
        Assert.AreEqual(0, map.GetPixel(0, 0).a);
        Assert.AreEqual(.75f, map.GetPixel(1, 0).a, .01f);
        Assert.AreEqual(1, mat.GetFloat("_GlossMapScale"));
    }

    [Test]
    public void MetalAndRoughnessOverrideLegacyFieldsInEitherOrder()
    {
        Image("metal.png", Color.white, Color.black);
        Image("rough.png", Color.green, Color.black);
        const string maps = "map_Pm metal.png\nmap_Pr -imfchan g rough.png\n";
        const string values = "Ks 1 0 0\nNs 75\nPm .8\nPr .6\n";
        foreach (string input in new[] { maps + values, values + maps })
        {
            var mat = Load(input);
            Assert.AreEqual("Standard", mat.shader.name);
            Assert.IsTrue(mat.IsKeywordEnabled("_METALLICGLOSSMAP"));
            var map = (Texture2D)mat.GetTexture("_MetallicGlossMap");
            Assert.IsFalse(map.isDataSRGB);
            Assert.AreEqual(.8f, map.GetPixel(0, 0).r, .01f);
            Assert.AreEqual(.4f, map.GetPixel(0, 0).a, .01f);
            Assert.AreEqual(0, map.GetPixel(1, 0).r);
            Assert.AreEqual(1, map.GetPixel(1, 0).a);
        }
        var simple = Load("Pm .8\nPr .3");
        Assert.AreEqual(.8f, simple.GetFloat("_Metallic"), .001f);
        Assert.AreEqual(.7f, simple.GetFloat("_Glossiness"), .001f);
    }

    [Test]
    public void OpacityMultipliesExistingAlphaAndPreservesDissolve()
    {
        Image("glass.png", new Color(.3f, .6f, 1, .5f));
        Image("mask.png", Color.gray, Color.white);
        var mat = Load("map_d mask.png\nd .8\nmap_Kd glass.png");
        Assert.AreEqual(.8f, mat.color.a, .001f);
        var map = (Texture2D)mat.mainTexture;
        Assert.AreEqual(.25f, map.GetPixel(0, 0).a, .01f);
        Assert.AreEqual(.5f, map.GetPixel(1, 0).a, .01f);
        Assert.AreEqual(.6f, map.GetPixel(1, 0).g, .01f);
        Assert.IsTrue(mat.IsKeywordEnabled("_ALPHABLEND_ON"));
        Assert.IsNull(SolarMaterials.CreateVariant(mat, SolarShader));
    }

    [Test]
    public void ObjNormalAndOcclusionMapsHaveIndependentLinearChannels()
    {
        Image("ao.png", new Color(.25f, 1, 1));
        Image("panel.png", new Color(.5f, .5f, 1));
        var mat = Load("map_AO ao.png\nbump -bm .4 panel.png");
        var normal = (Texture2D)mat.GetTexture("_BumpMap");
        Assert.IsFalse(normal.isDataSRGB);
        Assert.AreEqual(.4f, mat.GetFloat("_BumpScale"), .001f);
        var center = normal.GetPixel(0, 0);
        Assert.AreEqual(.5f, center.r * center.a, .01f, "Unity decodes X from red times alpha");
        Assert.AreEqual(.5f, center.g, .01f);
        var ao = (Texture2D)mat.GetTexture("_OcclusionMap");
        Assert.IsFalse(ao.isDataSRGB);
        Assert.AreEqual(.25f, ao.GetPixel(0, 0).g, .01f);
        var variant = Track(SolarMaterials.CreateVariant(mat, SolarShader));
        Assert.AreSame(ao, variant.GetTexture("_OcclusionMap"));
        Assert.IsTrue(variant.IsKeywordEnabled("VIZ_OCCLUSION"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ShadowBrightnessKeepsObjBlendModeAndMaps(bool specular)
    {
        VizardGUISettings.UseDefaultSpecularShader = specular;
        Image("panel.png", Color.gray);
        var material = Load("map_Kd panel.png\nd .6\nbump panel.png");
        var shader = material.shader;
        int queue = material.renderQueue;
        var albedo = material.mainTexture;
        var normal = material.GetTexture("_BumpMap");
        foreach (float value in new[] { .5f, .25f, 0f })
        {
            SpacecraftController.SetShadowBrightness(material, value);
            Assert.AreEqual(queue, material.renderQueue);
            Assert.AreEqual(.6f, material.color.a, .001f);
            Assert.AreSame(albedo, material.mainTexture);
            Assert.AreSame(normal, material.GetTexture("_BumpMap"));
            Assert.IsTrue(material.IsKeywordEnabled("_ALPHABLEND_ON"));
            Assert.IsTrue(material.IsKeywordEnabled("_NORMALMAP"));
            Assert.IsNull(SolarMaterials.CreateVariant(material, SolarShader));
            if (value > 0) Assert.AreEqual(value, material.GetFloat("_ShadowBrightness"));
            else Assert.AreSame(shader, material.shader);
        }
    }

    [Test]
    public void MapOptionsHandlePathsWithSpacesAndIndependentOffsets()
    {
        Image("two cells.png", Color.red, Color.green);
        var single = Load("map_Kd -s 2 3 -o -.25 .5 0 -clamp on two cells.png");
        Assert.AreEqual(new Vector2(2, 3), single.mainTextureScale);
        Assert.AreEqual(new Vector2(-.25f, .5f), single.mainTextureOffset);
        Assert.AreEqual(TextureWrapMode.Clamp, single.mainTexture.wrapMode);
        var independent = Load("map_Kd two cells.png\nmap_d -o .5 0 two cells.png");
        var pixels = ((Texture2D)independent.mainTexture).GetPixels();
        Assert.AreEqual(1, pixels[0].r);
        Assert.AreEqual(0, pixels[0].a, .01f);
        Assert.AreEqual(1, pixels[1].g);
        Assert.AreEqual(1, pixels[1].a, .01f);
    }

    [TestCase(0f)]
    [TestCase(.2f)]
    public void ObjEmitterSurvivesSpacecraftBrightnessAndViewChanges(float brightness)
    {
        Image("lamp.png", Color.white);
        var material = Load("map_Ke lamp.png\nKe .6 .1 0\nKa .1 .1 .1");
        var go = Track(new GameObject("Emitter"));
        var craft = go.AddComponent<SpacecraftController>();
        craft.enabled = false;
        craft.spacecraftModel = go;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        var old = PersistentUserSettings.persistentSettingsFromLastSave;
        try
        {
            PersistentUserSettings.persistentSettingsFromLastSave =
                new VizMessage.Types.VizSettingsPb { SpacecraftShadowBrightness = brightness };
            craft.ApplyCurrentEmissionSetting();
            var instance = Track(renderer.sharedMaterial);
            Assert.IsTrue(instance.IsKeywordEnabled("_EMISSION"));
            Assert.AreEqual(.6f, instance.GetColor("_EmissionColor").r, .001f);
            Assert.AreSame(material.GetTexture("_EmissionMap"), instance.GetTexture("_EmissionMap"));
            var variant = Track(SolarMaterials.CreateVariant(instance, SolarShader));
            Assert.AreSame(material.GetTexture("_EmissionMap"), variant.GetTexture("_EmissionMap"));
        }
        finally
        {
            PersistentUserSettings.persistentSettingsFromLastSave = old;
        }
    }

    private static void AssertRgb(Color expected, Color actual)
    {
        Assert.AreEqual(expected.r, actual.r, .001f, "red");
        Assert.AreEqual(expected.g, actual.g, .001f, "green");
        Assert.AreEqual(expected.b, actual.b, .001f, "blue");
    }

    [TestCase("glTF/PbrMetallicRoughness", false)]
    [TestCase("glTF/PbrMetallicRoughness", true)]
    [TestCase("glTF/PbrSpecularGlossiness", false)]
    [TestCase("glTF/PbrSpecularGlossiness", true)]
    public void GltfShadowBrightnessFollowsSliderAndCachedSolarView(string shader, bool textured)
    {
        var root = Track(new GameObject("Spacecraft"));
        var craft = root.AddComponent<SpacecraftController>();
        craft.enabled = false;
        var part = Track(new GameObject("Panel"));
        part.transform.SetParent(root.transform);
        craft.spacecraftModel = root;
        var renderer = part.AddComponent<MeshRenderer>();
        var source = Track(new Material(Shader.Find(shader)));
        var tint = new Color(.8f, .6f, .3f, 1);
        source.SetColor("baseColorFactor", tint);
        var map = textured ? Image("cells.png", Color.blue, Color.gray) : null;
        if (textured)
        {
            source.SetTexture("baseColorTexture", map);
            source.SetTextureScale("baseColorTexture", new Vector2(2, 3));
            source.SetTextureOffset("baseColorTexture", new Vector2(.1f, .2f));
            source.SetVector("baseColorTexture_Rotation", new Vector4(.5f, -.5f, 0, 0));
            source.SetFloat("baseColorTexture_texCoord", 1);
            source.EnableKeyword("_TEXTURE_TRANSFORM");
        }
        renderer.sharedMaterial = source;
        var old = PersistentUserSettings.persistentSettingsFromLastSave;
        var solar = new SolarMaterials();
        try
        {
            PersistentUserSettings.persistentSettingsFromLastSave = new VizMessage.Types.VizSettingsPb();
            Material cached = null;
            foreach (float value in new[] { 0f, .1f, .25f, .5f, 1f, 0f })
            {
                // A slider adjustment while the spacecraft is a sprite must survive zooming back in.
                root.SetActive(value != .25f);
                PersistentUserSettings.persistentSettingsFromLastSave.SpacecraftShadowBrightness = value;
                craft.ApplyCurrentEmissionSetting();
                root.SetActive(true);
                var local = Track(renderer.sharedMaterial);
                Assert.IsFalse(local.IsKeywordEnabled("_EMISSION"));
                Assert.AreEqual(source.rawRenderQueue, local.rawRenderQueue, "Keep automatic queue selection");
                Assert.AreEqual(tint, local.GetColor("baseColorFactor"));
                Assert.AreSame(map, local.GetTexture("baseColorTexture"));
                if (value > 0)
                {
                    Assert.AreEqual(value, local.GetFloat("_ShadowBrightness"));
                    Assert.AreEqual(shader, local.GetTag("VizardSource", false));
                    // Entering solar view for the first time with the slider already on.
                    var fresh = Track(SolarMaterials.CreateVariant(local, SolarShader));
                    Assert.AreEqual(value, fresh.GetFloat("_ShadowBrightness"));
                    Assert.AreEqual(source.HasProperty("specularFactor") ? 1 : 2, fresh.GetFloat("_Workflow"));
                }
                else Assert.AreSame(source.shader, local.shader);
                if (textured)
                {
                    Assert.IsTrue(local.IsKeywordEnabled("_TEXTURE_TRANSFORM"));
                    Assert.AreEqual(source.GetTextureScale("baseColorTexture"), local.GetTextureScale("baseColorTexture"));
                    Assert.AreEqual(source.GetTextureOffset("baseColorTexture"), local.GetTextureOffset("baseColorTexture"));
                    Assert.AreEqual(source.GetVector("baseColorTexture_Rotation"), local.GetVector("baseColorTexture_Rotation"));
                    Assert.AreEqual(1, local.GetFloat("baseColorTexture_texCoord"));
                }
                solar.Apply(renderer, SolarShader, new MaterialPropertyBlock(), null);
                var variant = renderer.sharedMaterial;
                Assert.AreSame(SolarShader, variant.shader);
                if (cached) Assert.AreSame(cached, variant);
                cached = variant;
                Assert.AreEqual(value, variant.GetFloat("_ShadowBrightness"));
                Assert.AreSame(map, variant.GetTexture("_MainTex"));
                AssertRgb(Color.black, variant.GetColor("_EmissionColor"));
                solar.Restore();
                Assert.AreSame(local, renderer.sharedMaterial);
                Assert.IsFalse(source.IsKeywordEnabled("_EMISSION"), "The shared model must remain unchanged");
            }
        }
        finally
        {
            solar.Restore();
            solar.Release();
            PersistentUserSettings.persistentSettingsFromLastSave = old;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void GltfAuthoredEmissionSurvivesShadowSlider(bool textured)
    {
        var lamp = Track(new Material(Shader.Find("glTF/PbrMetallicRoughness")));
        var color = new Color(.4f, .1f, .02f, 1);
        var emission = textured ? Image("lamp.png", Color.red) : null;
        lamp.SetTexture("baseColorTexture", Image("base.png", Color.blue));
        lamp.SetTexture("emissiveTexture", emission);
        lamp.SetColor("emissiveFactor", color);
        lamp.EnableKeyword("_EMISSION");
        foreach (float value in new[] { 0f, .5f, 0f })
        {
            SpacecraftController.SetShadowBrightness(lamp, value);
            Assert.IsTrue(lamp.IsKeywordEnabled("_EMISSION"));
            Assert.AreEqual(color, lamp.GetColor("emissiveFactor"));
            Assert.AreSame(emission, lamp.GetTexture("emissiveTexture"));
            var variant = Track(SolarMaterials.CreateVariant(lamp, SolarShader));
            Assert.AreSame(emission, variant.GetTexture("_EmissionMap"));
            AssertRgb(QualitySettings.activeColorSpace == ColorSpace.Gamma ? color.gamma : color,
                variant.GetColor("_EmissionColor"));
        }
    }

    [Test]
    public async Task CompressedGlbInstantiatesWithGeometryAndMaterial()
    {
        // This unit triangle has no uncompressed fallback. It requires the native Draco decoder.
        var path = Path.Combine(Application.dataPath, "Tests", "TestMessageFiles", "DracoTriangle.glb");
        using var gltf = new GLTFast.GltfImport();
        Assert.IsTrue(await gltf.Load(path), "Load the Draco-compressed GLB");
        var root = Track(new GameObject("Draco import test"));
        Assert.IsTrue(await gltf.InstantiateMainSceneAsync(root.transform));

        var filter = root.GetComponentInChildren<MeshFilter>();
        Assert.IsNotNull(filter);
        var mesh = filter.sharedMesh;
        // Bounds may come from accessor metadata. Check decoded data in any vertex order.
        var positions = mesh.vertices;
        var normals = mesh.normals;
        var uv = mesh.uv;
        Assert.AreEqual(3, positions.Length);
        foreach (var expected in new[] { Vector3.zero, Vector3.right, Vector3.up })
            Assert.IsTrue(System.Array.Exists(positions, point => point == expected), $"Missing vertex {expected}");
        CollectionAssert.AreEquivalent(new[] { 0, 1, 2 }, mesh.triangles);
        Assert.AreEqual(positions.Length, normals.Length);
        Assert.AreEqual(positions.Length, uv.Length);
        for (int i = 0; i < positions.Length; i++)
        {
            Assert.That(Vector3.Distance(normals[i], Vector3.forward), Is.LessThan(.001f));
            Assert.That(Vector2.Distance(uv[i], (Vector2)positions[i]), Is.LessThan(.001f));
        }

        var material = filter.GetComponent<MeshRenderer>().sharedMaterial;
        Assert.AreEqual("glTF/PbrMetallicRoughness", material.shader.name);
        Assert.AreEqual(.25f, material.GetFloat("metallicFactor"), .001f);
        Assert.AreEqual(.6f, material.GetFloat("roughnessFactor"), .001f);
    }

    // Runtime imports can combine features that no material in the project uses.
    // Check the collections themselves as the Editor can compile missing variants on demand.
    [TestCase("GltfPbr", "glTF/PbrMetallicRoughness", "_METALLICGLOSSMAP")]
    [TestCase("GltfPbr", "glTF/PbrSpecularGlossiness", "_SPECGLOSSMAP")]
    [TestCase("ObjMetallic", "Standard", "_METALLICGLOSSMAP")]
    [TestCase("ObjSpecular", "Standard (Specular setup)", "_SPECGLOSSMAP")]
    public void RuntimeMaterialVariantsArePreserved(string collection, string shaderName, string surfaceMap)
    {
        var variants = Resources.Load<ShaderVariantCollection>("Materials/Spacecraft/" + collection);
        var shader = Shader.Find(shaderName);
        Assert.IsNotNull(variants, collection);
        Assert.IsNotNull(shader, shaderName);
        bool gltf = collection == "GltfPbr";
        var alphaModes = gltf
            ? new[] { "", "_ALPHATEST_ON", "_ALPHABLEND_ON", "_ALPHAPREMULTIPLY_ON" }
            : new[] { "", "_ALPHABLEND_ON" };
        foreach (var pass in new[] { PassType.ForwardBase, PassType.ForwardAdd, PassType.ShadowCaster })
        {
            var features = new List<string>();
            if (pass != PassType.ShadowCaster || gltf) features.Add(surfaceMap);
            if (pass != PassType.ShadowCaster) features.Add("_NORMALMAP");
            if (pass == PassType.ForwardBase) features.Add("_EMISSION");
            if (gltf) features.AddRange(new[] { "_OCCLUSION", "_TEXTURE_TRANSFORM" });

            foreach (string alpha in alphaModes)
            for (int mask = 0; mask < (1 << features.Count); mask++)
            {
                var keywords = new List<string>();
                if (alpha.Length > 0) keywords.Add(alpha);
                for (int i = 0; i < features.Count; i++)
                    if ((mask & (1 << i)) != 0) keywords.Add(features[i]);
                var variant = new ShaderVariantCollection.ShaderVariant(shader, pass, keywords.ToArray());
                Assert.IsTrue(variants.Contains(variant), $"{shaderName} {pass} {string.Join(" ", keywords)}");
            }
        }
    }

    private static Shader SolarShader => Resources.Load<Shader>("Materials/Spacecraft/HeliocentricSunlight");

    [Test]
    public void BskSatReusesTheMetallicTextureForIndirectLight()
    {
        var prefab = Resources.Load<GameObject>("Models/BSKSAT_model");
        var body = prefab.GetComponent<MeshRenderer>().sharedMaterial;
        Assert.IsTrue(body.shader.isSupported);
        Assert.GreaterOrEqual(body.FindPass("FORWARD"), 0);
        Assert.GreaterOrEqual(body.FindPass("FORWARD_DELTA"), 0);
        Assert.GreaterOrEqual(body.FindPass("SHADOWCASTER"), 0);
        Assert.GreaterOrEqual(body.FindPass("DEFERRED"), 0);
        Assert.GreaterOrEqual(body.FindPass("META"), 0);
        Assert.AreSame(body.GetTexture("_MetallicGlossMap"), body.GetTexture("_OcclusionMap"));
        var variant = Track(SolarMaterials.CreateVariant(body, SolarShader));
        Assert.IsTrue(variant.IsKeywordEnabled("VIZ_PACKED_OCCLUSION"));
        Assert.IsFalse(variant.IsKeywordEnabled("VIZ_OCCLUSION"));
        Assert.Greater(variant.GetFloat("_OcclusionStrength"), 0);
        Assert.AreEqual(body.GetFloat("_OcclusionStrength"), variant.GetFloat("_OcclusionStrength"));
    }

    [TestCase("glTF/PbrMetallicRoughness")]
    [TestCase("glTF/PbrSpecularGlossiness")]
    public void GltfOcclusionRetainsItsOwnUvSetAndTransform(string name)
    {
        var source = Track(new Material(Shader.Find(name)));
        var mask = Image("visibility.png", Color.red);
        source.SetTexture("occlusionTexture", mask);
        source.SetTextureScale("occlusionTexture", new Vector2(.2f, .4f));
        source.SetTextureOffset("occlusionTexture", new Vector2(.1f, .3f));
        source.SetFloat("occlusionTexture_texCoord", 1);
        source.SetFloat("occlusionTexture_strength", .7f);
        source.SetVector("occlusionTexture_Rotation", new Vector4(.25f, -.5f, 0, 0));
        var variant = Track(SolarMaterials.CreateVariant(source, SolarShader));
        Assert.IsTrue(variant.IsKeywordEnabled("VIZ_OCCLUSION"));
        Assert.AreSame(mask, variant.GetTexture("_OcclusionMap"));
        Assert.AreEqual(.7f, variant.GetFloat("_OcclusionStrength"));
        Assert.AreEqual(new Vector2(.2f, .4f), variant.GetTextureScale("_OcclusionMap"));
        Assert.AreEqual(new Vector2(.1f, .3f), variant.GetTextureOffset("_OcclusionMap"));
        Assert.AreEqual(new Vector4(.25f, -.5f, 1, 1), variant.GetVector("_OcclusionUV"));
        source.SetFloat("occlusionTexture_strength", 0);
        var disabled = Track(SolarMaterials.CreateVariant(source, SolarShader));
        Assert.IsFalse(disabled.IsKeywordEnabled("VIZ_OCCLUSION"));
        Assert.IsFalse(disabled.IsKeywordEnabled("VIZ_PACKED_OCCLUSION"));
    }

    [TestCase("glTF/PbrMetallicRoughness")]
    [TestCase("glTF/PbrSpecularGlossiness")]
    [TestCase("Standard")]
    [TestCase("Standard (Specular setup)")]
    [TestCase("Vizard/BSKSat Thermal")]
    [TestCase("Vizard/Heliocentric Sunlight")]
    public void ShadowFillOnlyAffectsUnlitAndGrazingSurfaces(string shaderName)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("Camera rendering requires a graphics device.");

        var material = Track(new Material(Shader.Find(shaderName)));
        bool solar = material.shader == SolarShader;
        bool gltf = material.HasProperty("baseColorFactor");
        material.SetColor(gltf ? "baseColorFactor" : "_Color", new Color(.6f, .4f, .2f));
        if (material.HasProperty("metallicFactor")) material.SetFloat("metallicFactor", 0);
        if (material.HasProperty("specularFactor")) material.SetColor("specularFactor", Color.black);
        if (material.HasProperty("_SpecColor")) material.SetColor("_SpecColor", Color.black);

        var quad = Track(GameObject.CreatePrimitive(PrimitiveType.Quad));
        quad.layer = 31;
        var receiver = quad.GetComponent<MeshRenderer>();
        receiver.sharedMaterial = material;
        var camera = Track(new GameObject("Shadow test")).AddComponent<Camera>();
        camera.enabled = false;
        camera.renderingPath = RenderingPath.Forward;
        camera.orthographic = true;
        camera.orthographicSize = .4f; // [Unity units]
        camera.nearClipPlane = .01f; // [Unity units]
        camera.farClipPlane = 3; // [Unity units]
        camera.transform.position = Vector3.back;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.cullingMask = 1 << quad.layer;
        var target = Track(new RenderTexture(64, 64, 24, RenderTextureFormat.ARGB32));
        camera.targetTexture = target;
        var pixel = Track(new Texture2D(1, 1, TextureFormat.RGBA32, false));

        var sun = Track(new GameObject("Test Sun")).AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.cullingMask = camera.cullingMask;
        sun.shadows = LightShadows.Hard;
        sun.shadowBias = .01f;
        sun.shadowNormalBias = 0;
        sun.intensity = .45f;
        var blocker = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
        blocker.layer = quad.layer;
        blocker.transform.position = Vector3.back * .35f; // [Unity units]
        blocker.transform.localScale = Vector3.one * .2f; // [Unity units]
        blocker.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
        var previous = RenderTexture.active;
        var previousSun = RenderSettings.sun;
        var shadows = QualitySettings.shadows;
        float distance = QualitySettings.shadowDistance;

        float Read(float facing, float brightness, bool eclipsed = false, bool blocked = false)
        {
            var light = new Vector3(Mathf.Sqrt(1 - facing * facing), 0, -facing);
            sun.transform.forward = -light;
            sun.enabled = !eclipsed;
            blocker.SetActive(blocked && !solar);
            if (solar)
            {
                material.SetVector("_VehicleSun", new Vector4(light.x, light.y, light.z, eclipsed ? 0 : sun.intensity));
                material.SetVector("_VehicleTile", blocked ? new Vector4(.5f, .5f, 1, .001f) : Vector4.zero);
                material.SetMatrix("_VehicleBasis", Matrix4x4.Translate(.5f * Vector3.forward));
                material.SetTexture("_VehicleDepth", Texture2D.blackTexture);
                material.SetFloat("_ShadowBrightness", brightness);
            }
            else SpacecraftController.SetShadowBrightness(material, brightness);
            camera.Render();
            RenderTexture.active = target;
            pixel.ReadPixels(new Rect(32, 32, 1, 1), 0, 0);
            return pixel.GetPixel(0, 0).r;
        }

        try
        {
            RenderSettings.sun = sun;
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowDistance = 3; // [Unity units]
            var lit = Read(1, 0);
            Assert.That(lit, Is.InRange(.04f, .90f), "Use an unsaturated, illuminated surface");
            Assert.AreEqual(lit, Read(1, .5f), .01f, "No boost in direct sun");
            Assert.AreEqual(Read(.5f, 0), Read(.5f, .5f), .01f, "Oblique sunlight above the taper");
            Assert.AreEqual(.15f, Read(.17f, .5f) - Read(.17f, 0), .02f, "Half fill at grazing incidence");
            Assert.AreEqual(.30f, Read(-1, .5f) - Read(-1, 0), .02f, "Back side");
            Assert.AreEqual(.30f, Read(1, .5f, true) - Read(1, 0, true), .02f, "Eclipse");
            var dark = Read(1, 0, blocked: true);
            Assert.Less(dark, lit - .03f, "The blocker must cast a real shadow");
            Assert.AreEqual(.30f, Read(1, .5f, blocked: true) - dark, .02f, "Cast shadow");
            Assert.AreEqual(lit, Read(1, 0), .01f, "Reset");

            if (gltf)
            {
                // Transmission uses premultiplied alpha. Ordinary blending applies
                // alpha in the framebuffer. Both must scale the fill exactly once.
                foreach (bool premultiplied in new[] { false, true })
                {
                    if (premultiplied) GLTFast.Materials.BuiltInMaterialGenerator.SetAlphaModeTransparent(material);
                    else GLTFast.Materials.BuiltInMaterialGenerator.SetAlphaModeBlend(material);
                    foreach (float opacity in new[] { 0f, .5f })
                    {
                        material.SetColor("baseColorFactor", new Color(.6f, .4f, .2f, opacity));
                        Assert.AreEqual(.30f * opacity, Read(-1, .5f) - Read(-1, 0), .02f,
                            $"Opacity {opacity}, premultiplied {premultiplied}");
                    }
                }
            }
        }
        finally
        {
            RenderTexture.active = previous;
            RenderSettings.sun = previousSun;
            QualitySettings.shadows = shadows;
            QualitySettings.shadowDistance = distance;
            camera.targetTexture = null;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RenderedOcclusionOnlyAttenuatesIndirectLight(bool gltf)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("Camera rendering requires a graphics device.");

        // A zero red channel in glTF and a zero green channel in Standard must
        // produce the same result, even when the other channel is fully lit.
        var source = Track(new Material(Shader.Find(gltf ? "glTF/PbrMetallicRoughness" : "Standard")));
        source.SetTexture(gltf ? "occlusionTexture" : "_OcclusionMap",
            Image("mask.png", gltf ? Color.green : Color.red));
        source.SetFloat(gltf ? "metallicFactor" : "_Metallic", 0);
        var material = Track(SolarMaterials.CreateVariant(source, SolarShader));
        Assert.IsTrue(material.IsKeywordEnabled("VIZ_OCCLUSION"));
        var camera = Track(new GameObject("AO test")).AddComponent<Camera>();
        camera.enabled = false;
        camera.orthographic = true;
        camera.orthographicSize = .4f; // [Unity units]
        camera.transform.position = Vector3.back;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        var quad = Track(GameObject.CreatePrimitive(PrimitiveType.Quad));
        quad.layer = 31;
        camera.cullingMask = 1 << quad.layer;
        quad.GetComponent<MeshRenderer>().sharedMaterial = material;
        var target = Track(new RenderTexture(16, 16, 16, RenderTextureFormat.ARGB32));
        camera.targetTexture = target;
        var pixel = Track(new Texture2D(1, 1, TextureFormat.RGBA32, false));
        var previous = RenderTexture.active;
        float Read(float strength, float ambient, float sun)
        {
            material.SetFloat("_OcclusionStrength", strength);
            material.SetFloat("_VehicleAmbient", ambient);
            material.SetVector("_VehicleSun", new Vector4(0, 0, -1, sun));
            camera.Render();
            RenderTexture.active = target;
            pixel.ReadPixels(new Rect(8, 8, 1, 1), 0, 0);
            return pixel.GetPixel(0, 0).r;
        }
        try
        {
            var lit = Read(0, .5f, 0);
            Assert.Greater(lit, .1f);
            Assert.Less(Read(1, .5f, 0), .01f);
            Assert.That(Read(.5f, .5f, 0), Is.InRange(.05f, lit - .01f));
            var direct = Read(0, 0, .4f);
            Assert.Greater(direct, .03f);
            Assert.AreEqual(direct, Read(1, 0, .4f), .005f);
            material.SetColor("_EmissionColor", Color.red * .4f);
            Assert.Greater(Read(1, 0, 0), .3f);
        }
        finally
        {
            camera.targetTexture = null;
            RenderTexture.active = previous;
        }
    }
}
#endif
