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

using System;
using UnityEngine;
using Unity.Mathematics;

/// <summary>
/// Samples a parent-relative osculating orbit. A spacecraft camera enables extra
/// vertices where perspective makes the angular spacing too coarse.
/// </summary>
internal sealed class OsculatingOrbitSampler
{
    // Leave margin for the largest deviation occurring away from the angular midpoint.
    private const float MidpointTolerance = 0.2f; // [pixels]
    private const int MaxDepth = 16;
    private const int MaxExtraPoints = 256;

    private Vector3[] vertices = Array.Empty<Vector3>();
    internal Vector3[] Vertices => vertices;
    internal int PointCount { get; private set; }

    private OrbitalMotion.OrbitGeometry geometry;
    private double3 parent;
    private double scale;
    private Matrix4x4 worldToClip;
    private Vector2 halfViewport;
    private int remaining;
    private bool adaptive;
    private double3[] basePositions = Array.Empty<double3>(); // [km]
    private int baseIndex;
    private bool reuseBase;

    internal bool MatchesView(Camera camera)
    {
        if (camera == null) return !adaptive;
        return adaptive && worldToClip.Equals(camera.projectionMatrix * camera.worldToCameraMatrix) &&
               halfViewport.x == camera.pixelWidth * 0.5f && halfViewport.y == camera.pixelHeight * 0.5f;
    }

    // The return value splits the plotted line into its past and future portions.
    internal int Sample(double[] elements, double3 parentPosition, double unitsPerKm,
        double startOffset, double endOffset, int segments, Camera camera, bool reuseSamples = false)
    {
        geometry = new OrbitalMotion.OrbitGeometry(elements);
        parent = parentPosition;
        scale = unitsPerKm;
        PointCount = 0;
        adaptive = camera != null;
        remaining = adaptive ? MaxExtraPoints : 0;
        baseIndex = 0;
        reuseBase = reuseSamples;
        if (camera != null)
        {
            worldToClip = camera.projectionMatrix * camera.worldToCameraMatrix;
            halfViewport = new Vector2(camera.pixelWidth, camera.pixelHeight) * 0.5f;
        }

        double current = elements[5];
        // rv2elem wraps parabolic inbound anomalies into [0, 2 pi).
        if (elements[0] == 0 && current > Math.PI) current -= 2 * Math.PI;
        double start = current + startOffset;
        double end = current + endOffset;
        if (elements[0] <= 0.0)
        {
            // Keep open orbits clear of the asymptotes.
            double limit = 0.99 * (Math.PI - Math.Acos(1.0 / Math.Max(1.0, elements[1])));
            start = Math.Max(start, -limit);
            end = Math.Min(end, limit);
        }

        int split = 0;
        if (end > start)
        {
            int minimum = Math.Max(2, segments) + 1;
            if (vertices.Length < minimum) vertices = new Vector3[minimum];
            if (basePositions.Length < minimum) basePositions = new double3[minimum];
            vertices[PointCount++] = BasePosition(start);
            if (start < current && current < end)
            {
                // Anchor the spacecraft exactly once, without accumulating angular roundoff.
                segments = Math.Max(2, segments);
                int past = (int)Math.Round(segments * (current - start) / (end - start));
                past = Mathf.Clamp(past, 1, segments - 1);
                AppendRange(start, current, past);
                split = PointCount - 1;
                AppendRange(current, end, segments - past);
            }
            else
            {
                AppendRange(start, end, Math.Max(1, segments));
                if (end <= current) split = PointCount - 1;
            }
        }

        return split;
    }

    // Base samples are independent of the camera. Subdivision points depend on its view.
    private Vector3 BasePosition(double anomaly)
    {
        ref var point = ref basePositions[baseIndex++];
        if (!reuseBase) point = geometry.Position(anomaly);
        return Project(point);
    }

    private Vector3 Project(in double3 r)
    {
        // Subtract the camera target in double precision before converting to Unity coordinates.
        return new Vector3((float)(parent.x + r.y * scale), (float)(parent.y + r.z * scale),
            (float)(parent.z - r.x * scale));
    }

    private void AppendRange(double start, double end, int count)
    {
        double left = start;
        for (int i = 1; i <= count; ++i)
        {
            double right = i == count ? end : start + (end - start) * i / count;
            Vector3 point = BasePosition(right);
            if (adaptive) AppendSegment(left, vertices[PointCount - 1], right, point, 0);
            else vertices[PointCount++] = point;
            left = right;
        }
    }

    private void AppendSegment(double a, Vector3 start, double b, Vector3 end, int depth)
    {
        if (remaining > 0 && depth < MaxDepth)
        {
            double mid = (a + b) * 0.5;
            Vector3 midpoint = Project(geometry.Position(mid));
            if (NeedsSubdivision(start, midpoint, end))
            {
                --remaining;
                AppendSegment(a, start, mid, midpoint, depth + 1);
                AppendSegment(mid, midpoint, b, end, depth + 1);
                return;
            }
        }
        // Keep spare capacity when a camera move needs fewer subdivisions.
        if (PointCount == vertices.Length) Array.Resize(ref vertices, 2 * vertices.Length);
        vertices[PointCount++] = end;
    }

    private Vector4 Clip(Vector3 p)
    {
        return worldToClip * new Vector4(p.x, p.y, p.z, 1);
    }

    private Vector2 Pixel(Vector4 p)
    {
        return new Vector2(halfViewport.x * p.x / p.w, halfViewport.y * p.y / p.w);
    }

    private bool NeedsSubdivision(Vector3 start, Vector3 middle, Vector3 end)
    {
        Vector4 a = Clip(start), m = Clip(middle), b = Clip(end);
        // Reject arcs outside a common clip plane. Split near-plane crossings
        // before dividing by depth, including the arc behind the spacecraft.
        if ((a.x < -a.w && m.x < -m.w && b.x < -b.w) ||
            (a.x > a.w && m.x > m.w && b.x > b.w) ||
            (a.y < -a.w && m.y < -m.w && b.y < -b.w) ||
            (a.y > a.w && m.y > m.w && b.y > b.w) ||
            (a.z < -a.w && m.z < -m.w && b.z < -b.w)) return false;
        if (a.z < -a.w || m.z < -m.w || b.z < -b.w) return true;

        // Use the finite chord. A projected turnaround can extend beyond both endpoints.
        Vector2 fromStart = Pixel(m) - Pixel(a);
        Vector2 chord = Pixel(b) - Pixel(a);
        float lengthSquared = chord.sqrMagnitude;
        float t = lengthSquared > 0 ? Mathf.Clamp01(Vector2.Dot(fromStart, chord) / lengthSquared) : 0;
        return (fromStart - t * chord).sqrMagnitude > MidpointTolerance * MidpointTolerance;
    }
}
