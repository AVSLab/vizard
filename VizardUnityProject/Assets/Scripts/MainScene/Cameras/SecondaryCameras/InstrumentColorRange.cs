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

using System.Collections.Generic;
using UnityEngine;

/// <summary>Keep distant surfaces distinguishable from the rear atmosphere on forward-Z cameras.</summary>
internal sealed class InstrumentColorRange
{
    private readonly Plane[] frustum = new Plane[6];
    private readonly List<Renderer> renderers = new List<Renderer>();
    private Camera distant, current;
    private Skybox distantSky;
    private float originalNear, originalFar;
    private CameraClearFlags originalClear;

    internal void Begin(Camera camera)
    {
        if (!camera.targetTexture || camera.orthographic) return;

        var eye = camera.transform.position;
        var forward = camera.transform.forward;
        // The instrument's physical far plane can round to infinity in a float
        // projection. Build the side planes with a finite ratio instead.
        var perspective = Matrix4x4.Perspective(camera.fieldOfView, camera.aspect, 1, 100);
        GeometryUtility.CalculateFrustumPlanes(perspective * camera.worldToCameraMatrix, frustum);
        frustum[4] = new Plane(forward, eye + camera.nearClipPlane * forward);

        // At this ratio a 24-bit conventional depth buffer has about 256
        // codes between half the planet range and the full range.
        const float depthRatio = 65536f;
        float split = 0; // [Unity units]
        float limit = float.PositiveInfinity; // [Unity units]
        foreach (var body in CelestialBodyStateUtilities.CelestialBodiesList)
        {
            if (!body.TryGetComponent<PlanetController>(out var planet) || !planet.planetModel) continue;
            float radius = body.transform.localScale.x * 1.02f; // Include the atmosphere.
            var center = body.transform.position;
            float back = Vector3.Dot(center - eye, forward) + radius;
            if (back <= camera.nearClipPlane) continue;
            bool visible = true;
            for (int i = 0; i < 5; i++)
                if (frustum[i].GetDistanceToPoint(center) < -radius) { visible = false; break; }
            if (!visible) continue;

            float required = back / depthRatio;
            split = Mathf.Max(split, required);
            // A more distant planet must not push an entire nearer planet
            // into the millimeter pass. Keep the split ahead of its shell
            // when possible, including when looking along the limb.
            float front = back - 2 * radius;
            limit = Mathf.Min(limit, Mathf.Max(required, front * 0.5f));
        }

        split = Mathf.Min(split, limit);
        if (split <= camera.nearClipPlane) return;

        current = camera;
        originalNear = camera.nearClipPlane;
        originalFar = camera.farClipPlane;
        originalClear = camera.clearFlags;
        frustum[5] = new Plane(-forward, eye + forward * split);
        if (!NeedsForeground(camera))
        {
            camera.nearClipPlane = split;
            return;
        }

        // Render the distant scene with the very same eye, layers and target.
        // The original camera keeps the millimeter range and its image effects.
        if (!distant)
        {
            var go = new GameObject("Instrument distant color") { hideFlags = HideFlags.HideAndDontSave };
            distant = go.AddComponent<Camera>();
            distantSky = go.AddComponent<Skybox>();
        }
        distant.CopyFrom(camera);
        distant.enabled = false;
        distant.transform.SetPositionAndRotation(eye, camera.transform.rotation);
        distant.nearClipPlane = split;
        distantSky.enabled = camera.TryGetComponent<Skybox>(out var sky) && sky.enabled;
        if (distantSky.enabled) distantSky.material = sky.material;
        var previous = RenderTexture.active;
        try { distant.Render(); }
        finally
        {
            RenderTexture.active = previous;
            distant.targetTexture = null;
            distantSky.material = null;
        }
        camera.clearFlags = CameraClearFlags.Depth;
        camera.farClipPlane = split;
    }

    private bool NeedsForeground(Camera camera)
    {
        // HUD elements can also be drawn outside the body hierarchies.
        if ((camera.cullingMask & (1 << 16)) != 0) return true;
        foreach (var craft in SpacecraftStateUtilities.SpacecraftList)
            if (Intersects(camera, craft)) return true;
        foreach (var body in CelestialBodyStateUtilities.CelestialBodiesList)
            if (Intersects(camera, body)) return true;
        return false;
    }

    private bool Intersects(Camera camera, GameObject body)
    {
        body.GetComponentsInChildren(false, renderers);
        foreach (var renderer in renderers)
            if (renderer.enabled && (camera.cullingMask & (1 << renderer.gameObject.layer)) != 0 &&
                GeometryUtility.TestPlanesAABB(frustum, renderer.bounds))
                return true;
        return false;
    }

    internal void Restore()
    {
        renderers.Clear();
        if (!current) return;
        current.nearClipPlane = originalNear;
        current.farClipPlane = originalFar;
        current.clearFlags = originalClear;
        current = null;
    }

    internal void Dispose()
    {
        Restore();
        if (distant) Object.Destroy(distant.gameObject);
    }
}
