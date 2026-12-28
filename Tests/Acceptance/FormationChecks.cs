// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System.Collections;
using System.Linq;
using UnityEngine;
using Settings = VizardGUISettings;
using Messages = MessageList;

public sealed partial class AcceptanceProbe
{
    void CheckOpenTrack()
    {
        var track = All<GroundTrackOsculating>().Single(x => Read<int>(x, "spacecraftIndex") == 3);
        var line = track.GetComponent<LineRenderer>();
        var points = new Vector3[line.positionCount];
        line.GetPositions(points);
        var earth = Messages.CurrentMessage.CelestialBodies[track.parentBodyIndex];
        var p = Messages.CurrentMessage.Spacecraft[3].Position;
        var r = earth.Position;
        var direction = new Vector3((float)(p[1] - r[1]), (float)(p[2] - r[2]), (float)(r[0] - p[0])).normalized;
        var marker = track.markerSphere.transform.localPosition;
        Check(earth.BodyName == "earth" && line.enabled && !line.loop && points.Length > 2 &&
              points.All(x => Mathf.Abs(x.magnitude - 1.001f) < .0001f) &&
              Vector3.Distance(points.First(), points.Last()) > .01f, "open hyperbolic Earth arc " + points.Length);
        Check(Vector3.Distance(marker, 1.001f * direction) < .0001f &&
              points.Skip(1).Take(points.Length - 2).Contains(marker), "hyperbolic current point " + marker);
    }

    IEnumerator Chief()
    {
        var menu = All<ViewMenuMethods>().First();
        for (var node = menu.transform; node != null; node = node.parent)
            if (!node.gameObject.activeSelf)
                node.gameObject.SetActive(true);
        yield return Wait();
        menu.truePathLinesToggle.isOn = true;
        menu.orbitLinesToggle.isOn = true;
        yield return Seek(1000);
        Settings.SetChiefToCamTgt = false;
        Settings.SpacecraftRelativeOrbitMode = 3; // inertial axes
        Settings.TruePathLineMode = 2;
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        var deputy = All<OsculatingOrbitLine>().Single(x => x.isSpacecraft && x.bodyIndex == 2);
        var path = deputy.truePathOrbitLine.truePathLinePlotter;
        var line = deputy.osculatingOrbitLinePlotter.oscOrbitFutureLineRenderer;
        var fleet = SpacecraftStateUtilities.SpacecraftList;
        Vector3 original = default;
        int visit = 0;
        foreach (int idx in new[] { 0, 1, 0 })
        {
            Settings.RelativeTruePathChangeCount++;
            SpacecraftStateUtilities.UpdateChiefSpacecraft(idx);
            yield return Wait();
            Check(Settings.ChiefSpacecraftIndex == idx && fleet.Count == 3, "chief " + idx);
            float scale = (float)CelestialBodyStateUtilities.SpacecraftLocalViewScale;
            var origin = fleet[idx].transform.position;
            Vector3 Expected(int n)
            {
                var sc = Messages.GetMessageAtIndex(n).Spacecraft;
                var p = sc[2].Position;
                var r = sc[idx].Position;
                return origin + scale * new Vector3((float)(p[1] - r[1]), (float)(p[2] - r[2]), (float)(r[0] - p[0]));
            }
            int first = Messages.FirstMessageIndexOfPlottedMessages;
            int last = Messages.LastMessageIndexOfPlottedMessages;
            float tolerance = .001f * scale; // 1 mm
            Check(CelestialBodyStateUtilities.ViewIsSpacecraftLocal && path.PointCount == last - first + 1 &&
                  path.PointCount > 2, "relative history " + path.PointCount + " scale " + scale);
            foreach (int n in new[] { first, Messages.CurrentIndex, last })
            {
                var actual = path.pointsToDrawOnscreen[n - first];
                Check(Vector3.Distance(actual, Expected(n)) < tolerance, $"relative {n}: {actual} expected {Expected(n)}");
            }
            Check(line.enabled && line.positionCount > 2 &&
                  Vector3.Distance(fleet[2].transform.position, Expected(Messages.CurrentIndex)) < tolerance &&
                  Vector3.Distance(line.GetPosition(0), Expected(Messages.CurrentIndex)) < tolerance,
                  "deputy and osculating epoch " + line.GetPosition(0));
            var end = line.GetPosition(line.positionCount - 1);
            if (visit == 0) original = end;
            else Check(visit == 1 ? Vector3.Distance(original, end) > tolerance :
                       Vector3.Distance(original, end) < tolerance, "osculating endpoint " + end);
            Shot("chief-" + visit++);
        }
        var start = path.pointsToDrawOnscreen[0];
        Settings.SpacecraftRelativeOsculatingOrbits = false;
        yield return Wait();
        Check(Vector3.Distance(original, line.GetPosition(line.positionCount - 1)) > 1 &&
              Vector3.Distance(start, path.pointsToDrawOnscreen[0]) < .001f, "only osculating reference changed");
        Settings.SpacecraftRelativeOsculatingOrbits = true;
        Settings.TruePathLineMode = 3;
        Settings.RelativeTruePathChangeCount++;
        yield return Wait();
        Check(Vector3.Distance(original, line.GetPosition(line.positionCount - 1)) < .001f &&
              Vector3.Distance(start, path.pointsToDrawOnscreen[0]) > 1, "only actual history body-relative");
    }
}
