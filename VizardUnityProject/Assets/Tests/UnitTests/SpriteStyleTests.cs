// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using UnityEngine;
using VizProtobufferMessage;
using Types = VizProtobufferMessage.VizMessage.Types;

public class SpriteStyleTests : PlaybackTestFixture
{
    [TearDown]
    public void ReleasePages() => SpriteAppearance.Clear();

    private static Types.SpriteStyle Style(float width = 2) =>
        SpriteAppearance.Create(Color.blue, Color.red, width, 0, 1);

    private static void Frame(int frame, Types.SpriteStyle style = null, Types.SpriteStyle fallback = null)
    {
        var sample = new VizMessage { CurrentTime = new Types.TimeStamp { FrameNumber = frame } };
        if (frame == 1 || fallback != null)
            sample.Settings = new Types.VizSettingsPb { DefaultSpriteStyle = fallback };
        sample.Spacecraft.Add(new Types.Spacecraft { SpacecraftName = "Target", SpriteStyle = style });
        MessageList.AddLiveMessage(sample);
    }

    [TestCase(0, 0, 5)]
    [TestCase(7, 0, 7)]
    [TestCase(7, 20, 20)]
    [TestCase(7, 21, 7)]
    [TestCase(-3, 0, 5)]
    public void SizesRespectPreferencesAndLaunchOverrides(int preference, int script, int expected)
    {
        Assert.AreEqual(expected, SpriteSizing.Resolve(preference, script));
        var panel = Resources.Load<GameObject>("Prefabs/GUIPanels/SpriteAssignmentPanel")
            .GetComponent<SpritePanelMethods>();
        Assert.AreEqual(1, panel.spacecraftSizeSlider.minValue);
        Assert.AreEqual(SpriteSizing.MaxSize, panel.spacecraftSizeSlider.maxValue);
        Assert.AreEqual(SpriteSizing.DefaultSize, panel.spacecraftSizeSlider.value);
        Assert.IsTrue(panel.spacecraftSizeSlider.wholeNumbers);
        Assert.AreEqual(10, panel.planetSizeSlider.maxValue);
    }

    [Test]
    public void GlobalSizeLoadsFromRecordingWithoutReplacingUserPreference()
    {
        var preferred = PersistentUserSettings.persistentSettingsFromLastSave;
        var size = VizardGUISettings.SpacecraftSpriteSize;
        try
        {
            var settings = new Types.VizSettingsPb { SpacecraftSpriteSize = 6 };
            PersistentUserSettings.persistentSettingsFromLastSave = new Types.VizSettingsPb { SpacecraftSpriteSize = 11 };
            PersistentUserSettings.ApplyScenarioSpriteSize(Types.VizSettingsPb.Parser.ParseFrom(
                Google.Protobuf.MessageExtensions.ToByteArray(settings)));
            Assert.AreEqual(6, VizardGUISettings.SpacecraftSpriteSize);
            Assert.AreEqual(11, PersistentUserSettings.persistentSettingsFromLastSave.SpacecraftSpriteSize);
            PersistentUserSettings.ApplyScenarioSpriteSize(new Types.VizSettingsPb());
            Assert.AreEqual(11, VizardGUISettings.SpacecraftSpriteSize);
        }
        finally
        {
            PersistentUserSettings.persistentSettingsFromLastSave = preferred;
            VizardGUISettings.SpacecraftSpriteSize = size;
        }
    }

    [Test]
    public void ResetClearsManualShapeColorAndSizeWithoutChangingSavedDefaults()
    {
        var previous = PersistentUserSettings.persistentSettingsFromLastSave;
        var parents = SpacecraftStateUtilities.ParentSpacecraftList;
        int size = VizardGUISettings.SpacecraftSpriteSize;
        var recent = DataManager.DisplayMostRecentMessage;
        var obj = new GameObject("Target");
        try
        {
            var renderer = obj.AddComponent<SpriteRenderer>();
            var craft = obj.AddComponent<SpacecraftController>();
            craft.enabled = false;
            craft.spacecraftSprite = obj;
            SpacecraftStateUtilities.ParentSpacecraftList = new() { obj };
            var saved = new Types.VizSettingsPb { DefaultSpacecraftSprite = "Star 0 255 0 255", SpacecraftSpriteSize = 8 };
            PersistentUserSettings.persistentSettingsFromLastSave = saved;
            var launch = new Types.VizSettingsPb { DefaultSpacecraftSprite = "SQUARE", SpacecraftSpriteSize = 6 };
            Frame(1);
            PersistentUserSettings.ApplyScenarioSprites(null);
            Assert.AreEqual(Color.green, renderer.color);
            PersistentUserSettings.ApplyScenarioSprites(launch);
            Assert.AreEqual(Color.white, renderer.color);
            Assert.AreEqual("Star 0 255 0 255", saved.DefaultSpacecraftSprite);
            craft.OverrideSprite(VizardGUISettings.GetSprite("CIRCLE"), Color.red, Style());
            craft.ManualSpriteSize = 20;
            PersistentUserSettings.ApplyScenarioSprites(launch, resetOverrides: true);
            Assert.AreEqual(6, craft.CurrentSpriteSize);
            Assert.AreSame(VizardGUISettings.GetSprite("SQUARE"), renderer.sprite);
            Assert.AreEqual(Color.white, renderer.color);

            Frame(2, Style(3));
            MessageList.CurrentIndex = 1;
            craft.OverrideSprite(VizardGUISettings.GetSprite("STAR"), Color.red, null);
            PersistentUserSettings.ApplyScenarioSprites(launch, resetOverrides: true);
            Assert.AreEqual("Vizard/SpacecraftSprite", renderer.sharedMaterial.shader.name);
            Assert.AreEqual(8, saved.SpacecraftSpriteSize);
        }
        finally
        {
            Object.DestroyImmediate(obj);
            SpacecraftStateUtilities.ParentSpacecraftList = parents;
            PersistentUserSettings.persistentSettingsFromLastSave = previous;
            VizardGUISettings.SpacecraftSpriteSize = size;
            DataManager.DisplayMostRecentMessage = recent;
        }
    }

    [Test]
    public void SizeOnlyChangesSupportSeekingAndManualOverride()
    {
        var recent = DataManager.DisplayMostRecentMessage;
        int previous = VizardGUISettings.SpacecraftSpriteSize;
        var obj = new GameObject("Observer");
        try
        {
            var renderer = obj.AddComponent<SpriteRenderer>();
            renderer.sprite = VizardGUISettings.GetSprite("SQUARE");
            var craft = obj.AddComponent<SpacecraftController>();
            craft.enabled = false;
            craft.spacecraftSprite = obj;
            VizardGUISettings.SpacecraftSpriteSize = 6;
            var small = Style();
            small.Size = 10;
            var large = small.Clone();
            large.Size = 20;
            Frame(1, small);
            Frame(2);
            Frame(3, large);
            Frame(4, Style());
            MessageList.CurrentIndex = 1;
            craft.FollowSpriteScript();
            Assert.AreEqual(10, craft.CurrentSpriteSize);
            var material = renderer.sharedMaterial;
            craft.ManualSpriteSize = 13;
            MessageList.CurrentIndex = 2;
            craft.RefreshSpriteStyle();
            Assert.AreEqual(13, craft.CurrentSpriteSize);
            craft.FollowSpriteScript();
            Assert.AreEqual(20, craft.CurrentSpriteSize);
            Assert.AreSame(material, renderer.sharedMaterial);
            MessageList.CurrentIndex = 3;
            craft.RefreshSpriteStyle();
            Assert.AreEqual(6, craft.CurrentSpriteSize);
            MessageList.CurrentIndex = 0;
            craft.RefreshSpriteStyle();
            Assert.AreEqual(10, craft.CurrentSpriteSize);
        }
        finally
        {
            Object.DestroyImmediate(obj);
            VizardGUISettings.SpacecraftSpriteSize = previous;
            DataManager.DisplayMostRecentMessage = recent;
        }
    }

    [TestCase(false, 600, 1f, 3f, 30f)]
    [TestCase(false, 1200, 1f, 32f, 60f)]
    [TestCase(false, 1200, 2f, 32f, 90f)]
    [TestCase(true, 800, 1.5f, 8f, 60f)]
    public void ScreenDiameterIsIndependentOfWindowHeightAndZoom(
        bool orthographic, int height, float density, float depth, float fieldOfView)
    {
        var go = new GameObject("Test camera");
        var rt = new RenderTexture(2 * height, height, 16);
        try
        {
            var camera = go.AddComponent<Camera>();
            camera.enabled = false;
            camera.targetTexture = rt;
            camera.orthographic = orthographic;
            camera.fieldOfView = fieldOfView;
            var center = new Vector3(depth * 0.2f, 0, depth);
            foreach (string shape in new[] { "CIRCLE", "SQUARE", "TRIANGLE", "STAR", "bskSat" })
            {
                var bounds = VizardGUISettings.GetSprite(shape).bounds.size;
                float span = Mathf.Max(bounds.x, bounds.y);
                float scale = SpriteSizing.WorldScale(camera, center, span, 10 * SpriteSizing.PointsPerStep * density);
                Vector3 delta = Vector3.up * (span * scale * 0.5f);
                float pixels = camera.WorldToScreenPoint(center + delta).y - camera.WorldToScreenPoint(center - delta).y;
                Assert.That(pixels / density, Is.EqualTo(30).Within(0.001), shape);
            }
        }
        finally
        {
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(rt);
        }
    }

    [Test]
    public void SparseStyleSeeksAndRestartsWithoutLeakingAcrossRuns()
    {
        var recent = DataManager.DisplayMostRecentMessage;
        try
        {
            Frame(1, fallback: Style(1));
            Frame(2, Style(4));
            Frame(3);
            Frame(4, Style(0));
            Frame(1);
            MessageList.CurrentIndex = 4;
            Assert.IsNull(MessageList.CurrentSpriteStyle(0, true));
            MessageList.CurrentIndex = 3;
            Assert.AreEqual(0, MessageList.CurrentSpriteStyle(0, true).EdgeWidth);
            MessageList.CurrentIndex = 2;
            Assert.AreEqual(4, MessageList.CurrentSpriteStyle(0, true).EdgeWidth);
            MessageList.CurrentIndex = 0;
            Assert.AreEqual(1, MessageList.CurrentSpriteStyle(0, true).EdgeWidth);
            Assert.IsNull(MessageList.CurrentSpriteStyle(0, false));
        }
        finally { DataManager.DisplayMostRecentMessage = recent; }
    }

    [Test]
    public void SubsetAndCompressionRetainDroppedStyleWithoutChangingSource()
    {
        var recent = DataManager.DisplayMostRecentMessage;
        bool live = DataManager.IsLiveSim;
        try
        {
            DataManager.IsLiveSim = true;
            Frame(1);
            Frame(2, Style());
            Frame(3);
            Frame(4);
            Frame(5);
            MessageList.CurrentIndex = 2;
            Assert.AreEqual(Style(), MessageList.MessageForRecording(2, 2).Spacecraft[0].SpriteStyle);
            Assert.IsNull(MessageList.CurrentMessage.Spacecraft[0].SpriteStyle);
            MessageList.CompressLiveMessages(1, 2);
            MessageList.CurrentIndex = MessageList.TimestepsTotal - 1;
            Assert.AreEqual(Style(), MessageList.CurrentSpriteStyle(0, false));
        }
        finally
        {
            DataManager.IsLiveSim = live;
            DataManager.DisplayMostRecentMessage = recent;
        }
    }

    [TestCase("CIRCLE")]
    [TestCase("SQUARE")]
    [TestCase("TRIANGLE")]
    [TestCase("STAR")]
    public void OutlineUsesSharedMaterialAndRestoresOriginalRenderer(string shape)
    {
        var obj = new GameObject("Sprite test");
        try
        {
            var target = obj.AddComponent<SpriteRenderer>();
            var sprite = target.sprite = VizardGUISettings.GetSprite(shape);
            var material = target.sharedMaterial;
            var appearance = new SpriteAppearance(target);
            appearance.Apply(Style());
            Assert.AreEqual("Vizard/SpacecraftSprite", target.sharedMaterial.shader.name);
            var shared = target.sharedMaterial;
            appearance.Apply(Style(3));
            Assert.AreSame(shared, target.sharedMaterial);
            appearance.Apply(null);
            Assert.AreSame(sprite, target.sprite);
            Assert.AreSame(material, target.sharedMaterial);
        }
        finally { Object.DestroyImmediate(obj); }
    }

    [Test]
    public void ManualOverrideSurvivesUpdatesAndUseScriptRestoresCurrentFrame()
    {
        var recent = DataManager.DisplayMostRecentMessage;
        var obj = new GameObject("Target");
        try
        {
            var sprite = obj.AddComponent<SpriteRenderer>();
            var original = sprite.sprite = VizardGUISettings.GetSprite("CIRCLE");
            var craft = obj.AddComponent<SpacecraftController>();
            craft.enabled = false;
            craft.spacecraftSprite = obj;
            Frame(1);
            var star = VizardGUISettings.GetSprite("STAR");
            craft.OverrideSprite(star, Color.green, null);
            Frame(2, Style(4));
            MessageList.CurrentIndex = 1;
            craft.UpdateDefaultSprite("SQUARE");
            Assert.AreSame(star, sprite.sprite);
            Assert.AreEqual(Color.green, sprite.color);
            craft.FollowSpriteScript();
            Assert.AreEqual("Vizard/SpacecraftSprite", sprite.sharedMaterial.shader.name);
            craft.OverrideSprite(star, Color.red, Style(1));
            MessageList.CurrentIndex = 0;
            craft.FollowSpriteScript();
            Assert.AreSame(original, sprite.sprite);
            Assert.AreEqual(Color.white, sprite.color);
        }
        finally
        {
            Object.DestroyImmediate(obj);
            DataManager.DisplayMostRecentMessage = recent;
        }
    }

    [Test]
    public void ArtworkKeepsItsOwnMaterialAndTexture()
    {
        var obj = new GameObject("Icon");
        try
        {
            var target = obj.AddComponent<SpriteRenderer>();
            var original = target.sprite = VizardGUISettings.GetSprite("bskSat");
            Assert.IsNotNull(original);
            var material = target.sharedMaterial;
            new SpriteAppearance(target).Apply(Style());
            Assert.AreSame(original, target.sprite);
            Assert.AreSame(material, target.sharedMaterial);
        }
        finally { Object.DestroyImmediate(obj); }
    }

    [Test]
    public void InvalidChannelsAndRatesAreRejected()
    {
        Assert.IsFalse(SpriteAppearance.Valid(new Types.SpriteStyle()));
        var style = Style();
        style.EdgeBlinkHz = double.NaN;
        Assert.IsFalse(SpriteAppearance.Valid(style));
        Assert.IsFalse(SpriteAppearance.Valid(Style(-1)));
    }

    [TestCase(0f, 1f)]
    [TestCase(1f, 0f)]
    public void PauseAndIndependentBlinkPreserveThreePixelOutline(float fillHz, float edgeHz)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("Requires a graphics device.");
        var cameraObject = new GameObject("Sprite test camera");
        var obj = new GameObject("Sprite test");
        var image = new Texture2D(128, 128);
        var rt = RenderTexture.GetTemporary(128, 128, 24);
        var old = RenderTexture.active;
        var paused = MessageList.PlaybackPaused;
        try
        {
            var camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = 0.256f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = 1 << 28;
            camera.targetTexture = rt;
            obj.layer = 28;
            obj.transform.position = Vector3.forward * 2;
            var sprite = obj.AddComponent<SpriteRenderer>();
            sprite.sprite = VizardGUISettings.GetSprite("CIRCLE");
            var appearance = new SpriteAppearance(sprite);
            appearance.Apply(SpriteAppearance.Create(Color.blue, Color.red, 3, fillHz, edgeHz));
            MessageList.PlaybackPaused = true;
            SpriteAppearance.Tick();
            sprite.sharedMaterial.SetFloat("_PixelScale", 1f);
            camera.Render();
            RenderTexture.active = rt;
            image.ReadPixels(new Rect(0, 0, 128, 128), 0, 0);
            Assert.Greater(image.GetPixel(64, 64).b, 0.9f);
            int red = 0;
            for (int x = 64; x < 128; x++)
                if (image.GetPixel(x, 64).r > 0.5f) red++;
            Assert.AreEqual(3, red);

            // Half a second later only the channel blinking at 1 Hz should dim.
            sprite.sharedMaterial.SetFloat("_MarkerClock", 0.5f); // [s]
            camera.Render();
            RenderTexture.active = rt;
            image.ReadPixels(new Rect(0, 0, 128, 128), 0, 0);
            Assert.AreEqual(fillHz == 0, image.GetPixel(64, 64).b > 0.8f);
            Assert.AreEqual(edgeHz == 0, image.GetPixel(81, 64).r > 0.8f);

            // Both vertical tips of the original six-pointed star are filled.
            appearance.Restore();
            sprite.sprite = VizardGUISettings.GetSprite("STAR");
            new SpriteAppearance(sprite).Apply(Style());
            SpriteAppearance.Tick();
            sprite.sharedMaterial.SetFloat("_PixelScale", 1f);
            camera.Render();
            RenderTexture.active = rt;
            image.ReadPixels(new Rect(0, 0, 128, 128), 0, 0);
            Assert.Greater(image.GetPixel(64, 77).b, 0.9f);
            Assert.Greater(image.GetPixel(64, 50).b, 0.9f);
            Assert.Less(image.GetPixel(77, 64).b, 0.1f);
        }
        finally
        {
            MessageList.PlaybackPaused = paused;
            RenderTexture.active = old;
            Object.DestroyImmediate(cameraObject);
            Object.DestroyImmediate(obj);
            Object.DestroyImmediate(image);
            RenderTexture.ReleaseTemporary(rt);
        }
    }
}
#endif
