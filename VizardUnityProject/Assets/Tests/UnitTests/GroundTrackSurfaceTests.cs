// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

public class GroundTrackSurfaceTests
{
    internal static GameObject Box(PlanetController planet, bool rotated = false)
    {
        if (!SystemInfo.supportsAsyncGPUReadback ||
            !SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, GraphicsFormatUsage.Blend))
            Assert.Ignore("Surface capture requires a graphics device with float blending and readback.");

        planet.bodyDictionaryKey = "earth";
        var model = new GameObject("Box model");
        var outer = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
        outer.SetParent(model.transform, false);
        // Unit extent along X, half along Y and three quarters along Z.
        outer.localScale = new Vector3(2, 1, 1.5f);
        if (rotated)
        {
            outer.localPosition = Vector3.right * .125f;
            model.transform.localRotation = Quaternion.Euler(0, 0, 90); // [deg]
        }
        var inner = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
        inner.SetParent(model.transform, false);
        inner.localScale = Vector3.one * .25f;
        planet.FinalizeAppliedModel(model, false);
        return model;
    }

    [Test]
    public void OutermostHitIncludesNestedTransformsEvenAtLargeViewOffsets()
    {
        var body = new GameObject("Earth");
        try
        {
            var planet = body.AddComponent<PlanetController>();
            Assert.IsNull(planet.TrackSurface);
            Box(planet, true);
            body.transform.position = Vector3.one * 1e8f;
            body.transform.localScale = Vector3.one * .002f;
            Assert.IsNull(planet.TrackSurface, "Use the sphere while the asynchronous readback is pending");
            AsyncGPUReadback.WaitAllRequests();
            var surface = planet.TrackSurface;
            Assert.NotNull(surface);
            foreach (var direction in new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down,
                         Vector3.forward, Vector3.back, new Vector3(1, -1, 1).normalized,
                         new Vector3(-.99f, 1, -1).normalized, new Vector3(.7f, 1, .35f).normalized })
            {
                float distance = Mathf.Min(.5f / Mathf.Abs(direction.x),
                    (direction.y > 0 ? 1.125f : .875f) / Mathf.Abs(direction.y), .75f / Mathf.Abs(direction.z));
                var point = surface.Project(direction);
                Assert.That(Vector3.Distance(point, (distance + .001f) * direction), Is.LessThan(.0001f));
            }
            body.transform.localScale = Vector3.one * 100;
            Assert.AreSame(surface, planet.TrackSurface);
        }
        finally { Object.DestroyImmediate(body); }
    }

    [Test]
    public void MissingGeometryAndRaysUseTheReferenceSphere()
    {
        var body = new GameObject("Earth");
        try
        {
            var empty = new GroundTrackSurface();
            Assert.IsNull(empty.GetReady(body));
            var planet = body.AddComponent<PlanetController>();
            var model = Box(planet);
            model.transform.localPosition = 1.5f * Vector3.right;
            Assert.IsNull(planet.TrackSurface);
            AsyncGPUReadback.WaitAllRequests();
            var surface = planet.TrackSurface;
            Assert.NotNull(surface);
            Assert.AreEqual(1.001f * Vector3.left, surface.Project(Vector3.left));
            Assert.AreEqual(2.501f, surface.Project(Vector3.right).magnitude, 1e-5f);
        }
        finally { Object.DestroyImmediate(body); }
    }

    [Test]
    public void ReplacingPendingModelWithSphereDiscardsTheReadback()
    {
        var body = new GameObject("Earth");
        try
        {
            var planet = body.AddComponent<PlanetController>();
            Box(planet);
            Assert.IsNull(planet.TrackSurface);
            planet.FinalizeAppliedModel(GameObject.CreatePrimitive(PrimitiveType.Sphere), true);
            AsyncGPUReadback.WaitAllRequests();
            Assert.IsNull(planet.TrackSurface);
        }
        finally { Object.DestroyImmediate(body); }
    }
}
#endif
