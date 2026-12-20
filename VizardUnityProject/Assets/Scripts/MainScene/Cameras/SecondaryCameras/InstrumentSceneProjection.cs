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
using Unity.Mathematics;
using UnityEngine;

/// <summary>Temporarily express scene geometry relative to the instrument host.</summary>
internal sealed class InstrumentSceneProjection
{
    private struct DisplayState
    {
        internal Transform body;
        internal Vector3 position, scale;
        internal GameObject model, sprite;
        internal bool modelActive, spriteActive;
        internal AtmosphereShaderHelper atmosphere;
    }

    private readonly List<DisplayState> display = new List<DisplayState>();

    private double3 eye;
    private bool linear;

    internal void Apply(Transform camera, bool depth)
    {
        var host = camera.GetComponentInParent<SpacecraftController>();
        if (!host && DataManager.InNoDisplayMode && MainCameraUtilities.CameraTarget)
            host = MainCameraUtilities.CameraTarget.GetComponent<SpacecraftController>();
        if (!host || MessageList.TimestepsTotal == 0) return;

        // Mounted cameras inherit a display scale from their parent. The local mount
        // is in metres, so compute the eye before moving any scene transforms.
        linear = depth;
        eye = depth ? double3.zero : (double3)(float3)(host.transform.rotation * camera.localPosition);
        var origin = MainCameraUtilities.ObjectPositionBSK(host.spacecraftIndex, true);
        double scale = CelestialBodyStateUtilities.SpacecraftLocalViewScale;
        try
        {
            foreach (var obj in SpacecraftStateUtilities.SpacecraftList)
            {
                var craft = obj.GetComponent<SpacecraftController>();
                var delta = MainCameraUtilities.ObjectPositionBSK(craft.spacecraftIndex, true) - origin;
                Place(obj.transform, delta, scale, 1, craft.spacecraftModel, craft.spacecraftSprite);
            }
            foreach (var obj in CelestialBodyStateUtilities.CelestialBodiesList)
            {
                if (obj.TryGetComponent<PlanetController>(out var planet))
                {
                    var delta = MainCameraUtilities.ObjectPositionBSK(planet.planetIndex, false) - origin;
                    var helper = !depth && planet.planetModel
                        ? planet.planetModel.GetComponent<AtmosphereShaderHelper>() : null;
                    Place(obj.transform, delta, scale, planet.planetRadius, planet.planetModel, planet.planetSprite, helper);
                }
                else if (obj.TryGetComponent<SunBuilder>(out var sun))
                {
                    var delta = MainCameraUtilities.ObjectPositionBSK(sun.msgIndex, false) - origin;
                    Place(obj.transform, delta, scale, sun.sunRadius, sun.sunMesh, null);
                }
            }
            RefreshAtmospheres();
        }
        catch
        {
            RestoreDisplay();
            throw;
        }
    }

    private void Place(Transform body, double3 delta, double scale, float radius, GameObject model, GameObject sprite,
        AtmosphereShaderHelper atmosphere = null)
    {
        // Depth must remain linear. Color can compress long distances, provided
        // the ray and angular size are preserved about this instrument's eye.
        double3 position = OrbitVectorMath.TransformFromBSKCStoUnity(delta);
        double ratio = 1;
        if (!linear && math.any(delta != 0))
        {
            double distance = math.length(position - eye); // [m]
            const double wall = 1000; // [m]
            if (distance > wall)
            {
                ratio = MainCameraUtilities.StackedDistanceMeters(distance, wall) / distance;
                position = eye + (position - eye) * ratio;
            }
        }
        if (!linear)
        {
            sprite = null;
            model = null;
        }
        display.Add(new DisplayState
        {
            body = body, position = body.localPosition, scale = body.localScale,
            model = model, sprite = sprite, modelActive = model && model.activeSelf,
            spriteActive = sprite && sprite.activeSelf,
            atmosphere = atmosphere
        });
        body.position = (float3)(position * scale);
        body.localScale = Vector3.one * (float)(radius * scale * ratio);
        if (sprite && sprite.activeSelf) sprite.SetActive(false);
        if (model && !model.activeSelf) model.SetActive(true);
    }

    private void RefreshAtmospheres()
    {
        foreach (var state in display)
            if (state.atmosphere) state.atmosphere.RefreshAtmosphere();
    }

    internal void RestoreDisplay()
    {
        foreach (var state in display)
        {
            if (!state.body) continue;
            state.body.localPosition = state.position;
            state.body.localScale = state.scale;
            if (state.model && state.model.activeSelf != state.modelActive) state.model.SetActive(state.modelActive);
            if (state.sprite && state.sprite.activeSelf != state.spriteActive) state.sprite.SetActive(state.spriteActive);
        }
        try { RefreshAtmospheres(); }
        finally { display.Clear(); }
    }
}
