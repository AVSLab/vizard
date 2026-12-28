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
#if (USE_NATIVE_FILE_BROWSER && UNITY_STANDALONE_OSX && !UNITY_EDITOR) || UNITY_INCLUDE_TESTS
using System;
using System.IO;
using System.Runtime.InteropServices;

/// <summary>Restore the last playback selection in the native macOS Open panel.</summary>
internal static class MacPlaybackFileDialog
{
#if USE_NATIVE_FILE_BROWSER && UNITY_STANDALONE_OSX && !UNITY_EDITOR
    // Crosstales 2024 strips the filename from the directory argument and ignores
    // defaultName on macOS. The native panel accepts the full path, including the filename.
    [DllImport("FileBrowser")]
    private static extern IntPtr DialogOpenFilePanel(string title, string directory, string filter,
        [MarshalAs(UnmanagedType.I1)] bool multiselect);

    internal static bool TryOpen(string title, out string selection)
    {
        // The native filter format is "label;extensions".
        return TryOpen(DataManager.LastDirectory,
            file => Marshal.PtrToStringUTF8(DialogOpenFilePanel(title, file, "bin;bin", false)),
            directory => Crosstales.FB.FileBrowser.Instance.OpenSingleFile(title, directory, string.Empty, "bin"),
            out selection);
    }
#endif

    internal static bool TryOpen(string lastPath, Func<string, string> openWithSelection,
        Func<string, string> openInDirectory, out string selection)
    {
        // LastDirectory can also contain a model or texture path.
        if (File.Exists(lastPath) &&
            string.Equals(Path.GetExtension(lastPath), ".bin", StringComparison.OrdinalIgnoreCase))
        {
            selection = openWithSelection(Path.GetFullPath(lastPath));
        }
        else
        {
            string directory = lastPath;
            if (!string.IsNullOrEmpty(lastPath) && !Directory.Exists(lastPath))
                directory = Path.GetDirectoryName(lastPath);
            selection = openInDirectory(Directory.Exists(directory) ? directory : string.Empty);
        }

        return !string.IsNullOrEmpty(selection);
    }
}
#endif
