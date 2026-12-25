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
                Destroy(mat);
            }

            // Exercise the combination of metalness, emission and opacity
            // even when no scene asset uses these keywords together.
            string library = Path.Combine(dir, "lamp.mtl");
            pixel.SetPixel(0, 0, Color.white);
            File.WriteAllBytes(Path.Combine(dir, "metal.png"), pixel.EncodeToPNG());
            File.WriteAllText(library, "newmtl Lamp\nKd 0 0 0\nKe 1 0 0\nmap_Pm metal.png\nd 0.5\n");
            var lamp = new MTLLoader().Load(library)["Lamp"];
            var color = Sample(lamp);
            Check(color.r > .4f && color.r < .6f && color.g < .05f && color.b < .05f,
                "Translucent emissive OBJ metal " + color);
            Destroy(lamp.GetTexture("_MetallicGlossMap"));
            Destroy(lamp);
        }
        finally
        {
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
