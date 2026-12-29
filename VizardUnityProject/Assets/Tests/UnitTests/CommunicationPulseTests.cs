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
using UnityEngine;
using UnityEngine.Rendering;
using VizProtobufferMessage;

public class CommunicationPulseTests : PlaybackTestFixture
{
    private TransceiverHUDMethods hud;
    private bool previousLive;
    private const int Size = 160; // [px]

    [SetUp]
    public void CreateTransceiver()
    {
        previousLive = DataManager.IsLiveSim;
        DataManager.IsLiveSim = true;
        var prefab = Resources.Load<GameObject>("Prefabs/SpacecraftHUD/TransceiverHUD");
        hud = Object.Instantiate(prefab).GetComponent<TransceiverHUDMethods>();
        hud.ToggleTransceiverFrustumHUD(false);
        hud.ToggleTransceiverCommHUD(true);
    }

    [TearDown]
    public void DestroyTransceiver()
    {
        Object.DestroyImmediate(hud.gameObject);
        DataManager.IsLiveSim = previousLive;
    }

    private static VizMessage.Types.Transceiver StartPlayback()
    {
        var radio = new VizMessage.Types.Transceiver();
        MessageList.AddLiveMessage(new VizMessage
        {
            CurrentTime = new VizMessage.Types.TimeStamp { FrameNumber = 1 },
            Spacecraft = { new VizMessage.Types.Spacecraft { Transceivers = { radio } } }
        });
        MessageList.SetNextIndex(0);
        return radio;
    }

    [TestCase(-100000, 0, -1, 0)]
    [TestCase(0, -100000, 0, -1)]
    [TestCase(0, 100000, 0, 1)]
    [TestCase(100000, 0, 1, 0)]
    public void ClippingKeepsTheVisibleSegmentAndTransferDirection(float from, float to, float a, float b)
    {
        var sides = new[] { new Plane(Vector3.right, 1), new Plane(Vector3.left, 1) };
        var start = Vector3.right * from;
        var end = Vector3.right * to;
        Assert.IsTrue(LinkPulses.Clip(sides, ref start, ref end));
        Assert.AreEqual(a, start.x, 1e-5f);
        Assert.AreEqual(b, end.x, 1e-5f);
    }

    [Test]
    public void OffscreenAndZeroLengthLinksHaveNoPulses()
    {
        var planes = new[] { new Plane(Vector3.forward, 0) };
        var start = Vector3.back;
        var end = start * 2;
        Assert.IsFalse(LinkPulses.Clip(planes, ref start, ref end));
        start = end = Vector3.forward;
        Assert.IsFalse(LinkPulses.Clip(planes, ref start, ref end));
    }

    [TestCase(2, 100)]
    [TestCase(100, 2)]
    [TestCase(9, 9)]
    [TestCase(10000000, 1)]
    [TestCase(1, 10000000)]
    public void PulseSpacingIsUniformOnScreen(float startDepth, float endDepth)
    {
        var start = new Vector3(0, 0, startDepth);
        var end = new Vector3(endDepth, 0, endDepth);
        foreach (float u in new[] { 0f, .25f, .5f, .75f, 1f })
        {
            var point = LinkPulses.ProjectedPoint(start, end, startDepth, endDepth, u);
            Assert.AreEqual(u, point.x / point.z, 1e-5f);
        }
    }

    [Test]
    public void BothEmittersDoubleTheRateAndFollowPlaybackStatus()
    {
        var radio = StartPlayback();
        Assert.AreEqual(2f, hud.transmitParticles.emission.rateOverTime.constant);
        Assert.AreEqual(2f, hud.receiveParticles.emission.rateOverTime.constant);
        foreach (int mode in new[] { 0, 1, 2, 3, 0 })
        {
            radio.TransmitStatus = mode;
            hud.SendMessage("FixedUpdate");
            Assert.AreEqual(mode == 1 || mode == 3, hud.transmitParticles.gameObject.activeInHierarchy);
            Assert.AreEqual(mode == 2 || mode == 3, hud.receiveParticles.gameObject.activeInHierarchy);
        }
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public void ReturningFromSpriteModeUsesLatestVisibilityAndDirection(bool initiallyHidden, bool hidden)
    {
        var radio = StartPlayback();
        radio.TransmitStatus = 1;
        radio.IsHidden = initiallyHidden;
        hud.SendMessage("FixedUpdate");
        Assert.AreEqual(!initiallyHidden, hud.transmitParticles.gameObject.activeInHierarchy);

        hud.ConfigureHUDForSpriteMode(true);
        radio.TransmitStatus = 2;
        radio.IsHidden = hidden;
        hud.SendMessage("FixedUpdate");
        Assert.IsFalse(hud.transmitParticles.gameObject.activeInHierarchy);
        Assert.IsFalse(hud.receiveParticles.gameObject.activeInHierarchy);

        hud.ConfigureHUDForSpriteMode(false);
        Assert.AreEqual(!hidden, hud.receiveParticles.gameObject.activeInHierarchy);
        hud.SendMessage("FixedUpdate");
        Assert.IsFalse(hud.transmitParticles.gameObject.activeInHierarchy);
        Assert.AreEqual(!hidden, hud.receiveParticles.gameObject.activeInHierarchy);
    }

    [Test]
    public void SpriteTransitionPreservesIndependentCommAndFrustumToggles()
    {
        var radio = StartPlayback();
        radio.TransmitStatus = 3;
        hud.SendMessage("FixedUpdate");
        hud.ToggleTransceiverCommHUD(false);
        hud.ToggleTransceiverFrustumHUD(true);
        hud.ConfigureHUDForSpriteMode(true);
        Assert.IsFalse(hud.visibleCone.activeInHierarchy);

        hud.ConfigureHUDForSpriteMode(false);
        Assert.IsTrue(hud.visibleCone.activeInHierarchy);
        Assert.IsTrue(hud.visibleCone.GetComponent<MeshRenderer>().enabled);
        Assert.IsFalse(hud.transmitParticles.gameObject.activeInHierarchy);
        Assert.IsFalse(hud.receiveParticles.gameObject.activeInHierarchy);
        hud.ToggleTransceiverCommHUD(true);
        Assert.IsTrue(hud.transmitParticles.gameObject.activeInHierarchy);
        Assert.IsTrue(hud.receiveParticles.gameObject.activeInHierarchy);
    }

    // Use the prefab's emission direction and packed particle streams. Center the camera on one
    // pulse halfway through its lifetime. An edge-on planar ring would produce an empty frame.
    [Test]
    public void CrestFacesTravelAndClosesOnAxis(
        [Values] bool receive, [Values(-90f, 90f, 55f, 0f)] float angle, [Values] bool perspective)
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            Assert.Ignore("Pulse rendering requires a graphics device.");

        var roll = Quaternion.AngleAxis(37f, Vector3.forward); // [deg]
        hud.transform.rotation = roll * Quaternion.Euler(0, angle, 0); // [deg]
        var system = receive ? hud.receiveParticles : hud.transmitParticles;
        system.gameObject.SetActive(true);
        var main = system.main;
        main.startLifetime = 1f; // [s]
        main.startSpeed = 1f; // [Unity units/s]
        main.startSize = 1f; // [Unity units]
        main.startColor = Color.cyan;
        var size = system.sizeOverLifetime;
        size.enabled = false;
        system.Simulate(0.95f, false, true, false); // [s]
        var particles = new ParticleSystem.Particle[4];
        Assert.AreEqual(1, system.GetParticles(particles));
        var center = system.transform.TransformPoint(particles[0].position);
        var pixels = RenderPulse(center, system.gameObject.layer, roll, perspective);

        // Read the crest and both wings. The sign of their difference must reverse for RX.
        float RowCenter(int y)
        {
            int left = Size, right = -1;
            for (int x = 0; x < Size; ++x)
            {
                if (pixels[y * Size + x].g < 100) continue;
                left = Mathf.Min(left, x);
                right = x;
            }
            Assert.GreaterOrEqual(right, left, $"No visible pulse in row {y}");
            if (angle == 0f)
                Assert.Greater(right - left, Size / 2, "The on-axis ring must span both sides");
            return (left + right) * 0.5f;
        }

        float crest = RowCenter(Size / 2);
        float wings = (RowCenter(Size / 4) + RowCenter(3 * Size / 4)) * 0.5f;
        if (angle == 0f)
        {
            Assert.AreEqual(crest, wings, 2f);
            Assert.Less(pixels[Size / 2 * Size + Size / 2].g, 20, "The ring must have an open center");
        }
        else
        {
            float direction = Mathf.Sign(angle) * (receive ? -1 : 1);
            Assert.Greater((crest - wings) * direction, 5f);
        }
    }

    private static Color32[] RenderPulse(Vector3 center, int layer, Quaternion roll, bool perspective)
    {
        var camera = new GameObject("Pulse test camera").AddComponent<Camera>();
        var target = RenderTexture.GetTemporary(Size, Size, 24);
        var previous = RenderTexture.active;
        var capture = new Texture2D(Size, Size, TextureFormat.RGB24, false);
        try
        {
            camera.enabled = false;
            const float distance = 8f; // [Unity units]
            const float halfHeight = 0.6f; // [Unity units]
            camera.transform.SetPositionAndRotation(center - distance * Vector3.forward, roll);
            camera.orthographic = !perspective;
            camera.orthographicSize = halfHeight;
            camera.fieldOfView = 2f * Mathf.Atan(halfHeight / distance) * Mathf.Rad2Deg; // [deg]
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = 1 << layer;
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            capture.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
            return capture.GetPixels32();
        }
        finally
        {
            RenderTexture.active = previous;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(capture);
            Object.DestroyImmediate(camera.gameObject);
        }
    }
}
#endif
