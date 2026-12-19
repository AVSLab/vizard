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
using System.Buffers;
using UnityEngine;

/// <summary>Submit a contiguous range of orbit or ground-track vertices to Unity.</summary>
internal static class OrbitLineRenderer
{
    private static Material orbitMaterial;
    private static Material originalMaterial;
    private static MaterialPropertyBlock properties;
    private static readonly int OrbitWidth = Shader.PropertyToID("_OrbitWidth");

    // When both options are selected, the strip supplies the one-pixel minimum as well
    // as the configured world-space width. Ground tracks keep their original material.
    internal static void ConfigureOrbit(this LineRenderer line, bool minimumWidth)
    {
        if (!minimumWidth)
        {
            if (orbitMaterial && line.sharedMaterial == orbitMaterial)
            {
                line.sharedMaterial = originalMaterial;
                line.generateLightingData = false;
                line.SetPropertyBlock(null);
            }
            return;
        }

        if (!orbitMaterial)
        {
            originalMaterial = line.sharedMaterial;
            var shader = Resources.Load<Shader>("Materials/Spacecraft_HUD/OrbitLine");
            orbitMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            properties = new MaterialPropertyBlock();
        }

        if (line.sharedMaterial != orbitMaterial)
        {
            line.sharedMaterial = orbitMaterial;
            line.generateLightingData = true; // Supplies the view-aligned tangent to the vertex shader.
        }

        properties.SetFloat(OrbitWidth, line.startWidth);
        line.SetPropertyBlock(properties);
    }

    internal static void SetPositionRange(this LineRenderer line, Vector3[] points, int start, int count)
    {
        line.positionCount = count;
        if (count == 0) return;

        // SetPositions reads only positionCount vertices, including when the array is longer.
        if (start == 0)
        {
            line.SetPositions(points);
            return;
        }

        // Unity copies the vertices during SetPositions, so all lines can reuse this storage.
        var segment = ArrayPool<Vector3>.Shared.Rent(count);
        try
        {
            Array.Copy(points, start, segment, 0, count);
            line.SetPositions(segment);
        }
        finally
        {
            ArrayPool<Vector3>.Shared.Return(segment);
        }
    }
}
