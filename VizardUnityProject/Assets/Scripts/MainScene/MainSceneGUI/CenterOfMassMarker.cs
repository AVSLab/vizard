// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Screen overlay on the main GUI canvas only. No scene renderer or collider.</summary>
internal sealed class CenterOfMassMarker : Graphic
{
    private Vector2 toBody;
    // Draw the symbol and text together in a 16-unit design space, scaled to display points.
    private const float Radius = 7f;
    internal const float DiameterPoints = 14f; // [logical px]
    internal static float PixelsPerUnit(float displayScale) => DiameterPoints * displayScale / (2 * (Radius + 1));

    private static CenterOfMassMarker Create(Transform parent)
    {
        var go = new GameObject("Center of Mass", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        go.transform.SetAsFirstSibling();
        var marker = go.AddComponent<CenterOfMassMarker>();
        marker.raycastTarget = false;
        var label = new GameObject("C", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        label.transform.SetParent(go.transform, false);
        label.raycastTarget = false;
        label.text = "C";
        label.fontSize = 16;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        // Keep the letter clear of an orbit line crossing the marker horizontally.
        label.rectTransform.anchoredPosition = new Vector2(14, 10);
        label.outlineColor = Color.black;
        label.outlineWidth = 0.25f;
        return marker;
    }

    internal static void Refresh(ref CenterOfMassMarker marker)
    {
        if (VizardGUISettings.ShowCenterOfMass && VizardGUISettings.GUICanvas &&
            VizardGUISettings.GUICanvas.activeInHierarchy &&
            MainCameraUtilities.MainCamera && MainCameraUtilities.TryGetCenterOfMass(out var offset))
        {
            var target = MainCameraUtilities.CameraTarget.GetComponent<SpacecraftController>();
            var camera = MainCameraUtilities.MainCamera;
            var body = target.transform.position;
            var center = camera.WorldToScreenPoint(body + offset * target.GetDesiredSpacecraftScale());
            if (!target.GetSpriteOnLastFrame() && center.z > 0 && camera.pixelRect.Contains(center))
            {
                if (!marker) marker = Create(VizardGUISettings.GUICanvas.transform);
                if (!marker.gameObject.activeSelf) marker.gameObject.SetActive(true);
                marker.Place(center, camera.WorldToScreenPoint(body), target.inertialCoordinateAxes.activeInHierarchy);
                return;
            }
        }
        if (marker && marker.gameObject.activeSelf) marker.gameObject.SetActive(false);
    }

    private void Place(Vector3 center, Vector3 body, bool axes)
    {
        // Cancel the canvas resolution scale. Moving to another monitor only changes pixel density.
        float pixels = PixelsPerUnit(SpriteSizing.DisplayScale);
        rectTransform.localScale = Vector3.one * (pixels / canvas.scaleFactor);
        rectTransform.position = (Vector2)center;
        Vector2 delta = axes && body.z > 0 ? (Vector2)(body - center) / pixels : Vector2.zero;
        if (delta == toBody) return;
        toBody = delta;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Vector2 direction = toBody.normalized;
        Vector2 normal = Vector2.Perpendicular(direction);
        // Bound the vertex count when B is far outside the viewport.
        float distance = Mathf.Min(toBody.magnitude, 16384f); // [design units]
        for (float start = Radius + 2; start < distance; start += 8)
        {
            Vector2 a = direction * start;
            Vector2 b = direction * Mathf.Min(start + 4, distance);
            Quad(mesh, a - normal, a + normal, b + normal, b - normal, Color.black);
            Vector2 edge = normal * 0.5f;
            Quad(mesh, a - edge, a + edge, b + edge, b - edge, Color.white);
        }

        const int segments = 48;
        Vector2 prior = Vector2.right;
        for (int i = 1; i <= segments; i++)
        {
            float angle = 2 * Mathf.PI * i / segments; // [rad]
            Vector2 next = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var fill = ((i - 1) / (segments / 4)) % 2 == 0 ? Color.white : Color.black;
            Quad(mesh, Vector2.zero, prior * (Radius - 1), next * (Radius - 1), Vector2.zero, fill);
            Quad(mesh, prior * (Radius - 1), prior * Radius, next * Radius, next * (Radius - 1), Color.black);
            Quad(mesh, prior * Radius, prior * (Radius + 1), next * (Radius + 1), next * Radius, Color.white);
            prior = next;
        }
    }

    private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 tint)
    {
        int index = mesh.currentVertCount;
        mesh.AddVert(a, tint, Vector2.zero);
        mesh.AddVert(b, tint, Vector2.zero);
        mesh.AddVert(c, tint, Vector2.zero);
        mesh.AddVert(d, tint, Vector2.zero);
        mesh.AddTriangle(index, index + 1, index + 2);
        mesh.AddTriangle(index, index + 2, index + 3);
    }
}
