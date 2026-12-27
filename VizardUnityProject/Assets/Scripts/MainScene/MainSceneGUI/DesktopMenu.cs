// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Move the existing menu buttons and their actions into More as space runs out.</summary>
internal sealed class DesktopMenu
{
    private const float Row = 25;
    private const float MoreWidth = 72;
    private const float ListWidth = 140;
    private readonly RectTransform[] items;
    private readonly float[] widths;
    private readonly RectTransform more, list;
    private readonly TMP_Dropdown skybox;
    private readonly ClosePanelOnExit overflowExit;
    private ScrollRect open;
    private RectTransform thumb;
    private RectTransform submenu, sourceRow;
    private Vector2 size;

    internal DesktopMenu(RectTransform bar)
    {
        // The old horizontal layout reserves 120 units even for short titles like File.
        bar.GetComponent<HorizontalLayoutGroup>().enabled = false;
        items = new RectTransform[bar.childCount];
        widths = new float[items.Length];
        for (int i = 0; i < items.Length; ++i)
        {
            var item = items[i] = (RectTransform)bar.GetChild(i);
            if (item.TryGetComponent<TMP_Dropdown>(out var dropdown))
            {
                skybox = dropdown;
                widths[i] = item.sizeDelta.x; // Leave space for the skybox selector and its arrow.
                continue;
            }
            var caption = item.GetComponentInChildren<TextMeshProUGUI>(true);
            widths[i] = Mathf.Ceil(caption.preferredWidth) + 26;
            var panel = item.GetComponentInChildren<ClosePanelOnExit>(true);
            if (!panel) continue;
            var scroll = CreateViewport(item, (RectTransform)panel.transform);
            var indicator = Box("Scroll indicator", scroll.viewport);
            indicator.anchorMin = indicator.anchorMax = indicator.pivot = Vector2.one;
            var handle = indicator.gameObject.AddComponent<Image>();
            handle.color = new Color32(225, 227, 239, 190);
            handle.raycastTarget = false;
            indicator.gameObject.SetActive(false);
            item.GetComponent<Button>().onClick.AddListener(() =>
            {
                if (item.parent == bar) list.gameObject.SetActive(false);
                CloseMenu();
                if (!panel.gameObject.activeSelf) return;
                open = scroll;
                thumb = indicator;
                thumb.SetAsLastSibling();
                bar.SetAsLastSibling();
                // Account for entries added by a particular scenario.
                LayoutRebuilder.ForceRebuildLayoutImmediate(open.content);
                float preferred = LayoutUtility.GetPreferredHeight(open.content);
                if (preferred > open.content.rect.height)
                    open.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, preferred);
            });
        }

        var first = items[0].GetComponent<Button>();
        more = Box("More", bar);
        var image = more.gameObject.AddComponent<Image>();
        image.sprite = first.image.sprite;
        image.type = first.image.type;
        image.color = first.image.color;
        var button = more.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.colors = first.colors;
        var title = Object.Instantiate(first.GetComponentInChildren<TextMeshProUGUI>(true), more);
        title.text = "More…";
        list = Box("Overflow", more);
        list.gameObject.AddComponent<Image>().color = new Color32(40, 41, 49, 245);
        overflowExit = list.gameObject.AddComponent<ClosePanelOnExit>();
        list.gameObject.SetActive(false);
        button.onClick.AddListener(() =>
        {
            CloseMenu();
            bar.SetAsLastSibling();
            list.gameObject.SetActive(!list.gameObject.activeSelf);
        });
    }

    private static RectTransform Box(string name, RectTransform parent)
    {
        var box = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        box.gameObject.layer = parent.gameObject.layer;
        box.SetParent(parent, false);
        box.anchorMin = box.anchorMax = box.pivot = Vector2.up;
        return box;
    }

    private static ScrollRect CreateViewport(RectTransform item, RectTransform panel)
    {
        // Leave all menu content, event bindings and dynamically added entries intact.
        var viewport = Box("Menu viewport", item);
        viewport.gameObject.AddComponent<RectMask2D>();
        var scroll = viewport.gameObject.AddComponent<ScrollRect>();
        panel.SetParent(viewport, false);
        panel.anchoredPosition = Vector2.zero;
        scroll.content = panel;
        scroll.viewport = viewport;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 24;
        scroll.enabled = false;
        return scroll;
    }

    internal static int VisibleCount(float width, float[] entries)
    {
        float total = 0;
        foreach (float entry in entries) total += entry;
        if (total <= width) return entries.Length;
        int count = 0;
        float used = MoreWidth;
        while (count < entries.Length && used + entries[count] <= width)
            used += entries[count++];
        return count;
    }

    internal void Resize(Vector2 available)
    {
        size = available;
        int visible = VisibleCount(size.x, widths);
        list.gameObject.SetActive(false);
        float x = 0;
        for (int i = 0; i < items.Length; ++i)
        {
            var item = items[i];
            bool onBar = i < visible;
            var parent = onBar ? (RectTransform)more.parent : list;
            if (item.parent != parent) item.SetParent(parent, false);
            item.SetSiblingIndex(onBar ? i : i - visible);
            item.anchorMin = item.anchorMax = item.pivot = Vector2.up;
            item.sizeDelta = new Vector2(onBar ? widths[i] : ListWidth, Row);
            item.anchoredPosition = onBar ? new Vector2(x, 0) : new Vector2(0, -(i - visible) * Row);
            if (onBar) x += widths[i];
        }
        more.SetAsLastSibling();
        more.gameObject.SetActive(visible < items.Length);
        more.anchoredPosition = new Vector2(x, 0);
        more.sizeDelta = new Vector2(MoreWidth, Row);
        list.sizeDelta = new Vector2(ListWidth, Row * (items.Length - visible));
        list.anchoredPosition = new Vector2(Mathf.Min(0, size.x - x - ListWidth), -Row);
    }

    private void CloseMenu()
    {
        if (!open) return;
        open.content.gameObject.SetActive(false);
        open.StopMovement();
        open.enabled = false;
        open.content.anchoredPosition = Vector2.zero;
        thumb.gameObject.SetActive(false);
        open = null;
        submenu = sourceRow = null;
    }

    internal void PanelOpened(RectTransform panel, RectTransform selected)
    {
        if (!open || !selected || selected == open.content || !selected.IsChildOf(open.content)) return;
        // Only side menus and small selection panels follow their source row.
        // Centered dialogs and independent tools retain their own positions.
        if (panel.anchorMin != Vector2.up || panel.anchorMax != Vector2.up) return;
        var transient = panel.GetComponent<ClosePanelOnExit>();
        if (!transient && !panel.TryGetComponent<SubpanelMethods>(out _) &&
            !panel.TryGetComponent<LabelPanelMethods>(out _)) return;

        // The frame selector is a small arrow nested inside a toggle row.
        while (selected.parent != open.content)
            selected = (RectTransform)selected.parent;
        sourceRow = selected;
        submenu = panel;
        if (!DesktopLayout.PlaceBeside(panel, open.viewport, selected))
        {
            // Two menus cannot fit side by side. Leave the new selection in front.
            CloseMenu();
            list.gameObject.SetActive(false);
            return;
        }
        open.content.GetComponent<ClosePanelOnExit>().SetSubmenu(transient);
    }

    internal void UpdateOpenMenu()
    {
        // TMP installs a full-window click blocker while its options are open.
        // That blocker sends a pointer exit to More before a choice can be made.
        bool choosing = skybox && skybox.transform.parent == list && skybox.IsExpanded;
        if (choosing) overflowExit.enabled = false;
        else if (!overflowExit.enabled)
        {
            overflowExit.enabled = true;
            list.gameObject.SetActive(false);
        }

        if (!open) return;
        if (!open.content.gameObject.activeInHierarchy)
        {
            CloseMenu();
            return;
        }

        var item = (RectTransform)open.viewport.parent;
        var content = open.content.rect.size;
        bool nested = item.parent == list;
        float x = nested ? more.anchoredPosition.x + list.anchoredPosition.x : item.anchoredPosition.x;
        float itemTop = nested ? Row - item.anchoredPosition.y : 0;
        float width = Mathf.Min(size.x, content.x);
        float height = Mathf.Min(Mathf.Max(1, size.y - Row), content.y);
        float left = Mathf.Clamp(nested ? x - width : x, 0, size.x - width);
        float top = Mathf.Min(nested ? itemTop : Row, size.y - height);
        open.viewport.sizeDelta = new Vector2(width, height);
        open.viewport.anchoredPosition = new Vector2(left - x, itemTop - top);

        open.enabled = height < content.y;
        thumb.gameObject.SetActive(open.enabled);
        if (open.enabled)
        {
            float ratio = height / content.y;
            thumb.sizeDelta = new Vector2(3, height * ratio);
            thumb.anchoredPosition = new Vector2(0, -open.content.anchoredPosition.y * ratio);
        }
        else open.content.anchoredPosition = Vector2.zero;
        if (submenu && submenu.gameObject.activeSelf && sourceRow)
            DesktopLayout.PlaceBeside(submenu, open.viewport, sourceRow);
    }
}
