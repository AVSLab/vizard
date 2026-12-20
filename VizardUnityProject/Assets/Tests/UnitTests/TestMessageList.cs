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
}
#endif
