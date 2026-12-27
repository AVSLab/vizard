// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using UnityEngine;

/// <summary>Layout in canvas units. A larger font or denser display consumes more backing pixels.</summary>
internal static class DesktopLayout
{
    internal static bool TwoRows(float width) => width < 600;

    internal static void Playback(RectTransform bar, RectTransform panels, float width)
    {
        bool compact = TwoRows(width);
        float height = compact ? 70 : 36;
        bar.sizeDelta = new Vector2(0, height);
        panels.offsetMin = new Vector2(0, height);
        if (bar.parent.Find("VizardWatermark") is RectTransform logo)
        {
            logo.SetAsFirstSibling();
            logo.anchoredPosition = new Vector2(logo.anchoredPosition.x, height + 14);
        }

        // The time readout and rate need about 400 units. Give the remaining width to the slider.
        float pauseX = compact ? width - 24 : Mathf.Min(width / 2, width - 400);
        var slider = (RectTransform)bar.Find("BarOrganizer");
        slider.anchorMin = slider.anchorMax = slider.pivot = new Vector2(0, .5f);
        slider.anchoredPosition = new Vector2(0, compact ? 17 : 0);
        slider.sizeDelta = new Vector2(pauseX * 2, 36);
        var pause = (RectTransform)bar.Find("PlaybackPauseButton");
        pause.anchorMin = pause.anchorMax = new Vector2(0, .5f);
        pause.anchoredPosition = new Vector2(pauseX, compact ? 17 : 0);

        var time = (RectTransform)bar.Find("CenterObjects/SimTimeElapsed");
        time.anchorMin = time.anchorMax = new Vector2(.5f, .5f);
        time.anchoredPosition = new Vector2((compact ? 10 : pauseX + 28) - width / 2, compact ? -17 : 0);
        time.sizeDelta = new Vector2(compact ? width - 125 : width - pauseX - 143, 36);
        var text = time.GetComponent<TMPro.TextMeshProUGUI>();
        // At high zoom, wrap at the space before the timestamp to retain fractional seconds.
        text.textWrappingMode = TMPro.TextWrappingModes.Normal;
        text.overflowMode = TMPro.TextOverflowModes.Ellipsis;

        if (bar.Find("DataRateGroup") is RectTransform rate)
            rate.anchoredPosition = new Vector2(-5, height);
        if (bar.Find("FPSDisplay") is RectTransform fps)
            fps.anchoredPosition = new Vector2(-10, height + 32);
        if (pause.Find("RangeToTargetGroup") is RectTransform range)
        {
            float center = Mathf.Clamp(width / 2, 100, Mathf.Max(100, width - 290));
            range.anchoredPosition = new Vector2(center - pauseX, width < 390 ? 58 : 25);
        }
    }

    // Convert the rendered menu edges and the scrolled row into the panel container's
    // coordinates. This accounts for canvas scale, the menu bar and different pivots.
    internal static bool PlaceBeside(RectTransform panel, RectTransform menu, RectTransform row)
    {
        var container = (RectTransform)panel.parent;
        var area = container.rect;
        float left = container.InverseTransformPoint(menu.TransformPoint(menu.rect.min)).x;
        float right = container.InverseTransformPoint(menu.TransformPoint(menu.rect.max)).x;
        float top = container.InverseTransformPoint(row.TransformPoint(row.rect.max)).y;
        float width = panel.rect.width * panel.localScale.x;
        float height = panel.rect.height * panel.localScale.y;
        bool fitsRight = right + width <= area.xMax;
        bool fitsLeft = left - width >= area.xMin;
        float x = fitsRight ? right : fitsLeft ? left - width : Mathf.Clamp(left, area.xMin, area.xMax - width);
        float y = Mathf.Clamp(top, area.yMin + height, area.yMax);
        panel.localPosition = new Vector3(x + width * panel.pivot.x,
            y - height * (1 - panel.pivot.y), panel.localPosition.z);
        return fitsRight || fitsLeft;
    }

    internal static Vector2 Constrain(Rect available, Rect panel, Vector2 position)
    {
        // Keep the upper left corner, including the close button, reachable on oversized panels.
        float left = available.xMin - panel.xMin;
        float top = available.yMax - panel.yMax;
        return new Vector2(Mathf.Clamp(position.x, left, Mathf.Max(left, available.xMax - panel.xMax)),
            Mathf.Clamp(position.y, Mathf.Min(top, available.yMin - panel.yMin), top));
    }

    internal static void KeepPanelsVisible(RectTransform container)
    {
        for (int i = 0; i < container.childCount; ++i)
        {
            var panel = container.GetChild(i) as RectTransform;
            if (panel && panel.gameObject.activeSelf) KeepVisible(panel, container);
        }
    }

    // Only a dialog that cannot fit at the chosen zoom needs a smaller local scale.
    // Restore the requested zoom as soon as the dialog fits again.
    internal static void Fit(RectTransform panel, Vector2 available)
    {
        Vector2 size = panel.rect.size;
        if (size.x <= 0 || size.y <= 0 || available.x <= 0 || available.y <= 0) return;
        float scale = Mathf.Min(1, Mathf.Min(available.x / size.x, available.y / size.y));
        panel.localScale = Vector3.one * scale;
    }

    internal static void KeepVisible(RectTransform panel, RectTransform container)
    {
        if (panel.anchorMin != panel.anchorMax) return; // Stretched layers and full-window overlays.
        if (panel.TryGetComponent<FocusPanel>(out _)) Fit(panel, container.rect.size);
        Vector3 original = panel.localPosition;
        var bounds = new Rect(panel.rect.position * panel.localScale.x, panel.rect.size * panel.localScale.x);
        Vector2 constrained = Constrain(container.rect, bounds, original);
        if ((Vector2)original != constrained)
            panel.localPosition = new Vector3(constrained.x, constrained.y, original.z);
    }
}
