// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class AcceptanceProbe
{
    // The Editor can compile missing shader variants on demand. A player
    // must already contain the variants used by runtime GLB and OBJ imports.
    void ImportedMaterials()
    {
        var previous = RenderTexture.active;
        bool previousSpecular = VizardGUISettings.UseDefaultSpecularShader;
        var mode = RenderSettings.ambientMode;
        var ambient = RenderSettings.ambientLight;
        var lights = All<Light>().Where(l => l.isActiveAndEnabled).ToDictionary(l => l, l => l.cullingMask);
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        var renderer = quad.GetComponent<MeshRenderer>();
        quad.layer = 31;
        var camera = new GameObject("Material check").AddComponent<Camera>();
        camera.enabled = false;
        // Vizard draws the coordinate axes after the scene regardless of
        // the layer mask. Use the same exclusion as the reflection camera.
        camera.cameraType = CameraType.Reflection;
        camera.renderingPath = RenderingPath.Forward;
        camera.transform.position = Vector3.back;
        camera.cullingMask = 1 << quad.layer;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        var target = RenderTexture.GetTemporary(16, 16, 16);
        camera.targetTexture = target;
        var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        Color Sample(Material material)
        {
            renderer.sharedMaterial = material;
            camera.Render();
            RenderTexture.active = target;
            pixel.ReadPixels(new Rect(8, 8, 1, 1), 0, 0);
            return pixel.GetPixel(0, 0);
        }
        try
        {
            foreach (var pair in lights) pair.Key.cullingMask &= ~camera.cullingMask;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.gray;
            renderer.enabled = false;
            var background = Sample(renderer.sharedMaterial);
            Check(background.maxColorComponent < .01f, "Material sample background " + background);
            renderer.enabled = true;
            foreach (var name in new[] { "glTF/PbrMetallicRoughness", "glTF/PbrSpecularGlossiness" })
            {
                var shader = Shader.Find(name);
                if (!shader || !shader.isSupported)
                {
                    Check(false, "Missing player shader " + name);
                    continue;
                }
                var mat = new Material(shader);
                if (mat.HasProperty("metallicFactor")) mat.SetFloat("metallicFactor", 0);
                if (mat.HasProperty("specularFactor")) mat.SetColor("specularFactor", Color.black);
                mat.EnableKeyword("_OCCLUSION");
                mat.SetTexture("occlusionTexture", Texture2D.blackTexture);
                mat.SetFloat("occlusionTexture_strength", 0);
                float lit = Sample(mat).r;
                mat.SetFloat("occlusionTexture_strength", 1);
                float dark = Sample(mat).r;
                Check(lit > .1f && dark < .02f, $"{name} indirect light {lit} occluded {dark}");
                // A shaded GLB must retain its tint and texture in the standalone shader variants.
                mat.SetColor("baseColorFactor", new Color(.8f, .4f, .2f, 1));
                SpacecraftController.SetShadowBrightness(mat, .5f);
                Color fill = Sample(mat);
                Check(Mathf.Abs(fill.r - .4f) < .02f && Mathf.Abs(fill.g - .2f) < .02f &&
                      Mathf.Abs(fill.b - .1f) < .02f, $"{name} shadow brightness {fill}");
                SpacecraftController.SetShadowBrightness(mat, 0);
                mat.SetTexture("baseColorTexture", Texture2D.blackTexture);
                SpacecraftController.SetShadowBrightness(mat, .5f);
                Check(Sample(mat).maxColorComponent < .02f, $"{name} shadow brightness uses base texture");
                SpacecraftController.SetShadowBrightness(mat, 0);
                mat.SetTexture("baseColorTexture", Texture2D.whiteTexture);
                mat.SetColor("baseColorFactor", new Color(.8f, .4f, .2f, .5f));
                GLTFast.Materials.BuiltInMaterialGenerator.SetAlphaModeTransparent(mat);
                SpacecraftController.SetShadowBrightness(mat, .5f);
                float translucent = Sample(mat).r;
                Check(Mathf.Abs(translucent - .2f) < .02f, $"{name} translucent shadow brightness {translucent}");
                Destroy(mat);
            }

            // Exercise both OBJ workflows with emission and opacity
            // even when no scene asset uses these keywords together.
            string library = Path.Combine(dir, "lamp.mtl");
            pixel.SetPixel(0, 0, Color.white);
            File.WriteAllBytes(Path.Combine(dir, "metal.png"), pixel.EncodeToPNG());
            pixel.SetPixel(0, 0, new Color(.5f, .5f, 1));
            File.WriteAllBytes(Path.Combine(dir, "normal.png"), pixel.EncodeToPNG());
            File.WriteAllText(library,
                "newmtl Metal\nKd 0 0 0\nKe 1 0 0\nmap_Pm metal.png\nd 0.5\n" +
                "newmtl Specular\nKd 0 0 0\nKe 1 0 0\nmap_Ks metal.png\nmap_Bump normal.png\nd 0.5\n");
            VizardGUISettings.UseDefaultSpecularShader = true;
            var lamps = new MTLLoader().Load(library);
            foreach (string name in new[] { "Metal", "Specular" })
            {
                var lamp = lamps[name];
                var color = Sample(lamp);
                bool metal = name == "Metal";
                string shaderName = metal ? "Standard" : "Standard (Specular setup)";
                bool mapped = lamp.IsKeywordEnabled(metal ? "_METALLICGLOSSMAP" : "_SPECGLOSSMAP");
                if (!metal) mapped &= lamp.IsKeywordEnabled("_NORMALMAP");
                Check(lamp.shader.name == shaderName && mapped && color.r > .4f && color.r < .6f &&
                      color.g < .05f && color.b < .05f,
                    $"Translucent emissive OBJ {name} {color}");
                Destroy(lamp.GetTexture(metal ? "_MetallicGlossMap" : "_SpecGlossMap"));
                if (!metal) Destroy(lamp.GetTexture("_BumpMap"));
                Destroy(lamp);
            }
        }
        finally
        {
            VizardGUISettings.UseDefaultSpecularShader = previousSpecular;
            foreach (var pair in lights) pair.Key.cullingMask = pair.Value;
            RenderSettings.ambientLight = ambient;
            RenderSettings.ambientMode = mode;
            camera.targetTexture = null;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Destroy(camera.gameObject);
            Destroy(quad);
            Destroy(pixel);
        }
    }
}
