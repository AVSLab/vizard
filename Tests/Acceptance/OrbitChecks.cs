// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System;
using System.Linq;
using System.Collections;
using UnityEngine;
using CameraState = MainCameraUtilities;

public sealed partial class AcceptanceProbe
{
    IEnumerator SmallOrbit()
    {
        var manager = All<MainCameraViewManager>().First();
        var rig = manager.cameraRigTransform;
        rig.forward = new Vector3(.96f, .15f, .18f);
        rig.position = -rig.forward * rig.position.magnitude;
        manager.SetOffset();
        yield return Wait(.4f);
        float scale = (float)CelestialBodyStateUtilities.SpacecraftLocalViewScale;
        Check(CelestialBodyStateUtilities.ViewIsSpacecraftLocal && scale > 1, "small spacecraft scale " + scale);
        var camera = CameraState.MainCamera;
        var renderer = All<OsculatingOrbitLine>().Single(x => x.isSpacecraft).osculatingOrbitLinePlotter
            .oscOrbitFutureLineRenderer;
        Check(renderer.enabled && renderer.gameObject.activeInHierarchy && renderer.positionCount > 91,
              "adaptive future samples " + renderer.positionCount);
        // Include logarithmically spaced samples close to the spacecraft where
        // the curve changes direction most rapidly in screen coordinates.
        float worst = 0;
        for (int i = 0; i <= 200; i++)
        {
            double angle = Math.PI / 90 * Math.Pow(10, -6 + i * .03); // rad
            const double radius = 7000000; // m
            var offset = new Vector3((float)(radius * Math.Sin(angle)), 0,
                                     (float)(radius * (1 - Math.Cos(angle))));
            var p = camera.WorldToScreenPoint(scale * offset);
            if (p.z <= 0 || p.x < 0 || p.x > camera.pixelWidth || p.y < 0 || p.y > camera.pixelHeight)
                throw new InvalidOperationException("Circular reference outside viewport " + p);
            float distance = float.PositiveInfinity;
            for (int j = 1; j < renderer.positionCount; j++)
            {
                var a = camera.WorldToScreenPoint(renderer.GetPosition(j - 1));
                var b = camera.WorldToScreenPoint(renderer.GetPosition(j));
                if (a.z <= 0 || b.z <= 0) break;
                Vector2 chord = b - a;
                float t = chord.sqrMagnitude > 0 ? Mathf.Clamp01(Vector2.Dot(p - a, chord) / chord.sqrMagnitude) : 0;
                distance = Mathf.Min(distance, Vector2.Distance(p, (Vector2)a + t * chord));
            }
            worst = Mathf.Max(worst, distance);
        }
        Check(worst < .5f, $"6U first two degrees deviate by {worst} pixels");
        Shot("small-orbit");

        // The rig stops at the projection wall. Sample the real keyboard pan
        // at the end of each frame, before the next frame can correct any lag.
        CameraState.TrueCameraDistanceToTargetMeters = 1800; // [m]
        rig.position = -rig.forward * (float)CameraState.DistanceToProjectionWallUnityUnits;
        manager.SetOffset();
        yield return Wait();

        var start = rig.position;
        var endOfFrame = new WaitForEndOfFrame();
        float drift = 0; // [pixels]
        CameraState.KeyHorizPan = 10;
        for (int frame = 0; frame < 8; ++frame)
        {
            yield return null;
            yield return endOfFrame;
            Vector3 split = camera.WorldToScreenPoint(renderer.GetPosition(0));
            if (!renderer.enabled || renderer.positionCount < 2 || split.z <= 0)
                throw new InvalidOperationException("Missing forward arc during pan");
            drift = Mathf.Max(drift, Vector2.Distance(split, camera.pixelRect.center));
        }
        CameraState.KeyHorizPan = 0;
        float movement = Vector3.Distance(start, rig.position); // [Unity units]
        Check(MessageList.PlaybackPaused && CelestialBodyStateUtilities.ViewIsSpacecraftLocal && movement > 1f,
              $"paused spacecraft camera moved {movement} units during pan");
        Check(drift < .5f, $"projected orbit drifted by {drift} pixels during pan");
    }

    // At Bennu sample 748 the near and far lines overlap in screen space. Isolate
    // sections of the real renderer without changing their projected positions.
    void CheckBennu(bool osculating)
    {
        var camera = CameraState.MainCamera;
        var planet = All<PlanetController>().Single(p => p.bodyDictionaryKey == "bennu");
        var orbit = All<OsculatingOrbitLine>().Single(o => o.isSpacecraft && o.bodyIndex == 0);
        var line = osculating ? orbit.osculatingOrbitLinePlotter.oscOrbitFutureLineRenderer :
            orbit.truePathOrbitLine.truePathLinePlotter.GetComponentsInChildren<LineRenderer>().Single();
        var label = (CelestialBodyStateUtilities.ViewIsSpacecraftLocal ? "local-" : "planet-") +
                    (osculating ? "osculating" : "actual");
        Check(line.enabled && line.gameObject.activeInHierarchy && line.positionCount > 2, label + " enabled");
        var points = new Vector3[line.positionCount];
        line.GetPositions(points);
        var meshes = planet.planetModel.GetComponentsInChildren<MeshRenderer>();
        var layers = meshes.Select(x => x.gameObject.layer).ToArray();
        var oldLayer = line.gameObject.layer;
        var mask = camera.cullingMask;
        int width = 1280, height = 800;
        var center = camera.WorldToViewportPoint(planet.transform.position);
        float radius = height * planet.transform.lossyScale.x / (2 * center.z *
            Mathf.Tan(.5f * camera.fieldOfView * Mathf.Deg2Rad));
        try
        {
            // Separate layers keep the spacecraft, labels, plumes and other arcs out.
            foreach (var mesh in meshes) mesh.gameObject.layer = 29;
            line.gameObject.layer = 30;
            const int body = 1 << 29, arc = 1 << 30;
            Color32[] Render(int visible, string name)
            {
                camera.cullingMask = visible;
                return Shot(label + "-" + name, true);
            }
            var empty = Render(0, "empty");
            var asteroid = Render(body, "body");
            // The rotating-frame actual trajectory crosses behind Bennu at
            // message 3063. The final third of the future arc approaches 180 degrees.
            void Segment(int start, int count)
            {
                line.positionCount = count;
                for (int i = 0; i < count; i++) line.SetPosition(i, points[start + i]);
            }
            int start = osculating ? points.Length * 2 / 3 : 2962;
            Segment(start, osculating ? points.Length - start : 201);
            var bare = Render(arc, "bare");
            var far = Render(body | arc, "far");
            Segment(osculating ? 0 : 745, 4);
            var near = Render(body | arc, "near");

            int covered = 0, leaked = 0, outside = 0, foreground = 0;
            bool Changed(Color32 a, Color32 b) =>
                Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) > 40;
            for (int i = 0; i < bare.Length; i++)
            {
                float dx = i % width - center.x * width, dy = i / width - center.y * height;
                float d2 = (dx * dx + dy * dy) / (radius * radius);
                bool pixel = Changed(bare[i], empty[i]);
                if (d2 < .36f)
                {
                    if (pixel) covered++;
                    if (pixel && Changed(far[i], asteroid[i])) leaked++;
                    if (Changed(near[i], asteroid[i])) foreground++;
                }
                if (d2 > 1.44f && pixel && Changed(far[i], asteroid[i])) outside++;
            }
            Check(covered > 10 && leaked == 0, $"{label} leaked {leaked} of {covered} rear pixels");
            Check(outside > 10 && foreground > 10, $"{label} outside {outside} foreground {foreground}");
        }
        finally
        {
            camera.cullingMask = mask;
            for (int i = 0; i < meshes.Length; i++) meshes[i].gameObject.layer = layers[i];
            line.gameObject.layer = oldLayer;
            line.positionCount = points.Length;
            line.SetPositions(points);
        }
    }
}
