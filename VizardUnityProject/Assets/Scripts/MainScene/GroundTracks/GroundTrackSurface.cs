// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

/// <summary>One radial surface per irregular model, in body-fixed reference radii.</summary>
internal sealed class GroundTrackSurface
{
    internal const float Clearance = 0.001f; // reference radii
    internal const float SphereRadius = 1 + Clearance;
    private const int Size = 512; // [pixels per face] includes a one-pixel border
    private const int Stride = 3 * Size;
    private bool requested;
    private float[] radii;

    // The owner replaces this object when replacing a model. An old readback can only
    // populate its own instance. Until ready both tracks continue to use the sphere.
    internal GroundTrackSurface GetReady(GameObject model)
    {
        if (!model) return null;
        if (!requested)
        {
            requested = true;
            Capture(model);
        }
        return radii != null ? this : null;
    }

    private void Capture(GameObject model)
    {
        if (!SystemInfo.supportsAsyncGPUReadback ||
            !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat) ||
            !SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, GraphicsFormatUsage.Blend)) return;
        var shader = Resources.Load<Shader>("Materials/Spacecraft_HUD/GroundTrackSurface");
        if (!shader || !shader.isSupported) return;

        var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        RenderTexture target = null;
        try
        {
            material.SetFloat("_InteriorFraction", (Size - 2f) / Size);
            using var commands = new CommandBuffer { name = "Ground track surface" };
            target = RenderTexture.GetTemporary(Stride, 2 * Size, 0, RenderTextureFormat.RFloat,
                RenderTextureReadWrite.Linear);
            commands.SetRenderTarget(target);
            commands.ClearRenderTarget(false, true, Color.clear);
            var properties = new MaterialPropertyBlock();
            bool drewMesh = false;
            // The model root itself can be hidden while the planet is a sprite.
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (!mesh || !filter.TryGetComponent<MeshRenderer>(out var renderer) || !renderer.enabled) continue;

                // Compose only local transforms. Inverting a camera-relative world matrix
                // loses precision at large distances and includes view-dependent scaling.
                var meshToBody = Matrix4x4.identity;
                var node = filter.transform;
                while (node != model.transform && node.gameObject.activeSelf)
                {
                    meshToBody = LocalMatrix(node) * meshToBody;
                    node = node.parent;
                }
                if (node != model.transform) continue;
                meshToBody = LocalMatrix(node) * meshToBody;

                for (int face = 0; face < 6; face++)
                {
                    int axis = face / 2;
                    var basis = Matrix4x4.zero;
                    basis[0, (axis + 1) % 3] = 1;
                    basis[1, (axis + 2) % 3] = 1;
                    basis[2, axis] = face % 2 == 0 ? 1 : -1;
                    basis[3, 3] = 1;
                    properties.SetMatrix("_FaceFromMesh", basis * meshToBody);
                    commands.SetViewport(new Rect(axis * Size, face % 2 * Size, Size, Size));
                    for (int part = 0; part < mesh.subMeshCount; part++)
                    {
                        if (mesh.GetTopology(part) != MeshTopology.Triangles) continue;
                        commands.DrawMesh(mesh, Matrix4x4.identity, material, part, 0, properties);
                        drewMesh = true;
                    }
                }
            }
            if (!drewMesh) return;
            Graphics.ExecuteCommandBuffer(commands);
            var pending = target;
            AsyncGPUReadback.Request(pending, 0, request =>
            {
                try
                {
                    if (!request.hasError) radii = request.GetData<float>().ToArray();
                }
                finally { RenderTexture.ReleaseTemporary(pending); }
            });
            target = null; // The callback owns the temporary texture.
        }
        finally
        {
            if (target) RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.Destroy(material);
        }
    }

    private static Matrix4x4 LocalMatrix(Transform t) =>
        Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale);

    // Face columns are X, Y, Z. Positive and negative directions occupy separate rows.
    // The same mapping is used in Capture. No latitude singularities or wrap at a pole.
    private float Radius(Vector3 direction)
    {
        float ax = Math.Abs(direction.x), ay = Math.Abs(direction.y), az = Math.Abs(direction.z);
        if (!float.IsFinite(ax + ay + az)) return 1;
        int axis = ax >= ay && ax >= az ? 0 : ay >= az ? 1 : 2;
        float forward = direction[axis];
        if (forward == 0) return 1;
        float scale = (Size - 2) * .5f / Math.Abs(forward);
        float u = direction[(axis + 1) % 3] * scale + (Size - 1) * .5f;
        float v = direction[(axis + 2) % 3] * scale + (Size - 1) * .5f;
        int x = (int)u, y = (int)v;
        int i = (y + (forward < 0 ? Size : 0)) * Stride + axis * Size + x;
        float a = radii[i], b = radii[i + 1], c = radii[i + Stride], d = radii[i + Stride + 1];
        // An open mesh can leave a hole. Never interpolate a missing ray towards the origin.
        if (a <= 0 || b <= 0 || c <= 0 || d <= 0) return 1;
        float low = a + (u - x) * (b - a);
        float high = c + (u - x) * (d - c);
        float radius = low + (v - y) * (high - low);
        return float.IsFinite(radius) ? radius : 1;
    }

    internal Vector3 Project(Vector3 unitDirection) => (Radius(unitDirection) + Clearance) * unitDirection;

    // Build a single strip at a time. Unity copies the vertices, so the same scratch
    // buffer serves both track types and every spacecraft on this body.
    private Vector3[] strip = Array.Empty<Vector3>();
    private int used;

    internal void Draw(LineRenderer line, Vector3[] points, int first, int count)
    {
        used = 0;
        if (count > 0) Add(points[first]);
        for (int i = first + 1; i < first + count; i++) Segment(points[i - 1], points[i], 0);
        line.SetPositionRange(strip, 0, used);
    }

    internal void Append(LineRenderer line, Vector3 point)
    {
        int start = line.positionCount;
        used = 0;
        Segment(line.GetPosition(start - 1), point, 0);
        line.positionCount = start + used;
        for (int i = 0; i < used; i++) line.SetPosition(start + i, strip[i]);
    }

    private void Add(Vector3 point)
    {
        if (used == strip.Length) Array.Resize(ref strip, Mathf.Max(256, used * 2));
        strip[used++] = point;
    }

    private void Segment(Vector3 a, Vector3 b, int depth)
    {
        // Probe long chords even if the midpoint happens to agree. Bound the work
        // for sparse histories and discontinuities at the edge of a concavity.
        const int maxDepth = 7;
        const float maxChord = 8f / Size; // reference radii, about four central texels
        float chordSquared = (b - a).sqrMagnitude;
        if (depth < maxDepth && chordSquared > 1e-10f)
        {
            Vector3 middle = (a + b) * .5f;
            float length = middle.magnitude;
            float target = Radius(middle) + Clearance;
            if (length > 1e-6f && (chordSquared > maxChord * maxChord || Math.Abs(target - length) > Clearance * .5f))
            {
                Vector3 projected = middle * (target / length);
                Segment(a, projected, depth + 1);
                Segment(projected, b, depth + 1);
                return;
            }
        }
        Add(b);
    }
}
