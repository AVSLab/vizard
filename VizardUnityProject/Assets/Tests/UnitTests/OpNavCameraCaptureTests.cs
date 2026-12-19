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
using NUnit.Framework;
using TMPro;
using UnityEngine;
using VizProtobufferMessage;

/// <summary>Check the simulation state and actual pixels used on the first no-display request.</summary>
public class OpNavCameraCaptureTests : PlaybackTestFixture
{
    private sealed class CaptureScene : ScenarioSceneManager
    {
        public VizMessage Captured;
        internal override void CaptureOpNavImage() => Captured = MessageList.CurrentMessage;
    }

    private GameObject root;
    private Camera camera;
    private OpNavMainCameraController controller;
    private RenderTexture previousTarget;
    private (bool noDisplay, bool save, bool mostRecent) previousStream;
    private bool previousAtmosphere;
    private double previousCameraRange;

    [SetUp]
    public void SetUpCapture()
    {
        previousStream = (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit, DataManager.DisplayMostRecentMessage);
        DataManager.InNoDisplayMode = true;
        DataManager.SaveMsgFileOnQuit = false;
        previousAtmosphere = VizardGUISettings.UseAtmosphereShaderIfAvailable;
        previousTarget = RenderTexture.active;
        previousCameraRange = MainCameraUtilities.TrueCameraDistanceToTargetMeters;
        root = new GameObject("OpNav test");
        root.SetActive(false); // Drive capture explicitly without loading the startup scene.
    }

    [TearDown]
    public void TearDownCapture()
    {
        RenderTexture.active = previousTarget;
        MainCameraUtilities.TrueCameraDistanceToTargetMeters = previousCameraRange;
        if (camera) Object.DestroyImmediate(camera.transform.parent.gameObject);
        Object.DestroyImmediate(root);
        (DataManager.InNoDisplayMode, DataManager.SaveMsgFileOnQuit, DataManager.DisplayMostRecentMessage) = previousStream;
        VizardGUISettings.UseAtmosphereShaderIfAvailable = previousAtmosphere;
    }

    [TestCase(12)] // The first OpNav request in the Basilisk examples.
    [TestCase(25)] // Frame zero has already left the no-display buffer.
    public void FirstRequestUsesLatestLiveFrameAfterStartupRewindsPlayback(int frameCount)
    {
        VizardGUISettings.UseAtmosphereShaderIfAvailable = false;
        var scene = root.AddComponent<CaptureScene>();
        for (int i = 1; i < frameCount; i++)
        {
            MessageList.AddLiveMessage(new VizMessage
            {
                CurrentTime = new VizMessage.Types.TimeStamp { SimTimeElapsed = i * 0.5e9 } // [ns]
            });
        }
        var requested = new VizMessage
        {
            CurrentTime = new VizMessage.Types.TimeStamp { SimTimeElapsed = 60e9 } // [ns]
        };
        MessageList.AddLiveMessage(requested);
        MessageList.PlaybackPaused = true;
        MessageList.CurrentIndex = 0; // Scene initialization rewinds a pending REQUEST_IMAGE.

        scene.TryCaptureOpNavImage(0);

        Assert.That(scene.Captured, Is.SameAs(requested));
    }

    private static VizMessage.Types.CameraConfig Instrument(int id, int width, int height)
    {
        return new VizMessage.Types.CameraConfig
        {
            CameraID = id,
            FieldOfView = 55, // [deg]
            Resolution = { width, height }, // [pixels]
            CameraPosB = { 0, 0.2, 2.2 }, // [m]
            CameraDirB = { 0, 0, 0 }
        };
    }

    private void CreateCamera()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
        {
            Assert.Ignore("Camera readback requires a graphics device.");
        }

        MessageList.AddLiveMessage(new VizMessage
        {
            Cameras = { Instrument(1, 32, 24), Instrument(3, 16, 12) } // [pixels]
        });
        camera = new GameObject("OpNav camera").AddComponent<Camera>();
        camera.enabled = false;
        camera.cullingMask = 0;
        camera.clearFlags = CameraClearFlags.SolidColor;
        controller = camera.gameObject.AddComponent<OpNavMainCameraController>();
        controller.SetWorldCenterObject_NoDisplayMode();
        controller.skyboxSetter = root.AddComponent<SkyboxDropdown>();
        var title = new GameObject("Skybox title", typeof(RectTransform));
        title.transform.SetParent(root.transform);
        controller.skyboxSetter.dropdownTitle = title.AddComponent<TextMeshProUGUI>();
    }

    private void AssertImage(int id, Color color, int width, int height)
    {
        camera.backgroundColor = color;
        controller.ConfigureMainCameraToInstrumentCamera(id);
        var image = new Texture2D(2, 2);
        try
        {
            Assert.That(image.LoadImage(controller.RenderImage()), Is.True);
            Assert.That(image.width, Is.EqualTo(width));
            Assert.That(image.height, Is.EqualTo(height));
            Assert.That(image.GetPixel(width / 2, height / 2), Is.EqualTo(color));
        }
        finally
        {
            Object.DestroyImmediate(image);
        }
    }

    [Test]
    public void ScaledCameraUsesMetersForMountAndProjectsDistantBodies()
    {
        CreateCamera();
        double scale = CelestialBodyStateUtilities.SpacecraftLocalViewScale;
        double wall = MainCameraUtilities.DistanceToProjectionWallUnityUnits;
        try
        {
            CelestialBodyStateUtilities.SpacecraftLocalViewScale = 2000; // [Unity units/m]
            MainCameraUtilities.DistanceToProjectionWallUnityUnits = 2000000; // [Unity units]
            controller.ConfigureMainCameraToInstrumentCamera(1);
            Assert.AreEqual(new Vector3(400, 4400, 0), camera.transform.localPosition);
            Assert.Greater(camera.farClipPlane, 2100000);
            Assert.AreEqual(new Vector3(0.2f, 2.2f, 0).magnitude, MainCameraUtilities.TrueCameraDistanceToTargetMeters,
                1e-5, "World projection must use the camera mount offset in meters.");
        }
        finally
        {
            CelestialBodyStateUtilities.SpacecraftLocalViewScale = scale;
            MainCameraUtilities.DistanceToProjectionWallUnityUnits = wall;
        }
    }

    [Test]
    public void FirstImageContainsPixelsFromRequestedCamera()
    {
        CreateCamera();
        Assert.That(camera.targetTexture, Is.Null);
        AssertImage(1, Color.red, 32, 24);
    }

    [Test]
    public void SwitchingInstrumentsResizesTheRenderTargetAndReplacesPixels()
    {
        CreateCamera();
        AssertImage(1, Color.red, 32, 24);
        AssertImage(3, Color.green, 16, 12);
        Assert.That(camera.targetTexture.width, Is.EqualTo(16));
        Assert.That(camera.targetTexture.height, Is.EqualTo(12));
    }

    [Test]
    public void ReadbackRestoresThePreviouslyActiveRenderTexture()
    {
        CreateCamera();
        var other = RenderTexture.GetTemporary(8, 8);
        try
        {
            RenderTexture.active = other;
            AssertImage(1, Color.red, 32, 24);
            Assert.That(RenderTexture.active, Is.SameAs(other));
        }
        finally
        {
            RenderTexture.active = previousTarget;
        MainCameraUtilities.TrueCameraDistanceToTargetMeters = previousCameraRange;
            RenderTexture.ReleaseTemporary(other);
        }
    }

    [TestCase(40f)]
    [TestCase(100f)]
    public void HeadlessDepthEncodesPhysicalRangeAndRestoresColor(float farMeters)
    {
        CreateCamera();
        var config = MessageList.CurrentMessage.Cameras[0];
        config.RenderMode = 1;
        config.DepthMapClippingPlanes.Add(new[] { 0.1, (double)farMeters }); // [m]
        controller.ConfigureMainCameraToInstrumentCamera(1);
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var image = new Texture2D(2, 2);
        try
        {
            float scale = (float)CelestialBodyStateUtilities.SpacecraftLocalViewScale;
            cube.transform.SetParent(camera.transform, false);
            cube.transform.localPosition = Vector3.forward * (11 * scale); // [Unity units]
            cube.transform.localScale = Vector3.one * (2 * scale);
            cube.layer = 30;
            camera.cullingMask = 1 << cube.layer;
            Assert.IsTrue(image.LoadImage(controller.RenderImage()));
            Color32 pixel = image.GetPixel(16, 12);
            double distance = farMeters * (pixel.r / 255.0 + pixel.g / 65025.0 + pixel.b / 16581375.0);
            Assert.AreEqual(10, distance, 0.002); // [m] Front face of cube.
            camera.cullingMask = 0;
            AssertImage(3, Color.green, 16, 12);
        }
        finally
        {
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(cube);
        }
    }

    [Test]
    public void SwitchingToUnprocessedCameraDisablesPreviousVolume()
    {
        CreateCamera();
        var volume = root.AddComponent<UnityEngine.Rendering.PostProcessing.PostProcessVolume>();
        typeof(OpNavMainCameraController).GetField("postProcessVolume",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(controller, volume);
        MessageList.CurrentMessage.Cameras[1].PostProcessingOn = -1;
        controller.ConfigureMainCameraToInstrumentCamera(3);
        Assert.IsFalse(volume.enabled);
    }
}
#endif
