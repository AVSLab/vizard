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

    private readonly List<(GameObject obj, int layer)> changedLayers = new List<(GameObject, int)>();
    private readonly List<Transform> children = new List<Transform>();
    private readonly List<(double3 center, double radius)> occluders = new List<(double3, double)>();
    private readonly List<QuadMapMethods> maps = new();
    private readonly List<GameObject> temporaryMapMeshes = new();
    private SunBuilder source;
    private bool pointActive, directionalActive;
    private Quaternion lightRotation;
    private float intensity;

    private double farthest; // [m]

    private InstrumentColorRange colorRange;

    internal void Apply(Transform camera, bool depth, bool? reversedZ = null)
    {
        var host = camera.GetComponentInParent<SpacecraftController>();
        if (!host && DataManager.InNoDisplayMode && MainCameraUtilities.CameraTarget)
            host = MainCameraUtilities.CameraTarget.GetComponent<SpacecraftController>();
        if (!host || MessageList.TimestepsTotal == 0) return;

        // Both passes need one physical scale. Scaling a planet about its center
        // independently from nearby spacecraft can put its surface in front of them.
        farthest = 0;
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
                    if (!depth) occluders.Add((delta, planet.planetRadius));
                    Place(obj.transform, delta, scale, planet.planetRadius, planet.planetModel, planet.planetSprite, helper);
                }
                else if (obj.TryGetComponent<SunBuilder>(out var sun))
                {
                    var delta = MainCameraUtilities.ObjectPositionBSK(sun.msgIndex, false) - origin;
                    Place(obj.transform, delta, scale, sun.sunRadius, sun.sunMesh, null);
                    if (!depth && !source && sun.sunDirectionalLight && sun.sunPointLight && math.lengthsq(delta) > 0)
                        ApplySun(sun, delta);
                }
            }
            var instrument = depth ? null : camera.GetComponent<Camera>();
            if (instrument)
            {
                float far = (float)(farthest * scale * 1.05 + camera.position.magnitude); // [Unity units]
                if (far > instrument.farClipPlane) instrument.farClipPlane = far;
            }
            if (source)
                ApplyEclipses(origin, MainCameraUtilities.ObjectPositionBSK(source.msgIndex, false) - origin);
            RefreshAtmospheres();
            if (instrument && !(reversedZ ?? SystemInfo.usesReversedZBuffer))
            {
                colorRange ??= new InstrumentColorRange();
                colorRange.Begin(instrument);
            }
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
        double3 position = OrbitVectorMath.TransformFromBSKCStoUnity(delta);
        farthest = math.max(farthest, math.length(delta) + radius);
        display.Add(new DisplayState
        {
            body = body, position = body.localPosition, scale = body.localScale,
            model = model, sprite = sprite, modelActive = model && model.activeSelf,
            spriteActive = sprite && sprite.activeSelf,
            atmosphere = atmosphere
        });
        body.position = (float3)(position * scale);
        body.localScale = Vector3.one * (float)(radius * scale);
        if (sprite && sprite.activeSelf)
        {
            sprite.SetActive(false);
            // The viewer hides attached maps independently of the model.
            // Restore only their geometry, leaving labels and simulator flags alone.
            body.GetComponentsInChildren(true, maps);
            foreach (var map in maps)
                if (map.isActiveAndEnabled && map.ShowMeshForInstrument())
                    temporaryMapMeshes.Add(map.meshObject);
            maps.Clear();
        }
        if (model && !model.activeSelf) model.SetActive(true);
    }

    private void ApplySun(SunBuilder sun, double3 delta)
    {
        source = sun;
        var light = sun.sunDirectionalLight;
        directionalActive = light.gameObject.activeSelf;
        pointActive = sun.sunPointLight.gameObject.activeSelf;
        lightRotation = light.transform.localRotation;
        intensity = light.intensity;

        sun.sunPointLight.gameObject.SetActive(false);
        light.gameObject.SetActive(true);
        light.transform.forward = (float3)math.normalize(-OrbitVectorMath.TransformFromBSKCStoUnity(delta));
        var settings = PersistentUserSettings.persistentSettingsFromLastSave;
        if (settings?.AttenuateSunLightWithDistance == 1)
        {
            double au = CelestialBodyStateUtilities.GetAveDistanceToSun("earth") * 1000; // [m]
            light.intensity = (float)(settings.SunIntensity * au * au / math.lengthsq(delta));
        }
    }

    // Display colliders move with the viewer. Test the physical segment to the Sun
    // against body radii before projection, using the same lit and unlit layers.
    private void ApplyEclipses(double3 origin, double3 sun)
    {
        foreach (var obj in SpacecraftStateUtilities.SpacecraftList)
        {
            var craft = obj.GetComponent<SpacecraftController>();
            var model = craft.spacecraftModel;
            if (!model || (model.layer != 7 && model.layer != 11)) continue;
            double3 position = MainCameraUtilities.ObjectPositionBSK(craft.spacecraftIndex, true) - origin;
            double3 ray = sun - position;
            double lengthSquared = math.lengthsq(ray);
            int layer = 11;
            foreach (var body in occluders)
            {
                double3 center = body.center - position;
                double along = math.dot(center, ray);
                if (along <= 0 || along >= lengthSquared) continue;
                if (math.lengthsq(center - ray * (along / lengthSquared)) >= body.radius * body.radius) continue;
                layer = 7;
                break;
            }
            if (model.layer == layer) continue;
            model.GetComponentsInChildren(true, children);
            foreach (var child in children)
            {
                var part = child.gameObject;
                if (part.layer != 7 && part.layer != 11) continue;
                changedLayers.Add((part, part.layer));
                part.layer = layer;
            }
            children.Clear();
        }
    }

    private void RefreshAtmospheres()
    {
        foreach (var state in display)
            if (state.atmosphere) state.atmosphere.RefreshAtmosphere();
    }

    internal void Dispose() => colorRange?.Dispose();

    internal void RestoreDisplay()
    {
        colorRange?.Restore();
        foreach (var mesh in temporaryMapMeshes)
            if (mesh) mesh.SetActive(false);
        temporaryMapMeshes.Clear();
        foreach (var saved in changedLayers)
            if (saved.obj) saved.obj.layer = saved.layer;
        changedLayers.Clear();
        occluders.Clear();
        if (source)
        {
            var light = source.sunDirectionalLight;
            light.transform.localRotation = lightRotation;
            light.intensity = intensity;
            light.gameObject.SetActive(directionalActive);
            source.sunPointLight.gameObject.SetActive(pointActive);
        }
        source = null;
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
