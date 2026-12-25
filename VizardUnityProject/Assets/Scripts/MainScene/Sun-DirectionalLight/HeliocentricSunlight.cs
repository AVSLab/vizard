// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Bodies = CelestialBodyStateUtilities;
using Cameras = MainCameraUtilities;
using Fleet = SpacecraftStateUtilities;

/// <summary>Parallel sunlight and a bounded self-shadow atlas for the main solar system view.</summary>
internal sealed class HeliocentricSunlight
{
    private const int TileSize = 512; // [pixels]
    private static readonly int Light = Shader.PropertyToID("_VehicleSun");
    private static readonly int Ambient = Shader.PropertyToID("_VehicleAmbient");
    private static readonly int Basis = Shader.PropertyToID("_VehicleBasis");
    private static readonly int Tile = Shader.PropertyToID("_VehicleTile");
    private static readonly int Depth = Shader.PropertyToID("_VehicleDepth");

    private struct Vehicle
    {
        public SpacecraftController hub;
        public Bounds bounds;
        public Vector4 sun;
        public float priority;
    }

    private readonly Plane[] planes = new Plane[6];
    private readonly List<Vehicle> visible = new List<Vehicle>();
    private readonly List<(double3 center, double radius)> planets = new List<(double3, double)>();
    private readonly SolarMaterials materials = new SolarMaterials();
    private RenderTexture atlas;
    private CommandBuffer depthPass;
    private MaterialPropertyBlock properties;
    private Shader shader;

    // Called only for meshes with existing overrides. Unity gives a per-material
    // block precedence over the entire renderer block, including the light.
    internal static void CopyLighting(MaterialPropertyBlock source, MaterialPropertyBlock destination)
    {
        destination.SetVector(Light, source.GetVector(Light));
        destination.SetFloat(Ambient, source.GetFloat(Ambient));
        var tile = source.GetVector(Tile);
        destination.SetVector(Tile, tile);
        if (tile.z <= 0) return;
        destination.SetMatrix(Basis, source.GetMatrix(Basis));
        destination.SetTexture(Depth, source.GetTexture(Depth));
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

    internal static float Priority(bool selected, float radius, float distance, float focalLength)
    {
        if (selected) return float.PositiveInfinity;
        return radius * focalLength / Mathf.Max(distance, .0001f);
    }

    internal static Vector4 TileRect(int index, int grid, bool largeTarget)
    {
        // Reserve a two by two block for the tracked model, then pack the other tiles by row.
        if (largeTarget && index == 0)
            return new Vector4(1f / grid, 1f / grid, 1f / grid, 1f / (2 * TileSize));
        if (largeTarget)
        {
            index--;
            index += index < grid - 2 ? 2 : 4;
        }
        return new Vector4((index % grid + .5f) / grid, (index / grid + .5f) / grid,
            .5f / grid, 1f / TileSize);
    }

    private static int Compare(Vehicle a, Vehicle b)
    {
        int order = b.priority.CompareTo(a.priority);
        return order != 0 ? order : a.hub.spacecraftIndex.CompareTo(b.hub.spacecraftIndex);
    }

    private void Gather(Camera viewer, double3 star, float intensity)
    {
        GeometryUtility.CalculateFrustumPlanes(viewer, planes);
        float focalLength = .5f * viewer.pixelHeight * viewer.projectionMatrix.m11; // [pixels]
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
            bool selected = Cameras.CameraTarget == obj;
            if (!selected && Cameras.CameraTargetIsSpacecraftOrEffector && Cameras.CameraTarget &&
                Cameras.CameraTarget.TryGetComponent<SpacecraftController>(out var target))
                selected = target.isEffector && target.parentSpacecraftName == hub.spacecraftName;
            float distance = Vector3.Distance(viewer.transform.position, bounds.center);
            visible.Add(new Vehicle
            {
                hub = hub, bounds = bounds,
                sun = new Vector4(direction.x, direction.y, direction.z, strength),
                priority = strength > 0 ? Priority(selected, bounds.extents.magnitude, distance, focalLength) : 0
            });
        }
        visible.Sort(Compare);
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
        int count = Mathf.Min(visible.Count, PersistentUserSettings.SolarShadowLimit);
        if (point.shadows == LightShadows.None || QualitySettings.shadows == ShadowQuality.Disable ||
            !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat)) count = 0;
        while (count > 0 && visible[count - 1].priority < 1f) count--;
        bool track = count > 0 && float.IsPositiveInfinity(visible[0].priority);
        int maxGrid = SystemInfo.maxTextureSize / TileSize;
        if (maxGrid < 2) track = false;
        count = Mathf.Min(count, maxGrid * maxGrid - (track ? 3 : 0));
        int grid = Mathf.CeilToInt(Mathf.Sqrt(count + (track ? 3 : 0)));
        if (count > 0)
        {
            PrepareAtlas(grid);
            grid = atlas.width / TileSize;
        }
        else if (atlas && PersistentUserSettings.SolarShadowLimit == 0)
        {
            Object.Destroy(atlas);
            atlas = null;
        }
        if (count == 0) depthPass?.Clear();
        properties ??= new MaterialPropertyBlock();
        for (int i = 0; i < visible.Count; ++i)
        {
            var vehicle = visible[i];
            var tile = i < count ? TileRect(i, grid, track) : Vector4.zero;
            properties.Clear();
            properties.SetVector(Light, vehicle.sun);
            properties.SetFloat(Ambient, RenderSettings.ambientIntensity);
            properties.SetVector(Tile, tile);
            if (i < count)
            {
                float span = Mathf.Max(.001f, 2.05f * vehicle.bounds.extents.magnitude); // [Unity units]
                var pose = Matrix4x4.TRS(vehicle.bounds.center, Quaternion.LookRotation(-(Vector3)vehicle.sun), Vector3.one);
                var basis = Matrix4x4.Scale(new Vector3(2f, 2f, 1f) / span) * pose.inverse;
                basis.m23 += .5f;
                properties.SetMatrix(Basis, basis);
                properties.SetTexture(Depth, atlas);
            }
            Apply(vehicle.hub, i < count);
            if (Fleet.ParentAndEffectorDictionary == null || vehicle.hub.spacecraftName == null ||
                !Fleet.ParentAndEffectorDictionary.TryGetValue(vehicle.hub.spacecraftName, out var indices)) continue;
            foreach (int index in indices)
            {
                var part = Fleet.GetSpacecraftObject(index);
                if (part && part.TryGetComponent<SpacecraftController>(out var effector)) Apply(effector, i < count);
            }
        }
        if (count > 0) Graphics.ExecuteCommandBuffer(depthPass);
    }

    private void Apply(SpacecraftController craft, bool cast)
    {
        if (!craft.spacecraftModel || !craft.spacecraftModel.activeInHierarchy) return;
        foreach (var mesh in craft.ModelRenderers)
        {
            if (!mesh || !mesh.enabled || !mesh.gameObject.activeInHierarchy ||
                !(mesh is MeshRenderer || mesh is SkinnedMeshRenderer)) continue;
            materials.Apply(mesh, shader, properties, cast ? depthPass : null);
        }
    }

    private void PrepareAtlas(int grid)
    {
        depthPass ??= new CommandBuffer { name = "Spacecraft self-shadows" };
        depthPass.Clear();
        // Reuse capacity as vehicles pass in and out of the frustum.
        int size = grid * TileSize;
        if (!atlas || atlas.width < size)
        {
            if (atlas) Object.Destroy(atlas);
            atlas = new RenderTexture(size, size, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
            {
                name = "Spacecraft shadow atlas", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            atlas.Create();
        }
        depthPass.SetRenderTarget(atlas);
        depthPass.ClearRenderTarget(true, true, Color.white);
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
        depthPass?.Release();
        depthPass = null;
        if (atlas) Object.Destroy(atlas);
        atlas = null;
        shader = null;
    }
}
