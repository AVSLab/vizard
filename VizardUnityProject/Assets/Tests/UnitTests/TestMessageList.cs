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
using NUnit.Framework;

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
}
#endif
