/*
 ISC License

 Copyright (c) 2025, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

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
using Unity.Profiling;
using TMPro;
/// <summary>
/// Forces text label to track onscreen object's location 
/// </summary>
[DefaultExecutionOrder(100)] // Project after spacecraft and station updates.
public class ObjectLabel : MonoBehaviour
{
	public Transform targetTransform;
	public Vector2 screenOffset;
	public Camera cameraToUse;
	public bool updatePosition = true;
	internal SpacecraftController spacecraft;
	private RectTransform mainCanvasRect;
	private RectTransform labelRect;
	private TextMeshProUGUI labelText;
	private static readonly ProfilerMarker MoveMarker = new ProfilerMarker("Vizard.MoveLabel");
	private static readonly ProfilerMarker VisibilityMarker = new ProfilerMarker("Vizard.SetLabelVisibility");

	private void Start()
	{
		cameraToUse = Camera.main;
		mainCanvasRect = VizardGUISettings.GUICanvas.GetComponent<RectTransform>();
		labelRect = GetComponent<RectTransform>();
	}

	public void InitializeLabel(string displayText, Transform target, Vector2 offset, int alignment = 1){
		labelText = GetComponent<TextMeshProUGUI>();
		labelText.text = displayText;
		labelText.fontSize = LabelMaker.FontSize;
		targetTransform = target;
		screenOffset = offset;

		if (alignment  == 0){
			labelText.alignment = TextAlignmentOptions.MidlineLeft;
		}else if (alignment  == 2){
			labelText.alignment = TextAlignmentOptions.MidlineRight;
		}
	}

	private Color32 statusColor;
	private bool dynamicText;

	internal void BindDynamic(Transform target, SpacecraftController owner, Vector2 offset)
	{
		targetTransform = target;
		spacecraft = owner;
		screenOffset = offset;
		// Wait for this target's first projection before drawing a recycled view.
		labelText.enabled = false;
		if (dynamicText) return;
		dynamicText = true;
		labelText.richText = false;
		labelText.parseCtrlCharacters = false;
		labelText.raycastTarget = false;
		labelText.OnPreRenderText += TintStatus;
	}

	internal void SetDynamicText(string title, string status, Color32 color)
	{
		statusColor = color;
		labelText.text = string.IsNullOrEmpty(status) ? title : title + "\n" + status;
		labelText.SetVerticesDirty(); // A color-only update leaves the string unchanged.
	}

	// Color the second line directly so telemetry is always literal text, never markup.
	private void TintStatus(TMP_TextInfo info)
	{
		if (info.lineCount < 2) return;
		for (int i = info.lineInfo[1].firstCharacterIndex; i < info.characterCount; i++)
		{
			var glyph = info.characterInfo[i];
			if (!glyph.isVisible) continue;
			var colors = info.meshInfo[glyph.materialReferenceIndex].colors32;
			for (int j = 0; j < 4; j++) colors[glyph.vertexIndex + j] = statusColor;
		}
	}

	private void Update()
	{
		if (!updatePosition) return;
		// The location manager has already tested the marker's visibility.
		if (dynamicText && !spacecraft && !labelText.enabled) labelText.enabled = true;

#if VIZARD_OPENXR
		if (spacecraft && !UpdateVisibility(true)) return;
		Vector2 screen = RectTransformUtility.WorldToScreenPoint(cameraToUse, targetTransform.position);
		RectTransformUtility.ScreenPointToLocalPointInRectangle(mainCanvasRect, screen, cameraToUse, out var local);
		var position = new Vector3(local.x, local.y, 1f);
		if (!labelRect.localPosition.Equals(position)) labelRect.localPosition = position;
#else
		Vector3 screen = cameraToUse.WorldToScreenPoint(targetTransform.position);
		Vector2 anchor = new Vector2(screen.x, screen.y) + screenOffset;
		// The label layer can compensate for an independent menu and panel zoom.
		float scale = labelRect.lossyScale.x;
		if (spacecraft)
		{
			// Axis and sensor labels have their own anchors on the same spacecraft.
			if (dynamicText && screen.z > 0 && targetTransform == spacecraft.transform)
				anchor.y = spacecraft.ModelNameY(cameraToUse, screen.y, screenOffset.y);
			bool inView = screen.z > 0 && OverlapsView(anchor, scale);
			if (!UpdateVisibility(inView)) return;
		}
		else if (screen.z <= 0)
		{
			// Other label types manage their own visibility.
			anchor = mainCanvasRect.rect.position + new Vector2(100, 100);
		}

		Vector2 position = (1 / scale) * anchor;
		if (labelRect.anchoredPosition.Equals(position)) return;
		using (MoveMarker.Auto()) labelRect.anchoredPosition = position;
#endif
	}

#if !VIZARD_OPENXR
	private bool OverlapsView(Vector2 anchor, float scale)
	{
		Rect view = cameraToUse.pixelRect;
		if (view.Contains(anchor)) return true;

		// Floating labels have a zero-size RectTransform. Allow for overflowing text
		// on either side of the anchor so labels crossing a screen edge stay visible.
		float width = labelText.preferredWidth * scale;
		if (anchor.x + width < view.xMin || anchor.x - width > view.xMax) return false;
		float height = labelText.preferredHeight * scale;
		return anchor.y + height >= view.yMin && anchor.y - height <= view.yMax;
	}
#endif

	private bool UpdateVisibility(bool inView)
	{
		bool visible = inView && spacecraft.LabelsVisible();
		if (labelText.enabled != visible)
		{
			using (VisibilityMarker.Auto()) labelText.enabled = visible;
		}
		return visible;
	}
}
