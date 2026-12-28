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
using System.IO;
using NUnit.Framework;
using UnityEngine;

/// <summary>Isolate Vizard's static playback state between Play Mode cases.</summary>
public abstract class PlaybackTestFixture
{
    protected const string BufferRecording = "bufferTestFileWithMissingFramesBufferLimit10k.bin";
    protected const long FullBufferSize = 1_000_000; // bytes, enough for either recording

    [SetUp]
    public void SetUpPlayback()
    {
        MessageList.ResetForTests();
    }

    [TearDown]
    public void TearDownPlayback()
    {
        MessageList.ResetForTests();
    }

    protected static void LoadRecording(string name, long bufferSize = 0)
    {
        string path = Path.Combine(Application.dataPath, "Tests", "TestMessageFiles", name);
        Assert.That(File.Exists(path), Is.True, $"Missing test recording: {path}");
        Assert.That(MessageList.FirstMessageBuffersReadFromFile(path, bufferSize), Is.True, path);
    }

    protected static void LoadOrbitRecording()
    {
        LoadRecording("orbitVectorMathTestFile.bin", FullBufferSize);
        Assert.AreEqual(951, MessageList.TimestepsTotal);
    }

    // Count work on the Unity thread without making tests depend on machine speed.
    protected static void AssertProfilerSamples(string marker, int expected, System.Action update)
    {
        var recorder = UnityEngine.Profiling.Recorder.Get(marker);
        Assert.IsTrue(recorder.isValid, marker);
        recorder.enabled = false;
        recorder.FilterToCurrentThread();
        try
        {
            recorder.enabled = true;
            update();
        }
        finally
        {
            recorder.enabled = false;
            recorder.CollectFromAllThreads();
        }
        Assert.AreEqual(expected, recorder.sampleBlockCount, marker);
    }
}
#endif
