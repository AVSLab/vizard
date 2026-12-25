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
using Bodies = CelestialBodyStateUtilities;
using Cameras = MainCameraUtilities;

/// <summary>Keep the viewer's shadow precision independent of instrument-camera ranges.</summary>
[DisallowMultipleComponent]
public sealed class SpacecraftCameraShadows : MonoBehaviour
{
    private static SpacecraftCameraShadows activeOverride;
    private readonly Planetshine planetshine = new Planetshine();
    private Camera viewer;
    private float previousFar;
    private float previousNear;
    private float drawFar;
    private float previousDistance;
    private Light focusedLight;
    private Vector3 previousSplits;
    private float previousNormalBias;
    private readonly HeliocentricSunlight sunlight = new HeliocentricSunlight();

    // In a close view leave room for the projection wall plus 16 logarithmic layers of
    // trajectory. Wide views need extra room for uncompressed orbits and remote spacecraft.
    internal static float ViewerFarPlane(Vector3 eye, float configured)
    {
        bool projected = Bodies.ViewIsSpacecraftLocal;
        float far = projected
            ? (float)(Cameras.DistanceToProjectionWallUnityUnits + 16 * Cameras.ProjectionWallStackingConstantUnityUnits)
            : Mathf.Min(configured, Bodies.ViewIsLocal ? 1e6f : 1e5f); // [Unity units]
        foreach (var body in Bodies.CelestialBodiesList)
        {
            if (!body || !body.activeInHierarchy) continue;
            var center = body.transform;
            float edge = Vector3.Distance(eye, center.position) + 1.25f * center.lossyScale.x;
            far = Mathf.Max(far, edge * (projected ? 1.1f : 2f));
        }
        if (!projected && SpacecraftStateUtilities.SpacecraftList != null)
        {
            foreach (var craft in SpacecraftStateUtilities.SpacecraftList)
                if (craft) far = Mathf.Max(far, 2f * Vector3.Distance(eye, craft.transform.position));
        }
        return far;
    }

    internal static float ViewerNearPlane(float configured, float distance, float far)
    {
        // A jump from a planetary view can precede the first zoom event.
        float near = Mathf.Min(configured, Mathf.Max(.01f, distance * .1f));
        // At very high far/near ratios the float projection loses the far plane used
        // for shadow culling. Reserve precision without crossing the focused model.
        const float maxRatio = 2e6f;
        return Mathf.Max(near, Mathf.Min(distance * .30f, far / maxRatio));
    }

    // Concentrate the near cascades around the visible assembly. Body bounds
    // include deployed effectors and are already in the scaled camera frame.
    internal static float LocalShadowFocus(float near, float depth, float halfDepth, bool formation,
        ref float range, out Vector3 splits)
    {
        splits = default;
        float center = depth - near; // [Unity units]
        float span = range - near; // [Unity units]
        float back = center + 1.1f * halfDepth; // [Unity units] Include a margin for the outermost surfaces.
        if (center <= 0 || halfDepth <= 0 || back >= .75f * span) return 0;

        // Preserve the outer reach when another vehicle may be in view.
        if (!formation)
        {
            span = Mathf.Min(span, 4 * back);
            range = near + span;
        }

        // Straddle the vehicle with the second cascade. Divide the remaining
        // depth geometrically, keeping the far side of the assembly in the third.
        float padding = Mathf.Clamp(.55f * halfDepth, .1f * center, .3f * center); // [Unity units]
        float outer = Mathf.Max(back, Mathf.Sqrt((center + padding) * span)); // [Unity units]
        splits = new Vector3(center - padding, center + padding, outer) / span;
        // Return gradually to the configured splits as the camera pulls away.
        return Mathf.InverseLerp(.75f, .5f, back / span);
    }

    private void FocusLocalShadows(ref float range)
    {
        if (!Cameras.CameraTargetIsSpacecraftOrEffector || QualitySettings.shadows == ShadowQuality.Disable ||
            QualitySettings.shadowCascades != 4) return;
        var sun = Planetshine.DirectionalLight(out _);
        if (!sun || !sun.isActiveAndEnabled || sun.shadows == LightShadows.None ||
            !SpacecraftReflections.TryGetAssemblyBounds(Bodies.SpacecraftScaleReference(), out var bounds)) return;

        Vector3 forward = transform.forward;
        float depth = Vector3.Dot(bounds.center - transform.position, forward); // [Unity units]
        var axis = new Vector3(Mathf.Abs(forward.x), Mathf.Abs(forward.y), Mathf.Abs(forward.z));
        float halfDepth = Vector3.Dot(bounds.extents, axis); // [Unity units]
        // SpacecraftList also contains separately simulated panels and other attached parts.
        bool formation = SpacecraftStateUtilities.ParentSpacecraftList?.Count > 1;
        float focus = LocalShadowFocus(viewer.nearClipPlane, depth, halfDepth, formation, ref range, out var splits);
        if (focus <= 0) return;

        previousSplits = QualitySettings.shadowCascade4Split;
        previousNormalBias = sun.shadowNormalBias;
        focusedLight = sun;
        QualitySettings.shadowCascade4Split = Vector3.Lerp(previousSplits, splits, focus);
        sun.shadowNormalBias = Mathf.Lerp(previousNormalBias, Mathf.Min(previousNormalBias, .1f), focus);
    }

    private void OnPreCull()
    {
        if (activeOverride) return;
        var main = Cameras.MainCamera;
        // In no-display mode the main camera is the OpNav instrument. Its physical
        // clipping planes must survive culling, especially for normalized depth.
        bool isViewer = !DataManager.InNoDisplayMode && main && main.transform == transform;
        float scale = (float)Bodies.SpacecraftLocalViewScale;
        if (!isViewer && (!Bodies.ViewIsSpacecraftLocal || scale <= 1f)) return;

        // QualitySettings is shared. Keep nested renders from scaling the range twice.
        activeOverride = this;
        previousDistance = QualitySettings.shadowDistance;
        Vector3 eye = transform.position;
        float range = previousDistance; // [Unity units]
        if (isViewer)
        {
            viewer = main;
            previousFar = viewer.farClipPlane;
            previousNear = viewer.nearClipPlane;
            viewer.farClipPlane = ViewerFarPlane(eye, previousFar);
            if (Cameras.CameraTarget)
            {
                float distance = Vector3.Distance(eye, Cameras.CameraTarget.transform.position);
                viewer.nearClipPlane = ViewerNearPlane(previousNear, distance, viewer.farClipPlane);
                // Include the target when tracking a scaled model in the wide views.
                if (!Bodies.ViewIsSpacecraftLocal)
                    range = Mathf.Max(range, 1.5f * distance);
            }
            // With a far plane above 2^23, Unity's built-in renderer can lose
            // directional shadows during culling. Keep the full culling matrix for
            // distant objects, then restore the display projection before drawing.
            const float shadowFar = 8e6f; // [Unity units]
            if (Bodies.ViewIsLocal && viewer.farClipPlane > shadowFar && viewer.nearClipPlane < shadowFar)
            {
                drawFar = viewer.farClipPlane;
                viewer.cullingMatrix = viewer.projectionMatrix * viewer.worldToCameraMatrix;
                viewer.farClipPlane = shadowFar;
            }
            if (Bodies.ViewIsLocal)
            {
                sunlight.Release();
                planetshine.BeginView();
            }
            else sunlight.BeginView(viewer);
        }

        if (!Bodies.ViewIsSpacecraftLocal)
        {
            QualitySettings.shadowDistance = range;
            return;
        }
        range *= scale;
        foreach (var body in Bodies.CelestialBodiesList)
        {
            if (!body || !body.TryGetComponent<PlanetController>(out var planet) ||
                planet.GetRatioProjectionToTrueDistanceFromCam() >= 1) continue;

            // Stop the local shadow map before the compressed planet surface.
            var center = body.transform;
            float surface = Vector3.Distance(eye, center.position) - center.localScale.x;
            if (surface > 0) range = Mathf.Min(range, 0.95f * surface);
        }
        if (isViewer && Bodies.ViewIsLocal) FocusLocalShadows(ref range);
        if (isViewer || range > previousDistance) QualitySettings.shadowDistance = range;
    }

    private void OnPreRender()
    {
        if (viewer && drawFar > 0) viewer.farClipPlane = drawFar;
    }

    private void OnPostRender() => RestoreSettings();
    private void OnDisable()
    {
        RestoreSettings();
        sunlight.Release();
    }

    private void RestoreSettings()
    {
        if (activeOverride != this) return;
        if (viewer)
        {
            viewer.farClipPlane = previousFar;
            viewer.nearClipPlane = previousNear;
            if (drawFar > 0)
            {
                viewer.ResetCullingMatrix();
                drawFar = 0;
            }
            viewer = null;
        }
        if (focusedLight is not null)
        {
            QualitySettings.shadowCascade4Split = previousSplits;
            if (focusedLight) focusedLight.shadowNormalBias = previousNormalBias;
            focusedLight = null;
        }
        sunlight.EndView();
        planetshine.EndView();
        QualitySettings.shadowDistance = previousDistance;
        activeOverride = null;
    }
}
