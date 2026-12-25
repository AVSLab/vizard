// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using Unity.Mathematics;
using UnityEngine;
using Bodies = CelestialBodyStateUtilities;
using Cameras = MainCameraUtilities;

/// <summary>Approximate diffuse sunlight returned by nearby bodies with one spacecraft-only light.</summary>
internal sealed class Planetshine
{
    private static readonly int FillDirection = Shader.PropertyToID("_VizardPlanetshine");
    private Light fill;

    // Artistic full-phase tints and strengths relative to the directional Sun.
    internal static Color Reflectance(string key) => key switch
    {
        "earth" => new Color(.72f, .85f, 1f) * .16f,
        "venus" => new Color(1f, .94f, .78f) * .22f,
        "mars" => new Color(1f, .60f, .39f) * .11f,
        "moon" => new Color(1f, .97f, .91f) * .06f,
        _ => Color.white * .10f
    };

    // Irradiance scales with projected disk area and the Lambert sphere phase function.
    // Work in the physical BSK frame before Vizard compresses distances or exaggerates sizes.
    internal static float DiskFactor(double radius, double3 toVehicle, double3 toSun)
    {
        double d2 = math.lengthsq(toVehicle); // [m^2]
        double s2 = math.lengthsq(toSun); // [m^2]
        if (radius <= 0 || d2 < radius * radius || s2 == 0) return 0;
        double area = radius * radius / d2;
        if (area < 0.0001) return 0;
        double cosine = math.clamp(math.dot(toVehicle, toSun) / math.sqrt(d2 * s2), -1.0, 1.0);
        double angle = math.acos(cosine); // [rad]
        return (float)(area * (math.sin(angle) + (math.PI - angle) * cosine) / math.PI);
    }

    internal void EndView()
    {
        if (fill && fill.enabled)
        {
            fill.enabled = false;
            Shader.SetGlobalVector(FillDirection, Vector4.zero);
        }
    }

    // Local shadows and reflected light must use the same source even when
    // the recording omits the Sun or the user disables planetshine.
    internal static Light DirectionalLight(out SunBuilder source)
    {
        source = null;
        if (Bodies.SunMsgAvailable)
            return Bodies.SunTransform && Bodies.SunTransform.TryGetComponent(out source)
                ? source.sunDirectionalLight : null;

        var main = VizardGUISettings.MainLight;
        return main && main.TryGetComponent<Light>(out var sun) && sun.type == LightType.Directional
            ? sun : null;
    }

    internal void BeginView()
    {
        float multiplier = PersistentUserSettings.PlanetshineMultiplier;
        if (multiplier <= 0 || !Bodies.ViewIsLocal || !Cameras.CameraTargetIsSpacecraftOrEffector ||
            !Cameras.CameraTarget) return;

        var sun = DirectionalLight(out var source);
        bool hasSun = Bodies.SunMsgAvailable;
        if (!sun || !sun.isActiveAndEnabled || sun.intensity <= 0) return;

        double3 star = default;
        double3 fallbackDirection = default;
        if (hasSun)
            star = Cameras.ObjectPositionBSK(source.msgIndex, false);
        else
        {
            // Unity's forward axis follows the rays. Every body sees the same
            // direction toward the fallback light, regardless of its position.
            var direction = OrbitVectorMath.TransformFromUnityCStoBSK(-sun.transform.forward);
            fallbackDirection = new double3(direction.x, direction.y, direction.z);
        }
        var vehicle = Cameras.CameraTargetPositionBSK();
        Vector3 incoming = Vector3.zero;
        Color sum = Color.clear;
        foreach (var body in Bodies.CelestialBodiesList)
        {
            if (!body || !body.TryGetComponent<PlanetController>(out var planet)) continue;
            var center = Cameras.ObjectPositionBSK(planet.planetIndex, false);
            var ray = vehicle - center; // [m]
            float factor = DiskFactor(planet.planetRadius, ray, hasSun ? star - center : fallbackDirection);
            if (factor <= 0) continue;
            Color contribution = Reflectance(planet.bodyDictionaryKey) * factor;
            sum += contribution;
            double3 direction = OrbitVectorMath.TransformFromBSKCStoUnity(math.normalize(ray));
            incoming += new Vector3((float)direction.x, (float)direction.y, (float)direction.z) *
                        contribution.maxColorComponent;
        }

        float strength = incoming.magnitude;
        if (strength < .0001f) return;
        if (!fill)
        {
            var bounce = new GameObject("Planetshine");
            bounce.transform.SetParent(sun.transform, false);
            fill = bounce.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.cullingMask = LayerMask.GetMask("Spacecraft");
            fill.shadows = LightShadows.None;
            fill.renderMode = LightRenderMode.ForcePixel;
        }
        fill.transform.rotation = Quaternion.LookRotation(incoming);
        Color tint = sum / sum.maxColorComponent;
        tint.a = 1f;
        fill.color = tint;
        fill.intensity = sun.intensity * strength * multiplier;
        var directionToBody = -fill.transform.forward;
        Shader.SetGlobalVector(FillDirection,
            new Vector4(directionToBody.x, directionToBody.y, directionToBody.z, 1));
        fill.enabled = true;
    }
}
