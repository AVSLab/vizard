// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Scope the solar shader to the viewer's draw, preserving imported materials and renderer overrides.</summary>
internal sealed class SolarMaterials
{
    private sealed class Binding
    {
        public Renderer renderer;
        public readonly List<Material> originals = new List<Material>();
        public readonly MaterialPropertyBlock previous = new MaterialPropertyBlock();
        public List<MaterialPropertyBlock> slots;
    }

    private readonly Dictionary<Material, Material> variants = new Dictionary<Material, Material>();
    private readonly Dictionary<Material, Material> casters = new Dictionary<Material, Material>();
    private Shader depthShader;
    private readonly List<Binding> bindings = new List<Binding>();
    private readonly List<Material> replacements = new List<Material>();
    private MaterialPropertyBlock combined;
    private int used;

    internal void Apply(Renderer renderer, Shader shader, MaterialPropertyBlock light, CommandBuffer depth)
    {
        if (used == bindings.Count) bindings.Add(new Binding());
        var binding = bindings[used];
        renderer.GetSharedMaterials(binding.originals);
        replacements.Clear();
        bool changed = false;
        foreach (var original in binding.originals)
        {
            Material material = null;
            if (original && !variants.TryGetValue(original, out material))
            {
                material = CreateVariant(original, shader);
                variants.Add(original, material);
            }
            replacements.Add(material ? material : original);
            if (!material) continue;
            changed = true;
            // The same instance can change brightness, including back to zero,
            // after this solar variant was cached.
            material.SetFloat("_ShadowBrightness", Brightness(original));
        }
        if (!changed) return;
        binding.renderer = renderer;
        bool hasOverrides = renderer.HasPropertyBlock();
        ++used;
        renderer.SetSharedMaterials(replacements);
        if (hasOverrides) ApplyWithOverrides(binding, shader, light);
        else renderer.SetPropertyBlock(light);
        if (depth == null || renderer.shadowCastingMode == ShadowCastingMode.Off) return;
        for (int i = 0; i < replacements.Count; ++i)
        {
            var material = replacements[i];
            if (!material || material.shader != shader) continue;
            if (!casters.TryGetValue(material, out var caster))
            {
                if (!depthShader) depthShader = Resources.Load<Shader>("Materials/Spacecraft/SpacecraftDepth");
                caster = new Material(depthShader) { hideFlags = HideFlags.HideAndDontSave };
                caster.CopyMatchingPropertiesFromMaterial(material);
                casters.Add(material, caster);
            }
            depth.DrawRenderer(renderer, caster, i, 0);
        }
    }

    private void ApplyWithOverrides(Binding binding, Shader shader, MaterialPropertyBlock light)
    {
        var renderer = binding.renderer;
        combined ??= new MaterialPropertyBlock();
        binding.slots ??= new List<MaterialPropertyBlock>();
        for (int i = 0; i < replacements.Count; ++i)
        {
            if (!replacements[i] || replacements[i].shader != shader) continue;
            while (binding.slots.Count <= i) binding.slots.Add(new MaterialPropertyBlock());
            var slot = binding.slots[i];
            renderer.GetPropertyBlock(slot, i);
            if (slot.isEmpty) continue;
            renderer.GetPropertyBlock(combined, i);
            HeliocentricSunlight.CopyLighting(light, combined);
            renderer.SetPropertyBlock(combined, i);
        }
        renderer.GetPropertyBlock(binding.previous);
        if (binding.previous.isEmpty)
        {
            renderer.SetPropertyBlock(light);
            return;
        }
        renderer.GetPropertyBlock(combined);
        HeliocentricSunlight.CopyLighting(light, combined);
        renderer.SetPropertyBlock(combined);
    }

    // Preserve unlit and blended surfaces on their own shader. Opaque and cutout model
    // materials share one physically based shading pass, including the standard OBJ workflows.
    internal static Material CreateVariant(Material source, Shader shader)
    {
        if (source.renderQueue > (int)RenderQueue.AlphaTest + 50) return null;
        string name = source.GetTag("VizardSource", false, source.shader.name);
        bool decal = name == "Custom/SpriteShadow";
        bool gltf = name == "glTF/PbrMetallicRoughness" || name == "glTF/PbrSpecularGlossiness";
        bool specular = name == "Standard (Specular setup)" || name == "glTF/PbrSpecularGlossiness";
        if (!gltf && !decal && !specular && name != "Standard" && name != "Vizard/BSKSat Thermal") return null;

        var variant = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        string albedo = gltf ? "baseColorTexture" : "_MainTex";
        variant.SetTexture("_MainTex", source.GetTexture(albedo));
        variant.SetTextureScale("_MainTex", source.GetTextureScale(albedo));
        variant.SetTextureOffset("_MainTex", source.GetTextureOffset(albedo));
        variant.SetColor("_Color", source.GetColor(gltf ? "baseColorFactor" : "_Color"));
        bool cutout = decal || source.IsKeywordEnabled("_ALPHATEST_ON") ||
                      source.GetTag("RenderType", false) == "TransparentCutout";
        variant.SetFloat("_Cutoff", cutout ? source.GetFloat(gltf ? "alphaCutoff" : "_Cutoff") : -1f);
        if (decal || (gltf && source.HasProperty("_CullMode") && source.GetFloat("_CullMode") == 0))
            variant.SetFloat("_Cull", (float)CullMode.Off);
        if (decal) return variant;

        string surface = gltf
            ? (specular ? "specularGlossinessTexture" : "metallicRoughnessTexture")
            : (specular ? "_SpecGlossMap" : "_MetallicGlossMap");
        var map = source.GetTexture(surface);
        variant.SetTexture("_Surface", map);
        SetOcclusion(source, variant, gltf, map);
        variant.SetTexture("_BumpMap", source.GetTexture(gltf ? "normalTexture" : "_BumpMap"));
        variant.SetFloat("_BumpScale", source.GetFloat(gltf ? "normalTexture_scale" : "_BumpScale"));
        variant.SetFloat("_ShadowBrightness", Brightness(source));
        if (source.IsKeywordEnabled("_EMISSION"))
        {
            variant.SetTexture("_EmissionMap", source.GetTexture(gltf ? "emissiveTexture" : "_EmissionMap"));
            Color color = source.GetColor(gltf ? "emissiveFactor" : "_EmissionColor");
            if (gltf && QualitySettings.activeColorSpace == ColorSpace.Gamma) color = color.gamma;
            variant.SetColor("_EmissionColor", color);
        }
        if (specular)
        {
            variant.SetFloat("_Workflow", 1);
            variant.SetColor("_SpecColor", gltf ? source.GetColor("specularFactor")
                : map ? Color.white : source.GetColor("_SpecColor"));
        }
        else
        {
            variant.SetFloat("_Workflow", gltf ? 2 : 0);
            variant.SetFloat("_Metallic", gltf ? source.GetFloat("metallicFactor")
                : map ? 1 : source.GetFloat("_Metallic"));
        }
        variant.SetFloat("_Gloss", gltf ? source.GetFloat(specular ? "glossinessFactor" : "roughnessFactor")
            : source.GetFloat(map ? "_GlossMapScale" : "_Glossiness"));
        return variant;
    }

    private static float Brightness(Material source) =>
        source.HasProperty("_ShadowBrightness") ? source.GetFloat("_ShadowBrightness") : 0;

    private static void SetOcclusion(Material source, Material variant, bool gltf, Texture surface)
    {
        var texture = source.GetTexture(gltf ? "occlusionTexture" : "_OcclusionMap");
        if (!texture) return;
        float strength = source.GetFloat(gltf ? "occlusionTexture_strength" : "_OcclusionStrength");
        if (strength <= 0) return;
        variant.SetFloat("_OcclusionStrength", strength);

        // Standard uses the green channel and shares the albedo UVs. The
        // bskSat blanket already samples this map for metal and smoothness.
        if (!gltf && texture == surface)
        {
            variant.EnableKeyword("VIZ_PACKED_OCCLUSION");
            return;
        }

        variant.EnableKeyword("VIZ_OCCLUSION");
        variant.SetTexture("_OcclusionMap", texture);
        if (!gltf) return;

        // glTFast stores the off-diagonal terms separately from scale and offset.
        const string map = "occlusionTexture";
        variant.SetTextureScale("_OcclusionMap", source.GetTextureScale(map));
        variant.SetTextureOffset("_OcclusionMap", source.GetTextureOffset(map));
        var rotation = source.GetVector("occlusionTexture_Rotation");
        variant.SetVector("_OcclusionUV", new Vector4(rotation.x, rotation.y,
            source.GetFloat("occlusionTexture_texCoord"), 1));
    }

    internal void Restore()
    {
        for (int i = 0; i < used; i++)
        {
            var state = bindings[i];
            if (state.renderer)
            {
                state.renderer.SetSharedMaterials(state.originals);
                state.renderer.SetPropertyBlock(state.previous.isEmpty ? null : state.previous);
            }
            state.previous.Clear();
            if (state.slots != null)
            {
                for (int slot = 0; slot < state.slots.Count; ++slot)
                {
                    var saved = state.slots[slot];
                    if (saved.isEmpty) continue;
                    if (state.renderer) state.renderer.SetPropertyBlock(saved, slot);
                    saved.Clear();
                }
            }
            state.renderer = null;
            state.originals.Clear();
        }
        used = 0;
    }

    internal void Release()
    {
        foreach (var material in variants.Values)
            if (material) Object.Destroy(material);
        variants.Clear();
        foreach (var caster in casters.Values)
            if (caster) Object.Destroy(caster);
        casters.Clear();
        replacements.Clear();
        bindings.Clear();
    }
}
