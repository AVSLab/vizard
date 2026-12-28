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
using System.Collections.Concurrent;
using System.Collections.Generic;
using NetMQ;
using NetMQ.Sockets;
using NUnit.Framework;

/// <summary>Exercise the real broadcast listener against a local NetMQ publisher.</summary>
public class SubSocketTests
{
    private const string Loopback = "tcp://127.0.0.1";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [TearDown]
    public void TearDown()
    {
        // Release NetMQ's worker threads after both sockets have been disposed.
        NetMQConfig.Cleanup();
    }

    [TestCase("")]
    [TestCase("SIM_UPDATE")]
    [TestCase("SYNC_SETTINGS")]
    [TestCase("CUSTOM")]
    public void BroadcastRestartKeepsOneSubscriptionPerTopic(string existingTopic)
    {
        AsyncIO.ForceDotNet.Force();
        bool wasReceiveOnly = DataManager.SocketIsReceiveOnly;
        var host = new UnityEngine.GameObject("Broadcast restart test");
        try
        {
            DataManager.SocketIsReceiveOnly = true;
            var controller = host.AddComponent<DirectCommunicationController>();
            controller.enabled = false;
            if (existingTopic.Length > 0)
                controller.messageSubscriptions.Add(existingTopic);

            var expected = new List<string> { "SIM_UPDATE", "SYNC_SETTINGS" };
            if (existingTopic == "CUSTOM")
                expected.Add(existingTopic);

            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool started = false;
                try
                {
                    // Dispose the publisher before StopSocket cleans up the NetMQ context.
                    using var publisher = new XPublisherSocket();
                    publisher.Options.XPubVerbose = true;
                    int port = publisher.BindRandomPort(Loopback);
                    started = controller.StartCommunication($"{Loopback}:{port}");
                    Assert.IsTrue(started, "Could not start the broadcast subscriber.");
                    CollectionAssert.AreEquivalent(expected, controller.messageSubscriptions);
                    WaitForSubscriptions(publisher, expected);
                }
                finally
                {
                    if (started)
                        controller.StopSocket();
                }
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
            DataManager.SocketIsReceiveOnly = wasReceiveOnly;
        }
    }

    [Test]
    public void OneConnectionDeliversEachBroadcastOnce()
    {
        AsyncIO.ForceDotNet.Force();
        using var publisher = new XPublisherSocket();
        // Report every subscription, including identical ones from a second connection.
        publisher.Options.XPubVerbose = true;
        int port = publisher.BindRandomPort(Loopback);
        var topics = new List<string> { "SIM_UPDATE", "SYNC_SETTINGS" };
        using var received = new BlockingCollection<NetMQMessage>();
        var subscriber = new SubSocket(received.Add, $"{Loopback}:{port}", topics);
        Assert.IsTrue(subscriber.Start(), "Could not start the broadcast subscriber.");
        try
        {
            WaitForSubscriptions(publisher, topics);

            // Two deliberate copies of the same update must both survive.
            publisher.SendMoreFrame("SIM_UPDATE").SendFrame("frame");
            publisher.SendMoreFrame("UNRELATED").SendFrame("ignored");
            publisher.SendMoreFrame("SYNC_SETTINGS").SendFrame("settings");
            publisher.SendMoreFrame("SIM_UPDATE").SendFrame("frame");
            ExpectMessage(received, "SIM_UPDATE", "frame");
            ExpectMessage(received, "SYNC_SETTINGS", "settings");
            ExpectMessage(received, "SIM_UPDATE", "frame");

            // A second connection can finish subscribing after the first has received the entire batch.
            Assert.IsFalse(publisher.TryReceiveFrameString(TimeSpan.FromMilliseconds(500), out _),
                "A second subscription arrived after both topics were active.");
        }
        finally
        {
            subscriber.Stop();
        }
        Assert.Zero(received.Count, "The subscriber delivered extra messages.");
    }

    private static void WaitForSubscriptions(XPublisherSocket publisher, List<string> topics)
    {
        // Publishing before the XPUB socket sees both subscriptions can silently drop messages.
        var pending = new HashSet<string>(topics);
        while (pending.Count > 0)
        {
            Assert.IsTrue(publisher.TryReceiveFrameString(Timeout, out string command),
                $"Timed out waiting for subscriptions to {string.Join(", ", pending)}.");
            // A subscribe command starts with byte 1 followed by the topic.
            Assert.IsTrue(command.Length > 0 && command[0] == 1, "Expected a subscribe command.");
            string topic = command.Substring(1);
            Assert.IsTrue(pending.Remove(topic), $"Duplicate or unexpected subscription to {topic}.");
        }
    }

    private static void ExpectMessage(BlockingCollection<NetMQMessage> received, string topic, string payload)
    {
        Assert.IsTrue(received.TryTake(out var message, Timeout), $"Timed out waiting for {topic}.");
        Assert.AreEqual(2, message.FrameCount);
        Assert.AreEqual(topic, message[0].ConvertToString());
        Assert.AreEqual(payload, message[1].ConvertToString());
    }
}
#endif
