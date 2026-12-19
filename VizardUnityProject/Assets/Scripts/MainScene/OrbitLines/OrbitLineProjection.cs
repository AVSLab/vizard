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
using UnityEngine;
using Unity.Mathematics;

/// <summary>Keep orbit geometry at the same apparent depth as its projected parent in spacecraft view.</summary>
internal static class OrbitLineProjection
{
    // The camera rig stops at the wall. Compare both distances in Unity units.
    private static bool CameraBeyondProjectionWall =>
        MainCameraUtilities.TrueCameraDistanceToTargetMeters * CelestialBodyStateUtilities.SpacecraftLocalViewScale >
        MainCameraUtilities.DistanceToProjectionWallUnityUnits;

    internal static double ParentProjectionRatio(int parentBodyIndex, GameObject body)
    {
        return parentBodyIndex == CelestialBodyStateUtilities.SunIndex
            ? body.GetComponent<SunBuilder>().GetRatioProjectionToTrueDistanceFromCam()
            : body.GetComponent<PlanetController>().GetRatioProjectionToTrueDistanceFromCam();
    }

    // Default means no depth remapping. A camera move then leaves the vertices unchanged.
    internal struct DepthProjection
    {
        internal Vector3 eye;
        internal double ratio;
        internal double wall;
        internal double projectedDistance;

        internal bool Matches(in DepthProjection other)
        {
            return ratio == other.ratio && wall == other.wall && projectedDistance == other.projectedDistance &&
                   eye.Equals(other.eye);
        }
    }

    internal static DepthProjection GetDepthProjection(int parentBodyIndex)
    {
        if (!CelestialBodyStateUtilities.ViewIsSpacecraftLocal || CameraBeyondProjectionWall) return default;

        // A nearby spacecraft can orbit a small body projected much farther away.
        // Only an outward projection can put the body's far arc in front of it.
        GameObject body = CelestialBodyStateUtilities.GetCelestialBodyObject(parentBodyIndex);
        double ratio = ParentProjectionRatio(parentBodyIndex, body);
        if (ratio <= 1) return default;

        Vector3 eye = MainCameraUtilities.MainCamera.transform.position;
        return new DepthProjection
        {
            eye = eye,
            ratio = ratio,
            wall = MainCameraUtilities.DistanceToProjectionWallUnityUnits,
            projectedDistance = (body.transform.position - eye).magnitude
        };
    }

    internal static void ProjectDistantVertices(int parentBodyIndex, Vector3[] points, int count)
    {
        ProjectDistantVertices(GetDepthProjection(parentBodyIndex), points, count);
    }

    internal static void ProjectDistantVertices(in DepthProjection depthProjection, Vector3[] points,
        int count, int firstRow = 0)
    {
        double ratio = depthProjection.ratio;
        if (ratio <= 1) return;

        Vector3 eye = depthProjection.eye;
        double wall = depthProjection.wall;
        double projectedDistance = depthProjection.projectedDistance;
        double trueDistance = projectedDistance / ratio;

        // Leave local points at their physical depth. Move distant points along their
        // sightlines, interpolating depth from the wall to the projected body center.
        for (int i = firstRow; i < count; ++i)
        {
            // Preserve Vector3 rounding between operations without copying vectors through
            // the subtraction, scaling and addition operators for every vertex.
            ref var point = ref points[i];
            Vector3 ray;
            ray.x = point.x - eye.x;
            ray.y = point.y - eye.y;
            ray.z = point.z - eye.z;
            double distance = ray.magnitude;
            if (distance <= wall) continue;

            float factor = (float)ratio;
            if (distance < trueDistance)
            {
                double depth = wall + (distance - wall) * (projectedDistance - wall) / (trueDistance - wall);
                factor = (float)(depth / distance);
            }
            ray.x *= factor;
            ray.y *= factor;
            ray.z *= factor;
            point.x = eye.x + ray.x;
            point.y = eye.y + ray.y;
            point.z = eye.z + ray.z;
        }
    }

    internal static double3 ProjectOrigin(int parentBodyIndex, double3 origin, ref double unitsPerDistance)
    {
        if (!CelestialBodyStateUtilities.ViewIsSpacecraftLocal || !CameraBeyondProjectionWall) return origin;

        GameObject body = CelestialBodyStateUtilities.GetCelestialBodyObject(parentBodyIndex);
        double ratio = ParentProjectionRatio(parentBodyIndex, body);
        // Project the origin and its offsets together in double precision.
        var cameraPosition = MainCameraUtilities.CameraPositionMeters();
        double scale = CelestialBodyStateUtilities.SpacecraftLocalViewScale; // [Unity units/m]
        Vector3 eye = MainCameraUtilities.MainCamera.transform.position;
        unitsPerDistance *= ratio;
        return new double3(eye.x, eye.y, eye.z) + (origin - cameraPosition * scale) * ratio;
    }
}
