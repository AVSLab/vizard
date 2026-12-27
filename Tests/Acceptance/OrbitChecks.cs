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

    IEnumerator BennuGroundTracks(ViewMenuMethods view, string mode)
    {
        var planet = All<PlanetController>().Single(p => p.bodyDictionaryKey == "bennu");
        var orbit = All<OsculatingOrbitLine>().Single(o => o.isSpacecraft && o.bodyIndex == 0);
        var history = orbit.groundTrackLineTruePath;
        var osculating = orbit.groundTrackOsculating;
        bool wasTrue = view.truePathLinesToggle.isOn, wasOrbit = view.orbitLinesToggle.isOn;
        view.truePathLinesToggle.isOn = view.orbitLinesToggle.isOn = false;
        view.truePathGroundTracksToggle.isOn = true;
        float deadline = Time.realtimeSinceStartup + 5;
        while (planet.TrackSurface == null && Time.realtimeSinceStartup < deadline) yield return null;
        yield return Wait();
        var marker = history.markerSphere.transform.localPosition;
        // At 04:09:20 the bundled surface is about 263.8 m from the origin, with
        // another 0.28 m of clearance. The old sphere would put it at 282.8 m.
        Check(planet.TrackSurface != null && Mathf.Abs(marker.magnitude * planet.planetRadius - 264.1f) < 1,
              mode + " recorded subpoint radius (m) " + marker.magnitude * planet.planetRadius);
        Shot(mode + "-ground-actual");
        CheckBennu(false, history.GetComponentInChildren<LineRenderer>());
        view.truePathGroundTracksToggle.isOn = false;
        view.oscGroundTracksToggle.isOn = true;
        yield return Wait();
        Check(Vector3.Distance(marker, osculating.markerSphere.transform.localPosition) < .001f,
              mode + " osculating and actual subpoints agree");
        Shot(mode + "-ground-osculating");
        CheckBennu(true, osculating.GetComponent<LineRenderer>());
        view.oscGroundTracksToggle.isOn = false;
        view.truePathLinesToggle.isOn = wasTrue;
        view.orbitLinesToggle.isOn = wasOrbit;
        yield return Wait();
    }

    IEnumerator BennuCloseApproach(ViewMenuMethods view, MainCameraViewManager manager)
    {
        // At 1 day 09:58:00 the spacecraft is 989.4 m from Bennu. Zooming out
        // while paused moves the camera across the 1 km projection boundary.
        yield return Seek(6114);
        var planet = All<PlanetController>().Single(p => p.bodyDictionaryKey == "bennu");
        var orbit = All<OsculatingOrbitLine>().Single(o => o.isSpacecraft && o.bodyIndex == 0);
        view.truePathLinesToggle.isOn = view.orbitLinesToggle.isOn = false;
        view.truePathGroundTracksToggle.isOn = view.oscGroundTracksToggle.isOn = true;
        var rig = manager.cameraRigTransform;
        var direction = (planet.transform.position - rig.position).normalized;
        var look = (direction + .22f * Vector3.Cross(Vector3.up, direction).normalized).normalized;
        foreach (int range in new[] { 24, 8, 24 }) // [m]
        {
            CameraState.TrueCameraDistanceToTargetMeters = range;
            rig.position = -look * (float)(range * CelestialBodyStateUtilities.SpacecraftLocalViewScale);
            manager.SetOffset();
            yield return Wait();
            float radius = planet.transform.lossyScale.x;
            Check(MessageList.PlaybackPaused && CelestialBodyStateUtilities.ViewIsSpacecraftLocal &&
                  (range == 8 ? radius < 300 : radius > 2000), $"camera {range} m, displayed radius {radius}");
            void CheckWidth(LineRenderer line, string name)
            {
                float ratio = line.startWidth / radius;
                Check(line.enabled && line.gameObject.activeInHierarchy && line.positionCount > 2 &&
                      Mathf.Abs(ratio - .01f) < .0001f && line.endWidth == line.startWidth,
                      $"{name} at {range} m, width / radius {ratio}");
            }
            CheckWidth(orbit.groundTrackLineTruePath.GetComponentInChildren<LineRenderer>(), "recorded");
            CheckWidth(orbit.groundTrackOsculating.GetComponent<LineRenderer>(), "osculating");
            if (range == 8)
            {
                view.oscGroundTracksToggle.isOn = false;
                yield return Wait();
                Shot("bennu-close-approach");
                view.oscGroundTracksToggle.isOn = true;
            }
        }
    }

    // At Bennu sample 748 the near and far lines overlap in screen space. Isolate
    // sections of the real renderer without changing their projected positions.
    void CheckBennu(bool osculating, LineRenderer ground = null)
    {
        var camera = CameraState.MainCamera;
        var planet = All<PlanetController>().Single(p => p.bodyDictionaryKey == "bennu");
        var orbit = All<OsculatingOrbitLine>().Single(o => o.isSpacecraft && o.bodyIndex == 0);
        var line = ground ? ground : osculating ? orbit.osculatingOrbitLinePlotter.oscOrbitFutureLineRenderer :
            orbit.truePathOrbitLine.truePathLinePlotter.GetComponentsInChildren<LineRenderer>().Single();
        var label = (CelestialBodyStateUtilities.ViewIsSpacecraftLocal ? "local-" : "planet-") +
                    (ground ? "ground-" : "") + (osculating ? "osculating" : "actual");
        Check(line.enabled && line.gameObject.activeInHierarchy && line.positionCount > 2, label + " enabled");
        var points = new Vector3[line.positionCount];
        line.GetPositions(points);
        if (ground)
            Check(points.Length > 100 && points.All(p => p.magnitude > .7f && p.magnitude < 1.05f) &&
                  points.Min(p => p.magnitude) < .95f && points.Max(p => p.magnitude) > .97f,
                  $"{label} follows the terrain over {points.Length} vertices");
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
            // Adaptive ground-track samples have no fixed relationship to telemetry indices.
            // Pick the part nearest the center of each hemisphere in the rendered frame.
            void SurfaceSegment(float side)
            {
                var eye = line.transform.InverseTransformPoint(camera.transform.position).normalized * side;
                int best = 0;
                float alignment = -1;
                for (int i = 0; i < points.Length; i++)
                {
                    float dot = Vector3.Dot(eye, points[i].normalized);
                    if (dot <= alignment) continue;
                    best = i;
                    alignment = dot;
                }
                int count = Math.Min(48, points.Length);
                Segment(Mathf.Clamp(best - count / 2, 0, points.Length - count), count);
            }
            if (ground) SurfaceSegment(-1);
            else
            {
                int start = osculating ? points.Length * 2 / 3 : 2962;
                Segment(start, osculating ? points.Length - start : 201);
            }
            var bare = Render(arc, "bare");
            var far = Render(body | arc, "far");
            if (ground) SurfaceSegment(1);
            else Segment(osculating ? 0 : 745, 4);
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
            Check((ground ? outside == 0 : outside > 10) && foreground > 10,
                  $"{label} outside {outside} foreground {foreground}");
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
