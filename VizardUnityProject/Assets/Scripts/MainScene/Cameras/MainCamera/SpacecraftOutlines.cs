// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Types = VizProtobufferMessage.VizMessage.Types;
using Fleet = SpacecraftStateUtilities;

/// <summary>Draw visible model silhouettes on the display camera only, after scene geometry.</summary>
[RequireComponent(typeof(Camera))]
public sealed class SpacecraftOutlines : MonoBehaviour
{
    private const CameraEvent Stage = CameraEvent.AfterForwardAlpha;
    private static readonly int Mask = Shader.PropertyToID("_OutlineMask");
    private static readonly int Rows = Shader.PropertyToID("_OutlineRows");
    private static readonly int Style = Shader.PropertyToID("_OutlineStyle");
    private static readonly int Limit = Shader.PropertyToID("_OutlineLimit");
    private static readonly int Palette = Shader.PropertyToID("_OutlinePalette");
    private readonly Plane[] planes = new Plane[6];
    private readonly List<Material> surfaces = new();
    private readonly List<Color32> colors = new();
    private readonly Dictionary<Color32, int> slots = new();
    private Camera viewer;
    private CommandBuffer commands;
    private Material material;
    private Texture2D palette;
    private bool attached;


    internal static bool IsViewer(Camera camera) =>
        camera && camera == MainCameraUtilities.MainCamera && !DataManager.InNoDisplayMode &&
        camera.cameraType == CameraType.Game && !camera.stereoEnabled;

    internal static bool Resolve(Types.ModelOutline outline, Types.SpriteStyle sprite, float clock,
        out Color32 color, out float width)
    {
        width = 0;
        color = default;
        if (outline == null) return false;
        bool follow = outline.UseSpriteEdge;
        if (follow && !SpriteAppearance.Valid(sprite)) return false;
        var rgba = follow ? sprite.EdgeColor : outline.Color;
        double pixels = follow ? sprite.EdgeWidth : outline.Width;
        double rate = follow ? sprite.EdgeBlinkHz : outline.BlinkHz;
        if (rgba.Length != 4 || rgba[3] == 0 || !(pixels > 0 && pixels <= float.MaxValue) ||
            !(rate >= 0 && rate <= float.MaxValue)) return false;
        width = Mathf.Min((float)pixels, 8f); // [display px]
        float alpha = rgba[3];
        if (clock >= 0 && rate > 0)
            alpha *= 0.58f + 0.42f * Mathf.Cos(2 * Mathf.PI * Mathf.Repeat(clock * (float)rate, 1f));
        color = new Color32(rgba[0], rgba[1], rgba[2], (byte)Mathf.RoundToInt(alpha));
        return true;
    }

    private void Awake() => viewer = GetComponent<Camera>();

    private void OnPreRender()
    {
        if (!IsViewer(viewer) || !VizardGUISettings.ShowModelOutlines ||
            !MessageList.HasModelOutlines || Fleet.ParentSpacecraftList == null)
        {
            Detach();
            return;
        }

        colors.Clear();
        slots.Clear();
        commands?.Clear();
        GeometryUtility.CalculateFrustumPlanes(viewer, planes);
        float maxWidth = 0;
        foreach (var obj in Fleet.ParentSpacecraftList)
        {
            if (!obj || !obj.TryGetComponent<SpacecraftController>(out var hub)) continue;
            var outline = MessageList.CurrentModelOutline(hub.spacecraftIndex);
            if (outline == null || !hub.spacecraftModel || !hub.spacecraftModel.activeInHierarchy) continue;
            var sprite = outline.UseSpriteEdge ? hub.CurrentEdgeStyle : null;
            if (!Resolve(outline, sprite, SpriteAppearance.DisplayClock, out var color, out float width) ||
                !SpacecraftReflections.TryGetAssemblyBounds(hub, out var bounds) ||
                !GeometryUtility.TestPlanesAABB(planes, bounds)) continue;
            if (colors.Count == 0 && !BeginMask()) return;
            // A formation can reuse a color even if each spacecraft has a different width.
            if (!slots.TryGetValue(color, out int slot))
            {
                slot = colors.Count;
                slots.Add(color, slot);
                colors.Add(color);
            }
            float radius = width * SpriteSizing.DisplayScale;
            maxWidth = Mathf.Max(maxWidth, radius);
            commands.SetGlobalVector(Style, new Vector4(slot, radius, 0, 0));
            DrawModel(hub);
            var parts = Fleet.ParentAndEffectorDictionary;
            if (hub.spacecraftName == null || parts == null || !parts.TryGetValue(hub.spacecraftName, out var indicesForHub))
                continue;
            foreach (int index in indicesForHub)
            {
                var objPart = Fleet.GetSpacecraftObject(index);
                if (objPart && objPart.TryGetComponent<SpacecraftController>(out var part)) DrawModel(part);
            }
        }
        if (colors.Count == 0)
        {
            Detach();
            return;
        }
        Composite(Mathf.CeilToInt(maxWidth));
        if (!attached) viewer.AddCommandBuffer(Stage, commands);
        attached = true;
    }

    private bool BeginMask()
    {
        if (!material)
        {
            var shader = Resources.Load<Shader>("Materials/Spacecraft/ModelOutline");
            if (!shader || !shader.isSupported || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf))
                return false;
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            commands = new CommandBuffer { name = "Visible spacecraft outlines" };
        }

        // Reuse the viewer's existing scene depth. No extra scene camera or depth prepass.
        int samples = viewer.targetTexture ? viewer.targetTexture.antiAliasing :
            viewer.allowMSAA ? Mathf.Max(1, QualitySettings.antiAliasing) : 1;
        commands.GetTemporaryRT(Mask, -1, -1, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf,
            RenderTextureReadWrite.Linear, samples);
        commands.SetRenderTarget(Mask, BuiltinRenderTextureType.CameraTarget);
        commands.ClearRenderTarget(false, true, Color.clear);
        return true;
    }

    private void DrawModel(SpacecraftController craft)
    {
        if (!craft.spacecraftModel || !craft.spacecraftModel.activeInHierarchy) return;
        foreach (var mesh in craft.ModelRenderers)
        {
            if (!mesh || !mesh.enabled || !mesh.gameObject.activeInHierarchy || mesh.forceRenderingOff ||
                (viewer.cullingMask & (1 << mesh.gameObject.layer)) == 0 ||
                !(mesh is MeshRenderer || mesh is SkinnedMeshRenderer) ||
                mesh.shadowCastingMode == ShadowCastingMode.ShadowsOnly) continue;
            mesh.GetSharedMaterials(surfaces);
            for (int i = 0; i < surfaces.Count; i++)
            {
                var surface = surfaces[i];
                if (!surface || surface.renderQueue > (int)RenderQueue.GeometryLast) continue;
                commands.DrawRenderer(mesh, material, i, 0);
            }
        }
    }

    private void Composite(int range)
    {
        if (!palette || palette.width < colors.Count)
        {
            if (palette) Destroy(palette);
            palette = new Texture2D(Mathf.NextPowerOfTwo(colors.Count), 1, TextureFormat.RGBA32, false, true)
                { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
        }
        var pixels = palette.GetPixelData<Color32>(0);
        bool changed = false;
        for (int i = 0; i < colors.Count; i++)
        {
            if (pixels[i].Equals(colors[i])) continue;
            pixels[i] = colors[i];
            changed = true;
        }
        if (changed) palette.Apply(false, false);
        commands.SetGlobalTexture(Palette, palette);
        commands.SetGlobalInt(Limit, range);
        commands.GetTemporaryRT(Rows, -1, -1, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf,
            RenderTextureReadWrite.Linear);
        commands.SetRenderTarget(Rows);
        commands.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 3);
        commands.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        commands.DrawProcedural(Matrix4x4.identity, material, 2, MeshTopology.Triangles, 3);
        commands.ReleaseTemporaryRT(Rows);
        commands.ReleaseTemporaryRT(Mask);
    }

    private void Detach()
    {
        if (attached && viewer) viewer.RemoveCommandBuffer(Stage, commands);
        attached = false;
    }

    private void OnDisable() => Detach();

    private void OnDestroy()
    {
        Detach();
        commands?.Release();
        if (palette) Destroy(palette);
        if (material) Destroy(material);
    }
}
