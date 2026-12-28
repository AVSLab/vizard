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

/// <summary>Preserve the configured shadow range in meters while rendering a scaled spacecraft scene.</summary>
[DisallowMultipleComponent]
public sealed class SpacecraftCameraShadows : MonoBehaviour
{
    private static SpacecraftCameraShadows activeOverride;
    private float previousDistance;

    private void OnPreCull()
    {
        float scale = (float)CelestialBodyStateUtilities.SpacecraftLocalViewScale;
        if (!CelestialBodyStateUtilities.ViewIsSpacecraftLocal || scale <= 1f || activeOverride) return;

        // Unity exposes a global setting. A nested render must not scale it a second time.
        previousDistance = QualitySettings.shadowDistance;
        float range = previousDistance * scale; // [Unity units]
        Vector3 eye = transform.position;
        foreach (var body in CelestialBodyStateUtilities.CelestialBodiesList)
        {
            if (!body || !body.TryGetComponent<PlanetController>(out var planet) ||
                planet.GetRatioProjectionToTrueDistanceFromCam() >= 1) continue;

            // A compressed planet can appear only tens of meters away. Leave a
            // margin before its surface so a local shadow cannot land on it.
            var center = body.transform;
            float surface = Vector3.Distance(eye, center.position) - center.localScale.x; // [Unity units]
            range = Mathf.Min(range, 0.95f * surface);
        }
        if (range <= previousDistance) return;
        activeOverride = this;
        QualitySettings.shadowDistance = range;
    }

    private void OnPostRender() => RestoreDistance();
    private void OnDisable() => RestoreDistance();

    private void RestoreDistance()
    {
        if (activeOverride != this) return;
        QualitySettings.shadowDistance = previousDistance;
        activeOverride = null;
    }
}
