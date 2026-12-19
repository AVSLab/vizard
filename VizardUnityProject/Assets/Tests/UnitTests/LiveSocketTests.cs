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
using System.Collections.Generic;
using NetMQ;
using NetMQ.Sockets;
using NUnit.Framework;

/// <summary>Exercise the listener loops without measuring CPU usage or depending on scheduler timing.</summary>
public class LiveSocketTests
{
    // NetMQ passes the timeout to these interfaces before receiving or sending the first frame.
    private sealed class Peer : IReceivingSocket, IOutgoingSocket
    {
        internal Action Stop;
        internal bool MessageAtShutdown;
        internal readonly List<TimeSpan> Reads = new List<TimeSpan>();
        internal readonly List<TimeSpan> Writes = new List<TimeSpan>();

        public bool TryReceive(ref Msg msg, TimeSpan timeout)
        {
            Reads.Add(timeout);
            switch (Reads.Count)
            {
                case 1:
                    return false; // Idle interval.
                case 2:
                    msg.InitGC(new byte[] { 42 }, 1);
                    return true;
                case 3:
                    Stop();
                    if (!MessageAtShutdown) return false;
                    // Traffic can wake a receive while the main thread is joining the listener.
                    msg.InitGC(new byte[] { 43 }, 1);
                    return true;
                default:
                    throw new InvalidOperationException("Listener continued after Stop.");
            }
        }

        public bool TrySend(ref Msg msg, TimeSpan timeout, bool more)
        {
            Writes.Add(timeout);
            Assert.IsFalse(more);
            Assert.AreEqual(42, msg[0]);
            Assert.LessOrEqual(Writes.Count, 2);
            return Writes.Count == 2; // The first attempt timed out.
        }
    }

    private static void CheckWaits(List<TimeSpan> waits, int expected)
    {
        Assert.AreEqual(expected, waits.Count);
        foreach (TimeSpan wait in waits)
        {
            Assert.GreaterOrEqual(wait.TotalMilliseconds, 1, "A zero timeout busy-polls the socket.");
            Assert.LessOrEqual(wait.TotalMilliseconds, 100, "An idle listener must check for shutdown promptly.");
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BroadcastWaitsWhileIdleAndDeliversTheNextMessageOnce(bool messageAtShutdown)
    {
        var messages = new List<NetMQMessage>();
        var subscriber = new SubSocket(messages.Add, "", new List<string>());
        var peer = new Peer { Stop = subscriber.Stop, MessageAtShutdown = messageAtShutdown };
        subscriber.ProcessBroadcasts(peer);

        Assert.AreEqual(1, messages.Count);
        Assert.AreEqual(42, messages[0][0].Buffer[0]);
        CheckWaits(peer.Reads, 3);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DirectCommWaitsWhileIdleAndRetriesOnlyTheReply(bool messageAtShutdown)
    {
        int callbacks = 0;
        var server = new ResSocket("", message =>
        {
            ++callbacks;
            return message;
        });
        var peer = new Peer { Stop = server.Stop, MessageAtShutdown = messageAtShutdown };
        server.ProcessRequests(peer, peer);

        Assert.AreEqual(1, callbacks);
        CheckWaits(peer.Reads, 3);
        CheckWaits(peer.Writes, 2);
    }

    [Test]
    public void DirectCommAnswersSuccessiveRequestsAndStopsWhileIdle()
    {
        AsyncIO.ForceDotNet.Force();
        string address = "inproc://live-test-" + Guid.NewGuid();
        var server = new ResSocket(address, message => message);
        Assert.IsTrue(server.Start());
        try
        {
            using var client = new RequestSocket();
            client.Connect(address);
            var timeout = TimeSpan.FromSeconds(5);
            foreach (string payload in new[] { "PING", "next" })
            {
                Assert.IsTrue(client.TrySendFrame(timeout, payload));
                Assert.IsTrue(client.TryReceiveFrameString(timeout, out string response));
                Assert.AreEqual(payload, response);
            }
        }
        finally
        {
            server.Stop();
            NetMQConfig.Cleanup();
        }
    }
}
#endif
