// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEngine;
using CameraState = MainCameraUtilities;
using Bodies = CelestialBodyStateUtilities;

public sealed partial class AcceptanceProbe
{
    IEnumerator Docking()
    {
        var hubs = SpacecraftStateUtilities.SpacecraftList.ToArray();
        Check(hubs.Select(x => x.name).SequenceEqual(new[] { "hub_1", "hub_2" }) &&
              MessageList.CurrentMessage.CelestialBodies.Count == 0, "docking without celestial bodies");
        var manager = All<MainCameraViewManager>().First();
        var movement = All<MainCameraMovementController>().First();
        var rig = movement.cameraRigTransform;
        var cam = CameraState.MainCamera;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var pick = typeof(MainCameraMovementController).GetMethod("FindCameraTarget", flags);
        var zoom = typeof(MainCameraMovementController).GetMethod("HalveMainCameraDistanceToTarget", flags);
        int mask = Read<int>(movement, "layerMask");
        GameObject Pick(Ray ray) => (GameObject)pick.Invoke(movement, new object[] { ray, mask });

        // At contact hub_1 and the inertial origin coincide. Reproduce the
        // overlapping pick volumes independently of the user's axis size.
        yield return Seek(20);
        rig.forward = Vector3.right;
        rig.position = -rig.forward * 16; // m
        manager.SetOffset();
        yield return Wait();
        var contact = cam.ScreenPointToRay(cam.WorldToScreenPoint(hubs[0].transform.position));
        var origin = Bodies.CelestialBodiesList.Single(x => x.CompareTag("OriginTarget"));
        var axes = new GameObject("Axes pick volume") { layer = 1 };
        axes.transform.SetParent(origin.transform);
        axes.transform.position = contact.GetPoint(4); // m from the near plane
        axes.AddComponent<BoxCollider>();
        Physics.SyncTransforms();
        Check(Physics.Raycast(contact, out var first, cam.farClipPlane, mask) &&
              first.collider.transform.parent.CompareTag("OriginTarget"), "origin ahead of hub " + first.collider);
        Check(Pick(contact) == hubs[0], "pick through inertial origin");
        Destroy(axes);
        foreach (int n in new[] { 1, 20, 60 })
        {
            yield return Seek(n);
            foreach (var hub in hubs)
            {
                manager.SetupChangeOfMainCameraTarget(hub);
                yield return Wait(.7f);
                float scale = (float)Bodies.SpacecraftLocalViewScale;
                rig.forward = Vector3.right;
                rig.position = -rig.forward * (8 * scale); // 8 m
                manager.SetOffset();
                yield return Wait();
                zoom.Invoke(movement, new object[] { true });
                yield return Wait();
                float distance = Vector3.Distance(hubs[0].transform.position, hubs[1].transform.position) / scale;
                float expected = n == 1 ? 2.2294f : n == 20 ? 1 : 2.04f; // m
                var tag = "dock-" + n + "-" + hub.name;
                Check(CameraState.CameraTarget == hub && Bodies.ViewIsSpacecraftLocal &&
                      Mathf.Abs(distance - expected) < .001f && Mathf.Abs(rig.position.magnitude / scale - 4) < .01f,
                      tag + " separation " + distance + " scale " + scale + " rig " + rig.position);
                var point = cam.WorldToScreenPoint(hub.transform.position);
                var ray = cam.ScreenPointToRay(point);
                var selected = Pick(ray);
                Check(selected == hub, tag + " picked " + selected);
                var model = hub.GetComponent<SpacecraftController>().spacecraftModel;
                var meshes = model.GetComponentsInChildren<MeshRenderer>().Where(x => x.enabled).ToArray();
                var pixels = Shot(tag, true);
                foreach (var mesh in meshes) mesh.enabled = false;
                var background = Shot(tag + "-hidden", true);
                foreach (var mesh in meshes) mesh.enabled = true;
                int changed = 0;
                for (int i = 0; i < pixels.Length; i++)
                    if (Mathf.Abs(pixels[i].r - background[i].r) + Mathf.Abs(pixels[i].b - background[i].b) > 8)
                        changed++;
                Check(changed > 1000 && meshes.All(x => cam.WorldToScreenPoint(x.bounds.center).z -
                      x.bounds.extents.magnitude > cam.nearClipPlane), tag + " visible pixels " + changed);
            }
        }
        DockingShadows(hubs);
    }

    void DockingShadows(GameObject[] hubs)
    {
        // Terminal render in this dedicated player. The recording uses translucent cubes. Give both hulls opaque materials
        // and illuminate the target from the direction of the other hub.
        foreach (var light in All<Light>()) light.enabled = false;
        var sun = new GameObject("Test sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.shadows = LightShadows.Hard;
        sun.transform.forward = hubs[1].transform.position - hubs[0].transform.position;
        var material = new Material(Shader.Find("Standard"));
        MeshRenderer[] Hull(GameObject hub) => hub.GetComponent<SpacecraftController>().spacecraftModel
            .GetComponentsInChildren<MeshRenderer>();
        foreach (var mesh in hubs.SelectMany(Hull))
        {
            mesh.sharedMaterial = material;
            mesh.receiveShadows = true;
        }
        var rig = All<MainCameraMovementController>().First().cameraRigTransform;
        rig.forward = (sun.transform.forward + Vector3.right).normalized;
        rig.position = -rig.forward * (4 * (float)Bodies.SpacecraftLocalViewScale); // 4 m
        var prior = QualitySettings.shadowDistance;
        var quality = QualitySettings.shadows;
        var viewScale = Bodies.SpacecraftLocalViewScale;
        const float factor = 4; // Unity units per m
        Bodies.SpacecraftLocalViewScale = factor;
        foreach (var hub in hubs)
        {
            hub.transform.position *= factor;
            hub.transform.localScale *= factor;
        }
        rig.position *= factor;
        sun.shadowBias = .01f;
        sun.shadowNormalBias = .01f;
        RenderSettings.sun = sun;
        QualitySettings.shadows = ShadowQuality.All;
        try
        {
            QualitySettings.shadowDistance = 7; // m
            foreach (var mesh in Hull(hubs[0])) mesh.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            var shadow = Shot("dock-shadow", true);
            foreach (var mesh in Hull(hubs[0])) mesh.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var lit = Shot("dock-lit", true);
            int count = 0;
            // Restrict differences to the center of the target in the 1280 x 800 capture.
            for (int y = 330; y < 470; y++)
                for (int x = 570; x < 710; x++)
                {
                    int i = y * 1280 + x;
                    if (lit[i].g - shadow[i].g > 20) count++;
                }
            Check(count > 1000 && QualitySettings.shadowDistance == 7, "shadowed pixels " + count +
                  " camera " + CameraState.MainCamera.transform.position + " near " + CameraState.MainCamera.nearClipPlane);
        }
        finally
        {
            QualitySettings.shadowDistance = prior;
            QualitySettings.shadows = quality;
            Bodies.SpacecraftLocalViewScale = viewScale;
            Destroy(material);
            Destroy(sun.gameObject);
        }
    }
}
