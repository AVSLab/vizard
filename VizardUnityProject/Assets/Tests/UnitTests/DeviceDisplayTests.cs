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
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using VizProtobufferMessage;
using Types = VizProtobufferMessage.VizMessage.Types;

/// <summary>Exercise the spacecraft instrument displays with setup and telemetry in different frames.</summary>
public class DeviceDisplayTests : PlaybackTestFixture
{
    private GameObject root;

    [SetUp]
    public void CreatePanelRoot()
    {
        root = new GameObject("Device displays", typeof(RectTransform));
    }

    [TearDown]
    public void DestroyPanelRoot() => Object.DestroyImmediate(root);

    private static void AddSensorFrame(double reading, bool setup, double second = 1)
    {
        var sensor = new Types.CoarseSunSensor { CurrentMsmt = reading };
        if (setup)
        {
            sensor.MinMsmt = 0.5;
            sensor.MaxMsmt = 2;
            sensor.Position.Add(new double[] { 0, 0, 0 }); // [m]
            sensor.NormalVector.Add(new double[] { 1, 0, 0 });
            sensor.FieldOfView = 160; // [deg]
        }
        var other = sensor.Clone();
        other.CurrentMsmt = second;
        MessageList.AddLiveMessage(new VizMessage
        {
            CurrentTime = new Types.TimeStamp { FrameNumber = MessageList.TimestepsTotal + 1 },
            Spacecraft = { new Types.Spacecraft { SpacecraftName = "Sat", CSS = { sensor, other } } }
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SunSensorPanelFollowsSelectedReadingAndRewind(bool openLate)
    {
        AddSensorFrame(0.5, true);
        AddSensorFrame(1.08927807, false, 2);
        AddSensorFrame(2.5, false);
        MessageList.CurrentIndex = openLate ? 1 : 0;
        var group = Object.Instantiate(Resources.Load<CSSGroupPanelData>(
            "Prefabs/SpacecraftPanels/CSSGroupPanel"), root.transform);
        group.BuildSubpanel(0, new List<int> { 0, 1 });
        var units = group.GetComponentsInChildren<HoveringLabel>(true);
        var hover = units[0];
        var bar = hover.transform.GetChild(0).GetComponent<RectTransform>();
        Assert.AreEqual(openLate ? 19 : 8, bar.sizeDelta.y);
        foreach (int index in new[] { 1, 2, 0 })
        {
            MessageList.CurrentIndex = index;
            group.SendMessage("FixedUpdate");
            Assert.AreEqual(new[] { 8, 19, 40 }[index], bar.sizeDelta.y);
            Assert.AreEqual(MessageList.CurrentMessage.Spacecraft[0].CSS[0].CurrentMsmt.ToString("#.000"),
                hover.labelText.text);
            Assert.AreEqual(index == 1 ? 35 : 17,
                units[1].transform.GetChild(0).GetComponent<RectTransform>().sizeDelta.y);
            Assert.AreEqual(index == 2 ? 0.453f : 0.757f, bar.GetComponent<Image>().color.g, 1e-5f);
        }

        MessageList.CurrentIndex = 1;
        MessageList.CurrentMessage.Spacecraft[0].CSS.Clear();
        group.SendMessage("FixedUpdate");
        Assert.IsFalse(hover.gameObject.activeSelf);
        MessageList.CurrentIndex = 0;
        group.SendMessage("FixedUpdate");
        Assert.IsTrue(hover.gameObject.activeSelf);
        Assert.AreEqual(8, bar.sizeDelta.y);
    }
}
#endif
