// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>Show a full path or license above its control, within the startup panel.</summary>
public sealed class StartupHint : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public RectTransform popup;
    public TextMeshProUGUI content;

    public void OnPointerEnter(PointerEventData data)
    {
        if (string.IsNullOrEmpty(content.text)) return;
        popup.gameObject.SetActive(true);
        float height = content.GetPreferredValues(content.text, popup.rect.width - 20, Mathf.Infinity).y + 10;
        popup.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Min(height, 120));
    }

    public void OnPointerExit(PointerEventData data) => Hide();

    private void OnDisable() => Hide();

    private void Hide()
    {
        if (popup) popup.gameObject.SetActive(false);
    }
}
