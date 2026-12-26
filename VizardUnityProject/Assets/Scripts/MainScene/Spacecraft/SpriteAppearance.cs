// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using UnityEngine;
using Google.Protobuf;
using Style = VizProtobufferMessage.VizMessage.Types.SpriteStyle;

/// <summary>Keep the existing sprite object, layer, picking and camera visibility rules.</summary>
internal sealed class SpriteAppearance
{
    // The shared sprite mesh is dynamically batched by Unity. Its vertex color
    // indexes a small lookup texture so styles can vary within a single draw.
    private sealed class Page
    {
        internal const int Columns = 256;
        private const int Rows = 16;
        internal readonly Material material;
        private readonly Texture2D styles;
        private readonly System.Collections.Generic.Stack<int> free = new();
        private bool dirty;

        internal Page(Shader shader)
        {
            styles = new Texture2D(Columns, 3 * Rows, TextureFormat.RGBAFloat, false, true)
            {
                filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            material.SetTexture("_Styles", styles);
            for (int i = Columns * Rows - 1; i >= 0; --i) free.Push(i);
        }

        internal bool Full => free.Count == 0;
        internal int Allocate() => free.Pop();
        internal void Release(int slot) => free.Push(slot);

        internal void Set(int slot, int shape, Style style)
        {
            int x = slot % Columns, y = slot / Columns * 3;
            styles.SetPixel(x, y, Rgba(style.FillColor));
            styles.SetPixel(x, y + 1, Rgba(style.EdgeColor));
            styles.SetPixel(x, y + 2, new Color(shape, (float)style.EdgeWidth,
                (float)style.FillBlinkHz, (float)style.EdgeBlinkHz));
            dirty = true;
        }

        internal void Flush(float time)
        {
            if (dirty)
            {
                styles.Apply(false, false);
                dirty = false;
            }
            material.SetFloat(Clock, time);
            material.SetFloat(PixelScale, SpriteSizing.DisplayScale);
        }

        internal void Dispose()
        {
            Object.Destroy(material);
            Object.Destroy(styles);
        }
    }

    private static readonly System.Collections.Generic.List<Page> pages = new();
    private static Sprite quad;
    private Page page;
    private int slot;
    private static readonly int PixelScale = Shader.PropertyToID("_PixelScale");
    private static readonly int Clock = Shader.PropertyToID("_MarkerClock");
    private const string BlinkKey = "Vizard.SpriteBlinking";
    private static bool? blinking;

    internal static bool Blinking
    {
        get => blinking ??= PlayerPrefs.GetInt(BlinkKey, 1) != 0;
        set
        {
            blinking = value;
            PlayerPrefs.SetInt(BlinkKey, value ? 1 : 0);
        }
    }

    internal static float DisplayClock => Blinking && !MessageList.PlaybackPaused ? Time.unscaledTime : -1f;

    // Set once per display frame. A negative clock means full, steady opacity.
    internal static void Tick()
    {
        if (pages.Count == 0) return;
        float time = DisplayClock;
        foreach (var entry in pages) entry.Flush(time);
    }

    internal static void Clear()
    {
        foreach (var entry in pages) entry.Dispose();
        pages.Clear();
        if (quad) Object.Destroy(quad);
        quad = null;
    }

    internal static bool Valid(Style style)
    {
        return style != null && style.FillColor.Length == 4 && style.EdgeColor.Length == 4 &&
               ValidNumber(style.EdgeWidth) && ValidNumber(style.FillBlinkHz) && ValidNumber(style.EdgeBlinkHz);
    }

    private static bool ValidNumber(double x) => x >= 0 && x <= float.MaxValue;

    internal static Style Create(Color32 fill, Color32 edge, float width, float fillHz, float edgeHz) => new()
    {
        FillColor = ByteString.CopyFrom(fill.r, fill.g, fill.b, fill.a),
        EdgeColor = ByteString.CopyFrom(edge.r, edge.g, edge.b, edge.a),
        EdgeWidth = width,
        FillBlinkHz = fillHz,
        EdgeBlinkHz = edgeHz
    };

    private static Color Rgba(ByteString c) => new Color32(c[0], c[1], c[2], c[3]);

    private readonly SpriteRenderer renderer;
    private readonly Sprite original;
    private readonly Material material;
    private readonly Color color;
    private readonly int shape;
    private Style applied;
    internal Style Applied => applied;
    internal bool IsCircle => shape == 0;
    internal float Outline => applied == null ? 0 : (float)applied.EdgeWidth;

    internal SpriteAppearance(SpriteRenderer target)
    {
        renderer = target;
        original = target.sprite;
        material = target.sharedMaterial;
        color = target.color;
        shape = original ? original.name switch
        {
            "circle_primitive" => 0,
            "square_primitive" => 1,
            "triangle_primitive" => 2,
            "star_primitive" => 3,
            _ => -1
        } : -1;
    }

    internal void Apply(Style style)
    {
        if (shape < 0 || ReferenceEquals(applied, style)) return;
        if (!Valid(style))
        {
            Restore();
            return;
        }
        if (page == null)
        {
            foreach (var entry in pages)
                if (!entry.Full) { page = entry; break; }
            if (page == null)
            {
                var shader = Resources.Load<Shader>("Materials/SpacecraftSprite");
                if (!shader || !shader.isSupported || !SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat))
                    return;
                page = new Page(shader);
                pages.Add(page);
            }
            slot = page.Allocate();
        }
        if (!quad)
        {
            // A full quad leaves room for the outside stroke, even on tight imported meshes.
            // Use the default circle's nominal diameter for all four geometric markers.
            var white = Texture2D.whiteTexture;
            const float diameter = 0.128f; // [Unity units]
            quad = Sprite.Create(white, new Rect(0, 0, white.width, white.height), Vector2.one * 0.5f,
                white.width / diameter, 0, SpriteMeshType.FullRect);
            quad.hideFlags = HideFlags.HideAndDontSave;
        }
        if (applied == null)
        {
            renderer.sharedMaterial = page.material;
            renderer.sprite = quad;
            renderer.color = new Color32((byte)(slot % Page.Columns), (byte)(slot / Page.Columns), 255, 255);
        }
        page.Set(slot, shape, style);
        applied = style;
    }

    internal void Release()
    {
        page?.Release(slot);
        page = null;
        applied = null;
    }

    internal void Restore()
    {
        if (applied == null) return;
        Release();
        renderer.sharedMaterial = material;
        renderer.sprite = original;
        renderer.color = color;
    }
}
