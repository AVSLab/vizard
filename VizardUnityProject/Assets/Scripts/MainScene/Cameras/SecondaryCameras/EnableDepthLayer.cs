/*
 ISC License

 Copyright (c) 2025, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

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

/// <summary>
/// Enables calculation of depth texture for attached camera
/// </summary>
public class EnableDepthLayer : MonoBehaviour
{
    [SerializeField] private Material postProcessMaterial;

    public RenderTexture camOutput;
    public void OnEnable()
    {
        // The shared no-display camera adds this effect at runtime.
        if (!postProcessMaterial) postProcessMaterial = Resources.Load<Material>("Materials/DepthMapMat");
        Camera cam = GetComponent<Camera>();
        cam.depthTextureMode = cam.depthTextureMode | DepthTextureMode.Depth;
    }
    
    private struct DisplayState
    {
        internal Transform body;
        internal Vector3 position, scale;
        internal GameObject model, sprite;
        internal bool modelActive, spriteActive;
    }

    private readonly List<DisplayState> display = new List<DisplayState>();

    // The display uses a nonlinear distance mapping. A depth sensor needs a single
    // linear scale, with the origin at its own parent, even when viewing another craft.
    private void OnPreCull()
    {
        var host = GetComponentInParent<SpacecraftController>();
        if (!host && DataManager.InNoDisplayMode && MainCameraUtilities.CameraTarget)
            host = MainCameraUtilities.CameraTarget.GetComponent<SpacecraftController>();
        if (!host || MessageList.TimestepsTotal == 0) return;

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
                    Place(obj.transform, delta, scale, planet.planetRadius, planet.planetModel, planet.planetSprite);
                }
                else if (obj.TryGetComponent<SunBuilder>(out var sun))
                {
                    var delta = MainCameraUtilities.ObjectPositionBSK(sun.msgIndex, false) - origin;
                    Place(obj.transform, delta, scale, sun.sunRadius, sun.sunMesh, null);
                }
            }
        }
        catch
        {
            RestoreDisplay();
            throw;
        }
    }

    private void Place(Transform body, double3 delta, double scale, float radius, GameObject model, GameObject sprite)
    {
        display.Add(new DisplayState
        {
            body = body, position = body.localPosition, scale = body.localScale,
            model = model, sprite = sprite, modelActive = model && model.activeSelf,
            spriteActive = sprite && sprite.activeSelf
        });
        body.position = (float3)(OrbitVectorMath.TransformFromBSKCStoUnity(delta) * scale);
        body.localScale = Vector3.one * (float)(radius * scale);
        if (sprite && sprite.activeSelf) sprite.SetActive(false);
        if (model && !model.activeSelf) model.SetActive(true);
    }

    private void OnPostRender() => RestoreDisplay();
    private void OnDisable() => RestoreDisplay();

    private void RestoreDisplay()
    {
        foreach (var state in display)
        {
            if (!state.body) continue;
            state.body.localPosition = state.position;
            state.body.localScale = state.scale;
            if (state.model && state.model.activeSelf != state.modelActive) state.model.SetActive(state.modelActive);
            if (state.sprite && state.sprite.activeSelf != state.spriteActive) state.sprite.SetActive(state.spriteActive);
        }
        display.Clear();
    }

    void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        camOutput = source;
        Graphics.Blit(source, destination, postProcessMaterial);
    }
}
