// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC
using System.Collections.Generic;
using UnityEngine;

/// <summary>Draw the transceiver's curved wavefronts along visible, directed communication links.</summary>
internal sealed class LinkPulses : System.IDisposable
{
    private readonly List<(Vector3 start, Vector3 end, Color32 color)> links = new();
    private Plane[] planes;
    private Mesh quad;
    private Material material;
    private Color32[] tint;

    internal void Add(Vector3 start, Vector3 end, Color color)
    {
        if (color.a > 0) links.Add((start, end, color));
    }
    internal void Clear() => links.Clear();

    // The same position, center/age and velocity streams as a single transceiver particle.
    // A single quad is reused for every pulse, without a particle system per visible link.
    private void Initialize()
    {
        planes = new Plane[6];
        tint = new Color32[4];
        material = new Material(Resources.Load<Shader>("Materials/Spacecraft_HUD/CommunicationPulse"));
        quad = new Mesh { name = "Communication link pulse" };
        quad.vertices = new[] { new Vector3(-1, -1), new Vector3(1, -1), new Vector3(1, 1), new Vector3(-1, 1) };
        quad.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
        var center = new Vector4(0, 0, 0, 0.5f);
        quad.SetUVs(1, new[] { center, center, center, center });
        quad.SetUVs(2, new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward });
        quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
    }

    // In a spacecraft close-up, almost the entire link can be outside the camera frustum.
    // Clip first so the pulses remain visible on the short segment near the spacecraft.
    internal static bool Clip(Plane[] frustum, ref Vector3 start, ref Vector3 end)
    {
        foreach (var plane in frustum)
        {
            float a = plane.GetDistanceToPoint(start), b = plane.GetDistanceToPoint(end);
            if (a < 0 && b < 0) return false;
            if (a < 0) start = Vector3.Lerp(end, start, b / (b - a));
            else if (b < 0) end = Vector3.Lerp(start, end, a / (a - b));
        }
        return (end - start).sqrMagnitude > 0;
    }

    internal static Vector3 ProjectedPoint(Vector3 start, Vector3 end, float startDepth, float endDepth, float u)
    {
        // Interpolate from the nearer end. A fraction just below one can round to one
        // when receiving from a distant spacecraft, collapsing the pulses at the receiver.
        if (startDepth > endDepth)
        {
            (start, end) = (end, start);
            (startDepth, endDepth) = (endDepth, startDepth);
            u = 1 - u;
        }
        float t = u * startDepth / ((1 - u) * endDepth + u * startDepth);
        return Vector3.Lerp(start, end, t);
    }

    internal void Draw()
    {
        if (links.Count == 0) return;
        var camera = Camera.current;
        if (!camera || camera != MainCameraUtilities.MainCamera || camera.cameraType == CameraType.Reflection) return;
        if (!quad) Initialize();

        GeometryUtility.CalculateFrustumPlanes(camera, planes);
        var clock = VizardGUISettings.PlaybackManager;
        double seconds = clock ? clock.DisplaySeconds : MessageList.CurrentMessage.CurrentTime.SimTimeElapsed * 1e-9;
        const double interval = 3.0; // [s] Visual cadence, independent of radio propagation.
        float phase = Mathf.Repeat((float)((seconds % interval) / interval) + 0.5f, 1f);
        float scale = SpriteSizing.DisplayScale;
        foreach (var link in links)
        {
            Vector3 start = link.start, end = link.end;
            if (!Clip(planes, ref start, ref end)) continue;
            Vector3 a = camera.WorldToScreenPoint(start), b = camera.WorldToScreenPoint(end);
            float length = Vector2.Distance(a, b);
            if (length < 20f * scale || a.z <= 0 || b.z <= 0) continue;
            int count = Mathf.Clamp(Mathf.FloorToInt(length / (54f * scale)), 1, 4);
            float span = Mathf.Min(26f * scale, 0.46f * length / count);
            var rotation = Quaternion.FromToRotation(Vector3.forward, (end - start).normalized);
            if (!tint[0].Equals(link.color))
            {
                System.Array.Fill(tint, link.color);
                quad.colors32 = tint;
            }
            if (!material.SetPass(0)) continue;
            for (int i = 0; i < count; i++)
            {
                float u = (i + phase) / count;
                Vector3 p = camera.orthographic ? Vector3.Lerp(start, end, u)
                    : ProjectedPoint(start, end, a.z, b.z, u);
                float fade = Mathf.Clamp01(Mathf.Min(u, 1 - u) * count * 5);
                float size = SpriteSizing.WorldScale(camera, p, 2f, span * fade);
                if (size > 0)
                    Graphics.DrawMeshNow(quad, Matrix4x4.TRS(p, rotation, Vector3.one * size));
            }
        }
    }

    public void Dispose()
    {
        if (quad) Object.Destroy(quad);
        if (material) Object.Destroy(material);
    }
}
