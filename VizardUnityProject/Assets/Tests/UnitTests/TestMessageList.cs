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
#if UNITY_INCLUDE_TESTS
using System.IO;
using NUnit.Framework;
using VizProtobufferMessage;

public class TestMessageList : PlaybackTestFixture
{
    [Test]
    public void DefaultBufferSettings()
    {
        Assert.AreEqual(10_000_000, MessageList.GetBufferLimit());
        Assert.AreEqual(10, MessageList.GetIndexSpacing());
    }

    // The recording skips every hundredth frame and repeats an initial block of frames.
    // The first message includes settings, so the first small buffer holds one fewer frame.
    [TestCase(0L, 10_000, 11, 12, TestName = "LoadSmallBuffer")]
    [TestCase(FullBufferSize, 509_663, 595, 595, TestName = "LoadEntireFileIntoBuffer")]
    public void LoadAndSeek(long bufferSize, int expectedLimit, int firstCount, int subsequentCount)
    {
        LoadRecording(BufferRecording, bufferSize);
        Assert.AreEqual(expectedLimit, MessageList.GetBufferLimit());
        Assert.AreEqual(10, MessageList.GetIndexSpacing());
        Assert.AreEqual(595, MessageList.TimestepsTotal);
        Assert.AreEqual(firstCount, MessageList.NumberOfMessagesInBuffer());
        foreach (bool spacecraft in new[] { true, false })
        {
            Assert.AreEqual(firstCount, MessageList.GetPositionHistoryBSK(spacecraft, 0).GetLength(0));
            Assert.AreEqual(firstCount, MessageList.GetVelocityHistoryBSK(spacecraft, 0).GetLength(0));
        }

        Assert.AreEqual(1, MessageList.CurrentMessage.CurrentTime.FrameNumber);
        for (int i = 0; i < MessageList.TimestepsTotal; i++)
        {
            Seek(i);
        }
        Assert.AreEqual(594, MessageList.CurrentIndex);
        Assert.AreEqual(601, MessageList.CurrentMessage.CurrentTime.FrameNumber);

        MessageList.SetNextIndex(595);
        Assert.AreEqual(0, MessageList.CurrentIndex);
        Seek(0);
        CheckJump(100, 102, subsequentCount);
        CheckJump(350, 354, subsequentCount);
        CheckJump(10, 11, subsequentCount);
    }

    private static void Seek(int index)
    {
        // Crossing a buffer boundary loads data first, then applies the requested index.
        MessageList.SetNextIndex(index);
        if (MessageList.DesiredNextIndex != -1)
        {
            MessageList.SetNextIndex(index);
        }
        Assert.AreEqual(-1, MessageList.DesiredNextIndex, $"Pending seek to {index}");
        Assert.AreEqual(index, MessageList.CurrentIndex);
    }

    private static void CheckJump(int index, int frameNumber, int count)
    {
        Seek(index);
        Assert.AreEqual(frameNumber, MessageList.CurrentMessage.CurrentTime.FrameNumber);
        Assert.AreEqual(count, MessageList.NumberOfMessagesInBuffer());
    }

    // legacyOrbit2018.bin is the first 20 complete, unmodified frames of
    // Basilisk f29815f9e6, src/tests/scenarios/scenarioBasicOrbit_UnityViz.bin.
    // The two larger fixtures shipped with Vizard 2.4.
    [TestCase("legacyOrbit2018.bin", 20, "inertial", false)]
    [TestCase(BufferRecording, 595, "Servicer", true)]
    [TestCase("orbitVectorMathTestFile.bin", 951, "Satellite", true)]
    public void HistoricalRecordingSurvivesSeekTrimAndReopen(string name, int count, string craft, bool hasSettings)
    {
        bool wasLive = DataManager.IsLiveSim;
        string clip = null;
        try
        {
            DataManager.IsLiveSim = false;
            LoadRecording(name, 1);
            Assert.AreEqual(count, MessageList.TimestepsTotal);
            Assert.AreEqual(hasSettings, MessageList.FirstMessage.Settings != null);
            Seek(17);
            Assert.AreEqual(craft, MessageList.CurrentMessage.Spacecraft[0].SpacecraftName);
            var expected = MessageList.CurrentMessage.Clone();
            if (name == BufferRecording)
            {
                var wheels = expected.Spacecraft[0].ReactionWheels;
                Assert.AreEqual(3, wheels.Count);
                CollectionAssert.AreEqual(new double[] { 1, 0, 0 }, wheels[0].SpinAxisVector);
                Assert.AreEqual(14.744917433701142, wheels[0].WheelSpeed, 1e-12); // [rad/s]
            }
            Seek(0);
            clip = MessageList.SaveMessageSubset($"historical-{System.Guid.NewGuid():N}.bin", 17, 19);
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(clip));
            Assert.AreEqual(3, MessageList.TimestepsTotal);
            var reopened = MessageList.FirstMessage;
            Assert.AreEqual(hasSettings, reopened.Settings != null);
            Assert.IsFalse(reopened.RequiresSetup);
            Assert.AreEqual(expected.CurrentTime, reopened.CurrentTime);
            Assert.AreEqual(expected.Spacecraft, reopened.Spacecraft);
            Assert.AreEqual(expected.CelestialBodies, reopened.CelestialBodies);
        }
        finally
        {
            DataManager.IsLiveSim = wasLive;
            if (clip != null) File.Delete(clip);
        }
    }

    private static void MoveSlider(int index)
    {
        // SetArchiveFraction requests the same index twice to finish any pending buffer load.
        MessageList.SetNextIndex(index, sliderMoved: true);
        MessageList.SetNextIndex(index, sliderMoved: true);
        Assert.AreEqual(index, MessageList.CurrentIndex);
    }

    [TestCase(0)]
    [TestCase(150)]
    public void SliderReusesTheSameVisibleWindow(int first)
    {
        LoadRecording(BufferRecording);
        MoveSlider(first);
        int version = MessageList.VisibleHistoryUpdateCount;
        MoveSlider(first + 3);
        MoveSlider(first + 3);
        MoveSlider(first);
        Assert.AreEqual(first, MessageList.FirstMessageIndexOfPlottedMessages);
        Assert.AreEqual(version, MessageList.VisibleHistoryUpdateCount);
    }

    [Test]
    public void SliderInvalidatesOnceForNewBufferOfSameSize()
    {
        LoadRecording(BufferRecording);
        MoveSlider(120);
        int count = MessageList.NumberOfMessagesInBuffer();
        int version = MessageList.VisibleHistoryUpdateCount;
        MoveSlider(320);
        Assert.AreEqual(count, MessageList.NumberOfMessagesInBuffer());
        Assert.AreEqual(320, MessageList.FirstMessageIndexOfPlottedMessages);
        Assert.AreEqual(version + 1, MessageList.VisibleHistoryUpdateCount);
    }

    [Test]
    public void SliderTracksBothSidesOfWrappedBuffer()
    {
        LoadRecording(BufferRecording);
        int end = MessageList.TimestepsTotal - 1;
        MoveSlider(end - 2);
        int version = MessageList.VisibleHistoryUpdateCount;
        var wrapped = MessageList.GetMessageAtIndex(0);
        Assert.NotNull(wrapped);
        MoveSlider(0);
        Assert.AreSame(wrapped, MessageList.CurrentMessage);
        Assert.AreEqual(0, MessageList.FirstMessageIndexOfPlottedMessages);
        Assert.AreEqual(version + 1, MessageList.VisibleHistoryUpdateCount);
        MoveSlider(end);
        Assert.AreEqual(end - 2, MessageList.FirstMessageIndexOfPlottedMessages);
        Assert.AreEqual(end, MessageList.LastMessageIndexOfPlottedMessages);
        Assert.AreEqual(version + 2, MessageList.VisibleHistoryUpdateCount);
    }

    [TestCase(0, 594, 0)]
    [TestCase(103, 123, 0)]
    [TestCase(0, 594, FullBufferSize)]
    [TestCase(0, 10, 0)]
    public void ExportIncludesEveryRequestedFrameWithoutMovingPlayback(int first, int last, long bufferSize)
    {
        LoadRecording(BufferRecording, bufferSize);
        int count = MessageList.NumberOfMessagesInBuffer();
        var current = MessageList.CurrentMessage;
        string filename = $"export-{System.Guid.NewGuid():N}.bin";
        string path = MessageList.SaveMessageSubset(filename, first, last);
        try
        {
            Assert.AreSame(current, MessageList.CurrentMessage);
            Assert.AreEqual(count, MessageList.NumberOfMessagesInBuffer());
            using var original = File.OpenRead(Path.Combine(UnityEngine.Application.dataPath,
                "Tests", "TestMessageFiles", BufferRecording));
            using var saved = File.OpenRead(path);
            for (int i = 0; i <= last; ++i)
            {
                var expected = VizMessage.Parser.ParseDelimitedFrom(original);
                if (i < first) continue;
                Assert.Less(saved.Position, saved.Length, $"Missing sample {i}");
                var sample = VizMessage.Parser.ParseDelimitedFrom(saved);
                Assert.AreEqual(expected.CurrentTime, sample.CurrentTime);
                Assert.AreEqual(expected.Spacecraft[0].Position, sample.Spacecraft[0].Position);
            }
            Assert.AreEqual(saved.Length, saved.Position);
        }
        finally { File.Delete(path); }
    }

    [Test]
    public void FailedBufferedExportPreservesExistingRecording()
    {
        string source = Path.GetTempFileName();
        string filename = $"export-{System.Guid.NewGuid():N}.bin";
        string saved = null;
        try
        {
            File.Copy(Path.Combine(UnityEngine.Application.dataPath, "Tests", "TestMessageFiles",
                BufferRecording), source, true);
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(source));
            saved = MessageList.SaveMessageSubset(filename, 0, 10);
            var original = File.ReadAllBytes(saved);
            File.WriteAllBytes(source, System.Array.Empty<byte>());
            Assert.Throws<EndOfStreamException>(() => MessageList.SaveMessageSubset(filename, 0, 594));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(saved));
            File.Delete(source);
            Assert.Throws<FileNotFoundException>(() => MessageList.SaveMessageSubset(filename, 0, 594));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(saved));
        }
        finally
        {
            File.Delete(source);
            if (saved != null) File.Delete(saved);
        }
    }

    [TestCase("forward")]
    [TestCase("backward")]
    [TestCase("restart")]
    [TestCase("normal")]
    [TestCase("buffered")]
    [TestCase("slider")]
    public void RealTimePlaybackRebasesAfterDiscontinuousChanges(string action)
    {
        var go = new UnityEngine.GameObject("Playback clock");
        var old = (DataManager.IsLiveSim, MessageList.PlaybackPaused);
        try
        {
            DataManager.IsLiveSim = false;
            MessageList.PlaybackPaused = action == "backward";
            if (action == "buffered" || action == "slider") LoadRecording(BufferRecording);
            else
            {
                foreach (int seconds in new[] { 0, 100, 200, 0, 10, 20, 30 }) // [s]
                    MessageList.AddLiveMessage(new VizMessage
                    {
                        CurrentTime = new VizMessage.Types.TimeStamp
                        {
                            FrameNumber = seconds + 1, SimTimeElapsed = seconds * 1e9 // [ns]
                        },
                        Settings = seconds == 0 ? new VizMessage.Types.VizSettingsPb() : null
                    });
            }
            var clock = go.AddComponent<ItsAboutTime>();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic;
            typeof(ItsAboutTime).GetField("runInRealTimeMode", flags).SetValue(clock, true);
            MessageList.SetNextIndex(action == "restart" ? 2 : 1);
            clock.SendMessage("ResetSystemAndSimStartTimes");
            if (action == "restart" || action == "normal")
            {
                // Wait a full local sample interval before advancing or wrapping.
                clock.SendMessage("RealTimePlaybackUpdate");
                Assert.AreEqual(action == "restart" ? 2 : 1, MessageList.CurrentIndex);
                typeof(ItsAboutTime).GetField("systemRestartTime", flags)
                    .SetValue(clock, System.DateTime.Now.AddSeconds(-101)); // [s]
                clock.SendMessage("RealTimePlaybackUpdate");
                int expected = action == "restart" ? 3 : 2;
                Assert.AreEqual(expected, MessageList.CurrentIndex);
                for (int i = 0; i < 3; i++) clock.SendMessage("RealTimePlaybackUpdate");
                Assert.AreEqual(expected, MessageList.CurrentIndex);
                return;
            }

            int index = action == "backward" ? 0 : action == "forward" ? 2 : 100;
            if (action == "slider") clock.SetArchiveFraction((index + 0.5f) / MessageList.TimestepsTotal);
            else clock.GoToMessage((index + 1).ToString());
            Assert.AreEqual(index, MessageList.CurrentIndex);
            Assert.AreEqual(-1, MessageList.DesiredNextIndex);
            Assert.AreEqual(action == "backward", MessageList.PlaybackPaused);
            double anchor = (double)typeof(ItsAboutTime).GetField("simRestartSeconds", flags).GetValue(clock);
            Assert.AreEqual(MessageList.CurrentMessage.CurrentTime.SimTimeElapsed / 1e9, anchor);
        }
        finally
        {
            (DataManager.IsLiveSim, MessageList.PlaybackPaused) = old;
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [TestCase(1000)]
    [TestCase(FullBufferSize)]
    public void ExportIncludesOverlayUpdatesBeforeThePlaybackWindow(long capacity)
    {
        string source = Path.GetTempFileName();
        string saved = null;
        try
        {
            using (var file = File.Create(source))
            {
                for (int i = 0; i < 200; i++)
                {
                    var sample = new VizMessage { CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = i + 1 } };
                    if (i == 0) sample.Settings = new VizMessage.Types.VizSettingsPb();
                    if (i == 0 || i == 120 || i == 180)
                        sample.QuadMaps.Add(new VizMessage.Types.QuadMap { ID = i + 1, ParentBodyName = "Earth",
                            Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 }, Color = { 1, 2, 3 } }); // [m]
                    Google.Protobuf.MessageExtensions.WriteDelimitedTo(sample, file);
                }
            }
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(source, capacity));
            saved = MessageList.SaveMessageSubset($"subset-{System.Guid.NewGuid():N}.bin", 150, 151);
            using var stream = File.OpenRead(saved);
            var first = VizMessage.Parser.ParseDelimitedFrom(stream);
            CollectionAssert.AreEquivalent(new[] { 1, 121 }, System.Linq.Enumerable.Select(first.QuadMaps, map => map.ID));
            Assert.IsEmpty(VizMessage.Parser.ParseDelimitedFrom(stream).QuadMaps);
        }
        finally
        {
            if (saved != null) File.Delete(saved);
            File.Delete(source);
        }
    }

    [TestCase(-1, 10000, 103)]
    [TestCase(0, 10000, 103)]
    [TestCase(0, 50000000, 103)]
    [TestCase(1, 10000, 1)]
    [TestCase(1, 10000, 4)]
    public void BufferedExportIndexesOnlyAcceptedSamples(int emptyBefore, int capacity, int first)
    {
        string path = Path.GetTempFileName();
        try
        {
            var src = Path.Combine(UnityEngine.Application.dataPath, "Tests", "TestMessageFiles", BufferRecording);
            using var original = File.OpenRead(src);
            using (var output = File.Create(path))
            {
                if (emptyBefore == 1)
                    Google.Protobuf.MessageExtensions.WriteDelimitedTo(VizMessage.Parser.ParseDelimitedFrom(original), output);
                if (emptyBefore >= 0) output.WriteByte(0);
                original.CopyTo(output);
            }
            original.Position = 0;
            for (int i = 0; i < first; i++) VizMessage.Parser.ParseDelimitedFrom(original);
            var expected = VizMessage.Parser.ParseDelimitedFrom(original);
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path, capacity));
            var export = MessageList.SaveMessageSubset($"subset-{System.Guid.NewGuid():N}.bin", first, first + 2);
            try
            {
                using var saved = File.OpenRead(export);
                Assert.AreEqual(expected.CurrentTime.FrameNumber, VizMessage.Parser.ParseDelimitedFrom(saved).CurrentTime.FrameNumber);
                Seek(200);
                Seek(first);
                Assert.AreEqual(expected.CurrentTime, MessageList.CurrentMessage.CurrentTime);
            }
            finally { File.Delete(export); }
        }
        finally { File.Delete(path); }
    }

    [Test]
    public void RealTimeLookaheadDoesNotEvictTheDisplayedFileBuffer()
    {
        LoadRecording(BufferRecording);
        int next = MessageList.NumberOfMessagesInBuffer();
        Seek(next - 1);
        var current = MessageList.CurrentMessage;
        double deadline = MessageList.PlaybackSecondsAt(next);
        Assert.AreSame(current, MessageList.CurrentMessage);
        Assert.AreEqual(-1, MessageList.DesiredNextIndex);
        Seek(next);
        Assert.AreEqual(MessageList.CurrentMessage.CurrentTime.SimTimeElapsed / 1e9, deadline);
    }

    [TestCase(0.25, 0)]
    [TestCase(11.5, 1)]
    [TestCase(21.5, 2)]
    public void RealTimePlaybackWaitsForNextSampleDeadline(double secondsElapsed, int expected)
    {
        var go = new UnityEngine.GameObject("Real time");
        var old = (DataManager.IsLiveSim, MessageList.PlaybackPaused);
        try
        {
            DataManager.IsLiveSim = false;
            MessageList.PlaybackPaused = false;
            foreach (int seconds in new[] { 0, 10, 20, 30 }) // [s]
                MessageList.AddLiveMessage(new VizMessage
                {
                    CurrentTime = new VizMessage.Types.TimeStamp
                    {
                        FrameNumber = seconds / 10 + 1, SimTimeElapsed = seconds * 1e9 // [ns]
                    },
                    Settings = seconds == 0 ? new VizMessage.Types.VizSettingsPb() : null
                });
            var clock = go.AddComponent<ItsAboutTime>();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic;
            typeof(ItsAboutTime).GetField("runInRealTimeMode", flags).SetValue(clock, true);
            MessageList.SetNextIndex(0);
            clock.SendMessage("ResetSystemAndSimStartTimes");
            typeof(ItsAboutTime).GetField("systemRestartTime", flags).SetValue(clock, System.DateTime.Now.AddSeconds(-secondsElapsed));
            for (int i = 0; i < 4; ++i) clock.SendMessage("RealTimePlaybackUpdate");
            Assert.AreEqual(expected, MessageList.CurrentIndex, "expected last sample due at the wall-clock deadline");
        }
        finally
        {
            (DataManager.IsLiveSim, MessageList.PlaybackPaused) = old;
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PausedSeekOnIdleStreamHoldsSelection(bool realTime)
    {
        var go = new UnityEngine.GameObject("Clock", typeof(UnityEngine.RectTransform));
        var old =
            (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage, MessageList.PlaybackPaused,
             VizardGUISettings.AssetLoadingComplete, DataManager.FirstMessageDisplayed, VizardGUISettings.StartupCount);
        try
        {
            VizardGUISettings.StartupCount = 11;
            DataManager.IsLiveSim = true;
            VizardGUISettings.AssetLoadingComplete = DataManager.FirstMessageDisplayed = true;
            MessageList.PlaybackPaused = false;
            for (int i = 0; i < 10; i++)
                MessageList.AddLiveMessage(new VizMessage {
                    CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = i + 1, SimTimeElapsed = i * 1e9 }
                });
            var clock = go.AddComponent<ItsAboutTime>();
            clock.simTimeElapsedText = clock.playbackSpeedText = go.AddComponent<TMPro.TextMeshProUGUI>();
            clock.fpsDisplay = new UnityEngine.GameObject("Disabled FPS");
            clock.fpsDisplay.transform.SetParent(go.transform);
            clock.fpsDisplay.SetActive(false);
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            typeof(ItsAboutTime).GetField("runInRealTimeMode", flags).SetValue(clock, realTime);
            clock.SendMessage("ResetSystemAndSimStartTimes");
            clock.SendMessage("FixedUpdate");
            Assert.AreEqual(9, MessageList.CurrentIndex);
            MessageList.PlaybackPaused = true;
            clock.GoToMessage("4");
            Assert.AreEqual(3, MessageList.CurrentIndex);
            clock.SendMessage("FixedUpdate");
            Assert.AreEqual(3, MessageList.CurrentIndex, "No new telemetry, user seek while paused");
        }
        finally
        {
            (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage, MessageList.PlaybackPaused,
             VizardGUISettings.AssetLoadingComplete, DataManager.FirstMessageDisplayed,
             VizardGUISettings.StartupCount) = old;
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [TestCase(100, 1)]
    [TestCase(20, 1)]
    [TestCase(10, 1)]
    [TestCase(10, 2)]
    public void RealTimePlaybackSelectsLatestDueState(int stepMs, int multiplier)
    {
        var go = new UnityEngine.GameObject("Clock", typeof(UnityEngine.RectTransform));
        var was = (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage, MessageList.PlaybackPaused);
        try
        {
            DataManager.IsLiveSim = false;
            MessageList.PlaybackPaused = false;
            for (int i = 0; i < 1500; i++)
            {
                MessageList.AddLiveMessage(new VizMessage { CurrentTime = new VizMessage.Types.TimeStamp {
                    FrameNumber = i + 1, SimTimeElapsed = i * stepMs * 1e6
                } });
            }
            var clock = go.AddComponent<ItsAboutTime>();
            clock.simTimeElapsedText = go.AddComponent<TMPro.TextMeshProUGUI>();
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var type = typeof(ItsAboutTime);
            type.GetField("runInRealTimeMode", flags).SetValue(clock, true);
            type.GetField("playbackControlMultiplier", flags).SetValue(clock, (float)multiplier);
            MessageList.SetNextIndex(0);
            clock.SendMessage("ResetSystemAndSimStartTimes");
            int calls = (int)System.Math.Round(3 / UnityEngine.Time.fixedDeltaTime);
            for (int k = 1; k <= calls; k++)
            {
                type.GetField("systemRestartTime", flags)
                    .SetValue(clock, System.DateTime.Now.AddTicks(-(long)(3e7 * k / calls) - 20000));
                clock.SendMessage("RealTimePlaybackUpdate");
            }
            clock.SendMessage("UpdateMissionDateTimeDisplay");
            double state = MessageList.CurrentMessage.CurrentTime.SimTimeElapsed / 1e9;
            Assert.AreEqual(
                3.0 * multiplier, state, stepMs * 0.001 + 0.000001,
                $"After {calls} FixedUpdates at {multiplier}x. {clock.simTimeElapsedText.text}. Selected state in s");
        }
        finally
        {
            (DataManager.IsLiveSim, DataManager.DisplayMostRecentMessage, MessageList.PlaybackPaused) = was;
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void JumpCanReplacePendingBufferAdvance(bool pending)
    {
        LoadRecording(BufferRecording);
        int next = MessageList.NumberOfMessagesInBuffer();
        Seek(next - 1);
        MessageList.SetNextIndex(next);
        Assert.AreEqual(next, MessageList.DesiredNextIndex);
        if (!pending) MessageList.SetNextIndex(next);
        var go = new UnityEngine.GameObject("Playback", typeof(UnityEngine.RectTransform));
        try
        {
            var component = go.AddComponent<ItsAboutTime>();
            component.GoToMessage("201");
            Assert.IsFalse(MessageList.InBufferLoad);
            Assert.AreEqual(200, MessageList.CurrentIndex);
            MessageList.SetNextIndex(201);
            Assert.AreEqual(201, MessageList.CurrentIndex);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void FailedSeekLeavesTheDisplayedBufferUsable()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.Copy(Path.Combine(UnityEngine.Application.dataPath, "Tests", "TestMessageFiles", BufferRecording),
                      path, true);
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path, 1));
            var current = MessageList.CurrentMessage;
            int count = MessageList.NumberOfMessagesInBuffer();
            File.Delete(path);
            Assert.Throws<FileNotFoundException>(() => MessageList.SetNextIndex(count));
            Assert.IsFalse(MessageList.InBufferLoad);
            Assert.AreEqual(-1, MessageList.DesiredNextIndex);
            Assert.AreSame(current, MessageList.CurrentMessage);
            Seek(1);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestCase(1, 1)]
    [TestCase(1, 1000)]
    [TestCase(1, 10000000)]
    [TestCase(20, 1)]
    public void RealTimePlaybackCrossesSeveralDueBuffers(int stepMs, int buffer)
    {
        var go = new UnityEngine.GameObject("Clock", typeof(UnityEngine.RectTransform));
        bool old = DataManager.IsLiveSim;
        string path = Path.GetTempFileName();
        try
        {
            DataManager.IsLiveSim = false;
            using (var output = File.Create(path))
            {
                for (int i = 0; i < 3500; i++)
                {
                    var frame = new VizMessage {
                        CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = i + 1,
                                                                       SimTimeElapsed = i * stepMs * 1e6 },
                        Settings = i == 0 ? new VizMessage.Types.VizSettingsPb { MessageBufferSize = buffer } : null
                    };
                    frame.Spacecraft.Add(new VizMessage.Types.Spacecraft { SpacecraftName = "Vehicle",
                                                                           Position = { 7000000, 100, 10 },
                                                                           Velocity = { 3, 7500, 1 },
                                                                           Rotation = { 0, 0, 0 } });
                    Google.Protobuf.MessageExtensions.WriteDelimitedTo(frame, output);
                }
            }
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path));
            var clock = go.AddComponent<ItsAboutTime>();
            var type = typeof(ItsAboutTime);
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            type.GetField("runInRealTimeMode", flags).SetValue(clock, true);
            type.GetField("playbackControlMultiplier", flags).SetValue(clock, 1f);
            clock.SendMessage("ResetSystemAndSimStartTimes");
            for (int i = 1; i <= 150; i++)
            {
                type.GetField("systemRestartTime", flags)
                    .SetValue(clock, System.DateTime.Now.AddTicks(-200000L * i));
                clock.SendMessage("RealTimePlaybackUpdate");
            }
            Assert.AreEqual(3.0, MessageList.CurrentMessage.CurrentTime.SimTimeElapsed / 1e9, 0.05,
                            "State after 150 ticks [s]");
        }
        finally
        {
            File.Delete(path);
            DataManager.IsLiveSim = old;
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [TestCase(1)]
    [TestCase(12)]
    public void SkipEmptyRecordsThroughoutFile(int index)
    {
        string path = Path.GetTempFileName();
        try
        {
            using (var output = File.Create(path))
            {
                for (int i = 0; i < 50; i++)
                {
                    if (i == index) output.WriteByte(0);
                    var frame =
                        new VizMessage { CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = i + 1,
                                                                                        SimTimeElapsed = i * 1e9 },
                                         Settings = i == 0 ? new VizMessage.Types.VizSettingsPb() : null };
                    Google.Protobuf.MessageExtensions.WriteDelimitedTo(frame, output);
                }
            }
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path, 1));
            Seek(index);
            Assert.AreEqual(index, MessageList.PlaybackSecondsAt(index), 1e-6);
            Assert.AreEqual(50, MessageList.TimestepsTotal);
            var export = MessageList.SaveMessageSubset($"records-{System.Guid.NewGuid():N}.bin", index - 1, index + 1);
            try
            {
                using var input = File.OpenRead(export);
                for (int i = index - 1; i <= index + 1; i++)
                    Assert.AreEqual(i + 1, VizMessage.Parser.ParseDelimitedFrom(input).CurrentTime.FrameNumber);
            }
            finally { File.Delete(export); }
        }
        finally
        {
            File.Delete(path);
        }
    }
}
#endif
