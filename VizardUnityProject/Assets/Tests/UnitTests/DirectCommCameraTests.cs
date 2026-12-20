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
using System.Threading;
using System.Threading.Tasks;
using NetMQ;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using VizProtobufferMessage;
using Cameras = MainCameraUtilities;

public class DirectCommCameraTests : PlaybackTestFixture
{
    private DirectCommunicationController controller;
    private GameObject host;
    private InstrumentCameraMethods instrument;
    private Task<NetMQMessage> reply;
    private (bool loaded, bool displayed, bool noDisplay, bool recent) previous;
    private RenderTexture previousTexture;
    private System.Collections.Generic.List<GameObject> previousCameras;

    [SetUp]
    public void SetUpCamera()
    {
        previous = (VizardGUISettings.AssetLoadingComplete, DataManager.FirstMessageDisplayed,
            DataManager.InNoDisplayMode, DataManager.DisplayMostRecentMessage);
        previousTexture = RenderTexture.active;
        previousCameras = Cameras.InstrumentCameras;
        DataManager.InNoDisplayMode = false;
        VizardGUISettings.AssetLoadingComplete = DataManager.FirstMessageDisplayed = true;
        host = new GameObject("DirectComm");
        controller = host.AddComponent<DirectCommunicationController>();
        var prefab = Resources.Load<GameObject>("Prefabs/SpacecraftHUD/InstrumentCamera");
        instrument = Object.Instantiate(prefab, controller.transform).GetComponent<InstrumentCameraMethods>();
        Cameras.InstrumentCameras = new System.Collections.Generic.List<GameObject> { instrument.gameObject };
        instrument.isTestCamera = true;
        instrument.cameraID = 1;
        typeof(InstrumentCameraMethods).GetField("isInstrumentCamera",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(instrument, true);
        var cam = instrument.myCamera;
        cam.enabled = false;
        cam.cullingMask = 0;
        cam.clearFlags = CameraClearFlags.SolidColor;
        instrument.myPanelTexture = Surface(cam);
        instrument.myOutputTexture = Surface(cam);
        MessageList.AddLiveMessage(Frame(1));
        MessageList.AddLiveMessage(Frame(2));
        MessageList.CurrentIndex = 0;
    }

    private static VizMessage Frame(int frame) => new VizMessage
    {
        CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = frame },
        Cameras = { new VizMessage.Types.CameraConfig { CameraID = 1 } }
    };

    private GameObject Surface(Camera cam)
    {
        var go = new GameObject("Image", typeof(RectTransform), typeof(RawImage));
        go.transform.SetParent(controller.transform);
        go.AddComponent<CameraViewImageMethods>().InitializeCameraViewImage(cam, false, 8, 8);
        return go;
    }

    [TearDown]
    public void TearDownCamera()
    {
        AtomicImageBuffer.Pending?.Complete(null);
        if (reply != null && !reply.IsFaulted) reply.Wait(2000);
        instrument.myCamera.targetTexture = null;
        foreach (var image in host.GetComponentsInChildren<CameraViewImageMethods>(true))
            Object.DestroyImmediate(image.GetTargetTexture());
        Cameras.SecondaryCameras.Remove(instrument.myCamera);
        Cameras.InstrumentCameras = previousCameras;
        Object.DestroyImmediate(host);
        RenderTexture.active = previousTexture;
        (VizardGUISettings.AssetLoadingComplete, DataManager.FirstMessageDisplayed,
            DataManager.InNoDisplayMode, DataManager.DisplayMostRecentMessage) = previous;
    }

    private void Request()
    {
        var message = new NetMQMessage();
        message.Append("REQUEST_IMAGE_1");
        reply = Task.Run(() => controller.RequestCallback(message));
        Assert.IsTrue(SpinWait.SpinUntil(() => AtomicImageBuffer.IsRequestPending, 2000));
    }

    private void RenderStep()
    {
        instrument.SendMessage("Update");
        controller.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
    }

    [Test]
    public void SocketLeavesPlaybackSelectionOnMainThread()
    {
        Request();
        Assert.Zero(MessageList.CurrentIndex);
        Assert.IsFalse(MessageList.PlaybackPaused);
    }

    [Test]
    public void RequestBetweenTicksWaitsForSceneAndUsesNewPixels()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("Camera readback requires a graphics device.");
        for (int i = 0; i < 2; ++i)
        {
            if (i > 0) MessageList.AddLiveMessage(Frame(3));
            Request();
            instrument.myCamera.backgroundColor = Color.red;
            RenderStep();
            Assert.IsTrue(AtomicImageBuffer.IsRequestPending, "Captured before the next pose update.");
            controller.SendMessage("FixedUpdate", SendMessageOptions.DontRequireReceiver);
            Assert.AreEqual(i + 1, MessageList.CurrentIndex);
            instrument.myCamera.backgroundColor = Color.green;
            RenderStep();
            Assert.IsTrue(reply.Wait(2000));
            var png = new Texture2D(2, 2);
            try
            {
                Assert.IsTrue(png.LoadImage(reply.Result[1].ToByteArray()));
                Assert.AreEqual(Color.green, png.GetPixel(4, 4));
            }
            finally { Object.DestroyImmediate(png); }
        }
    }

    [Test]
    public void StartupRewindRequiresAnotherPoseUpdate()
    {
        Request();
        controller.SendMessage("FixedUpdate", SendMessageOptions.DontRequireReceiver);
        MessageList.CurrentIndex = 0;
        RenderStep();
        Assert.IsTrue(AtomicImageBuffer.IsRequestPending);
    }

    [TestCase("REQUEST_IMAGE_77")]
    [TestCase("REQUEST_IMAGE_bad")]
    [TestCase("REQUEST_IMAGE")]
    public void InvalidCameraRequestReturnsAnErrorWithoutWaitingForAPose(string command)
    {
        var message = new NetMQMessage();
        message.Append(command);
        reply = Task.Run(() => controller.RequestCallback(message));
        Assert.IsTrue(reply.Wait(1000));
        Assert.AreEqual("IMAGE_ERROR", reply.Result[0].ConvertToString());
        Assert.IsFalse(AtomicImageBuffer.IsRequestPending);
    }

    [Test]
    public void DisabledCameraReleasesRequestAndAllowsRetry()
    {
        instrument.enabled = false;
        Request();
        controller.SendMessage("FixedUpdate");
        controller.SendMessage("LateUpdate");
        Assert.IsTrue(reply.Wait(1000));
        Assert.AreEqual("IMAGE_ERROR", reply.Result[0].ConvertToString());
        instrument.enabled = true;
        Request();
        controller.SendMessage("FixedUpdate");
        RenderStep();
        Assert.IsTrue(reply.Wait(1000));
        Assert.Greater(reply.Result[1].MessageSize, 8);
    }

    [Test]
    public void DestroyingListenerReleasesPendingCamera()
    {
        Request();
        Object.DestroyImmediate(controller);
        Assert.IsTrue(reply.Wait(1000));
        Assert.AreEqual("IMAGE_ERROR", reply.Result[0].ConvertToString());
    }

    [Test]
    public void TimedOutCaptureCannotCompleteTheNextRequest()
    {
        var timedOut = Task.Run(() => AtomicImageBuffer.RequestScreenshot(1, CancellationToken.None, 200));
        Assert.IsTrue(SpinWait.SpinUntil(() => AtomicImageBuffer.IsRequestPending, 1000));
        var expired = AtomicImageBuffer.Pending;
        Assert.IsTrue(timedOut.Wait(2000));
        Assert.IsNull(timedOut.Result);
        Request();
        expired.Complete(new byte[] { 0 });
        Assert.IsTrue(AtomicImageBuffer.IsRequestPending);
        Assert.IsFalse(reply.IsCompleted);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CompressionKeepsLatestCameraFrameThroughExposure(bool requestFirst)
    {
        var previous = (DataManager.IsLiveSim, DataManager.SocketIsReceiveOnly);
        DataManager.IsLiveSim = true;
        DataManager.SocketIsReceiveOnly = false;
        try
        {
            if (requestFirst) Request();
            MessageList.CompressLiveMessages(1, 2);
            if (!requestFirst) Request();
            controller.SendMessage("FixedUpdate");
            int frame = (int)MessageList.CurrentMessage.CurrentTime.FrameNumber;
            instrument.myCamera.backgroundColor = frame == 2 ? Color.green : Color.red;
            RenderStep();
            Assert.IsTrue(reply.Wait(2000));
            Assert.AreEqual(2, frame, "Compression discarded the acknowledged sample.");
            Assert.Greater(reply.Result[1].MessageSize, 8);
        }
        finally { (DataManager.IsLiveSim, DataManager.SocketIsReceiveOnly) = previous; }
    }

    [TestCase(true, 2)]
    [TestCase(false, 3)]
    public void OnlyTwoWayCamerasPinTheLastSample(bool broadcast, int expectedCount)
    {
        var previous = (DataManager.IsLiveSim, DataManager.SocketIsReceiveOnly);
        DataManager.IsLiveSim = true;
        DataManager.SocketIsReceiveOnly = broadcast;
        try
        {
            MessageList.AddLiveMessage(Frame(3));
            MessageList.AddLiveMessage(Frame(4));
            MessageList.CompressLiveMessages(1, 2);
            Assert.AreEqual(expectedCount, MessageList.TimestepsTotal);
            Assert.AreEqual(3, MessageList.GetMessageAtIndex(1).CurrentTime.FrameNumber);
            if (!broadcast) Assert.AreEqual(4, MessageList.GetMessageAtIndex(2).CurrentTime.FrameNumber);
        }
        finally { (DataManager.IsLiveSim, DataManager.SocketIsReceiveOnly) = previous; }
    }

    [TestCase(0L)]
    [TestCase(2147483648L)]
    [TestCase(long.MaxValue)]
    public void ImageRequestPreservesTheFullCameraId(long id)
    {
        MessageList.FirstMessage.Cameras[0].CameraID = id;
        var message = new NetMQMessage();
        message.Append($"REQUEST_IMAGE_{id}");
        reply = Task.Run(() => controller.RequestCallback(message));
        Assert.IsTrue(SpinWait.SpinUntil(() => AtomicImageBuffer.IsRequestPending || reply.IsCompleted, 2000));
        var request = AtomicImageBuffer.Pending;
        Assert.IsNotNull(request);
        Assert.AreEqual(id, request.CameraID);
        request.Complete(new byte[] { 1, 2, 3 });
        Assert.IsTrue(reply.Wait(2000));
        Assert.AreEqual(3, reply.Result[1].MessageSize);
    }

    [Test]
    public void DirectCommWaitsUntilTheSkyboxCallbackAppliesTheMaterial()
    {
        var material = Resources.Load<Material>("Materials/Skyboxes/NASA_SVS_StarMap");
        var handle = UnityEngine.AddressableAssets.Addressables.ResourceManager
            .CreateCompletedOperation(material, null);
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        typeof(InstrumentCameraMethods).GetField("skyboxHandle", flags).SetValue(instrument, handle);
        Request();
        controller.SendMessage("FixedUpdate");
        RenderStep();
        Assert.IsTrue(AtomicImageBuffer.IsRequestPending, "The old skybox was captured.");
        typeof(InstrumentCameraMethods).GetMethod("SkyboxHandleLoaded", flags)
            .Invoke(instrument, new object[] { handle });
        controller.SendMessage("FixedUpdate");
        RenderStep();
        Assert.IsTrue(reply.Wait(2000));
        Assert.AreEqual(2, reply.Result.FrameCount);
        Assert.AreSame(material, instrument.myCamera.GetComponent<Skybox>().material);
    }

    [Test]
    public void ScheduledCameraSavesOncePerVisitToADueSample()
    {
        const double interval = 2e9; // [ns]
        var due = new VizMessage.Types.TimeStamp { FrameNumber = 2, SimTimeElapsed = interval };
        Assert.IsTrue(instrument.ScheduleImage(due, interval));
        Assert.IsFalse(instrument.ScheduleImage(due, interval), "Idle render tick");
        Assert.IsTrue(instrument.ScheduleImage(due.Clone(), interval), "New run at the same time");
        var next = new VizMessage.Types.TimeStamp { FrameNumber = 3, SimTimeElapsed = 3e9 }; // [ns]
        Assert.IsFalse(instrument.ScheduleImage(next, interval));
        Assert.IsTrue(instrument.ScheduleImage(due, interval), "Deliberate rewind");
        Assert.IsFalse(instrument.ScheduleImage(due, interval));
    }
}
#endif
