// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using Messages = MessageList;

public sealed partial class AcceptanceProbe
{
    void HistoryState(bool restart, bool? dialog)
    {
        Check(Messages.CurrentEpoch?.Year == (restart ? 2021 : 2020), "mission epoch");
        Check(Messages.GetPlaybackCameraSettings(1)?.FieldOfView == (restart ? 60 : 37), "camera configuration");
        Check(All<ReactionWheelHUDMethods>().Length == 1, "one restored wheel");
        // Live dialogs follow the latest command even while viewing older telemetry.
        if (dialog.HasValue)
            Check(All<EventDialogManager>().Single().CurrentEventDialogs.ContainsKey("history") == dialog.Value,
                  "history dialog " + dialog);
        var stations = All<DrawLocationMarker>().Where(x => x.name == "L0").ToArray();
        var maps = All<QuadMapMethods>().Where(x => Read<int>(x, "quadMapID") == 99).ToArray();
        Check(stations.Any(x => !Read<bool>(x, "hidden") && !Read<bool>(x, "beforeCreation")) == !restart,
              "recorded station");
        Check(maps.Any(x => !Read<bool>(x, "hidden")) == !restart, "recorded map");
        if (!restart)
        {
            Map(false, "Retained map");
            Check(Read<GameObject>(stations.Single(), "myLabel").GetComponent<TMPro.TextMeshProUGUI>().text ==
                  "Retained station", "retained station label");
        }
    }

    IEnumerator BufferedHistory()
    {
        Check(Messages.TimestepsTotal == 160 && Messages.LastMessageIndexOfPlottedMessages < 159,
              "bounded playback window");
        yield return Seek(130, 30);
        HistoryState(true, false);
        yield return Seek(41);
        HistoryState(false, true);
        var subset = Messages.SaveMessageSubset(Guid.NewGuid().ToString("N") + ".bin", 40, 130);
        Check(Messages.CurrentIndex == 40, "export preserves selected sample");
        yield return Reload(subset);
        Check(Messages.TimestepsTotal == 91, "inclusive subset");
        yield return Seek(1, 41);
        HistoryState(false, true);
        Check(Messages.FirstMessage.Spacecraft[0].TrueTrajectoryLineColor.SequenceEqual(new[] { 245, 35, 15, 255 }),
              "inherited trajectory color");
        yield return Seek(32, 72);
        HistoryState(false, false);
        yield return Seek(61, 1);
        HistoryState(true, false);
        yield return Seek(1, 41);
        HistoryState(false, true);
        var still = Messages.SaveMessageSubset(Guid.NewGuid().ToString("N") + ".bin", 0, 0);
        yield return Reload(still);
        Check(Messages.TimestepsTotal == 1 && Messages.PlaybackPaused &&
              Messages.CurrentMessage.CurrentTime.FrameNumber == 41, "single-frame export");
        HistoryState(false, true);
    }

    IEnumerator LiveHistory()
    {
        var deadline = Time.realtimeSinceStartup + 15;
        while (Messages.TimestepsTotal < 160 && Time.realtimeSinceStartup < deadline) yield return null;
        Check(Messages.TimestepsTotal == 160, "complete live burst");
        yield return Seek(41);
        Messages.CompressLiveMessages(1, 2);
        yield return Wait(.4f);
        Check(Messages.PlaybackPaused && Messages.TimestepsTotal < 100 &&
              Messages.CurrentMessage.CurrentTime.FrameNumber == 41, "paused selection survives compression");
        HistoryState(false, null);
        int boundary = Messages.LatestRunStart;
        Check(boundary > 0 && Messages.GetMessageAtIndex(boundary - 1).CurrentTime.FrameNumber == 100 &&
              Messages.GetMessageAtIndex(boundary).CurrentTime.FrameNumber == 1, "both sides of restart");
        Check(Messages.GetMessageAtIndex(Messages.TimestepsTotal - 1).CurrentTime.FrameNumber == 60,
              "newest camera sample");
        var plotter = All<TruePathOrbitLine>().Single().truePathLinePlotter;
        var pieces = plotter.GetComponentsInChildren<LineRenderer>().Where(x => x.positionCount > 1).ToArray();
        // Every color transition shares a vertex. The clock reset must omit exactly one edge.
        var edges = pieces.Sum(x => x.positionCount - 1);
        Check(plotter.colorChangeIndices.Contains(boundary) && edges == Messages.TimestepsTotal - 2,
              $"separate orbit strips with {edges} edges, restart at {boundary}");
        yield return Seek(Messages.TimestepsTotal, 60);
        HistoryState(true, false);
    }
}
