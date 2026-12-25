// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

#if UNITY_INCLUDE_TESTS
using System.IO;
using Google.Protobuf;
using NUnit.Framework;
using UnityEngine;
using VizProtobufferMessage;
using Settings = VizProtobufferMessage.VizMessage.Types.VizSettingsPb;

/// <summary>Read fixed BSK payloads independently of the C# writer under test.</summary>
public class ProtobufCompatibilityTests : PlaybackTestFixture
{
    // Produced with Basilisk's vizMessage_pb2 and a varint byte count per frame.
    // Frame 1 contains an empty settings message or explicit zeros for fields 66, 67 and 68.
    // Frame 2 contains only a timestamp. Do not regenerate these fixtures with VizMessage.cs.
    private static readonly byte[] Legacy = { 6, 10, 2, 8, 1, 58, 0 };
    private static readonly byte[] Off = {
        22, 10, 2, 8, 1, 58, 16, 144, 4, 0, 152, 4, 0, 161, 4, 0, 0, 0, 0, 0, 0, 0, 0
    };
    private static readonly byte[] Next = { 13, 10, 11, 8, 2, 17, 0, 0, 0, 0, 101, 205, 173, 65 };

    [Test]
    public void LegacyRecordingKeepsPackedVectorsAndMissingCameraOverrides()
    {
        // This checked-in recording predates the Vizard 2.5 settings. Its first
        // payload is 916 bytes, which also exercises a multi-byte size prefix.
        LoadRecording(BufferRecording);
        var frame = MessageList.CurrentMessage;
        Assert.AreEqual(595, MessageList.TimestepsTotal);
        Assert.AreEqual(1L, frame.CurrentTime.FrameNumber);
        Assert.AreEqual(100000000d, frame.CurrentTime.SimTimeElapsed); // ns
        Assert.AreEqual(3, frame.Spacecraft.Count);
        var vehicle = frame.Spacecraft[0];
        Assert.AreEqual("Servicer", vehicle.SpacecraftName);
        CollectionAssert.AreEqual(new[] { 7047823.801249777, 5499008.839308717, -1043591.056511865 },
            vehicle.Position); // m
        AssertNoOverrides(frame.Settings);
    }

    private static void AssertNoOverrides(Settings settings)
    {
        Assert.IsNotNull(settings);
        Assert.IsFalse(settings.HasHeliocentricShadowLimit);
        Assert.IsFalse(settings.HasSpacecraftReflectionQuality);
        Assert.IsFalse(settings.HasPlanetshineMultiplier);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PlaybackAndExportDistinguishMissingFromExplicitOff(bool off)
    {
        using var input = new MemoryStream(off ? Off : Legacy);
        var first = VizMessage.Parser.ParseDelimitedFrom(input);
        Assert.AreEqual(1L, first.CurrentTime.FrameNumber);
        using var output = new MemoryStream();
        first.WriteDelimitedTo(output);
        using var second = new MemoryStream(Next);
        VizMessage.Parser.ParseDelimitedFrom(second).WriteDelimitedTo(output);
        output.Position = 0;
        var settings = VizMessage.Parser.ParseDelimitedFrom(output).Settings;
        if (off)
        {
            Assert.IsTrue(settings.HasHeliocentricShadowLimit);
            Assert.IsTrue(settings.HasSpacecraftReflectionQuality);
            Assert.IsTrue(settings.HasPlanetshineMultiplier);
            Assert.AreEqual(0, settings.HeliocentricShadowLimit);
            Assert.AreEqual(0, settings.SpacecraftReflectionQuality);
            Assert.AreEqual(0d, settings.PlanetshineMultiplier);
        }
        else
        {
            AssertNoOverrides(settings);
        }
        var next = VizMessage.Parser.ParseDelimitedFrom(output);
        Assert.AreEqual(2L, next.CurrentTime.FrameNumber);
        Assert.AreEqual(250000000d, next.CurrentTime.SimTimeElapsed); // ns
        Assert.IsNull(next.Settings);
        Assert.AreEqual(output.Length, output.Position);
    }

    [Test]
    public void ClearingOneOverridePreservesOtherExplicitZeros()
    {
        using var input = new MemoryStream(Off);
        var frame = VizMessage.Parser.ParseDelimitedFrom(input);
        frame.Settings.ClearSpacecraftReflectionQuality();
        var settings = VizMessage.Parser.ParseFrom(frame.ToByteArray()).Settings;
        Assert.IsTrue(settings.HasHeliocentricShadowLimit);
        Assert.IsFalse(settings.HasSpacecraftReflectionQuality);
        Assert.IsTrue(settings.HasPlanetshineMultiplier);
        Assert.AreEqual(0, settings.HeliocentricShadowLimit);
        Assert.AreEqual(0d, settings.PlanetshineMultiplier);
    }

    [Test]
    public void UnknownFutureFieldSurvivesExportWithoutConsumingNextFrame()
    {
        // Append field 2047 (varint 42) to the first payload and adjust its length.
        byte[] future = { 9, 10, 2, 8, 1, 58, 0, 248, 127, 42 };
        using var input = new MemoryStream();
        input.Write(future, 0, future.Length);
        input.Write(Next, 0, Next.Length);
        input.Position = 0;
        var first = VizMessage.Parser.ParseDelimitedFrom(input);
        AssertNoOverrides(first.Settings);
        Assert.AreEqual(2L, VizMessage.Parser.ParseDelimitedFrom(input).CurrentTime.FrameNumber);
        using var output = new MemoryStream();
        first.WriteDelimitedTo(output);
        CollectionAssert.AreEqual(future, output.ToArray());
    }

    [Test]
    public void TruncatedTimestampLeavesPreviousFrameReadable()
    {
        using var input = new MemoryStream();
        input.Write(Legacy, 0, Legacy.Length);
        input.Write(Next, 0, Next.Length - 1);
        input.Position = 0;
        Assert.AreEqual(1L, VizMessage.Parser.ParseDelimitedFrom(input).CurrentTime.FrameNumber);
        Assert.Throws<InvalidProtocolBufferException>(() => VizMessage.Parser.ParseDelimitedFrom(input));
    }

    [Test]
    public void LegacyRadiusSurvivesExportAndYieldsToExplicitDimensions()
    {
        // MultiShape field 3, encoded by a legacy writer as a double of 1.5 m.
        byte[] legacy = { 25, 0, 0, 0, 0, 0, 0, 248, 63 };
        var shape = VizMessage.Types.MultiShape.Parser.ParseFrom(legacy);
        CollectionAssert.AreEqual(legacy, shape.ToByteArray());
        var diameter = Vector3.one * 3f; // [m]
        Assert.AreEqual(diameter, HudGeometry.MultiShapeScale(shape, Vector3.one));
        shape.Dimensions.Add(new[] { 0d, 0d, 0d }); // [m]
        Assert.AreEqual(diameter, HudGeometry.MultiShapeScale(shape, Vector3.one));
        shape.Dimensions.Clear();
        shape.Dimensions.Add(new[] { 4d, 5d, 6d }); // [m]
        Assert.AreEqual(new Vector3(5, 6, 4), HudGeometry.MultiShapeScale(shape, Vector3.one)); // [m]
    }

    [Test]
    public void LiveKeyboardReplyMatchesUnframedBasiliskPayload()
    {
        // Live VizInput messages use the transport's frame boundary, without a file size prefix.
        byte[] reply = { 8, 210, 9, 18, 4, 10, 2, 97, 122 };
        var input = new VizInput { FrameNumber = 1234, KeyInputs = new VizInput.Types.KeyboardInput { Keys = "az" } };
        CollectionAssert.AreEqual(reply, input.ToByteArray());
    }
}
#endif
