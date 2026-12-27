// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using UnityEngine;

/// <summary>Spacecraft diameters are measured in display points, independent of camera zoom.</summary>
internal static class SpriteSizing
{
    internal const int DefaultSize = 5;
    internal const int MaxSize = 20;
    internal const float PointsPerStep = 3f; // [logical px]
    internal static bool Valid(int size) => size >= 1 && size <= MaxSize;

    internal static int Resolve(int preferred, int scripted) =>
        Valid(scripted) ? scripted : Valid(preferred) ? preferred : DefaultSize;

    internal static float DisplayScale => DesktopDisplay.Scale;

    // Use view depth, not radial distance, so a marker keeps its size near screen edges.
    internal static float WorldScale(Camera camera, Vector3 center, float spriteSpan, float pixels)
    {
        if (!camera || spriteSpan <= 0 || camera.pixelHeight <= 0) return 0;
        float depth = camera.orthographic ? 1f : Mathf.Abs(camera.transform.InverseTransformPoint(center).z);
        float projection = Mathf.Abs(camera.projectionMatrix.m11);
        return 2f * depth * pixels / (camera.pixelHeight * Mathf.Max(projection, 1e-6f) * spriteSpan);
    }
}
