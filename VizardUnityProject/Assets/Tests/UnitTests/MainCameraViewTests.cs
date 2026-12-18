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
using VizProtobufferMessage;
using Bodies = CelestialBodyStateUtilities;
using Cameras = MainCameraUtilities;
using Craft = SpacecraftStateUtilities;

/// <summary>Check the camera rig before and after returning from planet view.</summary>
public class MainCameraViewTests : PlaybackTestFixture
{
    private GameObject root;
    private GameObject spacecraft;
    private MainCameraViewManager view;
    private Transform rig;

    private List<GameObject> previousBodies;
    private List<GameObject> previousCraft;
    private (bool local, bool spacecraft, bool spacecraftOnly, bool mostRecent) previousMode;
    private (double planet, double spacecraft, double wall, bool changed) previousScales;
    private (GameObject target, string name, int index, int parent, bool spacecraft, double range) previousCamera;

    [SetUp]
    public void SetUpCamera()
    {
        previousBodies = Bodies.CelestialBodiesList;
        previousCraft = Craft.SpacecraftList;
        previousMode = (Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal, Craft.SpacecraftMsgOnly,
            DataManager.DisplayMostRecentMessage);
        previousScales = (Bodies.LocalPlanetViewScale, Bodies.SpacecraftLocalViewScale,
            Cameras.DistanceToProjectionWallUnityUnits, Cameras.SpacecraftLocalViewScaleChanged);
        previousCamera = (Cameras.CameraTarget, Cameras.CameraTargetName, Cameras.CameraTargetIndex,
            Cameras.CameraTargetParentBodyIndex, Cameras.CameraTargetIsSpacecraftOrEffector,
            Cameras.TrueCameraDistanceToTargetMeters);

        // Drive the camera updates explicitly without starting the GUI or input controllers.
        root = new GameObject("Camera test");
        root.SetActive(false);
        rig = new GameObject("Rig").transform;
        rig.SetParent(root.transform);
        view = rig.gameObject.AddComponent<MainCameraViewManager>();
        view.mainCameraMovementController = rig.gameObject.AddComponent<MainCameraMovementController>();
        view.cameraRigTransform = rig;

        var body = new GameObject("Bennu") { tag = "Planet" };
        body.transform.SetParent(root.transform);
        body.AddComponent<PlanetController>().planetRadius = 282.5f; // [m]
        Bodies.CelestialBodiesList = new List<GameObject> { body };
        Craft.SpacecraftList = new List<GameObject>();
        Craft.SpacecraftMsgOnly = false;
        Cameras.SpacecraftLocalViewScaleChanged = false;
        spacecraft = AddSpacecraft("bskSat");
        MessageList.AddLiveMessage(new VizMessage
        {
            CelestialBodies = { new VizMessage.Types.CelestialBody { Position = { 0, 0, 0 }, Velocity = { 0, 0, 0 } } },
            Spacecraft =
            {
                // A polar orbit like the Bennu recording. The orbit normal is Basilisk +Y.
                new VizMessage.Types.Spacecraft
                {
                    Position = { 1045, 0, 0 }, // [m]
                    Velocity = { 0, 0, -0.0684 } // [m/s]
                }
            }
        });
    }

    [TearDown]
    public void TearDownCamera()
    {
        Object.DestroyImmediate(root);
        Bodies.CelestialBodiesList = previousBodies;
        Craft.SpacecraftList = previousCraft;
        (Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal, Craft.SpacecraftMsgOnly,
            DataManager.DisplayMostRecentMessage) = previousMode;
        (Bodies.LocalPlanetViewScale, Bodies.SpacecraftLocalViewScale,
            Cameras.DistanceToProjectionWallUnityUnits, Cameras.SpacecraftLocalViewScaleChanged) = previousScales;
        (Cameras.CameraTarget, Cameras.CameraTargetName, Cameras.CameraTargetIndex,
            Cameras.CameraTargetParentBodyIndex, Cameras.CameraTargetIsSpacecraftOrEffector,
            Cameras.TrueCameraDistanceToTargetMeters) = previousCamera;
    }

    private GameObject AddSpacecraft(string name)
    {
        var target = new GameObject(name) { tag = "Spacecraft" };
        target.transform.SetParent(root.transform);
        var controller = target.AddComponent<SpacecraftController>();
        controller.spacecraftIndex = Craft.SpacecraftList.Count;
        controller.meshDimension = 2.93f; // [m]
        controller.minDimension = 1; // [m]
        Craft.SpacecraftList.Add(target);
        return target;
    }

    private double EnterPlanetView()
    {
        view.ApplyMainCameraTargetChange(spacecraft, true);
        view.FixedUpdate();
        double range = Cameras.TrueCameraDistanceToTargetMeters;

        // Zoom-out keeps the current spacecraft as target and changes only the range.
        Bodies.ViewIsSpacecraftLocal = false;
        rig.position = -120 * rig.forward; // [Unity units]
        view.SetOffset();
        return range;
    }

    private void Aim(Quaternion orientation)
    {
        rig.rotation = orientation;
        rig.position = -rig.position.magnitude * rig.forward;
        view.SetOffset();
        view.SetUp();
    }

    private void CheckPose(Quaternion expected, double range)
    {
        Assert.IsTrue(Bodies.ViewIsLocal && Bodies.ViewIsSpacecraftLocal);
        Assert.AreEqual(range, Cameras.TrueCameraDistanceToTargetMeters, 1e-4, "Range in meters");
        Vector3 position = -(float)(range * Bodies.SpacecraftLocalViewScale) * (expected * Vector3.forward);
        Assert.Less(Vector3.Distance(position, rig.position), 1e-3f, "Rig offset in Unity units");
        Assert.Less(Vector3.Distance(expected * Vector3.forward, rig.forward), 1e-5f, "Look direction");
        Assert.Less(Vector3.Distance(expected * Vector3.up, rig.up), 1e-5f, "Camera up");
    }

    [Test]
    public void ReturningFromPlanetViewPreservesPolarOrbitRoll()
    {
        double range = EnterPlanetView();
        Quaternion expected = rig.rotation;
        Assert.Less(Vector3.Distance(Vector3.right, rig.up), 1e-5f, "Startup up follows the orbit normal.");
        view.ApplyMainCameraTargetChange(spacecraft, true);
        view.FixedUpdate();
        CheckPose(expected, range);
    }

    [TestCase(1f)]
    [TestCase(0.4f)]
    public void ReturningKeepsPanAndRollAtTheCloseUpRange(float minDimension)
    {
        spacecraft.GetComponent<SpacecraftController>().minDimension = minDimension; // [m]
        double range = EnterPlanetView();
        Quaternion adjusted = Quaternion.Euler(15, -35, 42); // [deg]
        Aim(adjusted);
        view.ApplyMainCameraTargetChange(spacecraft, true);
        CheckPose(adjusted, range);
        view.FixedUpdate();
        CheckPose(adjusted, range);
    }

    [Test]
    public void ReturnedViewFollowsTheMovingHillFrame()
    {
        double range = EnterPlanetView();
        Quaternion adjusted = Quaternion.Euler(-24, 37, 10); // [deg]
        Aim(adjusted);
        view.ApplyMainCameraTargetChange(spacecraft, true);

        // A quarter orbit about Basilisk +Y is a negative rotation about Unity +X.
        var craft = MessageList.CurrentMessage.Spacecraft[0];
        craft.Position[2] = -craft.Position[0];
        craft.Position[0] = 0;
        craft.Velocity[0] = craft.Velocity[2];
        craft.Velocity[2] = 0;
        view.FixedUpdate();
        CheckPose(Quaternion.AngleAxis(-90, Vector3.right) * adjusted, range);
    }

    [Test]
    public void SelectingAnotherSpacecraftUsesDefaultView()
    {
        double range = EnterPlanetView();
        Vector3 forward = rig.forward;
        Aim(Quaternion.Euler(15, -35, 42)); // [deg]
        var other = AddSpacecraft("Other");
        MessageList.CurrentMessage.Spacecraft.Add(MessageList.CurrentMessage.Spacecraft[0].Clone());
        view.ApplyMainCameraTargetChange(other, true);
        view.FixedUpdate();
        Assert.AreSame(other, Cameras.CameraTarget);
        CheckPose(Quaternion.LookRotation(forward, Vector3.up), range);
    }
}
#endif
