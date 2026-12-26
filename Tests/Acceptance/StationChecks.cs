// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System.Collections;
using System.Linq;
using UnityEngine;
using Bodies = CelestialBodyStateUtilities;

public sealed partial class AcceptanceProbe
{
    IEnumerator StationLinks()
    {
        var marker = All<DrawLocationMarker>().Single();
        var station = marker.GetComponentInChildren<FullLocationMethods>(true);
        station.UpdateLineRendererSettings(true);
        TMPro.TextMeshProUGUI CurrentLabel() => All<ObjectLabel>().SingleOrDefault(l =>
            l.targetTransform && l.targetTransform.IsChildOf(marker.transform) && l.isActiveAndEnabled)
            ?.GetComponent<TMPro.TextMeshProUGUI>();
        var receiver = All<SpacecraftController>().Single(x => x.name == "Chaser");
        receiver.antennaCollider.transform.localPosition = .25f * Vector3.back; // m, along body +X
        var other = All<SpacecraftController>().Single(x => x.name == "Target");
        var manager = All<MainCameraViewManager>().First();
        var rig = All<MainCameraMovementController>().First().cameraRigTransform;
        rig.forward = new Vector3(.25f, 0, 1);
        rig.position = -rig.forward * rig.position.magnitude;
        manager.SetOffset();
        yield return Wait();
        Check(Bodies.ViewIsSpacecraftLocal && marker.isFullLocation && CurrentLabel()?.text == "Relay",
              "full Earth station in spacecraft view");
        foreach (int n in new[] { 1, 2, 3, 4, 5, 9, 5, 6, 7, 8, 1 })
        {
            yield return Seek(n);
            if (n == 8)
            {
                // An antenna trigger ahead of the blocking hull must not grant
                // a link to the more distant receiver. Verify the hit order.
                var antenna = new GameObject("Additional antenna") { layer = 14 };
                antenna.transform.SetParent(other.transform);
                var start = marker.transform.position;
                var end = receiver.antennaCollider.transform.position;
                antenna.transform.position = Vector3.Lerp(start, end, .75f);
                var volume = antenna.AddComponent<SphereCollider>();
                volume.isTrigger = true;
                volume.radius = 2; // Unity units
                yield return Wait();
                Check(Physics.Raycast(start, end - start, out var hit, Vector3.Distance(start, end),
                      Read<int>(station, "layerMask")) && hit.collider == volume, "unrelated antenna ahead of hull");
                Inspect(n);
                Destroy(antenna);
            }
            else Inspect(n);
        }

        manager.triggerZoomTransitionToLocalView = true;
        yield return Wait(.7f);
        rig.forward = new Vector3(.9f, 0, 1);
        rig.position = -rig.forward * rig.position.magnitude;
        manager.SetOffset();
        yield return Wait();
        Check(Bodies.ViewIsLocal && !Bodies.ViewIsSpacecraftLocal && MessageList.CurrentIndex == 0,
              "same station sample after zoom to planet view");
        Inspect(1);
        foreach (int n in new[] { 2, 3, 4, 5, 1 })
        {
            yield return Seek(n);
            Inspect(n);
        }

        // Replay both physical alignments with the hull hidden, then with
        // a visible model much larger than the 5 m clearance offset.
        foreach (bool sprites in new[] { true, false })
        {
            VizardGUISettings.ShowSpritesForSpacecraft = sprites;
            SpacecraftStateUtilities.DefaultLocalViewSpacecraftScale = .1f;
            foreach (int n in new[] { 5, 9, 5 })
            {
                yield return Seek(n);
                Check(other.GetSpriteOnLastFrame() == sprites, $"station {n} sprite mode {sprites}");
                Inspect(n);
            }
        }

        void Inspect(int n)
        {
            string tag = (Bodies.ViewIsSpacecraftLocal ? "spacecraft" : "planet") + " station " + n;
            var lines = station.GetComponentsInChildren<LineRenderer>().Where(x => x.enabled).ToArray();
            // The marker is hidden by telemetry at 6 and by the near vehicle at 8.
            var label = CurrentLabel();
            bool labeled = label && label.isActiveAndEnabled;
            Check(labeled == (n != 6 && n != 8) && (!labeled || label.text == "Relay"), tag + " label " + labeled);
            bool visible = n != 2 && n != 3 && n != 6;
            int expected = n == 9 ? 2 : visible ? 1 : 0;
            Check(lines.Length == expected && station.antennasInRangeCoords.Count == lines.Length,
                  tag + " links " + lines.Length);
            if (!visible) return;

            // At 5 and 8 only the intervening spacecraft should receive a link.
            if (n != 5 && n != 8) InspectLink(receiver);
            if (n == 5 || n == 8 || n == 9) InspectLink(other);

            void InspectLink(SpacecraftController craft)
            {
                var start = marker.transform.position;
                var end = craft.antennaCollider.transform.position;
                var line = lines.FirstOrDefault(x => x.positionCount == 2 && x.GetPosition(1) == end);
                Check(line && line.useWorldSpace && line.GetPosition(0) == start && start != end,
                      tag + " endpoints to " + craft.name);
                var color = n < 4 ? Color.red : Color.green;
                Check(line && line.startColor == color && line.endColor == color && line.sharedMaterial.color == color,
                      tag + " line and material color to " + craft.name);
            }
        }
    }
}
