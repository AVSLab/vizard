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
using Google.Protobuf;
using NetMQ;
using NUnit.Framework;
using UnityEngine;
using VizProtobufferMessage;
using Types = VizProtobufferMessage.VizMessage.Types;

public class LiveSceneCompatibilityTests : PlaybackTestFixture
{
    private DirectCommunicationController controller;
    private bool wasRecent;

    [SetUp]
    public void SetUpController()
    {
        wasRecent = DataManager.DisplayMostRecentMessage;
        controller = new GameObject("Live scene test").AddComponent<DirectCommunicationController>();
    }

    [TearDown]
    public void TearDownController()
    {
        Object.DestroyImmediate(controller.gameObject);
        DataManager.DisplayMostRecentMessage = wasRecent;
    }

    private static VizMessage Frame(int count = 10)
    {
        var frame = new VizMessage
        {
            CurrentTime = new Types.TimeStamp { FrameNumber = 1 },
            Settings = new Types.VizSettingsPb()
        };
        for (int i = 0; i < count; ++i)
            frame.Spacecraft.Add(new Types.Spacecraft
            {
                SpacecraftName = $"sat{i}",
                Position = { 7e6, 20.0 * i, 0 }, // [m]
                Velocity = { 0, 7500, 0 }, // [m/s]
                Rotation = { 0, 0, 0 }
            });
        return frame;
    }

    private static Types.CameraConfig CameraSetup(long id, string parent) => new Types.CameraConfig
    {
        CameraID = id, ParentName = parent, FieldOfView = 50, // [deg]
        Resolution = { 512, 512 }, // [pixels]
        CameraPosB = { 0, 0, 0 }, CameraDirB = { 0, 0, 0 }
    };

    private NetMQMessage Send(VizMessage frame)
    {
        var request = new NetMQMessage();
        request.Append("SIM_UPDATE");
        request.Append("");
        request.Append("");
        request.Append(frame.ToByteArray());
        return controller.RequestCallback(request);
    }

    private static void CheckReply(NetMQMessage reply, string detail = null)
    {
        Assert.AreEqual(detail == null ? "OK" : "SCENE_MISMATCH", reply[0].ConvertToString());
        Assert.AreEqual(detail == null ? 1 : 2, reply.FrameCount);
        if (detail != null) StringAssert.Contains(detail, reply[1].ConvertToString());
    }

    [TestCase(100)]
    [TestCase(9)]
    public void RejectChangedCountWithoutAppendingAndAcceptCompatibleReconnect(int count)
    {
        CheckReply(Send(Frame()));
        var original = MessageList.CurrentMessage;
        DataManager.DisplayMostRecentMessage = false;
        CheckReply(Send(Frame(count)), $"Expected 10 spacecraft, received {count}.");
        Assert.AreEqual(1, MessageList.TimestepsTotal);
        Assert.AreSame(original, MessageList.CurrentMessage);
        Assert.IsFalse(DataManager.DisplayMostRecentMessage);

        var ping = new NetMQMessage();
        ping.Append("PING");
        Assert.AreEqual("PONG", controller.RequestCallback(ping)[0].ConvertToString());
        Assert.AreEqual("PONG", controller.RequestCallback(ping)[0].ConvertToString());
        CheckReply(Send(Frame()));
        Assert.AreEqual(2, MessageList.TimestepsTotal);
    }

    [Test]
    public void CheckNamesOnOrdinaryUpdatesEvenWithoutSettings()
    {
        CheckReply(Send(Frame()));
        var next = Frame();
        next.Settings = null;
        next.CurrentTime.FrameNumber = 2;
        next.Spacecraft[0].SpacecraftName = "sat1";
        next.Spacecraft[1].SpacecraftName = "sat0";
        CheckReply(Send(next), "spacecraft");
        Assert.AreEqual(1, MessageList.TimestepsTotal);
    }

    [Test]
    public void AcceptTelemetryAndOmittedInitialFieldsButRejectChangedParentOrDeviceCount()
    {
        var frame = Frame(2);
        frame.Spacecraft[1].ParentSpacecraftName = "sat0";
        frame.Spacecraft[0].ReactionWheels.Add(new Types.ReactionWheel { SpinAxisVector = { 0, 0, 1 } });
        CheckReply(Send(frame));
        var next = frame.Clone();
        next.Settings = null;
        next.CurrentTime.FrameNumber = 2;
        next.Spacecraft[1].ParentSpacecraftName = "";
        next.Spacecraft[0].Position[0] = 42; // [m]
        next.Spacecraft[0].ReactionWheels[0].WheelSpeed = 6; // [rad/s]
        CheckReply(Send(next));

        next.Settings = new Types.VizSettingsPb();
        CheckReply(Send(next), "parent");
        frame.Spacecraft[0].ReactionWheels.Clear();
        CheckReply(Send(frame), "reaction wheels");
        Assert.AreEqual(2, MessageList.TimestepsTotal);
    }

    [Test]
    public void RejectCelestialBodyCountAndOrderChanges()
    {
        var frame = Frame();
        frame.CelestialBodies.Add(new Types.CelestialBody { Position = { 0, 0, 0 }, Velocity = { 0, 0, 0 }, BodyName = "earth" });
        frame.CelestialBodies.Add(new Types.CelestialBody { Position = { 0, 0, 0 }, Velocity = { 0, 0, 0 }, BodyName = "moon" });
        CheckReply(Send(frame));
        frame.CelestialBodies[0].BodyName = "moon";
        frame.CelestialBodies[1].BodyName = "earth";
        CheckReply(Send(frame), "celestial body");
        frame.CelestialBodies.Clear();
        CheckReply(Send(frame), "celestial bodies");
        Assert.AreEqual(1, MessageList.TimestepsTotal);
    }

    [Test]
    public void CheckCameraIdentityAndParentWhileAllowingParameterChanges()
    {
        var frame = Frame();
        var camera = CameraSetup(7, "sat0");
        frame.Cameras.Add(camera);
        CheckReply(Send(frame));
        camera.FieldOfView = 12; // [deg]
        CheckReply(Send(frame));
        camera.CameraID = 9;
        CheckReply(Send(frame), "camera");
        camera.CameraID = 7;
        camera.ParentName = "sat1";
        CheckReply(Send(frame), "parent");
        frame.Cameras.Clear();
        CheckReply(Send(frame), "cameras");
        Assert.AreEqual(2, MessageList.TimestepsTotal);
    }

    private void Broadcast(VizMessage frame)
    {
        var update = new NetMQMessage();
        update.Append("SIM_UPDATE");
        update.Append(frame.ToByteArray());
        controller.ReceiveVizMessageSubSocket(update);
    }

    [Test]
    public void BroadcastRejectsForeignFramesAndSettingsThenResumes()
    {
        MessageList.SettingsMessageReceived = false;
        var first = Frame();
        first.Settings = null;
        Broadcast(first);
        Broadcast(Frame(100));
        Assert.IsFalse(MessageList.SettingsMessageReceived);
        Assert.IsNull(MessageList.FirstMessage.Settings);
        var sync = new NetMQMessage();
        sync.Append("SYNC_SETTINGS");
        sync.Append(new VizBroadcastSyncSettings().ToByteArray());
        controller.ReceiveVizMessageSubSocket(sync);
        Assert.IsNull(MessageList.LatestBroadcastSyncSettings);
        Broadcast(Frame());
        controller.ReceiveVizMessageSubSocket(sync);
        Assert.IsNotNull(MessageList.LatestBroadcastSyncSettings);
        Assert.IsTrue(MessageList.SettingsMessageReceived);
        Assert.AreEqual(2, MessageList.TimestepsTotal);
    }

    [Test]
    public void BroadcastWaitsForMatchingSettingsAfterRejectingIncompatibleScene()
    {
        var original = Frame(2);
        original.Spacecraft[1].ParentSpacecraftName = "sat0";
        Broadcast(original);
        var other = Frame(2);
        Broadcast(other);
        // Subsequent frames can omit the field that identified the incompatible sender.
        other.Settings = null;
        Broadcast(other);
        Assert.AreEqual(1, MessageList.TimestepsTotal);
        Broadcast(original);
        Assert.AreEqual(2, MessageList.TimestepsTotal);
    }

    [Test]
    public void QueueOneConsoleWarningUntilTheSceneIsReady()
    {
        var previous = (VizardGUISettings.ConsoleLog, VizardGUISettings.ConsoleMsgText, DataManager.InNoDisplayMode);
        var panel = new GameObject("Console", typeof(RectTransform));
        panel.SetActive(false);
        try
        {
            DataManager.InNoDisplayMode = false;
            VizardGUISettings.ConsoleLog = null;
            VizardGUISettings.ConsoleMsgText = "";
            Broadcast(Frame());
            Broadcast(Frame(100));
            controller.Update();
            Assert.IsEmpty(VizardGUISettings.ConsoleMsgText);

            var updater = panel.AddComponent<ConsoleLogUpdater>();
            updater.consoleLogText = panel.AddComponent<TMPro.TextMeshProUGUI>();
            VizardGUISettings.ConsoleLog = panel;
            controller.Update();
            Assert.IsTrue(panel.activeSelf);
            StringAssert.Contains("Expected 10 spacecraft, received 100.", updater.consoleLogText.text);
            StringAssert.Contains("Restart Vizard", updater.consoleLogText.text);

            panel.SetActive(false);
            Broadcast(Frame(100));
            controller.Update();
            Assert.IsFalse(panel.activeSelf, "A continuous rejected broadcast must not reopen the console.");
        }
        finally
        {
            (VizardGUISettings.ConsoleLog, VizardGUISettings.ConsoleMsgText, DataManager.InNoDisplayMode) = previous;
            Object.DestroyImmediate(panel);
        }
    }

    [Test]
    public void AcceptReorderedCamerasAndOmittedConfigurationButRejectDuplicateIds()
    {
        var frame = Frame();
        frame.Cameras.Add(CameraSetup(3, "sat0"));
        frame.Cameras.Add(CameraSetup(7, "sat1"));
        CheckReply(Send(frame));
        (frame.Cameras[0], frame.Cameras[1]) = (frame.Cameras[1], frame.Cameras[0]);
        CheckReply(Send(frame));
        var setup = frame.Clone();
        frame.Cameras[0] = frame.Cameras[1].Clone();
        CheckReply(Send(frame), "camera");
        frame.Settings = null;
        frame.Cameras.Clear();
        CheckReply(Send(frame), "setup");
        CheckReply(Send(setup));
        CheckReply(Send(frame));
    }

    [Test]
    public void CheckModelKeysWhenSupplied()
    {
        var frame = Frame();
        frame.Spacecraft[0].ModelDictionaryKey = "3USat";
        frame.CelestialBodies.Add(new Types.CelestialBody { Position = { 0, 0, 0 }, Velocity = { 0, 0, 0 }, BodyName = "earth" });
        CheckReply(Send(frame));
        frame.Settings = null;
        frame.Spacecraft[0].ModelDictionaryKey = "";
        CheckReply(Send(frame));
        frame.Spacecraft[0].ModelDictionaryKey = "6USat";
        CheckReply(Send(frame), "spacecraft model");
        frame.Spacecraft[0].ModelDictionaryKey = "";
        frame.CelestialBodies[0].ModelDictionaryKey = "changed";
        CheckReply(Send(frame), "celestial body model");
    }

    [Test]
    public void MatchingFleetComparisonDoesNotAllocate()
    {
        var first = Frame(500);
        first.Cameras.Add(CameraSetup(3, "sat0"));
        var scene = new LiveSceneCompatibility(first);
        var next = first.Clone();
        next.Settings = null;
        Assert.IsNull(scene.GetMismatch(next));
        AllocationAssert.NoManagedAllocations(() => scene.GetMismatch(next));
    }

    private static VizMessage CustomScene()
    {
        var frame = Frame(2);
        frame.Settings.CustomModels.Add(new Types.CustomModel
        {
            ModelPath = "CUBE", SimBodiesToModify = { "sat0" }, Scale = { 4, 17, 4 },
            Offset = { 0, 0, 0 }, Rotation = { 0, 0, 0 }
        });
        return frame;
    }

    [TestCase("scale")]
    [TestCase("path")]
    [TestCase("assignment")]
    [TestCase("offset")]
    [TestCase("rotation")]
    [TestCase("removed")]
    public void ReconnectChecksCustomModelsBeforeAppending(string change)
    {
        var frame = CustomScene();
        CheckReply(Send(frame));
        var update = frame.Clone();
        update.Settings = null;
        CheckReply(Send(update));
        var model = frame.Settings.CustomModels[0];
        switch (change)
        {
            case "scale": model.Scale[1] = 3; break;
            case "path": model.ModelPath = "SPHERE"; break;
            case "assignment": model.SimBodiesToModify[0] = "sat1"; break;
            case "offset": model.Offset[0] = 5; break;
            case "rotation": model.Rotation[1] = 1; break;
            case "removed": frame.Settings.CustomModels.Clear(); break;
        }
        CheckReply(Send(frame), "custom model");
        Assert.AreEqual(2, MessageList.TimestepsTotal);
        CheckReply(Send(CustomScene()));
    }

    [Test]
    public void BroadcastUsesFirstAcceptedSettingsForCustomGeometry()
    {
        MessageList.SettingsMessageReceived = false;
        var telemetry = Frame(2);
        telemetry.Settings = null;
        Broadcast(telemetry);
        Broadcast(CustomScene());
        var different = CustomScene();
        different.Settings.CustomModels[0].Scale[1] = 3;
        Broadcast(different);
        Broadcast(telemetry);
        Assert.AreEqual(2, MessageList.TimestepsTotal);
        Broadcast(CustomScene());
        Assert.AreEqual(3, MessageList.TimestepsTotal);
    }

    [Test]
    public void CompactBroadcastWaitsForModelEvenWithoutDevices()
    {
        MessageList.SettingsMessageReceived = false;
        var sample = Frame(1);
        sample.Settings = null;
        sample.RequiresSetup = true;
        Broadcast(sample);
        Assert.IsFalse(MessageList.TryExpireBroadcastSettings());
        Assert.IsFalse(MessageList.BroadcastSettingsExpired);

        var setup = Frame(1);
        setup.CurrentTime.FrameNumber = 2;
        setup.Spacecraft[0].ModelDictionaryKey = "3USat";
        Broadcast(setup);
        sample.CurrentTime.FrameNumber = 3;
        Broadcast(sample);
        Assert.IsTrue(MessageList.SettingsMessageReceived);
        Assert.AreEqual(3, MessageList.TimestepsTotal);
        Assert.AreEqual("3USat", MessageList.FirstMessage.Spacecraft[0].ModelDictionaryKey);
        Assert.IsFalse(MessageList.FirstMessage.RequiresSetup);
        var first = MessageList.MessageForRecording(0, 0);
        Assert.IsFalse(first.RequiresSetup);
        Assert.IsNotNull(first.Settings);
        Assert.AreEqual("3USat", first.Spacecraft[0].ModelDictionaryKey);
    }

    [TestCase(0)]
    [TestCase(1)]
    public void LateJoinRestoresSceneBeforeSetupAndSurvivesExport(int start)
    {
        var old = (DataManager.IsLiveSim, VizardGUISettings.UseSimpleMarkersForLocations,
            VizardGUISettings.ShowStationCommunicationLines, VizardGUISettings.ShowStationCone);
        var locations = new GameObject("Broadcast locations");
        string clip = null;
        try
        {
            DataManager.IsLiveSim = true;
            MessageList.SettingsMessageReceived = false;
            var sample = Frame(1);
            sample.Settings = null;
            sample.RequiresSetup = true;
            Broadcast(sample);
            sample.CurrentTime.FrameNumber = 2;
            Broadcast(sample);

            var setup = Frame(1);
            setup.CurrentTime.FrameNumber = 3;
            setup.Spacecraft[0].SpriteStyle = new Types.SpriteStyle { Size = 8 };
            setup.Spacecraft[0].ModelOutline = new Types.ModelOutline { Width = 2, UseSpriteEdge = true };
            for (int i = 0; i < 101; i++)
                setup.Locations.Add(new Types.Location { StationName = $"Site {i}", ParentBodyName = "sat0",
                    RGPP = { 1, 2, 3 }, GHatP = { 0, 0, 1 } });
            setup.QuadMaps.Add(new Types.QuadMap { ID = 4, ParentBodyName = "sat0", Color = { 1, 2, 3 },
                Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 } });
            setup.VizEventDialogs.Add(new VizEventDialog { DisplayString = "Ready" });
            Broadcast(setup);
            Assert.IsTrue(MessageList.SettingsMessageReceived);
            Assert.AreEqual(101, MessageList.FirstMessage.Locations.Count);
            locations.AddComponent<LocationManager>().SendMessage("Start");
            Assert.IsTrue(VizardGUISettings.UseSimpleMarkersForLocations);
            MessageList.CurrentIndex = start;
            Assert.AreEqual(8, MessageList.CurrentSpriteStyle(0, false).Size);
            Assert.AreEqual(2, MessageList.CurrentModelOutline(0).Width);
            Assert.AreEqual(setup.QuadMaps, MessageList.GetMessageAtIndex(0).QuadMaps);
            Assert.AreEqual(1, MessageList.GetMessageAtIndex(2).VizEventDialogs.Count);

            clip = MessageList.SaveMessageSubset($"late-join-{System.Guid.NewGuid():N}.bin", start, 1);
            DataManager.IsLiveSim = false;
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(clip));
            var first = MessageList.FirstMessage;
            Assert.AreEqual(start + 1, first.CurrentTime.FrameNumber);
            Assert.AreEqual(setup.Locations, first.Locations);
            Assert.AreEqual(setup.QuadMaps, first.QuadMaps);
            Assert.AreEqual(setup.Spacecraft[0].SpriteStyle, first.Spacecraft[0].SpriteStyle);
            Assert.AreEqual(setup.Spacecraft[0].ModelOutline, first.Spacecraft[0].ModelOutline);
            Assert.IsEmpty(first.VizEventDialogs);
            Assert.IsFalse(MessageList.GetMessageAtIndex(1 - start).RequiresSetup);
        }
        finally
        {
            Object.DestroyImmediate(locations);
            (DataManager.IsLiveSim, VizardGUISettings.UseSimpleMarkersForLocations,
                VizardGUISettings.ShowStationCommunicationLines, VizardGUISettings.ShowStationCone) = old;
            if (clip != null) System.IO.File.Delete(clip);
        }
    }

    [Test]
    public void LateSetupPreservesEarlierCommandsAndReadings()
    {
        MessageList.SettingsMessageReceived = false;
        var sample = Frame(1);
        sample.Settings = null;
        sample.RequiresSetup = true;
        sample.Spacecraft[0].SpriteStyle = new Types.SpriteStyle { Size = 5 };
        sample.QuadMaps.Add(new Types.QuadMap { ID = 4, IsHidden = true });
        Broadcast(sample);
        var setup = Frame(1);
        setup.CurrentTime.FrameNumber = 2;
        setup.Spacecraft[0].Position[0] += 100; // [m]
        setup.Spacecraft[0].SpriteStyle = new Types.SpriteStyle { Size = 12 };
        setup.QuadMaps.Add(new Types.QuadMap { ID = 4, ParentBodyName = "sat0", Color = { 1, 2, 3 },
            Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 } });
        Broadcast(setup);
        var first = MessageList.MessageForRecording(0, 0);
        Assert.AreEqual(sample.Spacecraft[0].Position, first.Spacecraft[0].Position);
        Assert.AreEqual(5, first.Spacecraft[0].SpriteStyle.Size);
        Assert.IsTrue(first.QuadMaps[0].IsHidden);
        Assert.AreEqual(setup.QuadMaps[0].Vertices, first.QuadMaps[0].Vertices);
        Assert.IsFalse(MessageList.GetMessageAtIndex(1).QuadMaps[0].IsHidden);
        MessageList.CurrentIndex = 1;
        Assert.AreEqual(12, MessageList.CurrentSpriteStyle(0, false).Size);
    }

    [Test]
    public void ExpiredBroadcastCannotIntroduceGeometryAfterSceneLoad()
    {
        MessageList.SettingsMessageReceived = false;
        var telemetry = Frame(2);
        telemetry.Settings = null;
        Broadcast(telemetry);
        Assert.IsTrue(MessageList.TryExpireBroadcastSettings());
        // Only the geometry differs from the scene loaded with inherited lighting.
        var setup = CustomScene();
        setup.Settings.Ambient = -1;
        setup.Settings.SpacecraftShadowBrightness = -1;
        Broadcast(setup);
        Assert.AreEqual(1, MessageList.TimestepsTotal);
        Assert.IsNull(MessageList.FirstMessage.Settings);
        setup.Settings.CustomModels.Clear();
        Broadcast(setup);
        Assert.AreEqual(2, MessageList.TimestepsTotal);
        Assert.IsFalse(MessageList.SettingsMessageReceived);

        MessageList.ResetFirstMessage();
        Assert.IsFalse(MessageList.BroadcastSettingsExpired);
    }

    [Test]
    public void FirstBroadcastWithSettingsCannotExpire()
    {
        MessageList.SettingsMessageReceived = false;
        Broadcast(CustomScene());
        Assert.IsFalse(MessageList.TryExpireBroadcastSettings());
        Assert.IsTrue(MessageList.SettingsMessageReceived);
        Assert.AreEqual(1, MessageList.FirstMessage.Settings.CustomModels.Count);
    }

    [TestCase("earth", "mu")]
    [TestCase("earth", "radius")]
    [TestCase("earth", "ratio")]
    [TestCase("custom", "mu")]
    [TestCase("custom", "radius")]
    [TestCase("custom", "ratio")]
    public void LiveBodyConstantsMustMatchEvenWhenModelKeyIsUnchanged(string name, string change)
    {
        var frame = Frame(1);
        frame.CelestialBodies.Add(new Types.CelestialBody
        {
            Position = { 0, 0, 0 }, Velocity = { 0, 0, 0 },
            BodyName = name, RadiusEq = 3000, Mu = 9000, RadiusRatio = 1 // [km], [km^3/s^2], [-]
        });
        CheckReply(Send(frame));
        var other = frame.Clone();
        var body = other.CelestialBodies[0];
        if (change == "mu") body.Mu += 10; // [km^3/s^2]
        if (change == "radius") body.RadiusEq += 1; // [km]
        if (change == "ratio") body.RadiusRatio = 0.95;
        CheckReply(Send(other), "celestial body");
        other.Settings = null;
        CheckReply(Send(other), "celestial body");
        Assert.AreEqual(1, MessageList.TimestepsTotal);
        body.Mu = body.RadiusEq = body.RadiusRatio = 0;
        body.Position[0] = 42; // [m]
        CheckReply(Send(other), "setup");
        CheckReply(Send(frame));
        CheckReply(Send(other));
    }

    [TestCase(-1L, false)]
    [TestCase(5L, true)]
    [TestCase(2147483648L, true)]
    public void InvalidInitialCameraIdentityIsRejectedBeforeAdmittingTelemetry(long id, bool duplicate)
    {
        var frame = Frame(1);
        frame.Cameras.Add(CameraSetup(id, "sat0"));
        if (duplicate) frame.Cameras.Add(frame.Cameras[0].Clone());
        CheckReply(Send(frame), "camera ID");
        Assert.Zero(MessageList.TimestepsTotal);
        frame.Cameras.Clear();
        frame.Cameras.Add(CameraSetup(0, "sat0"));
        frame.Cameras.Add(CameraSetup(1L << 32, "sat0"));
        CheckReply(Send(frame));
        CheckReply(Send(frame));
        Assert.AreEqual(2, MessageList.TimestepsTotal);
    }

    [TestCase(0, 1)]
    [TestCase(1, -1)]
    public void LiveSceneRejectsChangedAtmosphereBeforeHistoryIsUpdated(int initial, int changed)
    {
        var frame = Frame();
        frame.Settings.AtmospheresOff = initial;
        CheckReply(Send(frame));
        var next = frame.Clone();
        next.Settings.AtmospheresOff = changed;
        CheckReply(Send(next), "atmosphere");
        Assert.AreEqual(1, MessageList.TimestepsTotal);
        next.Settings = null;
        CheckReply(Send(next), "setup");
        CheckReply(Send(frame));
        CheckReply(Send(next));
    }

    [Test]
    public void LiveSceneAcceptsEquivalentAtmosphereDefaults()
    {
        var frame = Frame();
        CheckReply(Send(frame));
        frame.Settings.AtmospheresOff = -1;
        CheckReply(Send(frame));
    }

    [TestCase("sun intensity", 0.2, 1)]
    [TestCase("sun intensity", 1, 0.2)]
    [TestCase("sun intensity", 0, 1)]
    [TestCase("ambient intensity", 0, 1)]
    [TestCase("ambient intensity", 1, 0)]
    [TestCase("ambient intensity", 0, -1)]
    [TestCase("spacecraft shadow brightness", 0, 1)]
    [TestCase("spacecraft shadow brightness", 1, 0)]
    [TestCase("spacecraft shadow brightness", -1, 0)]
    [TestCase("sunlight attenuation", -1, 1)]
    [TestCase("sunlight attenuation", 1, 0)]
    public void NewRunCannotReuseDifferentLighting(string setting, double original, double changed)
    {
        VizMessage Setup(double value)
        {
            var frame = Frame(1);
            switch (setting)
            {
                case "sun intensity": frame.Settings.SunIntensity = value; break;
                case "ambient intensity": frame.Settings.Ambient = value; break;
                case "spacecraft shadow brightness": frame.Settings.SpacecraftShadowBrightness = value; break;
                case "sunlight attenuation": frame.Settings.AttenuateSunLightWithDistance = (int)value; break;
            }
            return frame;
        }

        var sparse = Frame(1);
        sparse.Settings = null;
        sparse.CurrentTime.FrameNumber = 2;
        sparse.CurrentTime.SimTimeElapsed = 1e9; // [ns]
        CheckReply(Send(Setup(original)));
        CheckReply(Send(sparse));
        var reply = Send(Setup(changed));
        CheckReply(reply, setting);
        StringAssert.Contains("Restart Vizard", reply[1].ConvertToString());
        CheckReply(Send(sparse), "setup");
        Assert.AreEqual(2, MessageList.TimestepsTotal);
        CheckReply(Send(Setup(original)));
        CheckReply(Send(sparse));
    }

    [Test]
    public void EquivalentLightingOverridesAllowReuse()
    {
        var frame = Frame(1);
        frame.Settings.Ambient = 1;
        frame.Settings.SpacecraftShadowBrightness = -1;
        CheckReply(Send(frame));
        frame.Settings.Ambient = 2; // Clamped to 1.
        frame.Settings.SpacecraftShadowBrightness = 2; // Outside [0, 1] uses the saved value.
        frame.Settings.SunIntensity = -1; // Both zero and negative use the saved value.
        CheckReply(Send(frame));
    }

    [Test]
    public void DelayedBroadcastBindsLightingOnlyAtStartup()
    {
        MessageList.SettingsMessageReceived = false;
        var frame = Frame(1);
        frame.Settings = null;
        Broadcast(frame);
        frame = Frame(1);
        frame.Settings.SunIntensity = 0.2;
        Broadcast(frame);
        Assert.IsTrue(MessageList.SettingsMessageReceived);
        frame.Settings.SunIntensity = 1;
        Broadcast(frame);
        Assert.AreEqual(2, MessageList.TimestepsTotal);
        Assert.AreEqual(0.2, MessageList.FirstMessage.Settings.SunIntensity);
    }

    [Test]
    public void ExpiredBroadcastCannotOverrideLighting()
    {
        MessageList.SettingsMessageReceived = false;
        var frame = Frame(1);
        frame.Settings = null;
        Broadcast(frame);
        Assert.IsTrue(MessageList.TryExpireBroadcastSettings());
        frame = Frame(1);
        frame.Settings.Ambient = -1;
        frame.Settings.SpacecraftShadowBrightness = -1;
        frame.Settings.SunIntensity = 0.2;
        Broadcast(frame);
        Assert.AreEqual(1, MessageList.TimestepsTotal);
        Assert.IsNull(MessageList.FirstMessage.Settings);
    }

    [TestCase(2025, false)]
    [TestCase(2027, false)]
    [TestCase(2025, true)]
    [TestCase(2027, true)]
    public void MissionTimeFollowsPlaybackAcrossRunBoundaries(int year, bool paused)
    {
        var old = (DataManager.IsLiveSim, MessageList.PlaybackPaused);
        var go = new GameObject("Mission time test", typeof(RectTransform));
        try
        {
            DataManager.IsLiveSim = true;
            MessageList.PlaybackPaused = false;
            var clock = go.AddComponent<ItsAboutTime>();
            clock.simTimeElapsedText = go.AddComponent<TMPro.TextMeshProUGUI>();
            var first = Frame();
            first.Epoch = new Types.EpochDateTime { Year = 2025, Month = 1, Day = 1 };
            CheckReply(Send(first));
            MessageList.CurrentIndex = 0;
            clock.SendMessage("CalculateEpoch");
            clock.SendMessage("UpdateMissionDateTimeDisplay");
            StringAssert.Contains("2025", clock.simTimeElapsedText.text);
            var restart = first.Clone();
            restart.Epoch.Year = year;
            CheckReply(Send(restart));
            var next = restart.Clone();
            next.Settings = null;
            next.Epoch = null;
            next.CurrentTime.FrameNumber = 2;
            next.CurrentTime.SimTimeElapsed = 12e9; // [ns]
            CheckReply(Send(next));
            MessageList.CurrentIndex = 2;
            MessageList.PlaybackPaused = paused;
            clock.SendMessage("UpdateMissionDateTimeDisplay");
            StringAssert.Contains(year.ToString(), clock.simTimeElapsedText.text);
            StringAssert.Contains(":00:12", clock.simTimeElapsedText.text);
            MessageList.PlaybackPaused = true;
            MessageList.CurrentIndex = 0;
            clock.SendMessage("UpdateMissionDateTimeDisplay");
            StringAssert.Contains("2025", clock.simTimeElapsedText.text);
            StringAssert.Contains(":00:00", clock.simTimeElapsedText.text);
            MessageList.CompressLiveMessages(1, 2);
            if (year != 2025) Assert.AreEqual(year, MessageList.MessageForRecording(1, 0).Epoch.Year);
            MessageList.CurrentIndex = 1;
            clock.SendMessage("UpdateMissionDateTimeDisplay");
            StringAssert.Contains(year.ToString(), clock.simTimeElapsedText.text);
            StringAssert.Contains(":00:12", clock.simTimeElapsedText.text);
        }
        finally
        {
            Object.DestroyImmediate(go);
            (DataManager.IsLiveSim, MessageList.PlaybackPaused) = old;
        }
    }

    [TestCase("missing", 2)]
    [TestCase("Sat0", 2)]
    [TestCase("", 0)]
    public void InitialCameraMountRejectsMissingParentBeforeAdmittingFrame(string parent, int count)
    {
        var frame = Frame(count);
        frame.Cameras.Add(CameraSetup(17, parent));
        var reply = Send(frame);
        CheckReply(reply, "17");
        if (parent.Length != 0) StringAssert.Contains(parent, reply[1].ConvertToString());
        Assert.Zero(MessageList.TimestepsTotal);

        var corrected = Frame(2);
        corrected.Spacecraft[1].ParentSpacecraftName = "sat0";
        corrected.Cameras.Add(CameraSetup(17, "sat1"));
        CheckReply(Send(corrected));
        Assert.AreEqual(1, MessageList.TimestepsTotal);
        Assert.AreEqual("sat1", CameraMessageUtilities.GetCameraParentName(17));
    }

    [TestCase("bus", "", "bus")]
    [TestCase("", "", "SC0")]
    [TestCase("", "SC0", "SC0")]
    [TestCase("bus", "bus", "bus")]
    public void InitialCameraMountResolvesNamedAndDefaultSpacecraft(string name, string parent, string expected)
    {
        var frame = Frame(1);
        frame.Spacecraft[0].SpacecraftName = name;
        frame.Cameras.Add(CameraSetup(4, parent));
        CheckReply(Send(frame));
        Assert.AreEqual(expected, CameraMessageUtilities.GetCameraParentName(4));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void InputRepliesAreDeliveredOnceAndResetOnlyOnAcceptedRestart(bool restart)
    {
        var old = (VizInputUtilities.eventDialogManager, DataManager.SocketIsReceiveOnly);
        try
        {
            DataManager.SocketIsReceiveOnly = false;
            var input = controller.gameObject.AddComponent<VizInputAccumulator>();
            controller.SendMessage("Awake");
            var frame = Frame(1);
            frame.Settings.KeyboardLiveInput = "x";
            CheckReply(Send(frame));
            var dialogs = controller.gameObject.AddComponent<EventDialogManager>();
            controller.ConnectEventDialogManager(dialogs);
            VizInput ReadInput()
            {
                var request = new NetMQMessage();
                request.Append("REQUEST_INPUT");
                return VizInput.Parser.ParseFrom(controller.RequestCallback(request)[1].ToByteArray());
            }

            dialogs.ReceiveEventReply(new VizEventReply { EventHandlerID = "run", Reply = "Acknowledge" });
            var first = ReadInput();
            var next = frame.Clone();
            next.Settings = null;
            next.CurrentTime.FrameNumber = 2;
            next.CurrentTime.SimTimeElapsed = 2e9; // [ns]
            CheckReply(Send(next));
            MessageList.SetNextIndex(1);
            input.currentKeys = "x";
            var ping = new NetMQMessage();
            ping.Append("PING");
            controller.RequestCallback(ping);
            CheckReply(Send(Frame(2)), "Expected 1 spacecraft");
            if (restart)
                frame.Settings.KeyboardLiveInput = "y";
            else
            {
                frame.CurrentTime.FrameNumber = 3;
                frame.CurrentTime.SimTimeElapsed = 3e9; // [ns]
            }
            CheckReply(Send(frame));
            MessageList.SetNextIndex(2);
            var result = ReadInput();
            Assert.AreEqual(restart ? "" : "x", result.KeyInputs.Keys);
            Assert.IsEmpty(result.Replies);
            Assert.AreEqual(restart ? 0 : 1, result.BroadcastSyncSettings.DialogEvents.Count);
            controller.Update();
            Assert.AreEqual(restart ? "y" : "x", typeof(VizInputAccumulator).GetField("listenerKeys",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(input));
            Assert.IsEmpty(ReadInput().Replies);
            Assert.AreEqual(1, first.Replies.Count);
            for (int i = 0; i < 4; ++i) ReadInput();
            Assert.IsEmpty(ReadInput().BroadcastSyncSettings.DialogEvents);
        }
        finally
        {
            (VizInputUtilities.eventDialogManager, DataManager.SocketIsReceiveOnly) = old;
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SavedRecordingRestoresSetupOnTheFirstExportedSample(bool lateSetup)
    {
        string path = System.IO.Path.GetTempFileName();
        try
        {
            MessageList.SettingsMessageReceived = false;
            var telemetry = Frame(2);
            telemetry.Settings = null;
            if (lateSetup)
            {
                Broadcast(telemetry);
                Broadcast(CustomScene());
            }
            else
            {
                CheckReply(Send(CustomScene()));
                CheckReply(Send(telemetry));
            }
            CheckReply(Send(telemetry));
            int start = lateSetup ? 0 : 1;
            Assert.AreEqual(1, MessageList.FirstMessage.Settings.CustomModels.Count);
            using (var stream = System.IO.File.Create(path))
                for (int index = start; index < 3; index++)
                    MessageList.MessageForRecording(index, start).WriteDelimitedTo(stream);
            Assert.IsNull(MessageList.GetMessageAtIndex(start).Settings);
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path));
            Assert.AreEqual("CUBE", MessageList.FirstMessage.Settings?.CustomModels[0].ModelPath);
        }
        finally { System.IO.File.Delete(path); }
    }

    [TestCase(66)]
    [TestCase(67)]
    [TestCase(68)]
    public void TrimmedRecordingPreservesOffAndInheritedLightingAcrossRestarts(int fieldNumber)
    {
        var off = fieldNumber switch
        {
            66 => new Types.VizSettingsPb { HeliocentricShadowLimit = 0 },
            67 => new Types.VizSettingsPb { SpacecraftReflectionQuality = 0 },
            68 => new Types.VizSettingsPb { PlanetshineMultiplier = 0 },
            _ => throw new System.ArgumentOutOfRangeException(nameof(fieldNumber))
        };
        var inherited = new Types.VizSettingsPb();
        foreach (var settings in new[] { inherited, off, inherited })
        {
            var setup = Frame(1);
            setup.Settings = settings;
            CheckReply(Send(setup));
            var sample = Frame(1);
            sample.Settings = null;
            sample.CurrentTime.FrameNumber = 2;
            CheckReply(Send(sample));

            int start = MessageList.TimestepsTotal - 1;
            var exported = MessageList.MessageForRecording(start, start);
            CollectionAssert.AreEqual(settings.ToByteArray(), exported.Settings.ToByteArray());
            CollectionAssert.AreEqual(settings.ToByteArray(), MessageList.OverlaySetup(start - 1).Settings.ToByteArray());
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void CompressedRecordingCarriesTheEffectiveSetup(bool newRun)
    {
        var old = DataManager.IsLiveSim;
        try
        {
            DataManager.IsLiveSim = true;
            var setup = Frame(1);
            setup.CurrentTime.FrameNumber = newRun ? 2 : 1;
            setup.Settings.KeyboardLiveInput = "x";
            CheckReply(Send(setup));
            var restart = Frame(1);
            restart.Settings.KeyboardLiveInput = "y";
            CheckReply(Send(restart));
            restart.Settings = null;
            restart.CurrentTime.FrameNumber = 2;
            CheckReply(Send(restart));
            MessageList.CompressLiveMessages(1, 2);
            Assert.AreEqual("x", MessageList.MessageForRecording(0, 0).Settings.KeyboardLiveInput);
            Assert.AreEqual("y", MessageList.MessageForRecording(1, 0).Settings?.KeyboardLiveInput);
            Assert.AreEqual(newRun, MessageList.GetMessageAtIndex(1).Settings != null);
            Assert.AreEqual(newRun, MessageList.IsRunStart(1));
        }
        finally { DataManager.IsLiveSim = old; }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OneSampleRecordingOpensPausedWithSafeTimelineBounds(bool compress)
    {
        bool old = DataManager.IsLiveSim;
        string path = System.IO.Path.GetTempFileName();
        try
        {
            DataManager.IsLiveSim = true;
            var frame = Frame(1);
            CheckReply(Send(frame));
            if (compress)
            {
                frame.Settings = null;
                frame.CurrentTime.FrameNumber = 2;
                frame.CurrentTime.SimTimeElapsed = 1e9; // [ns]
                CheckReply(Send(frame));
                MessageList.CompressLiveMessages(1, 2);
            }
            Assert.AreEqual(1, MessageList.TimestepsTotal);
            using (var stream = System.IO.File.Create(path))
                MessageList.MessageForRecording(0, 0).WriteDelimitedTo(stream);
            DataManager.IsLiveSim = false;
            MessageList.TimeStepSize = 1e9; // [ns]
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path));
            Assert.Zero(MessageList.TimeStepSize);
            Assert.IsTrue(MessageList.PlaybackPaused);
            MessageList.SetNextIndex(1);
            Assert.Zero(MessageList.CurrentIndex);
            Assert.AreEqual("sat0", MessageList.CurrentMessage.Spacecraft[0].SpacecraftName);
        }
        finally
        {
            DataManager.IsLiveSim = old;
            System.IO.File.Delete(path);
        }
    }

    [TestCase("position")]
    [TestCase("axis")]
    [TestCase("speed limit")]
    [TestCase("torque limit")]
    public void SameWheelCountStillRequiresMatchingHardware(string change)
    {
        var frame = Frame(1);
        frame.Spacecraft[0].ReactionWheels.Add(new Types.ReactionWheel
        {
            Position = { 1, 0, 0 }, // [m]
            SpinAxisVector = { 0, 0, 1 },
            MaxSpeed = 100, // [rad/s]
            MaxTorque = 0.1 // [N m]
        });
        CheckReply(Send(frame));
        var next = frame.Clone();
        var wheel = next.Spacecraft[0].ReactionWheels[0];
        switch (change)
        {
            case "position": wheel.Position[0] = 4; break; // [m]
            case "axis": wheel.SpinAxisVector[2] = -1; break;
            case "speed limit": wheel.MaxSpeed = 200; break; // [rad/s]
            case "torque limit": wheel.MaxTorque = 0.2; break; // [N m]
        }
        CheckReply(Send(next), "reaction wheel");
        Assert.AreEqual(1, MessageList.TimestepsTotal);
        frame.Spacecraft[0].ReactionWheels[0].WheelSpeed = 20; // [rad/s]
        frame.Spacecraft[0].ReactionWheels[0].WheelTorque = 0.05; // [N m]
        CheckReply(Send(frame));
        next.Settings = null;
        next.Spacecraft[0].ReactionWheels[0] = new Types.ReactionWheel { WheelSpeed = 5 }; // [rad/s]
        CheckReply(Send(next));
    }

    [TestCase(8193, 32, true)]
    [TestCase(32, 8193, true)]
    [TestCase(8193, 32, false)]
    [TestCase(32, 8193, false)]
    public void LiveCameraRejectsOversizedSetupAndCanRetry(int width, int height, bool headless)
    {
        bool previous = DataManager.InNoDisplayMode;
        try
        {
            DataManager.InNoDisplayMode = headless;
            var frame = Frame(1);
            var camera = CameraSetup(4, "sat0");
            frame.Cameras.Add(camera);
            camera.Resolution[0] = width; // [pixels]
            camera.Resolution[1] = height; // [pixels]
            CheckReply(Send(frame), "8192");
            Assert.AreEqual(0, MessageList.TimestepsTotal);
            camera.Resolution[0] = 513; // [pixels]
            camera.Resolution[1] = 511; // [pixels]
            CheckReply(Send(frame));
            CollectionAssert.AreEqual(camera.Resolution, MessageList.FirstMessage.Cameras[0].Resolution);
        }
        finally { DataManager.InNoDisplayMode = previous; }
    }

    [TestCase(0, true)]
    [TestCase(1, true)]
    [TestCase(0, false)]
    [TestCase(1, false)]
    public void LiveCameraRetainsLastResolutionAfterRejectedResize(int axis, bool headless)
    {
        bool previous = DataManager.InNoDisplayMode;
        try
        {
            DataManager.InNoDisplayMode = headless;
            var frame = Frame(1);
            var camera = CameraSetup(4, "sat0");
            frame.Cameras.Add(camera);
            camera.Resolution[axis] = 8192; // [pixels]
            camera.Resolution[1 - axis] = 32; // [pixels]
            CheckReply(Send(frame));
            frame.Settings = null;
            camera.UpdateCameraParameters = true;
            camera.Resolution[axis] = 8193; // [pixels]
            CheckReply(Send(frame), "8192");
            Assert.AreEqual(1, MessageList.TimestepsTotal);
            frame.Cameras.Clear();
            CheckReply(Send(frame));
            MessageList.CurrentIndex = 1;
            Assert.AreEqual(8192, MessageList.GetPlaybackCameraSettings(4).Resolution[axis]);
        }
        finally { DataManager.InNoDisplayMode = previous; }
    }

    [TestCase(8192, 32)]
    [TestCase(32, 8192)]
    [TestCase(513, 511)]
    [TestCase(1, 1)]
    public void LiveCameraAcceptsSupportedResolutionExactly(int width, int height)
    {
        var frame = Frame(1);
        var camera = CameraSetup(4, "sat0");
        camera.Resolution[0] = width; // [pixels]
        camera.Resolution[1] = height; // [pixels]
        frame.Cameras.Add(camera);
        CheckReply(Send(frame));
        CollectionAssert.AreEqual(camera.Resolution, MessageList.FirstMessage.Cameras[0].Resolution);
    }

    [TestCase("resolution", true)]
    [TestCase("position", true)]
    [TestCase("orientation", true)]
    [TestCase("resolution", false)]
    [TestCase("position", false)]
    [TestCase("orientation", false)]
    [TestCase("nonfinite", false)]
    public void IncompleteInstrumentSetupDoesNotReplaceLastValidSample(string missing, bool initial)
    {
        var frame = Frame(1);
        frame.Cameras.Add(CameraSetup(4, "sat0"));
        if (!initial) CheckReply(Send(frame));
        var invalid = frame.Clone();
        var camera = invalid.Cameras[0];
        if (!initial)
        {
            invalid.Settings = null;
            camera.UpdateCameraParameters = true;
        }
        camera.Resolution[0] = 180; // [pixels]
        switch (missing)
        {
            case "resolution": camera.Resolution.RemoveAt(1); break;
            case "position": camera.CameraPosB.Clear(); break;
            case "orientation": camera.CameraDirB.Clear(); break;
            case "nonfinite": camera.CameraDirB[2] = double.NaN; break;
        }
        CheckReply(Send(invalid), "Camera 4");
        Assert.AreEqual(initial ? 0 : 1, MessageList.TimestepsTotal);
        if (!initial) Assert.AreEqual(512, MessageList.CurrentMessage.Cameras[0].Resolution[0]);
        frame.Cameras[0].Resolution[0] = 160; // [pixels]
        CheckReply(Send(frame));
        Assert.AreEqual(160, MessageList.GetMessageAtIndex(MessageList.TimestepsTotal - 1).Cameras[0].Resolution[0]);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FractionalEpochCarriesAcrossMidnightAndBackOnSeek(bool paused)
    {
        var go = new GameObject("Clock", typeof(RectTransform));
        try
        {
            var clock = go.AddComponent<ItsAboutTime>();
            clock.simTimeElapsedText = go.AddComponent<TMPro.TextMeshProUGUI>();
            var frame = Frame(1);
            frame.Epoch = new Types.EpochDateTime
            {
                Year = 2025, Month = 12, Day = 31, Hours = 23, Minutes = 59, Seconds = 59.75 // [s]
            };
            CheckReply(Send(frame));
            frame.Epoch = null;
            frame.Settings = null;
            frame.CurrentTime.FrameNumber = 2;
            frame.CurrentTime.SimTimeElapsed = 0.5e9; // [ns]
            CheckReply(Send(frame));
            MessageList.PlaybackPaused = paused;
            MessageList.SetNextIndex(1);
            clock.SendMessage("UpdateMissionDateTimeDisplay");
            StringAssert.Contains("2026", clock.simTimeElapsedText.text);
            StringAssert.Contains(":00:00", clock.simTimeElapsedText.text);
            MessageList.SetNextIndex(0);
            clock.SendMessage("UpdateMissionDateTimeDisplay");
            StringAssert.Contains("2025", clock.simTimeElapsedText.text);
            StringAssert.Contains(":59:59", clock.simTimeElapsedText.text);
        }
        finally { Object.DestroyImmediate(go); }
    }

    [TestCase("model")]
    [TestCase("body")]
    [TestCase("parent")]
    public void SubsetPreservesFirstFrameBodyAndSpacecraftMetadata(string field)
    {
        var frame = Frame(2);
        frame.CelestialBodies.Add(new Types.CelestialBody {
            BodyName = "custom", Mu = 1, RadiusEq = 2, RadiusRatio = 1,
            Position = { 0, 0, 0 }, Velocity = { 0, 0, 0 } });
        frame.Spacecraft[0].ModelDictionaryKey = "3USat";
        frame.Spacecraft[1].ParentSpacecraftName = "sat0";
        CheckReply(Send(frame));
        var sample = frame.Clone();
        sample.Settings = null;
        sample.CurrentTime.FrameNumber = 2;
        sample.CurrentTime.SimTimeElapsed = 1e9;
        sample.Spacecraft[0].Position[0] = 4200; // [m]
        sample.Spacecraft[0].ModelDictionaryKey = "";
        sample.Spacecraft[1].ParentSpacecraftName = "";
        sample.CelestialBodies[0].Mu = 0;
        sample.CelestialBodies[0].RadiusEq = 0;
        sample.CelestialBodies[0].RadiusRatio = 0;
        CheckReply(Send(sample));
        var first = MessageList.MessageForRecording(1, 1);
        Assert.NotNull(first.Settings);
        Assert.AreEqual(4200, first.Spacecraft[0].Position[0]);
        Assert.IsEmpty(MessageList.GetMessageAtIndex(1).Spacecraft[0].ModelDictionaryKey);
        Assert.AreEqual("sat0", MessageList.GetMessageAtIndex(1).Spacecraft[1].ParentSpacecraftName);
        if (field == "model") Assert.AreEqual("3USat", first.Spacecraft[0].ModelDictionaryKey);
        if (field == "parent") Assert.AreEqual("sat0", first.Spacecraft[1].ParentSpacecraftName);
        if (field == "body") Assert.AreEqual(1, first.CelestialBodies[0].Mu);
    }

    [Test]
    public void LateBroadcastPreservesParentsBeforeAndAfterSetup()
    {
        MessageList.SettingsMessageReceived = false;
        for (int i = 0; i < 4; i++)
        {
            var frame = Frame(2);
            frame.CurrentTime.FrameNumber = i + 1;
            if (i == 2) frame.Spacecraft[1].ParentSpacecraftName = "sat0";
            else frame.Settings = null;
            Broadcast(frame);
        }
        Assert.IsTrue(MessageList.SettingsMessageReceived);
        Assert.AreEqual(4, MessageList.TimestepsTotal);
        for (int i = 0; i < 4; i++)
            Assert.AreEqual("sat0", MessageList.GetMessageAtIndex(i).Spacecraft[1].ParentSpacecraftName);
    }

    [TestCase(1, false)]
    [TestCase(1, true)]
    [TestCase(10000000, false)]
    [TestCase(10000000, true)]
    public void TrimAfterLateWheelSetupUsesTheNewSlotOrder(long bytes, bool hasExistingWheel)
    {
        string path = System.IO.Path.GetTempFileName();
        string clip = null;
        bool live = DataManager.IsLiveSim;
        try
        {
            DataManager.IsLiveSim = false;
            using (var output = System.IO.File.Create(path))
            {
                for (int i = 0; i < 100; i++)
                {
                    var frame = Frame(1);
                    frame.CurrentTime.FrameNumber = i + 1;
                    frame.CurrentTime.SimTimeElapsed = i * 1e9; // [ns]
                    if (i != 0 && i != 1) frame.Settings = null;
                    var wheels = frame.Spacecraft[0].ReactionWheels;
                    if (i != 0)
                    {
                        var added = new Types.ReactionWheel { WheelSpeed = i }; // [rad/s]
                        if (i == 1) added.SpinAxisVector.Add(new double[] { 0, 1, 0 });
                        wheels.Add(added);
                    }
                    if (hasExistingWheel)
                    {
                        var existing = new Types.ReactionWheel { WheelSpeed = 2 }; // [rad/s]
                        if (i <= 1) existing.SpinAxisVector.Add(new double[] { 1, 0, 0 });
                        wheels.Add(existing);
                    }
                    frame.WriteDelimitedTo(output);
                }
            }
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path, bytes));
            int originalCount = hasExistingWheel ? 1 : 0;
            Assert.AreEqual(originalCount, MessageList.MessageForRecording(0, 0).Spacecraft[0].ReactionWheels.Count);
            clip = MessageList.SaveMessageSubset($"late-wheel-{System.Guid.NewGuid():N}.bin", 90, 92);
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(clip));
            Assert.AreEqual(3, MessageList.TimestepsTotal);
            Assert.IsNull(LiveSceneCompatibility.CheckState(MessageList.FirstMessage, true));
            var wheelsAtStart = MessageList.FirstMessage.Spacecraft[0].ReactionWheels;
            Assert.AreEqual(originalCount + 1, wheelsAtStart.Count);
            CollectionAssert.AreEqual(new double[] { 0, 1, 0 }, wheelsAtStart[0].SpinAxisVector);
            Assert.AreEqual(90, wheelsAtStart[0].WheelSpeed);
            if (hasExistingWheel)
            {
                CollectionAssert.AreEqual(new double[] { 1, 0, 0 }, wheelsAtStart[1].SpinAxisVector);
                Assert.AreEqual(2, wheelsAtStart[1].WheelSpeed);
            }
            var next = MessageList.GetMessageAtIndex(1).Spacecraft[0].ReactionWheels;
            Assert.AreEqual(91, next[0].WheelSpeed);
            Assert.IsEmpty(next[0].SpinAxisVector);
        }
        finally
        {
            DataManager.IsLiveSim = live;
            System.IO.File.Delete(path);
            if (clip != null) System.IO.File.Delete(clip);
        }
    }

    [Test]
    public void DenseLegacySamplePreservesMountsWhenDeviceCountsChange()
    {
        var first = DeviceSetup();
        var next = first.Clone();
        next.CurrentTime.FrameNumber++;
        next.Settings = null;
        var craft = next.Spacecraft[0];
        craft.ReactionWheels.Insert(0, new Types.ReactionWheel { SpinAxisVector = { 1, 0, 0 } });
        craft.Thrusters.Insert(0, new Types.Thruster { ThrustVector = { 0, 1, 0 }, Position = { 0, 1, 0 } });
        craft.CSS.Insert(0, new Types.CoarseSunSensor { NormalVector = { 0, 1, 0 }, Position = { 1, 1, 0 } });
        MessageList.AddLiveMessage(first);
        MessageList.AddLiveMessage(next);
        Assert.AreEqual(craft, MessageList.MessageForRecording(1, 1).Spacecraft[0]);
    }

    [TestCase(1)]
    [TestCase(10000000)]
    public void SparseRecordingRetainsParentAndDeviceReadingsAcrossSeeks(long bytes)
    {
        bool live = DataManager.IsLiveSim;
        string path = System.IO.Path.GetTempFileName();
        try
        {
            DataManager.IsLiveSim = false;
            using (var output = System.IO.File.Create(path))
            {
                for (int i = 0; i < 101; i++)
                {
                    var frame = i == 0 ? DeviceSetup() : DeviceTelemetry();
                    frame.CurrentTime.FrameNumber = i + 1;
                    frame.CurrentTime.SimTimeElapsed = i * 1e9; // [ns]
                    var panel = Frame(2).Spacecraft[1];
                    if (i == 0) panel.ParentSpacecraftName = "sat0";
                    frame.Spacecraft.Add(panel);
                    frame.WriteDelimitedTo(output);
                }
            }
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path, bytes));
            foreach (int i in new[] { 90, 1 })
            {
                MessageList.SetNextIndex(i, true);
                if (MessageList.DesiredNextIndex != -1) MessageList.SetNextIndex(i, true);
                var sample = MessageList.CurrentMessage;
                Assert.AreEqual(i + 1, sample.CurrentTime.FrameNumber);
                Assert.AreEqual("sat0", sample.Spacecraft[1].ParentSpacecraftName);
                Assert.IsEmpty(sample.Spacecraft[0].ReactionWheels[0].SpinAxisVector);
                CheckDeviceSnapshot(MessageList.MessageForRecording(i, i).Spacecraft[0]);
            }
        }
        finally { DataManager.IsLiveSim = live; System.IO.File.Delete(path); }
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    public void CompressedRecordingKeepsRunBreakAfterReload(int stride)
    {
        var old = DataManager.IsLiveSim;
        var path = System.IO.Path.GetTempFileName();
        try
        {
            DataManager.IsLiveSim = true;
            for (int i = 0; i < 6; i++)
            {
                var f = Frame(1);
                if (i % 3 != 0) f.Settings = null;
                f.CurrentTime.FrameNumber = i % 3 + 1;
                f.CurrentTime.SimTimeElapsed = i % 3 * 1e9;
                CheckReply(Send(f));
            }
            MessageList.SetNextIndex(3);
            var selected = MessageList.CurrentMessage;
            MessageList.CompressLiveMessages(1, stride);
            Assert.AreSame(selected, MessageList.CurrentMessage);
            int restart = 1;
            while (restart < MessageList.TimestepsTotal && !MessageList.IsRunStart(restart)) restart++;
            Assert.IsTrue(MessageList.IsRunStart(restart), "live");
            using (var stream = System.IO.File.Create(path))
                for (int i = 0; i < MessageList.TimestepsTotal; i++)
                    MessageList.MessageForRecording(i, 0).WriteDelimitedTo(stream);
            DataManager.IsLiveSim = false;
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path));
            Assert.IsTrue(MessageList.IsRunStart(restart), "reopened");
            Assert.AreEqual(3, MessageList.GetMessageAtIndex(restart - 1).CurrentTime.FrameNumber);
            Assert.AreEqual(1, MessageList.GetMessageAtIndex(restart).CurrentTime.FrameNumber);
        }
        finally { DataManager.IsLiveSim = old; System.IO.File.Delete(path); }
    }

    [TestCase("thruster")]
    [TestCase("css")]
    [TestCase("tag")]
    [TestCase("sensor limit")]
    [TestCase("readings")]
    [TestCase("thrust only")]
    public void ReconnectChecksThrusterAndSunSensorGeometry(string change)
    {
        var frame = Frame(1);
        frame.CurrentTime.FrameNumber = 12;
        frame.Spacecraft[0].Thrusters.Add(new Types.Thruster {
            MaxThrust = 1, ThrusterTag = "main", Position = { 0, 1, 0 }, ThrustVector = { 1, 0, 0 } });
        frame.Spacecraft[0].CSS.Add(new Types.CoarseSunSensor {
            FieldOfView = 60, MaxMsmt = 1, NormalVector = { 1, 0, 0 }, Position = { 1, 1, 1 } });
        CheckReply(Send(frame));
        frame.CurrentTime.FrameNumber = 1;
        if (change == "thruster") frame.Spacecraft[0].Thrusters[0].Position[1] = -1;
        if (change == "css") frame.Spacecraft[0].CSS[0].FieldOfView = 120;
        if (change == "tag") frame.Spacecraft[0].Thrusters[0].ThrusterTag = "other";
        if (change == "sensor limit") frame.Spacecraft[0].CSS[0].MaxMsmt = 2;
        if (change == "readings") frame.Spacecraft[0].CSS[0].CurrentMsmt = 0.5;
        if (change == "thrust only") frame.Spacecraft[0].Thrusters[0].CurrentThrust = .2;
        var reply = Send(frame);
        bool accepted = change == "thrust only" || change == "readings";
        Assert.AreEqual(accepted ? "OK" : "SCENE_MISMATCH", reply[0].ConvertToString());
        Assert.AreEqual(accepted ? 2 : 1, MessageList.TimestepsTotal);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void BroadcastLearnsCameraMountsFromFirstCompleteSetup(bool sparse)
    {
        MessageList.SettingsMessageReceived = false;
        var setup = Frame(1);
        setup.Cameras.Add(CameraSetup(17, "sat0"));
        var telemetry = setup.Clone();
        telemetry.Settings = null;
        if (sparse) telemetry.Cameras.Clear();
        Broadcast(telemetry);
        Assert.IsFalse(MessageList.SettingsMessageReceived);
        setup.CurrentTime.FrameNumber = 2;
        Broadcast(setup);
        Assert.IsTrue(MessageList.SettingsMessageReceived);
        Assert.AreEqual(1, MessageList.FirstMessage.Cameras.Count);
        Assert.AreEqual(17, MessageList.MessageForRecording(0, 0).Cameras[0].CameraID);
        Assert.AreEqual(1, MessageList.FirstMessage.CurrentTime.FrameNumber);
        setup.Cameras.Clear();
        Broadcast(setup);
        Assert.AreEqual(2, MessageList.TimestepsTotal, "Later setups must retain every camera");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LateCameraSetupMustBeValidAndArriveBeforeTimeout(bool expired)
    {
        MessageList.SettingsMessageReceived = false;
        var telemetry = Frame(1);
        telemetry.Settings = null;
        Broadcast(telemetry);
        if (expired) Assert.IsTrue(MessageList.TryExpireBroadcastSettings());
        var setup = Frame(1);
        setup.Settings.Ambient = -1;
        setup.Settings.SpacecraftShadowBrightness = -1;
        setup.Cameras.Add(CameraSetup(17, expired ? "sat0" : "unknown"));
        Broadcast(setup);
        Assert.IsFalse(MessageList.SettingsMessageReceived);
        Assert.IsEmpty(MessageList.FirstMessage.Cameras);
        Assert.AreEqual(1, MessageList.TimestepsTotal);
    }

    [TestCase("time")]
    [TestCase("position")]
    [TestCase("velocity")]
    [TestCase("rotation")]
    [TestCase("nonfinite")]
    [TestCase("clock")]
    [TestCase("valid")]
    public void LiveStateIsValidatedBeforePublication(string field)
    {
        var frame = Frame(1);
        CheckReply(Send(frame));
        frame.Settings = null;
        frame.CurrentTime.FrameNumber = 2;
        var craft = frame.Spacecraft[0];
        if (field == "nonfinite") craft.Velocity[2] = double.NaN;
        if (field == "clock") frame.CurrentTime.SimTimeElapsed = double.PositiveInfinity;
        if (field == "time") frame.CurrentTime = null;
        if (field == "position") craft.Position.Clear();
        if (field == "velocity") craft.Velocity.Clear();
        if (field == "rotation") craft.Rotation.Clear();
        var response = Send(frame);
        Assert.AreEqual(field == "valid" ? "OK" : "SCENE_MISMATCH", response[0].ConvertToString());
        Assert.AreEqual(field == "valid" ? 2 : 1, MessageList.TimestepsTotal);
    }

    [TestCase("position")]
    [TestCase("velocity")]
    [TestCase("rotation")]
    [TestCase("omitted")]
    [TestCase("zero")]
    public void BroadcastChecksFirstBodyStateAndCanRecover(string field)
    {
        MessageList.SettingsMessageReceived = false;
        var frame = Frame(1);
        var body = new Types.CelestialBody { BodyName = "earth", Position = { 0, 0, 0 }, Velocity = { 0, 0, 0 } };
        frame.CelestialBodies.Add(body);
        var valid = frame.Clone();
        if (field == "position") body.Position.Clear();
        if (field == "velocity") body.Velocity[1] = double.NaN;
        if (field == "rotation") body.Rotation.Add(1);
        if (field == "zero") body.Rotation.Add(new double[9]);
        bool accepted = field == "omitted" || field == "zero";
        Broadcast(frame);
        Assert.AreEqual(accepted, MessageList.SettingsMessageReceived);
        Assert.AreEqual(accepted ? 1 : 0, MessageList.TimestepsTotal);
        Broadcast(valid);
        Assert.IsTrue(MessageList.SettingsMessageReceived);
        Assert.AreEqual(accepted ? 2 : 1, MessageList.TimestepsTotal);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void CameraMountMustResolveToOneSpacecraft(bool named)
    {
        var frame = Frame(2);
        frame.Spacecraft[0].SpacecraftName = named ? "SC0" : "";
        frame.Spacecraft[1].SpacecraftName = "SC0";
        frame.Cameras.Add(CameraSetup(1, "SC0"));
        CheckReply(Send(frame), "ambiguous spacecraft parent");
        Assert.AreEqual(0, MessageList.TimestepsTotal);
    }

    [Test]
    public void UnrelatedDuplicateNamesDoNotInvalidateCameraMount()
    {
        var frame = Frame(3);
        frame.Spacecraft[1].SpacecraftName = frame.Spacecraft[0].SpacecraftName;
        frame.Cameras.Add(CameraSetup(1, "sat2"));
        CheckReply(Send(frame));
    }

    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    public void ActualLinesResetDefaultColorsAtRunBoundaries(bool orbit, bool incremental)
    {
        var go = new GameObject("colors");
        try
        {
            var plot = go.AddComponent<TruePathLinePlotter>();
            plot.isOrbitLine = orbit;
            var first = Frame(1);
            first.CurrentTime.FrameNumber = 9;
            first.Spacecraft[0].TrueTrajectoryLineColor.Add(new[] { 255, 0, 0 });
            first.Spacecraft[0].GroundTrackLineColor.Add(new[] { 255, 0, 0 });
            MessageList.AddLiveMessage(first);
            var sparse = Frame(1);
            sparse.Settings = null;
            sparse.CurrentTime.FrameNumber = 10;
            MessageList.AddLiveMessage(sparse);
            var next = Frame(1);
            next.CurrentTime.FrameNumber = 5;
            MessageList.AddLiveMessage(next);
            var colored = Frame(1);
            colored.Spacecraft[0].TrueTrajectoryLineColor.Add(new[] { 0, 255, 0 });
            colored.Spacecraft[0].GroundTrackLineColor.Add(new[] { 0, 255, 0 });
            MessageList.AddLiveMessage(colored);
            Assert.IsTrue(MessageList.IsRunStart(2));
            Assert.IsTrue(MessageList.IsRunStart(3));
            if (incremental)
            {
                plot.RecordLineColor(0, first.Spacecraft[0]);
                plot.RecordLineColor(1, sparse.Spacecraft[0]);
                plot.RecordLineColor(2, next.Spacecraft[0]);
                plot.RecordLineColor(3, colored.Spacecraft[0]);
            }
            else MessageList.GetTruePathColorHistory(plot, 0, orbit);

            CollectionAssert.AreEqual(new[] { 0, 2, 3 }, plot.colorChangeIndices);
            CollectionAssert.AreEqual(new[] { Color.red, plot.defaultTruePathColor, Color.green }, plot.lineColors);
        }
        finally { Object.DestroyImmediate(go); }
    }

    [TestCase("position")]
    [TestCase("normal")]
    [TestCase("zero normal")]
    [TestCase("field of view")]
    [TestCase("too many angles")]
    [TestCase("nonfinite angle")]
    [TestCase("extreme angle")]
    [TestCase("size")]
    [TestCase("no settings")]
    public void InvalidSensorSetupCannotStartALiveScene(string field)
    {
        var frame = DeviceSetup();
        var sensor = frame.Spacecraft[0].GenericSensors[0];
        switch (field)
        {
            case "position": sensor.Position.RemoveAt(2); break;
            case "normal": sensor.NormalVector.Clear(); break;
            case "zero normal": sensor.NormalVector[1] = 0; break;
            case "no settings":
                frame.Settings = null;
                goto case "field of view";
            case "field of view": sensor.FieldOfView.Clear(); break;
            case "too many angles": sensor.FieldOfView.Add(new[] { 25.0, 30.0 }); break; // [deg]
            case "nonfinite angle": sensor.FieldOfView.Add(double.NaN); break;
            case "extreme angle": sensor.FieldOfView[0] = 1e9; break; // [deg]
            case "size": sensor.Size = double.PositiveInfinity; break;
        }
        var reply = Send(frame);
        CheckReply(reply, "Generic sensor 0 on spacecraft 0");
        if (field == "field of view") StringAssert.Contains(field, reply[1].ConvertToString());
        Assert.AreEqual(0, MessageList.TimestepsTotal);
        CheckReply(Send(DeviceSetup()));
    }

    [TestCase(0)]
    [TestCase(30)]
    [TestCase(-1)]
    public void SparseSensorTelemetryKeepsSetupGeometry(int secondAngle)
    {
        var frame = DeviceSetup();
        var angles = frame.Spacecraft[0].GenericSensors[0].FieldOfView;
        if (secondAngle != 0) angles.Add(secondAngle); // [deg]
        CheckReply(Send(frame));
        CheckReply(Send(DeviceTelemetry()));
        CollectionAssert.AreEqual(angles, MessageList.FirstMessage.Spacecraft[0].GenericSensors[0].FieldOfView);
    }

    [Test]
    public void LateSensorSetupMustBeValidBeforeBroadcastBinding()
    {
        MessageList.SettingsMessageReceived = false;
        Broadcast(DeviceTelemetry());
        var invalid = DeviceSetup();
        invalid.Spacecraft[0].GenericSensors[0].FieldOfView.Clear();
        Broadcast(invalid);
        Assert.IsFalse(MessageList.SettingsMessageReceived);
        Assert.AreEqual(1, MessageList.TimestepsTotal);
        Broadcast(DeviceSetup());
        Assert.IsTrue(MessageList.SettingsMessageReceived);
        CheckDeviceSnapshot(MessageList.FirstMessage.Spacecraft[0]);
    }

    [TestCase(true, "axes")]
    [TestCase(false, "axes")]
    [TestCase(false, "nonfinite")]
    [TestCase(false, "overflow")]
    [TestCase(false, "position")]
    public void InvalidEllipsoidGeometryIsNotPublished(bool first, string field)
    {
        var frame = Frame(1);
        var shape = new Types.Ellipsoid { UseBodyFrame = 1 };
        frame.Spacecraft[0].Ellipsoids.Add(shape);
        if (!first)
        {
            CheckReply(Send(frame)); // Disabled ellipsoids need no dimensions.
            frame.Settings = null;
        }
        shape.IsOn = 1;
        shape.SemiMajorAxes.Add(new[] { 2.0, 3.0, 4.0 }); // [m]
        var valid = frame.Clone();
        switch (field)
        {
            case "axes": shape.SemiMajorAxes.RemoveAt(2); break;
            case "nonfinite": shape.SemiMajorAxes[1] = double.NaN; break;
            case "overflow": shape.SemiMajorAxes[0] = float.MaxValue; break;
            case "position": shape.Position.Add(new[] { 1.0, double.PositiveInfinity, 0.0 }); break;
        }
        CheckReply(Send(frame), "Ellipsoid 0 on spacecraft 0");
        Assert.AreEqual(first ? 0 : 1, MessageList.TimestepsTotal);
        CheckReply(Send(valid)); // An isolated bad sample does not require a new setup.
    }

    [Test]
    public void MissingSensorTelemetryHidesTheConeUntilTheDeviceReturns()
    {
        var unit = Object.Instantiate(Resources.Load<GenericSensorHUDMethods>(
            "Prefabs/SpacecraftHUD/GenericSensorHUD"));
        try
        {
            var cone = unit.visibleCone.transform.parent.gameObject;
            cone.SetActive(true);
            MessageList.AddLiveMessage(DeviceSetup());
            MessageList.AddLiveMessage(Frame(1));
            MessageList.CurrentIndex = 1;
            unit.SendMessage("FixedUpdate");
            Assert.IsFalse(cone.activeSelf);
            MessageList.CurrentIndex = 0;
            unit.SendMessage("FixedUpdate");
            Assert.IsTrue(cone.activeSelf);
        }
        finally { Object.DestroyImmediate(unit.gameObject); }
    }

    [TestCase("sensor")]
    [TestCase("axes")]
    [TestCase("missing")]
    public void RecordedHudGeometrySkipsInvalidDevicesAndRecovers(string field)
    {
        string path = System.IO.Path.GetTempFileName();
        var parent = new GameObject("Recording");
        bool live = DataManager.IsLiveSim;
        string console = VizardGUISettings.ConsoleMsgText;
        try
        {
            DataManager.IsLiveSim = false;
            var frame = DeviceSetup();
            var shape = new Types.Ellipsoid { IsOn = 1, UseBodyFrame = 1, SemiMajorAxes = { 2, 3, 4 } }; // [m]
            frame.Spacecraft[0].Ellipsoids.Add(shape);
            if (field == "sensor") frame.Spacecraft[0].GenericSensors[0].FieldOfView.Clear();
            using (var stream = System.IO.File.Create(path))
            {
                for (int i = 0; i < 3; ++i)
                {
                    var sample = frame.Clone();
                    sample.CurrentTime.FrameNumber = i + 1;
                    sample.CurrentTime.SimTimeElapsed = i * 1e9; // [ns]
                    if (i == 1 && field == "axes") sample.Spacecraft[0].Ellipsoids[0].SemiMajorAxes.RemoveAt(2);
                    if (i == 1 && field == "missing") sample.Spacecraft[0].Ellipsoids.Clear();
                    sample.WriteDelimitedTo(stream);
                }
            }
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path, FullBufferSize));
            if (field == "sensor")
            {
                var unit = Object.Instantiate(Resources.Load<GenericSensorHUDMethods>(
                    "Prefabs/SpacecraftHUD/GenericSensorHUD"), parent.transform);
                Assert.IsNull(unit.InitializeGenericSensorHUDUnit(0, 0, 1, false));
                Assert.IsFalse(unit.gameObject.activeSelf);
                return;
            }

            var hud = Object.Instantiate(Resources.Load<EllipsoidHUDMethods>(
                "Prefabs/SpacecraftHUD/EllipsoidHUD"), parent.transform);
            hud.InitializeEllipsoid(0, parent, 0, -1);
            foreach (int index in new[] { 0, 1, 2, 1, 0 })
            {
                MessageList.CurrentIndex = index;
                hud.SendMessage("Update");
                Assert.AreEqual(index != 1, hud.myEllipsoid.activeSelf);
            }
        }
        finally
        {
            Object.DestroyImmediate(parent);
            DataManager.IsLiveSim = live;
            VizardGUISettings.ConsoleMsgText = console;
            System.IO.File.Delete(path);
        }
    }

    [TestCase("reaction wheel", "short")]
    [TestCase("reaction wheel", "zero")]
    [TestCase("thruster", "position")]
    [TestCase("thruster", "short")]
    [TestCase("thruster", "zero")]
    [TestCase("sun sensor", "position")]
    [TestCase("sun sensor", "short")]
    [TestCase("sun sensor", "zero")]
    [TestCase("light", "position")]
    [TestCase("light", "short")]
    [TestCase("light", "zero")]
    [TestCase("transceiver", "position")]
    [TestCase("transceiver", "short")]
    [TestCase("transceiver", "zero")]
    [TestCase("transceiver", "nonfinite")]
    public void LiveDeviceMountMustBeUsableBeforeSceneCreation(string kind, string issue)
    {
        var broken = DeviceSetup();
        var sc = broken.Spacecraft[0];
        var (position, axis) = kind switch
        {
            "reaction wheel" => (sc.ReactionWheels[0].Position, sc.ReactionWheels[0].SpinAxisVector),
            "thruster" => (sc.Thrusters[0].Position, sc.Thrusters[0].ThrustVector),
            "sun sensor" => (sc.CSS[0].Position, sc.CSS[0].NormalVector),
            "light" => (sc.Lights[0].Position, sc.Lights[0].NormalVector),
            _ => (sc.Transceivers[0].Position, sc.Transceivers[0].NormalVector)
        };
        if (issue == "position") position.RemoveAt(2);
        if (issue == "short") axis.RemoveAt(2);
        if (issue == "zero") axis[0] = axis[1] = axis[2] = 0;
        if (issue == "nonfinite") position[0] = double.PositiveInfinity;
        CheckReply(Send(broken), kind);
        Assert.AreEqual(0, MessageList.TimestepsTotal);
        CheckReply(Send(DeviceSetup()));
        CheckReply(Send(DeviceTelemetry()));
        Assert.AreEqual(2, MessageList.TimestepsTotal);
    }

    private static VizMessage DeviceSetup()
    {
        var f = Frame(1);
        // Positions in m, fields of view in degrees and speeds in rad/s.
        f.Spacecraft[0].GenericSensors.Add(new Types.GenericSensor {
            Position = { 1, 2, 3 }, NormalVector = { 0, 1, 0 }, FieldOfView = { 20 }, Label = "sensor" });
        f.Spacecraft[0].Transceivers.Add(new Types.Transceiver {
            Position = { 0, 2, 0 }, NormalVector = { 0, 1, 0 }, FieldOfView = 20 });
        f.Spacecraft[0].Lights.Add(new Types.Light {
            Position = { 0, 1, 0 }, NormalVector = { 1, 0, 0 }, FieldOfView = 20 });
        f.Spacecraft[0].ReactionWheels.Add(new Types.ReactionWheel {
            Position = { 1, 0, 0 }, SpinAxisVector = { 0, 1, 0 }, MaxSpeed = 100 });
        f.Spacecraft[0].CSS.Add(new Types.CoarseSunSensor {
            Position = { 1, 0, 0 }, NormalVector = { 0, 0, 1 }, FieldOfView = 50, MaxMsmt = 1 });
        f.Spacecraft[0].Thrusters.Add(new Types.Thruster {
            Position = { 1, 0, 0 }, ThrustVector = { 1, 0, 0 }, ThrusterTag = "main" });
        f.Spacecraft[0].StorageDevices.Add(new Types.GenericStorage { Label = "battery", Units = "J" });
        return f;
    }

    private static VizMessage DeviceTelemetry()
    {
        var sample = Frame(1);
        sample.Settings = null;
        var sc = sample.Spacecraft[0];
        sc.GenericSensors.Add(new Types.GenericSensor { ActivityStatus = 1, IsHidden = true });
        sc.ReactionWheels.Add(new Types.ReactionWheel { WheelSpeed = 9 }); // [rad/s]
        sc.CSS.Add(new Types.CoarseSunSensor { CurrentMsmt = 0.25 });
        sc.Thrusters.Add(new Types.Thruster { CurrentThrust = 2, Color = { 255, 0, 0 } }); // [N]
        sc.Transceivers.Add(new Types.Transceiver { TransmitStatus = 2, AnimationSpeed = 4 });
        sc.Lights.Add(new Types.Light { LightOn = 1 });
        sc.StorageDevices.Add(new Types.GenericStorage { CurrentValue = 42, MaxValue = 100 }); // [J]
        return sample;
    }

    [TestCase("Slewing")]
    [TestCase("")]
    public void SensorAndStatusTextAreTelemetryAcrossRecordingBoundaries(string text)
    {
        var setup = DeviceSetup();
        var sample = setup.Clone();
        var craft = sample.Spacecraft[0];
        craft.DisplayLabel = "Observer";
        craft.StatusText = "Battery 72%";
        craft.ShowLabel = 1;
        craft.GenericSensors[0].Label = text;
        craft.GenericSensors[0].ShowLabel = -1;
        sample.CurrentTime.FrameNumber++;
        var compatibility = new LiveSceneCompatibility(setup);
        Assert.IsNull(compatibility.GetMismatch(sample));
        MessageList.AddLiveMessage(setup);
        MessageList.AddLiveMessage(sample);
        var restored = VizMessage.Parser.ParseFrom(MessageList.MessageForRecording(1, 1).ToByteArray()).Spacecraft[0];
        Assert.AreEqual("Observer", restored.DisplayLabel);
        Assert.AreEqual("Battery 72%", restored.StatusText);
        Assert.AreEqual(1, restored.ShowLabel);
        Assert.IsTrue(restored.GenericSensors[0].HasLabel);
        Assert.AreEqual(text, restored.GenericSensors[0].Label);
        Assert.AreEqual(-1, restored.GenericSensors[0].ShowLabel);
        Assert.AreEqual("sensor", MessageList.FirstMessage.Spacecraft[0].GenericSensors[0].Label);
        craft.GenericSensors[0].Position[0] += 1; // [m]
        Assert.IsNotNull(compatibility.GetMismatch(sample));
    }

    [TestCase("sensor")]
    [TestCase("")]
    public void TrimmedRecordingRestoresOmittedSensorTextAfterTemporaryTitle(string initial)
    {
        var setup = DeviceSetup();
        setup.Spacecraft[0].GenericSensors[0].Label = initial;
        var temporary = DeviceTelemetry();
        temporary.Spacecraft[0].GenericSensors[0].Label = "Busy";
        var omitted = DeviceTelemetry();
        MessageList.AddLiveMessage(setup);
        MessageList.AddLiveMessage(temporary);
        MessageList.AddLiveMessage(omitted);
        Assert.AreEqual("Busy", MessageList.MessageForRecording(1, 1).Spacecraft[0].GenericSensors[0].Label);
        var restored = MessageList.MessageForRecording(2, 1).Spacecraft[0].GenericSensors[0];
        Assert.IsTrue(restored.HasLabel);
        Assert.AreEqual(initial, restored.Label);
        Assert.IsFalse(omitted.Spacecraft[0].GenericSensors[0].HasLabel);
        Assert.IsFalse(MessageList.MessageForRecording(2, 0).Spacecraft[0].GenericSensors[0].HasLabel);
    }

    [Test]
    public void TrimmedRecordingKeepsCurrentLineAndSpriteSelectionsAndReturnsToFleetDefaults()
    {
        var setup = Frame(1);
        setup.Spacecraft[0].ShowOsculatingOrbitLine = 1;
        var compatibility = new LiveSceneCompatibility(setup);
        var sample = Frame(1);
        sample.CurrentTime.FrameNumber = 2;
        sample.Settings = null;
        var craft = sample.Spacecraft[0];
        craft.AlwaysShowAsSprite = true;
        craft.ShowOsculatingOrbitLine = -1;
        craft.ShowTrueTrajectoryLine = 1;
        craft.ShowOsculatingGroundTrack = 1;
        craft.ShowTrueTrajectoryGroundTrack = -1;
        var inherit = Frame(1);
        inherit.CurrentTime.FrameNumber = 3;
        inherit.Settings = null;
        Assert.IsNull(compatibility.GetMismatch(sample));
        Assert.IsNull(compatibility.GetMismatch(inherit));
        MessageList.AddLiveMessage(setup);
        MessageList.AddLiveMessage(sample);
        MessageList.AddLiveMessage(inherit);

        Types.Spacecraft Read(int index) =>
            VizMessage.Parser.ParseFrom(MessageList.MessageForRecording(index, 1).ToByteArray()).Spacecraft[0];
        var selected = Read(1);
        Assert.IsTrue(selected.AlwaysShowAsSprite);
        Assert.AreEqual(-1, selected.ShowOsculatingOrbitLine);
        Assert.AreEqual(1, selected.ShowTrueTrajectoryLine);
        Assert.AreEqual(1, selected.ShowOsculatingGroundTrack);
        Assert.AreEqual(-1, selected.ShowTrueTrajectoryGroundTrack);
        var reset = Read(2);
        Assert.IsFalse(reset.AlwaysShowAsSprite);
        Assert.Zero(reset.ShowOsculatingOrbitLine);
        Assert.Zero(reset.ShowTrueTrajectoryLine);
        Assert.Zero(reset.ShowOsculatingGroundTrack);
        Assert.Zero(reset.ShowTrueTrajectoryGroundTrack);
    }

    [Test]
    public void StationLabelUpdatesDistinguishAbsenceFromClearAndInherit()
    {
        var station = new Types.Location { StationName = "A", Label = "Ready", ShowLabel = 1 };
        var retained = MessageList.MergeLocation(station, new Types.Location { StationName = "A" });
        Assert.AreEqual("Ready", retained.Label);
        Assert.AreEqual(1, retained.ShowLabel);
        var cleared = MessageList.MergeLocation(retained, new Types.Location { StationName = "A", Label = "", ShowLabel = 0 });
        Assert.IsTrue(cleared.HasLabel && cleared.HasShowLabel);
        Assert.AreEqual("", cleared.Label);
        Assert.AreEqual(0, cleared.ShowLabel);
        Assert.AreEqual("Ready", station.Label);
    }

    private static void CheckDeviceSnapshot(Types.Spacecraft actual)
    {
        var expected = DeviceSetup().Spacecraft[0];
        expected.GenericSensors[0].ActivityStatus = 1;
        expected.GenericSensors[0].IsHidden = true;
        expected.ReactionWheels[0].WheelSpeed = 9; // [rad/s]
        expected.CSS[0].CurrentMsmt = 0.25;
        expected.Thrusters[0].CurrentThrust = 2; // [N]
        expected.Thrusters[0].Color.Add(new[] { 255, 0, 0 });
        expected.Transceivers[0].TransmitStatus = 2;
        expected.Transceivers[0].AnimationSpeed = 4;
        expected.Lights[0].LightOn = 1;
        expected.StorageDevices[0].CurrentValue = 42; // [J]
        expected.StorageDevices[0].MaxValue = 100; // [J]
        Assert.AreEqual(expected, actual);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RecordingBoundaryRestoresDeviceSetupWithoutReplacingTelemetry(bool rolling)
    {
        var old = (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit);
        try
        {
            DataManager.InNoDisplayMode = rolling;
            DataManager.SaveMsgFileOnQuit = false;
            MessageList.AddLiveMessage(DeviceSetup());
            int first = rolling ? 21 : 1;
            for (int i = 1; i <= (rolling ? 40 : 1); i++)
            {
                var sample = DeviceTelemetry();
                sample.CurrentTime.FrameNumber = i + 1;
                MessageList.AddLiveMessage(sample);
            }
            var output = MessageList.MessageForRecording(first, first);
            var restored = VizMessage.Parser.ParseFrom(output.ToByteArray());
            CheckDeviceSnapshot(restored.Spacecraft[0]);
            Assert.IsEmpty(MessageList.GetMessageAtIndex(first).Spacecraft[0].GenericSensors[0].Position);
            Assert.AreEqual(0, MessageList.FirstMessage.Spacecraft[0].ReactionWheels[0].WheelSpeed);
        }
        finally { (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit) = old; }
    }

    [Test]
    public void TrimmedRecordingUsesTheMostRecentRunSetup()
    {
        var initial = DeviceSetup();
        initial.CurrentTime.FrameNumber = 10;
        MessageList.AddLiveMessage(initial);
        var restart = DeviceSetup();
        restart.Spacecraft[0].GenericSensors[0].Position[0] = 4; // [m]
        MessageList.AddLiveMessage(restart);
        MessageList.AddLiveMessage(DeviceTelemetry());
        var last = MessageList.MessageForRecording(2, 2);
        Assert.AreEqual(4, last.Spacecraft[0].GenericSensors[0].Position[0]);
        Assert.AreEqual(1, last.Spacecraft[0].GenericSensors[0].ActivityStatus);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LateBroadcastRestoresDevicesAndAcceptsRepeatedSetup(bool repeat)
    {
        MessageList.SettingsMessageReceived = false;
        Broadcast(DeviceTelemetry());
        var setup = DeviceSetup();
        Assert.IsFalse(MessageList.TryExpireBroadcastSettings(), "Missing mounts require a full setup.");
        setup.CurrentTime.FrameNumber = 2;
        Broadcast(setup);
        Assert.IsTrue(MessageList.SettingsMessageReceived);
        if (repeat)
        {
            setup.CurrentTime.FrameNumber = 3;
            Broadcast(setup);
            Assert.AreEqual(3, MessageList.TimestepsTotal);
        }
        CheckDeviceSnapshot(MessageList.FirstMessage.Spacecraft[0]);
        CheckDeviceSnapshot(MessageList.MessageForRecording(0, 0).Spacecraft[0]);
        Assert.IsEmpty(MessageList.GetMessageAtIndex(0).Spacecraft[0].GenericSensors[0].NormalVector);
    }

    private sealed class CameraFactoryProbe : SecondaryCamerasFactory
    {
        internal readonly System.Collections.Generic.List<long> Created = new();
        internal override void CreateInstrumentCamera(Types.CameraConfig config) => Created.Add(config.CameraID);
    }

    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void InstrumentCameraFactoryUsesCompletedBroadcastSetup(bool sparse, bool headless)
    {
        bool previous = DataManager.InNoDisplayMode;
        var go = new GameObject("Broadcast camera factory");
        try
        {
            DataManager.InNoDisplayMode = headless;
            MessageList.SettingsMessageReceived = false;
            var setup = Frame(1);
            setup.Cameras.Add(CameraSetup(17, "sat0"));
            var telemetry = setup.Clone();
            telemetry.Settings = null;
            if (sparse) telemetry.Cameras.Clear();
            Broadcast(telemetry);
            setup.CurrentTime.FrameNumber = 2;
            Broadcast(setup);
            setup.CurrentTime.FrameNumber = 3;
            Broadcast(setup);
            Assert.IsTrue(MessageList.SettingsMessageReceived);
            Assert.AreEqual(0, MessageList.CurrentIndex);
            Assert.AreEqual(3, MessageList.TimestepsTotal);
            var factory = go.AddComponent<CameraFactoryProbe>();
            factory.CreateInstrumentCameras();
            if (headless) Assert.IsEmpty(factory.Created);
            else CollectionAssert.AreEqual(new long[] { 17 }, factory.Created);
        }
        finally
        {
            DataManager.InNoDisplayMode = previous;
            Object.DestroyImmediate(go);
        }
    }

    [TestCase("sensor")]
    [TestCase("sensor FOV")]
    [TestCase("radio")]
    [TestCase("light")]
    [TestCase("light intensity")]
    [TestCase("activity")]
    [TestCase("sparse")]
    public void LiveSceneChecksDeviceMountsButAcceptsTelemetry(string change)
    {
        var frame = DeviceSetup();
        frame.CurrentTime.FrameNumber = 9;
        CheckReply(Send(frame));
        frame.CurrentTime.FrameNumber = 1;
        var craft = frame.Spacecraft[0];
        switch (change)
        {
            case "sensor": craft.GenericSensors[0].Position[1] += 1; break; // [m]
            case "sensor FOV": craft.GenericSensors[0].FieldOfView[0] += 5; break; // [deg]
            case "radio": craft.Transceivers[0].NormalVector[1] = -1; break;
            case "light": craft.Lights[0].Position[1] += 1; break; // [m]
            case "light intensity": craft.Lights[0].Intensity = 2; break;
            case "activity":
                craft.GenericSensors[0].ActivityStatus = 1;
                craft.Lights[0].LightOn = 1;
                craft.Transceivers[0].TransmitStatus = 1;
                craft.Transceivers[0].AnimationSpeed = 2;
                break;
            case "sparse": frame = DeviceTelemetry(); break;
        }
        bool accepted = change == "activity" || change == "sparse";
        Assert.AreEqual(accepted ? "OK" : "SCENE_MISMATCH", Send(frame)[0].ConvertToString());
        Assert.AreEqual(accepted ? 2 : 1, MessageList.TimestepsTotal);
    }

    [TestCase(false, "subset")]
    [TestCase(true, "subset")]
    [TestCase(false, "compress")]
    [TestCase(true, "compress")]
    [TestCase(false, "original")]
    public void ActualLineColorsSurviveSubsetsAndCompression(bool ground, string mode)
    {
        var wasLive = DataManager.IsLiveSim;
        var go = new GameObject("Actual line colors");
        try
        {
            DataManager.IsLiveSim = true;
            for (int i = 0; i < 5; i++)
            {
                var data = Frame(1);
                data.CurrentTime.FrameNumber = i + 1;
                if (i != 0) data.Settings = null;
                if (i == 1)
                {
                    var sc = data.Spacecraft[0];
                    sc.TrueTrajectoryLineColor.Add(new[] {255, 0, 0});
                    sc.GroundTrackLineColor.Add(new[] {255, 0, 0});
                }
                CheckReply(Send(data));
            }
            if (mode == "subset")
            {
                var sc = MessageList.MessageForRecording(2, 2).Spacecraft[0];
                var color = ground
                    ? SpacecraftStateUtilities.GetGroundTrackColorFromMessage(sc, Color.white)
                    : SpacecraftStateUtilities.GetTruePathColorFromMessage(sc, Color.white);
                Assert.AreEqual(Color.red, color);
                return;
            }
            if (mode == "compress") MessageList.CompressLiveMessages(1, 2);
            var plot = go.AddComponent<TruePathLinePlotter>();
            MessageList.GetTruePathColorHistory(plot, 0, !ground);
            Assert.AreEqual(Color.red, plot.lineColors[plot.lineColors.Count - 1]);
        }
        finally { DataManager.IsLiveSim = wasLive; Object.DestroyImmediate(go); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DiscardedTailColorAppliesOnlyWithinItsRun(bool restart)
    {
        bool wasLive = DataManager.IsLiveSim;
        try
        {
            DataManager.IsLiveSim = true;
            var initial = Frame(1);
            initial.CurrentTime.FrameNumber = 10;
            MessageList.AddLiveMessage(initial);
            var change = Frame(1);
            change.CurrentTime.FrameNumber = 11;
            change.Settings = null;
            int[] color = { 33, 66, 99, 122 };
            change.Spacecraft[0].GroundTrackLineColor.Add(color);
            MessageList.AddLiveMessage(change);
            MessageList.CompressLiveMessages(1, 2);
            Assert.AreEqual(1, MessageList.TimestepsTotal);
            var next = Frame(1);
            if (!restart)
            {
                next.Settings = null;
                next.CurrentTime.FrameNumber = 12;
            }
            MessageList.AddLiveMessage(next);
            var craft = MessageList.GetMessageAtIndex(1).Spacecraft[0];
            if (restart) Assert.IsEmpty(craft.GroundTrackLineColor);
            else CollectionAssert.AreEqual(color, craft.GroundTrackLineColor);
            Assert.IsEmpty(craft.TrueTrajectoryLineColor);
            Assert.IsEmpty(next.Spacecraft[0].GroundTrackLineColor);
        }
        finally { DataManager.IsLiveSim = wasLive; }
    }

    [TestCase(0.0, "00:00:00:00.0")]
    [TestCase(9.94, "00:00:00:09.9")]
    [TestCase(9.99, "00:00:00:10.0")]
    [TestCase(59.99, "00:00:01:00.0")]
    [TestCase(60.0, "00:00:01:00.0")]
    [TestCase(3599.99, "00:01:00:00.0")]
    [TestCase(86399.99, "01:00:00:00.0")]
    [TestCase(8640000.0, "100:00:00:00.0")]
    [TestCase(-0.16, "-00:00:00:00.2")]
    public void ElapsedTimeRoundsBeforeSplittingClockFields(double seconds, string expected)
    {
        var go = new GameObject("clock", typeof(RectTransform));
        try
        {
            var clock = go.AddComponent<ItsAboutTime>();
            clock.simTimeElapsedText = go.AddComponent<TMPro.TextMeshProUGUI>();
            var frame = Frame(1);
            frame.CurrentTime.SimTimeElapsed = seconds * 1e9; // [ns]
            CheckReply(Send(frame));
            clock.SendMessage("UpdateSimElapsedTimeDisplay");
            Assert.AreEqual("Sim Time Elapsed: " + expected, clock.simTimeElapsedText.text);
        }
        finally { Object.DestroyImmediate(go); }
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void TrimmedRecordingKeepsEffectiveOverlayDefinitions(bool rolling, bool restart)
    {
        var old = (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit);
        try
        {
            DataManager.InNoDisplayMode = rolling;
            DataManager.SaveMsgFileOnQuit = false;
            var initial = Frame(1);
            initial.Locations.Add(new Types.Location { StationName = "A", ParentBodyName = "sat0",
                RGPP = { 1, 2, 3 }, GHatP = { 1, 0, 0 } }); // [m], unit normal
            initial.QuadMaps.Add(new Types.QuadMap { ID = 3, ParentBodyName = "sat0", Color = { 1, 2, 3 },
                Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 } }); // [m]
            MessageList.AddLiveMessage(initial);
            int first = rolling ? 22 : 3;
            for (int i = 1; i < first + (rolling ? 20 : 1); i++)
            {
                var sample = Frame(1);
                if (!restart || i != 2)
                {
                    sample.Settings = null;
                    sample.CurrentTime.FrameNumber = i + 1;
                }
                if (i == 1)
                {
                    sample.QuadMaps.Add(new Types.QuadMap { ID = 3, Label = "Updated" });
                    sample.QuadMaps.Add(new Types.QuadMap { ID = 4, ParentBodyName = "sat0",
                        Vertices = { initial.QuadMaps[0].Vertices }, Color = { 3, 2, 1 } });
                }
                if (i == first && !restart) sample.QuadMaps.Add(new Types.QuadMap { ID = 3, IsHidden = true });
                MessageList.AddLiveMessage(sample);
            }
            var saved = MessageList.MessageForRecording(first, first);
            Assert.AreEqual(restart ? 0 : 1, saved.Locations.Count);
            Assert.AreEqual(restart ? 0 : 2, saved.QuadMaps.Count);
            if (restart) return;
            var map = System.Linq.Enumerable.Single(saved.QuadMaps, x => x.ID == 3);
            Assert.IsTrue(map.IsHidden);
            Assert.AreEqual("Updated", map.Label);
            Assert.AreEqual(initial.QuadMaps[0].Vertices, map.Vertices);
            Assert.IsEmpty(MessageList.GetMessageAtIndex(first).QuadMaps[0].Vertices);
            Assert.IsFalse(initial.QuadMaps[0].IsHidden);
        }
        finally { (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit) = old; }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void CompressionRetainsOneTimeOverlayCommands(bool compress)
    {
        bool wasLive = DataManager.IsLiveSim;
        DataManager.IsLiveSim = true;
        try
        {
            MessageList.AddLiveMessage(Frame(1));
            var sample = Frame(1);
            sample.Settings = null;
            sample.CurrentTime.FrameNumber = 2;
            sample.Locations.Add(new Types.Location { StationName = "A", ParentBodyName = "sat0", RGPP = { 1, 2, 3 }, GHatP = { 0, 0, 1 } });
            sample.QuadMaps.Add(new Types.QuadMap { ID = 10, ParentBodyName = "sat0", Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 } });
            MessageList.AddLiveMessage(sample);
            var next = Frame(1);
            next.Settings = null;
            next.CurrentTime.FrameNumber = 3;
            MessageList.AddLiveMessage(next);
            if (compress) MessageList.CompressLiveMessages(1, 2);
            int count = 0;
            for (int i = 0; i < MessageList.TimestepsTotal; ++i)
            {
                var saved = MessageList.MessageForRecording(i, 0);
                count += saved.Locations.Count + saved.QuadMaps.Count;
            }
            Assert.AreEqual(2, count);
        }
        finally { DataManager.IsLiveSim = wasLive; }
    }

    [Test]
    public void CompressionRemapsAlreadyAppliedOverlayIndices()
    {
        var values = new System.Collections.Generic.Dictionary<int, string> { [2] = "create", [4] = "hide" };
        int first = 2, current = 4;
        var mapped = MessageList.RemapOverlayHistory(values, new[] { 0, 1, 1, 2, 2, 3 }, ref first, ref current);
        Assert.AreEqual(1, first);
        Assert.AreEqual(2, current);
        Assert.AreEqual("create", mapped[first]);
        Assert.AreEqual("hide", mapped[current]);
    }

    private static VizMessage ShapeFrame(bool setup, double size = 1)
    {
        var frame = Frame(1);
        var item = new Types.MultiShape { IsOn = 1, CurrentValue = setup ? 3 : 4 };
        if (setup)
        {
            item.Shape = "CUBE";
            item.Position.Add(new[] { 2.0, 3, 4 }); // [m]
            item.Dimensions.Add(new[] { size, size, size }); // [m]
            item.MaxValue = 10; // [C]
        }
        else frame.Settings = null;
        frame.Spacecraft[0].MultiShapes.Add(item);
        return frame;
    }

    [TestCase(1)]
    [TestCase(2)]
    public void LiveSceneChecksMultiShapeDimensions(int size)
    {
        CheckReply(Send(ShapeFrame(true)));
        var setup = ShapeFrame(true, size);
        Assert.AreEqual(size == 1 ? "OK" : "SCENE_MISMATCH", Send(setup)[0].ConvertToString());
    }

    [Test]
    public void LiveSceneDetectsChangedLegacyRadius()
    {
        var setup = ShapeFrame(true);
        var shape = setup.Spacecraft[0].MultiShapes[0];
        shape.Dimensions.Clear();
        shape.MergeFrom(new byte[] { 25, 0, 0, 0, 0, 0, 0, 240, 63 }); // Legacy radius of 1 m.
        CheckReply(Send(setup));
        CheckReply(Send(setup.Clone()));
        shape.MergeFrom(new byte[] { 25, 0, 0, 0, 0, 0, 0, 0, 64 }); // Legacy radius of 2 m.
        Assert.AreEqual("SCENE_MISMATCH", Send(setup)[0].ConvertToString());
    }

    [TestCase("mount")]
    [TestCase("color")]
    [TestCase("telemetry")]
    [TestCase("sparse")]
    public void LiveMultiShapeChecksOnlyInitializationFields(string change)
    {
        CheckReply(Send(ShapeFrame(true)));
        var frame = ShapeFrame(change != "sparse");
        var shape = frame.Spacecraft[0].MultiShapes[0];
        shape.CurrentValue = 5; // [C]
        shape.IsOn = -1;
        if (change == "mount") shape.Position[0] += 1; // [m]
        if (change == "color") shape.PositiveColor.Add(new[] { 255, 0, 0, 255 });
        bool incompatible = change == "mount" || change == "color";
        CheckReply(Send(frame), incompatible ? "Multi-shape 0" : null);
        Assert.AreEqual(incompatible ? 1 : 2, MessageList.TimestepsTotal);
    }

    [TestCase("record")]
    [TestCase("broadcast")]
    [TestCase("full")]
    public void RestoreMultiShapeSetupWithCurrentCharge(string kind)
    {
        var setup = ShapeFrame(true);
        var telemetry = ShapeFrame(false);
        telemetry.Spacecraft[0].MultiShapes[0].IsOn = -1;
        Types.MultiShape item;
        if (kind == "broadcast")
        {
            MessageList.SettingsMessageReceived = false;
            Broadcast(telemetry);
            setup.CurrentTime.FrameNumber = 2;
            Broadcast(setup);
            Assert.IsTrue(MessageList.SettingsMessageReceived);
            item = MessageList.FirstMessage.Spacecraft[0].MultiShapes[0];
        }
        else
        {
            MessageList.AddLiveMessage(setup);
            telemetry.CurrentTime.FrameNumber = 2;
            MessageList.AddLiveMessage(telemetry);
            int index = kind == "record" ? 1 : 0;
            item = MessageList.MessageForRecording(index, index).Spacecraft[0].MultiShapes[0];
        }
        Assert.AreEqual(kind == "full" ? 3 : 4, item.CurrentValue);
        Assert.AreEqual(kind == "full" ? 1 : -1, item.IsOn);
        Assert.AreEqual(10, item.MaxValue);
        Assert.IsEmpty(telemetry.Spacecraft[0].MultiShapes[0].Dimensions);
        Assert.AreEqual(1, setup.Spacecraft[0].MultiShapes[0].IsOn);
        Assert.AreEqual("CUBE", item.Shape);
        Assert.AreEqual(3, item.Dimensions.Count);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RestartDoesNotInheritPreviousEpoch(bool newEpoch)
    {
        var setup = Frame(1);
        setup.CurrentTime.FrameNumber = 10;
        setup.Epoch = new Types.EpochDateTime { Year = 2026, Month = 6, Day = 1 };
        MessageList.AddLiveMessage(setup);
        var restart = Frame(1);
        if (newEpoch) restart.Epoch = new Types.EpochDateTime { Year = 2024, Month = 6, Day = 1 };
        MessageList.AddLiveMessage(restart);
        Assert.IsTrue(MessageList.IsRunStart(1));
        MessageList.SetNextIndex(1);
        Assert.AreEqual(newEpoch ? 2024 : 0, MessageList.MessageForRecording(1, 1).Epoch?.Year ?? 0);
        Assert.AreEqual(newEpoch ? 2024 : 0, MessageList.CurrentEpoch?.Year ?? 0);
        var periodic = Frame(1);
        periodic.CurrentTime.FrameNumber = 2;
        MessageList.AddLiveMessage(periodic);
        MessageList.SetNextIndex(2);
        Assert.AreEqual(newEpoch ? 2024 : 0, MessageList.CurrentEpoch?.Year ?? 0);
        var later = Frame(1);
        later.CurrentTime.FrameNumber = 3;
        later.Epoch = new Types.EpochDateTime { Year = 2030, Month = 1, Day = 1 };
        MessageList.AddLiveMessage(later);
        MessageList.SetNextIndex(3);
        Assert.AreEqual(2030, MessageList.CurrentEpoch.Year);
        MessageList.SetNextIndex(0);
        Assert.AreEqual(2026, MessageList.CurrentEpoch.Year);
        MessageList.SetNextIndex(1);
        Assert.AreEqual(newEpoch ? 2024 : 0, MessageList.CurrentEpoch?.Year ?? 0);
    }

    [TestCase("label")]
    [TestCase("units")]
    [TestCase("colors")]
    [TestCase("limits")]
    [TestCase("telemetry")]
    public void LiveStorageSetupChangesRequireNewScene(string what)
    {
        var frame = Frame(1);
        frame.CurrentTime.FrameNumber = 11;
        frame.Spacecraft[0].StorageDevices.Add(
            new Types.GenericStorage { Label = "Battery", Units = "J", MaxValue = 100, CurrentValue = 20,
                                       Color = { 255, 0, 0, 255, 0, 255, 0, 255 }, Thresholds = { 15 } });
        CheckReply(Send(frame));
        var next = frame.Clone();
        next.CurrentTime.FrameNumber = 1;
        var dev = next.Spacecraft[0].StorageDevices[0];
        switch (what)
        {
        case "label":
            dev.Label = "Fuel";
            break;
        case "units":
            dev.Units = "Wh";
            break;
        case "colors":
            dev.Color[0] = 127;
            break;
        case "limits":
            dev.Thresholds[0] = 40;
            break;
        case "telemetry":
            dev.MaxValue = 250;
            dev.CurrentValue = 55;
            break;
        }
        Assert.AreEqual(what == "telemetry" ? "OK" : "SCENE_MISMATCH", Send(next)[0].ConvertToString());
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StoragePanelKeepsNameAndUnitsOnTelemetry(bool repeatLabel)
    {
        CheckReply(Send(DeviceSetup()));
        var sample = DeviceTelemetry();
        sample.CurrentTime.FrameNumber = 2;
        if (repeatLabel) sample.Spacecraft[0].StorageDevices[0].Label = "battery";
        CheckReply(Send(sample));
        MessageList.SetNextIndex(1);
        var obj = Object.Instantiate(Resources.Load<GameObject>("Prefabs/SpacecraftPanels/GenericStoragePanelUnit"));
        try
        {
            var bar = obj.GetComponent<GenericStorageUnitMethods>();
            bar.verboseText.gameObject.SetActive(true);
            bar.InitializeStorageUnit(0, 0, MessageList.FirstMessage.Spacecraft[0].StorageDevices[0]);
            Assert.AreEqual("battery", bar.deviceName.text);
            StringAssert.Contains("42 / 100 J", bar.verboseText.text);
        }
        finally { Object.DestroyImmediate(obj); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RestartCannotDisplayFuelInJoules(bool newDevice)
    {
        var frame = Frame(1);
        frame.CurrentTime.FrameNumber = 10;
        frame.Spacecraft[0].StorageDevices.Add(
            new Types.GenericStorage { Label = "Battery", Units = "J", CurrentValue = 50, MaxValue = 100 });
        CheckReply(Send(frame));
        var obj = Object.Instantiate(Resources.Load<GameObject>("Prefabs/SpacecraftPanels/GenericStoragePanelUnit"));
        try
        {
            var bar = obj.GetComponent<GenericStorageUnitMethods>();
            bar.verboseText.gameObject.SetActive(true);
            bar.InitializeStorageUnit(0, 0, MessageList.FirstMessage.Spacecraft[0].StorageDevices[0]);
            var next = frame.Clone();
            next.CurrentTime.FrameNumber = 1;
            var dev = next.Spacecraft[0].StorageDevices[0];
            if (newDevice)
            {
                dev.Units = "kg";
                dev.Label = "Fuel";
            }
            dev.CurrentValue = 22;
            var reply = Send(next);
            if (newDevice && reply[0].ConvertToString() == "SCENE_MISMATCH")
            {
                StringAssert.Contains("Storage device", reply[1].ConvertToString());
                Assert.AreEqual(1, MessageList.TimestepsTotal);
                return;
            }
            CheckReply(reply);
            MessageList.SetNextIndex(1);
            bar.SendMessage("FixedUpdate");
            Assert.AreEqual(dev.Label, bar.deviceName.text);
            StringAssert.Contains(dev.Units, bar.verboseText.text, bar.deviceName.text);
        }
        finally
        {
            Object.DestroyImmediate(obj);
        }
    }

    [TestCase(1)]
    [TestCase(10000000)]
    public void ForwardSeekReadsInterveningMapAndStationCommands(long bytes)
    {
        string path = System.IO.Path.GetTempFileName();
        bool live = DataManager.IsLiveSim;
        try
        {
            DataManager.IsLiveSim = false;
            using (var output = System.IO.File.Create(path))
            {
                for (int i = 0; i <= 100; i++)
                {
                    var frame = Frame();
                    frame.CurrentTime.FrameNumber = i + 1;
                    if (i != 0) frame.Settings = null;
                    if (i == 30) frame.QuadMaps.Add(new Types.QuadMap { ID = 11 });
                    if (i == 45) frame.Locations.Add(new Types.Location { StationName = "Station" });
                    frame.WriteDelimitedTo(output);
                }
            }
            Assert.IsTrue(MessageList.FirstMessageBuffersReadFromFile(path, bytes));
            MessageList.SetNextIndex(90, true);
            if (MessageList.DesiredNextIndex != -1) MessageList.SetNextIndex(90, true);
            int maps = 0, stations = 0;
            MessageList.ReplayOverlays(1, 90, (sample, index) =>
            {
                if (sample.QuadMaps.Count != 0) Assert.AreEqual(30, index);
                if (sample.Locations.Count != 0) Assert.AreEqual(45, index);
                maps += sample.QuadMaps.Count;
                stations += sample.Locations.Count;
            });
            Assert.AreEqual(1, maps);
            Assert.AreEqual(1, stations);
            Assert.AreEqual(90, MessageList.CurrentIndex);
            Assert.AreEqual(91, MessageList.CurrentMessage.CurrentTime.FrameNumber);
        }
        finally
        {
            DataManager.IsLiveSim = live;
            System.IO.File.Delete(path);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TrimInheritsLastValidStationFieldOfView(bool change)
    {
        var frame = Frame(1);
        frame.Locations.Add(new Types.Location { StationName = "A", ParentBodyName = "sat0", RGPP = { 1, 2, 3 },
                                                 GHatP = { 1, 0, 0 }, FieldOfView = 75, Range = 2000 });
        MessageList.AddLiveMessage(frame);
        var hide = Frame(1);
        hide.Settings = null;
        hide.Locations.Add(new Types.Location { StationName = "A", IsHidden = true });
        MessageList.AddLiveMessage(hide);
        var show = Frame(1);
        show.Settings = null;
        show.Locations.Add(new Types.Location { StationName = "A", Label = "Visible", FieldOfView = change ? 50 : 0 });
        MessageList.AddLiveMessage(show);
        var restored = MessageList.MessageForRecording(2, 2).Locations[0];
        Assert.AreEqual(3, restored.RGPP.Count);
        Assert.AreEqual(change ? 50 : 75, restored.FieldOfView, "FOV inherited by FullLocationMethods");
    }

    [TestCase("same")]
    [TestCase("logo")]
    [TestCase("sprite")]
    public void RestartRequiresMatchingSpacecraftArtwork(string what)
    {
        var frame = Frame(1);
        frame.CurrentTime.FrameNumber = 20;
        frame.Spacecraft[0].SpacecraftSprite = "Circle 255 255 255 255";
        CheckReply(Send(frame));
        var next = frame.Clone();
        next.CurrentTime.FrameNumber = 1;
        if (what == "logo") next.Spacecraft[0].LogoTexture = "team.png";
        if (what == "sprite") next.Spacecraft[0].SpacecraftSprite = "Circle 255 0 0 255";
        Assert.AreEqual(what == "same" ? "OK" : "SCENE_MISMATCH", Send(next)[0].ConvertToString());
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StructuralMismatchRequiresCompatibleSetup(bool restoreSetup)
    {
        var start = Frame(1);
        start.Spacecraft[0].ModelDictionaryKey = "CUBE";
        CheckReply(Send(start));
        var different = start.Clone();
        different.Spacecraft[0].ModelDictionaryKey = "SPHERE";
        CheckReply(Send(different), "model");
        var next = start.Clone();
        next.CurrentTime.FrameNumber = 2;
        if (!restoreSetup)
        {
            next.Settings = null;
            next.Spacecraft[0].ModelDictionaryKey = "";
        }
        var reply = Send(next);
        Assert.AreEqual(restoreSetup ? "OK" : "SCENE_MISMATCH", reply[0].ConvertToString());
    }

    [Test]
    public void InvalidTelemetryCanRecoverWithoutSetup()
    {
        var frame = Frame(1);
        CheckReply(Send(frame));
        frame.Settings = null;
        frame.Spacecraft[0].Position[1] = double.NaN;
        CheckReply(Send(frame), "finite");
        frame.Spacecraft[0].Position[1] = 1; // [m]
        CheckReply(Send(frame));
        Assert.AreEqual(2, MessageList.TimestepsTotal);
    }

    [Test]
    public void RejectedPeerCannotConsumePendingInput()
    {
        var old = (VizInputUtilities.eventDialogManager, DataManager.SocketIsReceiveOnly);
        try
        {
            DataManager.SocketIsReceiveOnly = false;
            var input = controller.gameObject.AddComponent<VizInputAccumulator>();
            controller.SendMessage("Awake");
            var setup = Frame(1);
            CheckReply(Send(setup));
            var dialogs = controller.gameObject.AddComponent<EventDialogManager>();
            controller.ConnectEventDialogManager(dialogs);
            dialogs.ReceiveEventReply(new VizEventReply { EventHandlerID = "run", Reply = "Abort" });
            input.QueueKey("x");
            CheckReply(Send(Frame(2)), "Expected 1 spacecraft");
            var request = new NetMQMessage();
            request.Append("REQUEST_INPUT");
            Assert.AreEqual("ERROR", controller.RequestCallback(request)[0].ConvertToString());
            setup.CurrentTime.FrameNumber++;
            CheckReply(Send(setup));
            var result = VizInput.Parser.ParseFrom(controller.RequestCallback(request)[1].ToByteArray());
            Assert.AreEqual("x", result.KeyInputs.Keys);
            Assert.AreEqual("Abort", result.Replies[0].Reply);
        }
        finally
        {
            (VizInputUtilities.eventDialogManager, DataManager.SocketIsReceiveOnly) = old;
        }
    }

    [Test]
    public void RejectedPeerCannotCaptureTheOldScene()
    {
        var setup = Frame(1);
        setup.Cameras.Add(CameraSetup(7, "sat0"));
        CheckReply(Send(setup));
        CheckReply(Send(Frame(2)), "Expected 1 spacecraft");
        var request = new NetMQMessage();
        request.Append("REQUEST_IMAGE_7");
        NetMQMessage Capture(bool expectCamera)
        {
            var reply = System.Threading.Tasks.Task.Run(() => controller.RequestCallback(request));
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(
                () => reply.IsCompleted || AtomicImageBuffer.IsRequestPending, 2000)); // [ms]
            var pending = AtomicImageBuffer.Pending;
            pending?.Complete(new byte[] { 1 });
            Assert.IsTrue(reply.Wait(2000)); // [ms]
            Assert.AreEqual(expectCamera, pending != null);
            return reply.Result;
        }
        Assert.AreEqual("IMAGE_ERROR", Capture(false)[0].ConvertToString());
        CheckReply(Send(setup));
        Assert.AreEqual(1, Capture(true)[1].MessageSize);
    }

    [TestCase("model")]
    [TestCase("mount")]
    [TestCase("duplicate")]
    [TestCase("telemetry")]
    public void SparseUpdateChecksStructureDespiteInvalidTelemetry(string change)
    {
        var setup = Frame(2);
        setup.Spacecraft[1].ModelDictionaryKey = "CUBE";
        setup.Cameras.Add(CameraSetup(1, "sat0"));
        setup.Cameras.Add(CameraSetup(2, "sat0"));
        CheckReply(Send(setup));

        var invalid = setup.Clone();
        invalid.Settings = null;
        if (change == "model")
        {
            invalid.Spacecraft[0].Position[0] = double.NaN;
            invalid.Spacecraft[1].ModelDictionaryKey = "SPHERE";
        }
        else
        {
            invalid.Cameras[0].Resolution.Clear();
            if (change == "mount") invalid.Cameras[1].ParentName = "sat1";
            if (change == "duplicate") invalid.Cameras[1].CameraID = 1;
        }
        Assert.AreEqual("SCENE_MISMATCH", Send(invalid)[0].ConvertToString());

        var sparse = Frame(2);
        sparse.Settings = null;
        sparse.CurrentTime.FrameNumber = 2;
        if (change != "telemetry")
        {
            CheckReply(Send(sparse), "setup");
            Assert.AreEqual(1, MessageList.TimestepsTotal);
            CheckReply(Send(setup));
        }
        CheckReply(Send(sparse));
        Assert.AreEqual(change == "telemetry" ? 2 : 3, MessageList.TimestepsTotal);
    }

    [Test]
    public void InvalidSetupCannotHideAModelChange()
    {
        var a = Frame(1);
        a.Spacecraft[0].ModelDictionaryKey = "CUBE";
        CheckReply(Send(a));
        var b = Frame(1);
        b.Spacecraft[0].ModelDictionaryKey = "SPHERE";
        b.Spacecraft[0].Position[0] = double.NaN;
        CheckReply(Send(b), "finite");
        var sparse = Frame(1);
        sparse.Settings = null;
        sparse.CurrentTime.FrameNumber = 2;
        CheckReply(Send(sparse), "setup");
        Assert.AreEqual(1, MessageList.TimestepsTotal);
        CheckReply(Send(a));
        CheckReply(Send(sparse));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void IncompleteUpdateReturnsAnErrorAndAllowsRecovery(bool hasPayload)
    {
        CheckReply(Send(Frame(1)));
        var request = new NetMQMessage();
        request.Append("SIM_UPDATE");
        if (hasPayload)
        {
            request.Append("");
            request.Append("");
            request.Append(new byte[] { 0x0a, 0x04, 0x08 });
        }
        CheckReply(controller.RequestCallback(request), "Malformed");
        Assert.AreEqual(1, MessageList.TimestepsTotal);
        CheckReply(Send(Frame(1)));
    }

    [TestCase("SYNC_SETTINGS")]
    [TestCase("SIM_UPDATE")]
    public void IncompleteBroadcastCannotInterruptSubsequentUpdates(string topic)
    {
        Broadcast(Frame(1));
        var request = new NetMQMessage();
        request.Append(topic);
        controller.ReceiveVizMessageSubSocket(request);
        request.Append(new byte[] { 0x0a, 0x04, 0x08 });
        controller.ReceiveVizMessageSubSocket(request);
        Assert.AreEqual(1, MessageList.TimestepsTotal);
        Broadcast(Frame(1));
        Assert.AreEqual(2, MessageList.TimestepsTotal);
    }

    [TestCase("normal", 0)]
    [TestCase("position", 0)]
    [TestCase("parent", 0)]
    [TestCase("name", 0)]
    [TestCase("normal", 25)]
    [TestCase("position", 25)]
    public void StationSubsetRequiresACompleteFirstDefinition(string missing, int following)
    {
        var old = (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit);
        try
        {
            DataManager.InNoDisplayMode = following > 0;
            DataManager.SaveMsgFileOnQuit = false;
            var valid = new Types.Location { StationName = "A", ParentBodyName = "sat0",
                RGPP = { 1, 2, 3 }, GHatP = { 1, 0, 0 } }; // [m], unit normal
            var partial = valid.Clone();
            partial.Label = "Rejected";
            if (missing == "normal") partial.GHatP.Clear();
            if (missing == "position") partial.RGPP.Clear();
            if (missing == "parent") partial.ParentBodyName = "";
            if (missing == "name") partial.StationName = "";
            MessageList.AddLiveMessage(Frame(1));
            void Append(Types.Location station = null)
            {
                var frame = Frame(1);
                frame.Settings = null;
                frame.CurrentTime.FrameNumber = MessageList.TimestepsTotal + 1;
                if (station != null) frame.Locations.Add(station);
                MessageList.AddLiveMessage(frame);
            }
            Append(partial);
            for (int i = 0; i < following; i++) Append();
            int cut = MessageList.TimestepsTotal - 1;
            Assert.IsEmpty(MessageList.MessageForRecording(cut, cut).Locations);
            Append(valid);
            Assert.AreEqual(valid, MessageList.MessageForRecording(cut + 1, cut + 1).Locations[0]);
            Assert.AreEqual("Rejected", partial.Label);
        }
        finally { (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit) = old; }
    }

    [Test]
    public void ExportIgnoresInvalidStationChanges()
    {
        var initial = Frame(1);
        initial.Locations.Add(new Types.Location { StationName = "A", ParentBodyName = "sat0",
            RGPP = { 1, 2, 3 }, GHatP = { 1, 0, 0 } }); // [m], unit normal
        MessageList.AddLiveMessage(initial);
        var next = Frame(1);
        next.Locations.Add(new Types.Location { StationName = "A", ParentBodyName = "Missing" });
        next.Locations.Add(new Types.Location { StationName = "A", RGPP = { 4, 5 } });
        MessageList.AddLiveMessage(next);
        Assert.AreEqual(initial.Locations[0], MessageList.MessageForRecording(1, 1).Locations[0]);
    }

    [TestCase(1, 0)]
    [TestCase(2, 1)]
    [TestCase(1, 25)]
    public void IncompleteMapColorCannotReplaceRecordedGeometry(int components, int followingFrames)
    {
        var old = (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit);
        try
        {
            DataManager.InNoDisplayMode = followingFrames > 20;
            DataManager.SaveMsgFileOnQuit = false;
            var start = Frame(1);
            var original = new Types.QuadMap { ID = 7, ParentBodyName = "sat0", Color = { 0, 255, 0 },
                Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 } }; // [m]
            start.QuadMaps.Add(original);
            MessageList.AddLiveMessage(start);
            var next = Frame(1);
            next.Settings = null;
            var invalid = new Types.QuadMap { ID = 7, Label = "Invalid", IsHidden = true };
            invalid.Color.Add(new int[components]);
            next.QuadMaps.Add(invalid);
            MessageList.AddLiveMessage(next);
            for (int i = 0; i < followingFrames; ++i)
            {
                var sample = Frame(1);
                sample.Settings = null;
                MessageList.AddLiveMessage(sample);
            }
            int cut = MessageList.TimestepsTotal - 1;
            if (followingFrames > 20) Assert.Greater(MessageList.FirstMessageIndexOfPlottedMessages, 1);
            var maps = MessageList.MessageForRecording(cut, cut).QuadMaps;
            Assert.AreEqual(1, maps.Count);
            Assert.AreEqual(original, maps[0]);
            Assert.AreEqual(components, invalid.Color.Count);
        }
        finally { (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit) = old; }
    }

    [TestCase("missing", 0)]
    [TestCase("missing", 25)]
    [TestCase("", 1)]
    [TestCase("sat1", 1)]
    public void RecordedMapRequiresAResolvableParent(string parent, int followingFrames)
    {
        var old = (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit);
        try
        {
            DataManager.InNoDisplayMode = followingFrames > 20;
            DataManager.SaveMsgFileOnQuit = false;
            var start = Frame(2);
            var original = new Types.QuadMap { ID = 7, ParentBodyName = "sat0", Color = { 0, 255, 0 },
                Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 } }; // [m]
            start.QuadMaps.Add(original);
            MessageList.AddLiveMessage(start);
            var next = Frame(2);
            next.Settings = null;
            next.QuadMaps.Add(new Types.QuadMap { ID = 7, ParentBodyName = parent, Label = "Updated", IsHidden = true });
            MessageList.AddLiveMessage(next);
            for (int i = 0; i < followingFrames; i++)
            {
                var sample = Frame(2);
                sample.Settings = null;
                MessageList.AddLiveMessage(sample);
            }
            var expected = original.Clone();
            if (parent != "missing")
            {
                expected.ParentBodyName = parent.Length == 0 ? "sat0" : parent;
                expected.Label = "Updated";
                expected.IsHidden = true;
            }
            int cut = MessageList.TimestepsTotal - 1;
            var maps = MessageList.MessageForRecording(cut, cut).QuadMaps;
            Assert.AreEqual(1, maps.Count);
            Assert.AreEqual(expected, maps[0]);
            Assert.AreEqual(parent, next.QuadMaps[0].ParentBodyName);
        }
        finally { (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit) = old; }
    }

    [TestCase("")]
    [TestCase("missing")]
    public void UnboundQuadCannotSeedARecording(string parent)
    {
        MessageList.AddLiveMessage(Frame(1));
        var frame = Frame(1);
        frame.Settings = null;
        frame.QuadMaps.Add(new Types.QuadMap { ID = 7, ParentBodyName = parent, Color = { 1, 2, 3 },
            Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 } }); // [m]
        MessageList.AddLiveMessage(frame);
        Assert.IsEmpty(MessageList.MessageForRecording(1, 1).QuadMaps);
    }

    [TestCase("color", 0)]
    [TestCase("geometry", 0)]
    [TestCase("color", 25)]
    [TestCase("geometry", 25)]
    public void RecordingCannotAssembleAMapFromRejectedCommands(string missing, int following)
    {
        var old = (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit);
        try
        {
            DataManager.InNoDisplayMode = following > 0;
            DataManager.SaveMsgFileOnQuit = false;
            var map = new Types.QuadMap { ID = 3, ParentBodyName = "sat0", Label = "Rejected",
                Color = { 20, 50, 100 }, Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 } }; // [m]
            var first = Frame(1);
            var partial = map.Clone();
            if (missing == "color") partial.Color.Clear();
            else partial.Vertices.Clear();
            first.QuadMaps.Add(partial);
            MessageList.AddLiveMessage(first);
            var update = new Types.QuadMap { ID = map.ID };
            if (missing == "color") update.Color.Add(map.Color);
            else update.Vertices.Add(map.Vertices);
            void Append(Types.QuadMap command = null)
            {
                var frame = Frame(1);
                frame.Settings = null;
                frame.CurrentTime.FrameNumber = MessageList.TimestepsTotal + 1;
                if (command != null) frame.QuadMaps.Add(command);
                MessageList.AddLiveMessage(frame);
            }
            Append(update);
            for (int i = 0; i < following; i++) Append();
            int cut = MessageList.TimestepsTotal - 1;
            Assert.IsEmpty(MessageList.MessageForRecording(cut, cut).QuadMaps);
            var valid = map.Clone();
            valid.Label = "";
            Append(valid);
            Assert.AreEqual(valid, MessageList.MessageForRecording(cut + 1, cut + 1).QuadMaps[0]);
        }
        finally { (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit) = old; }
    }

    [Test]
    public void IncompleteMapColorAtCutCannotIntroduceAnInvalidMap()
    {
        MessageList.AddLiveMessage(Frame(1));
        var next = Frame(1);
        next.Settings = null;
        next.QuadMaps.Add(new Types.QuadMap { ID = 8, ParentBodyName = "sat0", Color = { 255 },
            Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 } }); // [m]
        MessageList.AddLiveMessage(next);
        Assert.IsEmpty(MessageList.MessageForRecording(1, 1).QuadMaps);
        Assert.AreEqual(1, next.QuadMaps.Count);
    }

    [Test]
    public void TrimKeepsValidQuadsAcrossIncompleteGeometry()
    {
        var start = Frame(1);
        start.QuadMaps.Add(new Types.QuadMap { ID = 7, ParentBodyName = "sat0", Color = { 255, 0, 0 },
            Vertices = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 } }); // [m]
        MessageList.AddLiveMessage(start);
        var next = Frame(1);
        next.QuadMaps.Add(new Types.QuadMap { ID = 7, Vertices = { 0, 1, 2 }, IsHidden = true });
        MessageList.AddLiveMessage(next);
        Assert.AreEqual(start.QuadMaps[0], MessageList.MessageForRecording(1, 1).QuadMaps[0]);
    }
}
#endif
