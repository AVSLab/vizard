// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using UnityEngine;

/// <summary>Spacecraft diameters are measured in display points, independent of camera zoom.</summary>
internal static class SpriteSizing
{
    internal const int DefaultSize = 5;
    internal const int MaxSize = 20;
    internal const float PointsPerStep = 3f; // [logical px]
    private static int displayFrame = -1;
    private static float displayScale;

    internal static bool Valid(int size) => size >= 1 && size <= MaxSize;

    internal static int Resolve(int preferred, int scripted) =>
        Valid(scripted) ? scripted : Valid(preferred) ? preferred : DefaultSize;

    // Query the display once per frame, including after moving the player between monitors.
    internal static float DisplayScale
    {
        get
        {
            if (displayFrame != Time.frameCount)
            {
                displayFrame = Time.frameCount;
                displayScale = ResolveDisplayScale(ReadDisplayScale(), displayScale);
            }
            return displayScale;
        }
    }

    // Losing focus can temporarily remove the active window. Keep the last known scale
    // until the OS supplies the current window's scale again, including on a new display.
    internal static float ResolveDisplayScale(float measured, float previous) =>
        measured > 0 && float.IsFinite(measured) ? measured : previous > 0 ? previous : 1f;

    private static float ReadDisplayScale()
    {
        // An offscreen render target has no window backing scale. DPI from the
        // machine running the job must not affect an exported recording.
        if (Application.isBatchMode) return 1f;
#if UNITY_EDITOR
        return UnityEditor.EditorGUIUtility.pixelsPerPoint;
#elif UNITY_STANDALONE_OSX
        // Retina uses backing pixels per window point, independent of a monitor's physical DPI.
        var window = Send(ApplicationInstance, MainWindow);
        // A player launched in the background may never have had a main window.
        if (window == System.IntPtr.Zero && displayScale == 0)
            window = Send(GetClass("NSScreen"), Selector("mainScreen"));
        return window == System.IntPtr.Zero ? 0f : (float)WindowScale(window, BackingScale);
#elif UNITY_STANDALONE_WIN
        var window = GetActiveWindow();
        if (window != System.IntPtr.Zero) return GetDpiForWindow(window) / 96f;
        return displayScale == 0 ? GetDpiForSystem() / 96f : 0f;
#else
        // Other platforms may only report approximate DPI, or zero when unavailable.
        return Mathf.Clamp(Mathf.Round(Screen.dpi / 24f) * 0.25f, 1f, 4f);
#endif
    }

#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
    private static readonly System.IntPtr ApplicationInstance = Send(GetClass("NSApplication"), Selector("sharedApplication"));
    private static readonly System.IntPtr MainWindow = Selector("mainWindow");
    private static readonly System.IntPtr BackingScale = Selector("backingScaleFactor");
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [System.Runtime.InteropServices.DllImport(ObjC, EntryPoint = "objc_getClass")]
    private static extern System.IntPtr GetClass(string name);
    [System.Runtime.InteropServices.DllImport(ObjC, EntryPoint = "sel_registerName")]
    private static extern System.IntPtr Selector(string name);
    [System.Runtime.InteropServices.DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern System.IntPtr Send(System.IntPtr receiver, System.IntPtr selector);
    [System.Runtime.InteropServices.DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern double WindowScale(System.IntPtr receiver, System.IntPtr selector);
#elif UNITY_STANDALONE_WIN && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern System.IntPtr GetActiveWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(System.IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();
#endif

    // Use view depth, not radial distance, so a marker keeps its size near screen edges.
    internal static float WorldScale(Camera camera, Vector3 center, float spriteSpan, float pixels)
    {
        if (!camera || spriteSpan <= 0 || camera.pixelHeight <= 0) return 0;
        float depth = camera.orthographic ? 1f : Mathf.Abs(camera.transform.InverseTransformPoint(center).z);
        float projection = Mathf.Abs(camera.projectionMatrix.m11);
        return 2f * depth * pixels / (camera.pixelHeight * Mathf.Max(projection, 1e-6f) * spriteSpan);
    }
}
