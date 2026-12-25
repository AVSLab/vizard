// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using Bodies = CelestialBodyStateUtilities;
using Cameras = MainCameraUtilities;
using Fleet = SpacecraftStateUtilities;

/// <summary>Parallel sunlight for each spacecraft for the main solar system view.</summary>
internal sealed class HeliocentricSunlight
{
    private static readonly int Light = Shader.PropertyToID("_VehicleSun");
    private static readonly int Ambient = Shader.PropertyToID("_VehicleAmbient");

    private struct Vehicle
    {
        public SpacecraftController hub;
        public Vector4 sun;
    }

    private readonly Plane[] planes = new Plane[6];
    private readonly List<Vehicle> visible = new List<Vehicle>();
    private readonly List<(double3 center, double radius)> planets = new List<(double3, double)>();
    private readonly SolarMaterials materials = new SolarMaterials();
    private MaterialPropertyBlock properties;
    private Shader shader;

    // Called only for meshes with existing overrides. Unity gives a per-material
    // block precedence over the entire renderer block, including the light.
    internal static void CopyLighting(MaterialPropertyBlock source, MaterialPropertyBlock destination)
    {
        destination.SetVector(Light, source.GetVector(Light));
        destination.SetFloat(Ambient, source.GetFloat(Ambient));
    }

    internal static Vector3 Direction(double3 toSun)
    {
        return (float3)OrbitVectorMath.TransformFromBSKCStoUnity(math.normalizesafe(toSun));
    }

    internal static bool Obstructed(double3 ray, double3 toBody, double radius)
    {
        double along = math.dot(toBody, ray);
        double length = math.lengthsq(ray);
        return along > 0 && along < length && math.lengthsq(toBody - ray * (along / length)) < radius * radius;
    }

    private void Gather(Camera viewer, double3 star, float intensity)
    {
        GeometryUtility.CalculateFrustumPlanes(viewer, planes);
        var settings = PersistentUserSettings.persistentSettingsFromLastSave;
        bool attenuate = settings?.AttenuateSunLightWithDistance == 1;
        double au = attenuate ? Bodies.GetAveDistanceToSun("earth") * 1000 : 0; // [m]
        planets.Clear();
        foreach (var obj in Bodies.CelestialBodiesList)
            if (obj && obj.TryGetComponent<PlanetController>(out var planet))
                planets.Add((Cameras.ObjectPositionBSK(planet.planetIndex, false), planet.planetRadius));

        visible.Clear();
        foreach (var obj in Fleet.SpacecraftList)
        {
            if (!obj || !obj.TryGetComponent<SpacecraftController>(out var hub) || hub.isEffector ||
                !hub.spacecraftModel || !hub.spacecraftModel.activeInHierarchy ||
                !SpacecraftReflections.TryGetAssemblyBounds(hub, out var bounds) ||
                !GeometryUtility.TestPlanesAABB(planes, bounds)) continue;

            double3 position = Cameras.ObjectPositionBSK(hub.spacecraftIndex, true);
            double3 ray = star - position; // [m]
            Vector3 direction = Direction(ray);
            if (direction == Vector3.zero) continue;
            float strength = attenuate ? (float)(intensity * au * au / math.lengthsq(ray)) : intensity;
            foreach (var planet in planets)
            {
                if (!Obstructed(ray, planet.center - position, planet.radius)) continue;
                strength = 0;
                break;
            }
            visible.Add(new Vehicle
            {
                hub = hub,
                sun = new Vector4(direction.x, direction.y, direction.z, strength)
            });
        }
    }

    internal void BeginView(Camera viewer)
    {
        if (!Bodies.SunMsgAvailable || !Bodies.SunTransform || Fleet.SpacecraftList == null ||
            !Bodies.SunTransform.TryGetComponent<SunBuilder>(out var source) ||
            !source.sunPointLight || !source.sunPointLight.isActiveAndEnabled) return;
        if (!shader) shader = Resources.Load<Shader>("Materials/Spacecraft/HeliocentricSunlight");
        if (!shader || !shader.isSupported) return;
        var point = source.sunPointLight;
        float intensity = (float)(PersistentUserSettings.persistentSettingsFromLastSave?.SunIntensity ?? point.intensity);
        Gather(viewer, Cameras.ObjectPositionBSK(source.msgIndex, false), intensity);
        properties ??= new MaterialPropertyBlock();
        for (int i = 0; i < visible.Count; ++i)
        {
            var vehicle = visible[i];
            properties.Clear();
            properties.SetVector(Light, vehicle.sun);
            properties.SetFloat(Ambient, RenderSettings.ambientIntensity);
            Apply(vehicle.hub);
            if (Fleet.ParentAndEffectorDictionary == null || vehicle.hub.spacecraftName == null ||
                !Fleet.ParentAndEffectorDictionary.TryGetValue(vehicle.hub.spacecraftName, out var indices)) continue;
            foreach (int index in indices)
            {
                var part = Fleet.GetSpacecraftObject(index);
                if (part && part.TryGetComponent<SpacecraftController>(out var effector)) Apply(effector);
            }
        }
    }

    private void Apply(SpacecraftController craft)
    {
        if (!craft.spacecraftModel || !craft.spacecraftModel.activeInHierarchy) return;
        foreach (var mesh in craft.ModelRenderers)
        {
            if (!mesh || !mesh.enabled || !mesh.gameObject.activeInHierarchy ||
                !(mesh is MeshRenderer || mesh is SkinnedMeshRenderer)) continue;
            materials.Apply(mesh, shader, properties);
        }
    }

    internal void EndView()
    {
        materials.Restore();
        visible.Clear();
    }

    internal void Release()
    {
        if (!shader) return;
        EndView();
        materials.Release();
        shader = null;
    }
}
