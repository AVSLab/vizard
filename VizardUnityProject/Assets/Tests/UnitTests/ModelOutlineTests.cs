// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using Google.Protobuf;
using UnityEngine;
using VizProtobufferMessage;
using Types = VizProtobufferMessage.VizMessage.Types;
using Fleet = SpacecraftStateUtilities;
using Cameras = MainCameraUtilities;

public class ModelOutlineTests : PlaybackTestFixture
{
    private static Types.ModelOutline Red(int width) => new()
    {
        Color = ByteString.CopyFrom(255, 0, 0, 255), Width = width
    };

    private static void Frame(int frame, Types.ModelOutline outline = null, Types.SpriteStyle sprite = null)
    {
        var sample = new VizMessage { CurrentTime = new Types.TimeStamp { FrameNumber = frame } };
        if (frame == 1) sample.Settings = new Types.VizSettingsPb();
        sample.Spacecraft.Add(new Types.Spacecraft { SpacecraftName = "A", ModelOutline = outline, SpriteStyle = sprite });
        MessageList.AddLiveMessage(sample);
    }

    [Test]
    public void CloseUpFollowsSpriteChangesAndRewindsWithoutAnActiveSprite()
    {
        var recent = DataManager.DisplayMostRecentMessage;
        bool live = DataManager.IsLiveSim;
        var obj = new GameObject("A");
        try
        {
            DataManager.IsLiveSim = true;
            var craft = obj.AddComponent<SpacecraftController>();
            craft.enabled = false;
            craft.spacecraftIndex = 0;
            Frame(1, new Types.ModelOutline { UseSpriteEdge = true },
                SpriteAppearance.Create(Color.blue, Color.red, 3.5f, 0, 1));
            Frame(2, sprite: SpriteAppearance.Create(Color.blue, Color.green, 2, 0, 0));
            Frame(3);
            void Check(int index, Color32 edge, float width)
            {
                MessageList.CurrentIndex = index;
                Assert.IsTrue(SpacecraftOutlines.Resolve(MessageList.CurrentModelOutline(0), craft.CurrentEdgeStyle,
                    -1, out var actual, out float pixels));
                Assert.AreEqual(edge, actual);
                Assert.AreEqual(width, pixels);
            }
            Check(0, Color.red, 3.5f);
            Check(2, Color.green, 2);
            Check(0, Color.red, 3.5f);
        }
        finally
        {
            Object.DestroyImmediate(obj);
            DataManager.DisplayMostRecentMessage = recent;
            DataManager.IsLiveSim = live;
        }
    }

    [Test]
    public void InheritedOutlineUsesOnlyTheEdgeAndTheDisplayClock()
    {
        var follow = new Types.ModelOutline { UseSpriteEdge = true };
        var style = SpriteAppearance.Create(Color.blue, Color.green, 3, 0, 1);
        Assert.IsFalse(SpacecraftOutlines.Resolve(follow, null, 0, out _, out _));
        Assert.IsTrue(SpacecraftOutlines.Resolve(follow, style, -1, out var steady, out float width));
        Assert.AreEqual(3, width);
        Assert.AreEqual((Color32)Color.green, steady);
        Assert.IsTrue(SpacecraftOutlines.Resolve(follow, style, 0.5f, out var blink, out _));
        Assert.That(blink.a, Is.InRange(40, 42));
        Assert.IsFalse(SpacecraftOutlines.Resolve(Red(0), style, 0, out _, out _));
        var bad = Red(2);
        bad.BlinkHz = double.NaN;
        Assert.IsFalse(SpacecraftOutlines.Resolve(bad, null, 0, out _, out _));
    }

    [Test]
    public void SparseChangesSurviveSeekingSubsetsCompressionAndExplicitClear()
    {
        var recent = DataManager.DisplayMostRecentMessage;
        bool live = DataManager.IsLiveSim;
        try
        {
            DataManager.IsLiveSim = true;
            Assert.IsFalse(MessageList.HasModelOutlines);
            Frame(1);
            Frame(2, Red(4));
            Frame(3);
            Frame(4, Red(0));
            Frame(5);
            Frame(1);
            Assert.IsTrue(MessageList.HasModelOutlines);
            MessageList.CurrentIndex = 5;
            Assert.IsNull(MessageList.CurrentModelOutline(0));
            MessageList.CurrentIndex = 4;
            Assert.AreEqual(0, MessageList.CurrentModelOutline(0).Width);
            MessageList.CurrentIndex = 2;
            Assert.AreEqual(4, MessageList.CurrentModelOutline(0).Width);
            Assert.AreEqual(Red(4), MessageList.MessageForRecording(2, 2).Spacecraft[0].ModelOutline);
            Assert.IsNull(MessageList.CurrentMessage.Spacecraft[0].ModelOutline);
            MessageList.CurrentIndex = 0;
            Assert.IsNull(MessageList.CurrentModelOutline(0));
            MessageList.CompressLiveMessages(1, 2);
            MessageList.CurrentIndex = 1;
            Assert.AreEqual(4, MessageList.CurrentModelOutline(0).Width);
        }
        finally
        {
            DataManager.DisplayMostRecentMessage = recent;
            DataManager.IsLiveSim = live;
        }
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    public void OnlyVisibleModelPixelsGenerateAnExteriorStroke(int width)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("Requires a graphics device.");
        var parents = Fleet.ParentSpacecraftList;
        var previous = Cameras.MainCamera;
        var recent = DataManager.DisplayMostRecentMessage;
        var hidden = DataManager.InNoDisplayMode;
        var previousOutlines = VizardGUISettings.ShowModelOutlines;
        var camObj = new GameObject("Test viewer");
        var root = new GameObject("A");
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var foreground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var image = new Texture2D(128, 128, TextureFormat.RGB24, false);
        var rt = RenderTexture.GetTemporary(128, 128, 24);
        var old = RenderTexture.active;
        var blue = new Material(Shader.Find("Unlit/Color")) { color = Color.blue };
        try
        {
            DataManager.InNoDisplayMode = false;
            VizardGUISettings.ShowModelOutlines = true;
            var cam = Cameras.MainCamera = camObj.AddComponent<Camera>();
            cam.enabled = false;
            cam.allowMSAA = false;
            cam.orthographic = true;
            cam.orthographicSize = 2;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.cullingMask = 1 << 28;
            cam.targetTexture = rt;
            box.layer = foreground.layer = 28;
            box.transform.position = Vector3.forward * 3;
            box.GetComponent<Renderer>().sharedMaterial = foreground.GetComponent<Renderer>().sharedMaterial = blue;
            foreground.transform.position = Vector3.forward * 6;
            foreground.transform.localScale = Vector3.one * 2;
            var craft = root.AddComponent<SpacecraftController>();
            craft.enabled = false;
            craft.spacecraftModel = box;
            Fleet.ParentSpacecraftList = new() { root };
            Frame(1, Red(width));
            MessageList.CurrentIndex = 0;
            camObj.AddComponent<SpacecraftOutlines>();
            int CountStroke()
            {
                cam.Render();
                RenderTexture.active = rt;
                image.ReadPixels(new Rect(0, 0, 128, 128), 0, 0);
                int red = 0;
                for (int x = 64; x < 128; ++x)
                    if (image.GetPixel(x, 64).r > 0.5f) red++;
                return red;
            }
            Assert.AreEqual(Mathf.RoundToInt(width * SpriteSizing.DisplayScale), CountStroke());
            Assert.Greater(image.GetPixel(64, 64).b, 0.95f);
            Assert.AreSame(blue, box.GetComponent<Renderer>().sharedMaterial);
            VizardGUISettings.ShowModelOutlines = false;
            Assert.AreEqual(0, CountStroke());
            Assert.IsEmpty(cam.GetCommandBuffers(UnityEngine.Rendering.CameraEvent.AfterForwardAlpha));
            VizardGUISettings.ShowModelOutlines = true;
            Assert.AreEqual(Mathf.RoundToInt(width * SpriteSizing.DisplayScale), CountStroke());
            foreground.transform.position = Vector3.forward * 1.5f;
            foreground.transform.localScale = Vector3.one * 1.4f;
            foreground.SetActive(true);
            Assert.AreEqual(0, CountStroke(), "A fully hidden model must not have a silhouette.");
            foreground.SetActive(false);
            Frame(2, Red(0));
            MessageList.CurrentIndex = 1;
            Assert.AreEqual(0, CountStroke(), "An explicit clear takes effect during playback.");
            Assert.IsEmpty(cam.GetCommandBuffers(UnityEngine.Rendering.CameraEvent.AfterForwardAlpha));
            MessageList.CurrentIndex = 0;
            Assert.AreEqual(Mathf.RoundToInt(width * SpriteSizing.DisplayScale), CountStroke());
            DataManager.InNoDisplayMode = true;
            Assert.AreEqual(0, CountStroke());
            DataManager.InNoDisplayMode = false;
            Cameras.MainCamera = null;
            Assert.AreEqual(0, CountStroke(), "Secondary cameras never show outlines.");
            Cameras.MainCamera = cam;
            box.SetActive(false);
            Assert.AreEqual(0, CountStroke(), "Inactive sprite-mode models must release the pass.");

            // Reuse the second cube as an independently highlighted spacecraft.
            var second = foreground.AddComponent<SpacecraftController>();
            second.enabled = false;
            second.spacecraftIndex = 1;
            second.spacecraftModel = foreground;
            Fleet.ParentSpacecraftList.Add(foreground);
            foreground.transform.position = new Vector3(1.25f, 0, 3);
            foreground.transform.localScale = Vector3.one;
            foreground.SetActive(true);
            box.SetActive(true);
            var pair = new VizMessage { CurrentTime = new Types.TimeStamp { FrameNumber = 3 } };
            pair.Spacecraft.Add(new Types.Spacecraft { SpacecraftName = "A", ModelOutline = Red(width) });
            pair.Spacecraft.Add(new Types.Spacecraft
            {
                SpacecraftName = "B",
                ModelOutline = new Types.ModelOutline { Color = ByteString.CopyFrom(0, 255, 0, 255), Width = 2 }
            });
            MessageList.AddLiveMessage(pair);
            MessageList.CurrentIndex = 2;
            Assert.AreEqual(Mathf.RoundToInt(width * SpriteSizing.DisplayScale), CountStroke());
            Assert.Greater(image.GetPixel(120, 64).g, 0.95f, "The second model keeps its own outline color.");
            Assert.Greater(image.GetPixel(104, 64).b, 0.95f, "The second model keeps its original material.");
            Assert.AreEqual(1, cam.GetCommandBuffers(UnityEngine.Rendering.CameraEvent.AfterForwardAlpha).Length);
        }
        finally
        {
            Cameras.MainCamera = previous;
            VizardGUISettings.ShowModelOutlines = previousOutlines;
            DataManager.InNoDisplayMode = hidden;
            DataManager.DisplayMostRecentMessage = recent;
            Fleet.ParentSpacecraftList = parents;
            RenderTexture.active = old;
            Object.DestroyImmediate(camObj);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(box);
            Object.DestroyImmediate(foreground);
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(blue);
            RenderTexture.ReleaseTemporary(rt);
        }
    }
}
#endif
