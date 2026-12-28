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
#if UNITY_INCLUDE_TESTS
using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

public class MacPlaybackFileDialogTests
{
    private string folder;

    [SetUp]
    public void SetUp()
    {
        folder = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
    }

    [TearDown]
    public void TearDown()
    {
        Directory.Delete(folder, true);
    }

    private static string UnexpectedDialog(string path)
    {
        throw new AssertionException($"Unexpected dialog for '{path}'.");
    }

    [TestCase("Misión β.bin")]
    [TestCase("Orbit.BIN")]
    public void ExistingRecordingReachesTheNativePanelWithItsFilename(string name)
    {
        string recording = Path.Combine(folder, name);
        File.WriteAllText(recording, "");
        string other = Path.Combine(folder, "second.bin");

        bool chosen = MacPlaybackFileDialog.TryOpen(recording, initial =>
        {
            Assert.AreEqual(recording, initial);
            return other;
        }, _ => throw new AssertionException("The standard browser strips the filename."), out string selection);

        Assert.IsTrue(chosen);
        Assert.AreEqual(other, selection);
    }

    [TestCase(null)]
    [TestCase("")]
    public void CancelDoesNotReopenOrForgetTheRecording(string cancelled)
    {
        string recording = Path.Combine(folder, "previous.bin");
        File.WriteAllText(recording, "");
        string current = recording;
        if (MacPlaybackFileDialog.TryOpen(current, _ => cancelled, UnexpectedDialog, out string selection))
            current = selection;

        Assert.AreEqual(recording, current);
        Assert.IsTrue(MacPlaybackFileDialog.TryOpen(current, path => path, UnexpectedDialog, out selection));
        Assert.AreEqual(recording, selection);
    }

    [TestCase("missing.bin", false)]
    [TestCase("texture.png", true)]
    [TestCase("model.obj", true)]
    [TestCase("", false)]
    public void OnlyExistingRecordingsCanBePreselected(string name, bool createFile)
    {
        string last = name.Length == 0 ? folder : Path.Combine(folder, name);
        if (createFile) File.WriteAllText(last, "");
        string recording = Path.Combine(folder, "chosen.bin");

        bool chosen = MacPlaybackFileDialog.TryOpen(last, UnexpectedDialog, directory =>
        {
            Assert.AreEqual(folder, directory);
            return recording;
        }, out string selection);

        Assert.IsTrue(chosen);
        Assert.AreEqual(recording, selection);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("removed")]
    public void NoUsableHistoryKeepsTheDefaultFolder(string last)
    {
        if (last == "removed") last = Path.Combine(folder, "removed", "orbit.bin");
        Assert.IsFalse(MacPlaybackFileDialog.TryOpen(last, UnexpectedDialog, directory =>
        {
            Assert.AreEqual(string.Empty, directory);
            return "";
        }, out _));
    }
}
#endif
