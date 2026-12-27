// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using UnityEngine;

/// <summary>Backing pixels per desktop point, shared by sprites and the window UI.</summary>
internal static class DesktopDisplay
{
    internal const int MinimumWidth = 640; // [points]
    internal const int MinimumHeight = 480; // [points]
    private static int displayFrame = -1;
    private static float displayScale;

    // Query the display once per frame, including after moving the player between monitors.
    internal static float Scale
    {
        get
        {
            if (displayFrame != Time.frameCount)
            {
                displayFrame = Time.frameCount;
                displayScale = Resolve(ReadDisplayScale(), displayScale);
            }
            return displayScale;
        }
    }

    // Losing focus can temporarily remove the active window. Keep the last known scale
    // until the OS supplies the current window's scale again, including on a new display.
    internal static float Resolve(float measured, float previous) =>
        measured > 0 && float.IsFinite(measured) ? measured : previous > 0 ? previous : 1f;

    // Missing DPI must reach Resolve as an unknown measurement, even on a high-density display.
    internal static float EstimateScale(float dpi) =>
        dpi > 0 && float.IsFinite(dpi) ? Mathf.Clamp(Mathf.Round(dpi / 24f) * 0.25f, 1f, 4f) : 0f;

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
        return EstimateScale(Screen.dpi);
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

#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
    // AppKit expects the minimum content size in points, independent of backing pixels.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct WindowSize { public double width, height; }
    [System.Runtime.InteropServices.DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SetSize(System.IntPtr window, System.IntPtr selector, WindowSize size);

    internal static bool SetMinimumSize()
    {
        var window = Send(ApplicationInstance, MainWindow);
        if (window == System.IntPtr.Zero) return false;
        SetSize(window, Selector("setContentMinSize:"), new WindowSize { width = MinimumWidth, height = MinimumHeight });
        return true;
    }
#endif
}
