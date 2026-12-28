/*
 ISC License

 Copyright (c) 2025, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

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

using System;
using System.IO;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Text;
using UnityEngine;
using VizProtobufferMessage;
using Location = VizProtobufferMessage.VizMessage.Types.Location;
using QuadMap = VizProtobufferMessage.VizMessage.Types.QuadMap;
using VizSettings = VizProtobufferMessage.VizMessage.Types.VizSettingsPb;
using ModelOutline = VizProtobufferMessage.VizMessage.Types.ModelOutline;
using SpriteStyle = VizProtobufferMessage.VizMessage.Types.SpriteStyle;
using LineColor = Google.Protobuf.Collections.RepeatedField<int>;

/// <summary>
/// Maintains the dictionary of available VizMessages by loading
/// from playback file or by adding streamed messages. 
/// </summary>
public static class MessageList
{
    public static bool PlaybackPaused = false;

    private static string filepath;

    private const long DefaultBufferLimit = 10_000_000; // bytes
    private const int DefaultIndexSpacing = 10;
    private static long bufferLimit = DefaultBufferLimit;
    private static int countToNextMessagePositionIndex = DefaultIndexSpacing;

    // The socket listener appends on a worker thread while the UI can compact the same indices.
    private static readonly object liveHistoryLock = new object();
    private static ConcurrentDictionary<int, VizMessage> messages = new ConcurrentDictionary<int, VizMessage>();

    // One snapshot per selected body, shared by all actual ground tracks in this buffer.
    private static readonly Dictionary<int, (int version, int first, GroundTrackFrame[] frames)> groundTrackHistories =
        new Dictionary<int, (int, int, GroundTrackFrame[])>();

    private static List<long> messageFilePositions = new List<long>();
    private static readonly List<double> blockSeconds = new();

    private static int bufferStartIndex = -1;
    private static int bufferEndIndex = -1;

    private static int startMsgIndexToPlot;
    private static int endMsgIndexToPlot;
    public static int VisibleHistoryUpdateCount = 0;

    private static bool firstMessageAdded;

    public static int FirstMessageIndexOfPlottedMessages
    {
        get { return startMsgIndexToPlot; }
    }

    public static int LastMessageIndexOfPlottedMessages
    {
        get { return endMsgIndexToPlot; }
    }

    public static bool InBufferLoad;
    public static int DesiredNextIndex = -1;

    private static int timestepsTotal;

    public static int TimestepsTotal
    {
        get { return timestepsTotal; }
        set { timestepsTotal = value; }
    }

    private const int HeadlessHistoryLength = 20;
    private static int currentIndex;
    private static VizMessage selectedExposure;
    internal static bool RollingHeadless => DataManager.InNoDisplayMode && !DataManager.SaveMsgFileOnQuit;

    public static int CurrentIndex
    {
        get => currentIndex;
        set
        {
            if (!RollingHeadless)
            {
                currentIndex = value;
                return;
            }

            // Only the main thread selects exposures. Pin its sample separately
            // from the twenty-frame history pruned by the socket thread.
            lock (liveHistoryLock)
            {
                if (value == 0) selectedExposure = null;
                else if (value == currentIndex && selectedExposure != null) return;
                else if (!messages.TryGetValue(value, out var sample)) return;
                else selectedExposure = sample;
                currentIndex = value;
            }
        }
    }

    private static VizMessage firstMessage;
    internal static readonly object BroadcastSettingsLock = new object();
    public static volatile bool SettingsMessageReceived = true;
    internal static bool BroadcastSettingsExpired { get; private set; }
    private static VizMessage tempHoldMessage;
    public static VizMessage FirstMessage
    {
        get
        {
            if (firstMessage == null)
            {
                firstMessage = messages[0].Clone(); 
            }
            return firstMessage;
        }
    }

    public static double TimeStepSize { get; set; } //Assumes messages have a constant time step size

    public static VizMessage CurrentMessage
    {
        get
        {
            if (DesiredNextIndex != -1)
            {
                return tempHoldMessage;
            }
            if (RollingHeadless)
            {
                if (selectedExposure != null) return selectedExposure;
                // Initialization can still read frame zero after it leaves the window.
                if (CurrentIndex == 0) return messages.TryGetValue(0, out var initial) ? initial : FirstMessage;
            }
            return messages[CurrentIndex];
        }
    }

    private static volatile VizBroadcastSyncSettings latestBroadcastSyncSettings;
    public static VizBroadcastSyncSettings LatestBroadcastSyncSettings
    {
        get => latestBroadcastSyncSettings;
        set => latestBroadcastSyncSettings = value;
    }

    public static void SetNextIndex(int nextIndexRequested, bool sliderMoved = false)
    {
        int nextIndex = nextIndexRequested;
        if ((DesiredNextIndex != -1) && (!sliderMoved))
        {
            //If waiting on a buffer load, try again to get the last message frame requested
            nextIndex = DesiredNextIndex;
        }

        if (nextIndex >= TimestepsTotal)
        {
            nextIndex = 0;
        }

        if (RollingHeadless || messages.Count == TimestepsTotal)
        {
            DesiredNextIndex = -1;
            CurrentIndex = nextIndex;
            
        }
        else
        {
            if (messages.ContainsKey(nextIndex))
            {
                DesiredNextIndex = -1;
                CurrentIndex = nextIndex;
                if (sliderMoved)
                {
                    SetVisibleHistoryRanges();
                }
            }
            else
            {
                LoadNextBuffer(nextIndex);
                SetVisibleHistoryRanges(replaced: true);
            }
        }

        if (CurrentIndex == 0)
        {
            SetVisibleHistoryRanges();
        }
    }

    // Orbit calculations and panel grouping need the parent on the selected
    // sample. Share the setup string without copying the device hierarchy.
    private static void RestoreParents(int index, VizMessage sample)
    {
        if (sample.Settings != null) return;
        var setup = sceneSetups.At(index) ?? firstMessage;
        if (setup == null) return;
        for (int i = 0; i < Math.Min(sample.Spacecraft.Count, setup.Spacecraft.Count); i++)
        {
            var craft = sample.Spacecraft[i];
            var original = setup.Spacecraft[i];
            if (original.ParentSpacecraftName.Length != 0 && craft.ParentSpacecraftName.Length == 0 &&
                craft.SpacecraftName == original.SpacecraftName)
                craft.ParentSpacecraftName = original.ParentSpacecraftName;
        }
    }

    public static void AddMessage(int messageIndex, VizMessage message)
    {
        RestoreParents(messageIndex, message);
	    if (!messages.TryAdd(messageIndex, message))
	    {
		    // see https://stackoverflow.com/questions/11501931/can-concurrentdictionary-tryadd-fail
		    // for conditions of TryAdd failure
		    Debug.LogError("Failed to add message to log.");
	    }
        if (!firstMessageAdded)
        {
            firstMessage = messages[0].Clone();
            firstMessageAdded = true;
        }
        
        int expired = messageIndex - HeadlessHistoryLength;
        if (RollingHeadless && expired >= 0 && messages.TryRemove(expired, out var sample))
        {
            evictedOverlays.Apply(expired, sample, allowMapDeltas: true);
            RememberEvictedDialogs(sample);
        }
    }

    internal static string QuadMapError(QuadMap map)
    {
        // Empty fields inherit the previous values. Reject partial replacements
        // before applying any part of the command to the mesh or its history.
        if (map.Color.Count == 1 || map.Color.Count == 2) return "Supply RGB or RGBA, or omit the color.";
        const string invalidVertices = "Each quad requires four finite XYZ vertices.";
        if (map.Vertices.Count % 12 != 0) return invalidVertices;
        for (int i = 0; i < map.Vertices.Count; ++i)
            if (!float.IsFinite((float)map.Vertices[i])) return invalidVertices;
        return null;
    }

    // Published commands are read-only. Keep references to their repeated fields
    // across metadata changes and materialize a protobuf only for replay or export.
    internal sealed class MapState
    {
        private readonly QuadMap command;
        internal string ParentBodyName { get; }
        public Google.Protobuf.Collections.RepeatedField<double> Vertices { get; }
        internal LineColor Color { get; }
        internal string Label { get; }
        internal bool IsHidden => command.IsHidden;

        private MapState(QuadMap update, MapState previous)
        {
            command = update;
            ParentBodyName = update.ParentBodyName.Length == 0 && previous != null
                ? previous.ParentBodyName : update.ParentBodyName;
            Vertices = update.Vertices.Count == 0 && previous != null ? previous.Vertices : update.Vertices;
            Color = update.Color.Count == 0 && previous != null ? previous.Color : update.Color;
            Label = update.Label.Length == 0 && previous != null ? previous.Label : update.Label;
        }

        internal static MapState Merge(MapState previous, QuadMap update)
        {
            if (previous != null && previous.IsHidden == update.IsHidden &&
                (update.Label.Length == 0 || previous.Label == update.Label) &&
                (update.ParentBodyName.Length == 0 || previous.ParentBodyName == update.ParentBodyName) &&
                (update.Color.Count == 0 || previous.Color.Equals(update.Color)) &&
                (update.Vertices.Count == 0 || previous.Vertices.Equals(update.Vertices)))
                return previous;

            return new MapState(update, previous);
        }

        internal QuadMap ToMessage()
        {
            var map = command.Clone();
            map.ParentBodyName = ParentBodyName;
            map.Label = Label;
            if (map.Vertices.Count == 0) map.Vertices.Add(Vertices);
            if (map.Color.Count == 0) map.Color.Add(Color);
            return map;
        }
    }

    internal const double DefaultStationFieldOfView = 160; // [deg]

    internal static double StationFieldOfView(double angle, double fallback = DefaultStationFieldOfView)
    {
        // Some senders convert the negative default sentinel from radians to degrees.
        return angle >= 0.0001 && angle <= 179.9999 ? angle : fallback; // [deg]
    }

    private static bool FiniteTriple(Google.Protobuf.Collections.RepeatedField<double> vector) =>
        vector.Count == 3 && float.IsFinite((float)vector[0]) && float.IsFinite((float)vector[1]) &&
        float.IsFinite((float)vector[2]);

    internal static bool ValidStationFields(Location station)
    {
        // A sparse update may omit either vector, but cannot supply part of one.
        var normal = station.GHatP;
        return (station.Color.Count == 0 || station.Color.Count >= 3) &&
               (station.RGPP.Count == 0 || FiniteTriple(station.RGPP)) &&
               (normal.Count == 0 || (FiniteTriple(normal) &&
                   new Vector3((float)normal[0], (float)normal[1], (float)normal[2]) != Vector3.zero)) &&
               float.IsFinite((float)station.FieldOfView) && float.IsFinite((float)station.Range) &&
               float.IsFinite((float)station.MarkerScale);
    }

    private static bool HasOverlayParent(VizMessage sample, string name)
    {
        // A folded prefix can contain just overlays. It has already been checked.
        if (name.Length == 0 || (sample.Spacecraft.Count == 0 && sample.CelestialBodies.Count == 0)) return true;
        for (int i = 0; i < sample.Spacecraft.Count; i++)
            if (SpacecraftFactory.SceneName(sample.Spacecraft[i].SpacecraftName, i) == name) return true;
        foreach (var body in sample.CelestialBodies)
            if (body.BodyName == name) return true;
        return false;
    }

    internal static Location MergeLocation(Location previous, Location update)
    {
        var station = update.Clone();
        if (station.ParentBodyName.Length == 0) station.ParentBodyName = previous.ParentBodyName;
        if (station.RGPP.Count == 0) station.RGPP.Add(previous.RGPP);
        if (station.GHatP.Count == 0) station.GHatP.Add(previous.GHatP);
        if (station.Color.Count == 0) station.Color.Add(previous.Color);
        if (!station.HasLabel && previous.HasLabel) station.Label = previous.Label;
        if (!station.HasShowLabel && previous.HasShowLabel) station.ShowLabel = previous.ShowLabel;
        if (station.MarkerScale <= 0) station.MarkerScale = previous.MarkerScale;
        station.FieldOfView = StationFieldOfView(station.FieldOfView, StationFieldOfView(previous.FieldOfView));
        return station;
    }

    // Keep only the last effective definition per object outside the rolling
    // window. A visibility or label update need not repeat the original mesh.
    private sealed class OverlayState
    {
        private readonly Dictionary<int, (int index, MapState map)> maps = new();
        private readonly Dictionary<string, (int index, Location station)> stations = new();

        internal void Clear()
        {
            maps.Clear();
            stations.Clear();
        }

        internal void Apply(int index, VizMessage sample, bool allowMapDeltas = false)
        {
            foreach (var update in sample.QuadMaps)
            {
                if (QuadMapError(update) != null) continue;
                maps.TryGetValue(update.ID, out var previous);
                // A delayed display may already own the mesh and need only
                // a visibility change. A recording must stand on its own.
                if (!HasOverlayParent(sample, update.ParentBodyName)) continue;
                if (previous.map == null || previous.map.Vertices.Count == 0)
                {
                    if (update.Vertices.Count == 0)
                    {
                        if (!allowMapDeltas) continue;
                    }
                    else
                    {
                        // Match InitializeQuadMap. Earlier standalone deltas cannot
                        // supply missing setup or change the first accepted label.
                        if (update.ParentBodyName.Length == 0 || update.Color.Count < 3) continue;
                        previous = default;
                    }
                }
                var map = MapState.Merge(previous.map, update);
                if (map != previous.map) maps[update.ID] = (index, map);
            }
            foreach (var update in sample.Locations)
            {
                if (!ValidStationFields(update) || !HasOverlayParent(sample, update.ParentBodyName)) continue;
                var station = update;
                if (stations.TryGetValue(update.StationName, out var previous))
                {
                    var old = previous.station;
                    if (old.Equals(update)) continue;
                    station = MergeLocation(old, update);
                }
                else if (update.StationName.Length == 0 || update.ParentBodyName.Length == 0 ||
                         update.RGPP.Count != 3 || update.GHatP.Count != 3)
                {
                    // As in LocationManager, sparse commands can only modify a station
                    // after its first complete definition in this run.
                    continue;
                }
                stations[update.StationName] = (index, station);
            }
        }

        internal VizMessage Since(int first, int last)
        {
            VizMessage result = null;
            foreach (var entry in maps.Values)
                if (entry.index >= first && entry.index <= last)
                    (result ??= new VizMessage()).QuadMaps.Add(entry.map.ToMessage());
            foreach (var entry in stations.Values)
                if (entry.index >= first && entry.index <= last)
                    (result ??= new VizMessage()).Locations.Add(entry.station);
            return result;
        }
    }

    // File-backed samples may not be resident at export time. Retain offsets
    // only for packets containing overlay commands, never their vertex arrays.
    private static readonly List<(int index, long offset)> overlayOffsets = new();

    // Only dialog packets need to survive a seek outside the resident file
    // buffer. Keep their commands and clocks without retaining scene geometry.
    private static readonly List<int> dialogIndices = new();
    private static readonly List<VizMessage> recordedDialogs = new();

    // Keep the last evicted boundary for scene consumers which may not run
    // until the producer has already advanced past the entire headless window.
    private static volatile int evictedRunStart;
    internal static VizMessage OverlaySetup(int run)
    {
        lock (liveHistoryLock)
            return run == 0 ? FirstMessage : sceneSetups.At(run) ?? FirstMessage;
    }

    internal static int OverlayRunAt(int index) =>
        index >= evictedRunStart ? Math.Max(evictedRunStart, RunStartAt(index)) : RunStartAt(index);

    internal static int RunStartAt(int index)
    {
        var starts = runStarts;
        int position = Array.BinarySearch(starts, index);
        if (position < 0) position = ~position - 1;
        return position >= 0 ? starts[position] : 0;
    }

    internal static void ReplayDialogs(int first, int last, Action<VizMessage> apply)
    {
        int i = dialogIndices.BinarySearch(first);
        if (i < 0) i = ~i;
        for (; i < dialogIndices.Count && dialogIndices[i] <= last; i++) apply(recordedDialogs[i]);
    }

    private static void IndexFileSample(VizMessage message, long offset)
    {
        // Logical indices count timestamped records only.
        if (timestepsTotal % countToNextMessagePositionIndex == 0)
        {
            messageFilePositions.Add(offset);
            blockSeconds.Add(message.CurrentTime.SimTimeElapsed / 1e9);
        }
        if (message.VizEventDialogs.Count != 0)
        {
            dialogIndices.Add(timestepsTotal);
            recordedDialogs.Add(new VizMessage { CurrentTime = message.CurrentTime, VizEventDialogs = { message.VizEventDialogs } });
        }
        if (message.QuadMaps.Count != 0 || message.Locations.Count != 0)
            overlayOffsets.Add((timestepsTotal, offset));
        RecordPlaybackSettings(timestepsTotal, message);
    }

    private static readonly OverlayState evictedOverlays = new();

    // The active playback buffer can start after the last processed sample.
    // Read only the indexed overlay commands in that gap, with one file handle
    // per seek. Keep the original indices so rewinding reproduces their timing.
    internal static void ReplayOverlays(int first, int last, Action<VizMessage, int> apply)
    {
        if (first > last) return;
        if (!DataManager.IsLiveSim && filepath != null && first < FirstMessageIndexOfPlottedMessages)
        {
            int end = Math.Min(last, FirstMessageIndexOfPlottedMessages - 1);
            int lo = 0, hi = overlayOffsets.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (overlayOffsets[mid].index < first) lo = mid + 1;
                else hi = mid;
            }
            if (lo < overlayOffsets.Count && overlayOffsets[lo].index <= end)
            {
                using var input = File.OpenRead(filepath);
                for (; lo < overlayOffsets.Count && overlayOffsets[lo].index <= end; lo++)
                {
                    var entry = overlayOffsets[lo];
                    input.Position = entry.offset;
                    apply(VizMessage.Parser.ParseDelimitedFrom(input), entry.index);
                }
            }
            first = end + 1;
        }
        for (int index = first; index <= last; index++)
        {
            var sample = ReadOverlaySample(ref index, last);
            if (sample != null) apply(sample, index);
            else index = SkipMissingSample(index);
        }
    }

    // Each consumer owns its cursor. Fold a missed prefix into one update,
    // then let the consumer process every still-resident sample in order.
    private static VizMessage ReadOverlaySample(ref int index, int last)
    {
        if (!RollingHeadless) return GetMessageAtIndex(index);
        lock (liveHistoryLock)
        {
            int first = timestepsTotal - HeadlessHistoryLength;
            if (index >= first) return GetMessageAtIndex(index);
            int start = index;
            index = Math.Min(last, first - 1);
            return evictedOverlays.Since(start, index);
        }
    }

    // The first file scan and live reception both visit samples in order. Keep
    // just the changes, independent of which playback buffer is resident.
    private sealed class FrameHistory<T> where T : class
    {
        private readonly List<(int index, T value)> changes = new List<(int, T)>();
        private readonly Func<T, T, bool> same;

        public FrameHistory(Func<T, T, bool> same = null) => this.same = same ?? EqualityComparer<T>.Default.Equals;

        public void Clear() => changes.Clear();

        public void Record(int index, T value)
        {
            int last = changes.Count - 1;
            if (last >= 0 && same(changes[last].value, value)) return;
            if (last >= 0 && changes[last].index == index) changes[last] = (index, value);
            else changes.Add((index, value));
        }

        public T At(int index, T fallback = null)
        {
            int last = changes.Count - 1;
            if (last < 0 || changes[0].index > index) return fallback;
            if (changes[last].index <= index) return changes[last].value;
            int lo = 0, hi = last;
            while (hi - lo > 1)
            {
                int mid = lo + (hi - lo) / 2;
                if (changes[mid].index <= index) lo = mid;
                else hi = mid;
            }
            return changes[lo].value;
        }

        public void FillInitialGap(T setup)
        {
            if (changes.Count == 0 || changes[0].index > 0)
                changes.Insert(0, (0, setup));
        }

        public void TrimBefore(int first)
        {
            // Keep the last change at or before the first retained sample.
            int discard = 0;
            while (discard + 1 < changes.Count && changes[discard + 1].index <= first) discard++;
            if (discard > 0) changes.RemoveRange(0, discard);
        }

        public void Compress(int[] retainedBefore, HashSet<int> moved = null)
        {
            // A discarded change takes effect on the next retained sample.
            // This also covers a pinned last exposure and a pending next append.
            int written = 0;
            for (int i = 0; i < changes.Count; i++)
            {
                var (index, value) = changes[i];
                int mapped = retainedBefore[index];
                if (moved != null && index + 1 < retainedBefore.Length && mapped == retainedBefore[index + 1])
                    moved.Add(mapped);
                if (written > 0 && changes[written - 1].index == mapped) written--;
                changes[written++] = (mapped, value);
            }
            changes.RemoveRange(written, changes.Count - written);
        }
    }

    private static readonly Dictionary<long, FrameHistory<VizMessage.Types.CameraConfig>> cameraHistory =
        new Dictionary<long, FrameHistory<VizMessage.Types.CameraConfig>>();

    internal static string CurrentSceneSkybox
    {
        get
        {
            lock (liveHistoryLock)
                return (sceneHistory.At(CurrentIndex) ?? firstMessage?.Settings)?.Skybox;
        }
    }

    // Protobuf's generated Equals compares scalar values. A trimmed recording
    // also needs to distinguish an explicit Off from an inherited preference.
    private static bool SameSettingPresence(VizSettings a, VizSettings b) =>
        a.HasHeliocentricShadowLimit == b.HasHeliocentricShadowLimit &&
        a.HasSpacecraftReflectionQuality == b.HasSpacecraftReflectionQuality &&
        a.HasPlanetshineMultiplier == b.HasPlanetshineMultiplier &&
        a.HasSpacecraftSpriteSize == b.HasSpacecraftSpriteSize;

    private static readonly FrameHistory<VizSettings> sceneHistory =
        new((a, b) => SameSettingPresence(a, b) && a.Equals(b));

    // The initial setup lives in firstMessage. Keep subsequent runs and
    // layout changes, without retaining periodic copies of an unchanged scene.
    private static readonly FrameHistory<VizMessage> sceneSetups =
        new((a, b) => SameSettingPresence(a.Settings, b.Settings) && a.Equals(b));

    // Index only explicit color changes. Missing RGB components inherit within
    // the current run, including across a file buffer or compression boundary.
    private static readonly Dictionary<(int craft, bool orbit), FrameHistory<LineColor>> lineColors = new();
    private static readonly LineColor defaultColor = new();
    private static bool pendingColors;
    private static readonly Dictionary<int, FrameHistory<SpriteStyle>> spriteStyles = new();

    private static readonly Dictionary<int, FrameHistory<ModelOutline>> modelOutlines = new();

    internal static bool HasModelOutlines
    {
        get { lock (liveHistoryLock) return modelOutlines.Count != 0; }
    }

    internal static ModelOutline CurrentModelOutline(int craft)
    {
        lock (liveHistoryLock)
            return modelOutlines.TryGetValue(craft, out var history) ? history.At(CurrentIndex) : null;
    }

    internal static SpriteStyle CurrentSpriteStyle(int craft, bool useDefault)
    {
        lock (liveHistoryLock)
        {
            if (spriteStyles.TryGetValue(craft, out var history) && history.At(CurrentIndex) is { } value)
                return value;
            if (!useDefault) return null;
            var setup = sceneHistory.At(CurrentIndex) ?? firstMessage?.Settings;
            if (setup?.DefaultSpriteStyle != null || !string.IsNullOrEmpty(setup?.DefaultSpacecraftSprite))
                return setup.DefaultSpriteStyle;
            return PersistentUserSettings.persistentSettingsFromLastSave?.DefaultSpriteStyle;
        }
    }


    // Match the actual ground track and subset writer when frames omit an unchanged color.
    internal static LineColor CurrentGroundTrackColor(int spacecraftIndex)
    {
        var sample = CurrentMessage.Spacecraft[spacecraftIndex].GroundTrackLineColor;
        if (sample.Count >= 3) return sample;
        lock (liveHistoryLock)
            return lineColors.TryGetValue((spacecraftIndex, false), out var history)
                ? history.At(CurrentIndex, sample) : sample;
    }

    private static void RecordColor(int index, int craft, bool orbit, LineColor color)
    {
        if (color.Count < 3) return;
        if (!lineColors.TryGetValue((craft, orbit), out var history))
            lineColors.Add((craft, orbit), history = new FrameHistory<LineColor>());
        history.Record(index, color);
    }

    // Materialize inherited colors, styles and outlines only where a new sequence starts. Never
    // modify the source telemetry, which can still be in use by a camera.
    private static VizMessage WithBoundaryColors(int index, VizMessage source)
    {
        var result = source;
        foreach (var entry in spriteStyles)
        {
            int craft = entry.Key;
            if (craft >= source.Spacecraft.Count || source.Spacecraft[craft].SpriteStyle != null) continue;
            var style = entry.Value.At(index);
            if (style == null) continue;
            if (ReferenceEquals(result, source)) result = source.Clone();
            result.Spacecraft[craft].SpriteStyle = style.Clone();
        }
        foreach (var entry in modelOutlines)
        {
            int craft = entry.Key;
            if (craft >= source.Spacecraft.Count || source.Spacecraft[craft].ModelOutline != null) continue;
            var style = entry.Value.At(index);
            if (style == null) continue;
            if (ReferenceEquals(result, source)) result = source.Clone();
            result.Spacecraft[craft].ModelOutline = style.Clone();
        }
        foreach (var entry in lineColors)
        {
            var (craft, orbit) = entry.Key;
            if (craft >= source.Spacecraft.Count) continue;
            var color = entry.Value.At(index);
            if (color == null || color.Count == 0) continue;
            var sc = source.Spacecraft[craft];
            if ((orbit ? sc.TrueTrajectoryLineColor : sc.GroundTrackLineColor).Count >= 3) continue;
            if (ReferenceEquals(result, source)) result = source.Clone();
            sc = result.Spacecraft[craft];
            var target = orbit ? sc.TrueTrajectoryLineColor : sc.GroundTrackLineColor;
            target.Clear();
            target.Add(color);
        }
        return result;
    }

    private static readonly FrameHistory<VizMessage.Types.EpochDateTime> epochHistory =
        new FrameHistory<VizMessage.Types.EpochDateTime>();

    internal static VizMessage.Types.EpochDateTime CurrentEpoch
    {
        get
        {
            lock (liveHistoryLock) return epochHistory.At(CurrentIndex, firstMessage?.Epoch);
        }
    }

    // Publish a sorted snapshot only on a restart. Most sessions have no breaks.
    private static volatile int[] runStarts = Array.Empty<int>();
    private static VizMessage.Types.TimeStamp previousTime;

    internal static int LatestRunStart
    {
        get
        {
            var starts = runStarts;
            return starts.Length == 0 ? 0 : starts[starts.Length - 1];
        }
    }

    internal static bool IsRunStart(int index)
    {
        var starts = runStarts;
        return starts.Length != 0 && Array.BinarySearch(starts, index) >= 0;
    }

    // Older files may introduce a wheel, thruster or sun sensor in a later
    // setup. A newly published device can precede existing devices in its list.
    private static bool DeviceLayoutChanged(VizMessage previous, VizMessage next)
    {
        if (previous == null) return false;
        if (previous.Spacecraft.Count != next.Spacecraft.Count) return true;
        for (int i = 0; i < next.Spacecraft.Count; i++)
        {
            var a = previous.Spacecraft[i];
            var b = next.Spacecraft[i];
            if (a.SpacecraftName != b.SpacecraftName || a.ReactionWheels.Count != b.ReactionWheels.Count ||
                a.Thrusters.Count != b.Thrusters.Count || a.CSS.Count != b.CSS.Count)
                return true;
        }
        return false;
    }

    private static void RecordPlaybackSettings(int index, VizMessage message, bool opNav = false)
    {
        if (StartsNewRun(previousTime, message) && !IsRunStart(index))
        {
            var starts = runStarts;
            Array.Resize(ref starts, starts.Length + 1);
            starts[starts.Length - 1] = index;
            runStarts = starts;
            sceneSetups.Record(index, message);
            foreach (var history in lineColors.Values) history.Record(index, defaultColor);
            foreach (var history in spriteStyles.Values) history.Record(index, null);
            foreach (var history in modelOutlines.Values) history.Record(index, null);
        }
        else if (index > 0 && message.Settings != null &&
                 DeviceLayoutChanged(sceneSetups.At(index) ?? firstMessage, message))
        {
            sceneSetups.Record(index, message);
        }
        for (int i = 0; i < message.Spacecraft.Count; i++)
        {
            var craft = message.Spacecraft[i];
            if (craft.SpriteStyle != null)
            {
                if (!spriteStyles.TryGetValue(i, out var history))
                    spriteStyles.Add(i, history = new FrameHistory<SpriteStyle>());
                history.Record(index, craft.SpriteStyle);
            }
            if (craft.ModelOutline != null)
            {
                if (!modelOutlines.TryGetValue(i, out var history))
                    modelOutlines.Add(i, history = new FrameHistory<ModelOutline>());
                history.Record(index, craft.ModelOutline);
            }
            RecordColor(index, i, true, craft.TrueTrajectoryLineColor);
            RecordColor(index, i, false, craft.GroundTrackLineColor);
        }
        previousTime = message.CurrentTime;
        if (message.Settings != null) sceneHistory.Record(index, message.Settings);
        // Basilisk sends a fresh epoch separately from ordinary telemetry.
        // An omitted epoch on a restart selects the standalone default. A
        // null entry differs from no entry before a late broadcast setup.
        if (message.Epoch != null || IsRunStart(index)) epochHistory.Record(index, message.Epoch);
        if (message.Cameras.Count == 0) return;
        bool setup = opNav || index == 0 || message.Settings != null;
        foreach (var camera in message.Cameras)
        {
            if (!setup && !camera.UpdateCameraParameters) continue;
            if (!cameraHistory.TryGetValue(camera.CameraID, out var history))
                cameraHistory.Add(camera.CameraID, history = new FrameHistory<VizMessage.Types.CameraConfig>());
            history.Record(index, camera);
        }
    }

    internal static VizMessage.Types.CameraConfig GetPlaybackCameraSettings(long id)
    {
        lock (liveHistoryLock)
        {
            if (DataManager.InNoDisplayMode) return GetLiveCameraSettings(id);
            return cameraHistory.TryGetValue(id, out var history) ? history.At(CurrentIndex) : null;
        }
    }

    // A complete setup can arrive between Unity ticks. Keep its effective camera
    // settings until explicitly superseded, even when the next sample omits them.
    private static readonly Dictionary<long, VizMessage.Types.CameraConfig> liveCameraSettings =
        new Dictionary<long, VizMessage.Types.CameraConfig>();

    internal static VizMessage.Types.CameraConfig GetLiveCameraSettings(long id)
    {
        lock (liveHistoryLock)
        {
            if (timestepsTotal == 0 || CurrentIndex != timestepsTotal - 1) return null;
            liveCameraSettings.TryGetValue(id, out var settings);
            return settings;
        }
    }

    // Periodic full setups and socket pings are not run boundaries.
    internal static bool StartsNewRun(VizMessage.Types.TimeStamp previous, VizMessage frame) =>
        frame.Settings != null && previous != null && frame.CurrentTime != null &&
        (frame.CurrentTime.SimTimeElapsed < previous.SimTimeElapsed ||
         frame.CurrentTime.FrameNumber < previous.FrameNumber);

    public static void AddLiveMessage(VizMessage message)
    {
        lock (liveHistoryLock)
        {
            if (DataManager.InNoDisplayMode)
            {
                // OpNav applies each supplied definition, including unflagged updates.
                if (timestepsTotal == 0 || message.Settings != null) liveCameraSettings.Clear();
                foreach (var camera in message.Cameras) liveCameraSettings[camera.CameraID] = camera;
            }
            RecordPlaybackSettings(timestepsTotal, message, DataManager.InNoDisplayMode);
            if (RollingHeadless && timestepsTotal >= HeadlessHistoryLength)
            {
                int first = timestepsTotal + 1 - HeadlessHistoryLength;
                sceneHistory.TrimBefore(first);
                sceneSetups.TrimBefore(first);
                foreach (var history in lineColors.Values) history.TrimBefore(first);
                foreach (var history in spriteStyles.Values) history.TrimBefore(first);
                foreach (var history in modelOutlines.Values) history.TrimBefore(first);
                epochHistory.TrimBefore(first);
                foreach (var history in cameraHistory.Values) history.TrimBefore(first);
                // Forget the previous run when its successor leaves the resident window.
                if (IsRunStart(first - 1))
                {
                    evictedOverlays.Clear();
                    ClearEvictedDialogs();
                    evictedRunStart = first - 1;
                }
                if (runStarts.Length > 0 && runStarts[0] < first)
                    runStarts = runStarts.SkipWhile(start => start < first).ToArray();
            }
            if (pendingColors)
            {
                message = WithBoundaryColors(timestepsTotal, message);
                pendingColors = false;
            }
            AddMessage(timestepsTotal, message);
            // Only the startup snapshot needs this transport flag. Saved playback
            // samples use the setup at the start of the selected range.
            message.RequiresSetup = false;
            DataManager.DisplayMostRecentMessage = true;
            timestepsTotal++;
            SetVisibleHistoryRanges();
        }
    }

    private static void SetVisibleHistoryRanges(bool replaced = false)
    {
        int oldFirst = startMsgIndexToPlot;
        int oldLast = endMsgIndexToPlot;
        if (RollingHeadless)
        {
            // The rolling window has no file buffer. Publish its actual bounds so
            // consumers can advance over evicted samples during startup and bursts.
            startMsgIndexToPlot = System.Math.Max(0, timestepsTotal - HeadlessHistoryLength);
            endMsgIndexToPlot = timestepsTotal - 1;
            if (oldFirst != startMsgIndexToPlot) VisibleHistoryUpdateCount++;
            return;
        }
        if (messages.Count == timestepsTotal) 
        {
            startMsgIndexToPlot = 0;
            endMsgIndexToPlot = timestepsTotal - 1;
            //Happens during live streaming, count on the livestreaming catches in DrawTruePath to fix this
        }
        else
        {
            startMsgIndexToPlot = bufferStartIndex; 
            endMsgIndexToPlot = bufferEndIndex; 
            if (startMsgIndexToPlot != 0)
            {
                if (startMsgIndexToPlot > endMsgIndexToPlot) //contains EOF wrap
                {
                    int currentIndexToUse = CurrentIndex;
                    if (DesiredNextIndex != -1)
                    {
                        currentIndexToUse = DesiredNextIndex;
                    }

                    if (currentIndexToUse >= startMsgIndexToPlot)
                    {
                        endMsgIndexToPlot = timestepsTotal - 1;
                    }
                    else
                    {
                        startMsgIndexToPlot = 0;
                    }
                }
            }
            // A seek within the same loaded window only moves the marker.
            // Reloading or crossing the file wrap changes the plotted history.
            if (replaced || oldFirst != startMsgIndexToPlot || oldLast != endMsgIndexToPlot)
                VisibleHistoryUpdateCount++;
        }
        
    }

    public static bool FirstMessageBuffersReadFromFile(string filename, long testBufferSize = 0)
    {
        filepath = filename;
        if (!InBufferLoad)
        {
            // A missing or inaccessible file must leave the startup screen ready to retry.
            using var msgFile = File.Open(filepath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            ResetMessageListVariables();
            InBufferLoad = true;
            ClearBuffer();
            messageFilePositions = new List<long>();
            blockSeconds.Clear();
            timestepsTotal = 0;
            
            int messageReadAttempt = 0; // frames are indexed at 0

            try
            {
                bool firstMsg = true;
                while (msgFile.Position < msgFile.Length)
                {
                    try
                    {
                        long offset = msgFile.Position;
                        VizMessage message = VizMessage.Parser.ParseDelimitedFrom(msgFile);
                        messageReadAttempt++;
                        if (message.CurrentTime == null)
                        {
                            Debug.Log($"Skipping message {messageReadAttempt} at byte {offset} without a timestamp.");
                            continue;
                        }
                        if (firstMsg)
                        {
                            bufferStartIndex = 0;
                            CurrentIndex = 0;
                            firstMessage = message.Clone();
                            if (firstMessage.Settings != null)
                                SetBufferLimitAndIndexSpacing(firstMessage.Settings.MessageBufferSize,
                                    msgFile.Length, msgFile.Position - offset, testBufferSize);

                            SettingsMessageReceived = true;
                            firstMsg = false;
                        }

                        IndexFileSample(message, offset);
                        if (timestepsTotal < 2 || msgFile.Position < bufferLimit)
                        {
                            AddMessage(timestepsTotal, message);
                            bufferEndIndex = timestepsTotal;
                        }
                        timestepsTotal++;
                    }
                    catch(Exception ex)
                    {
                        VizardGUISettings.UpdateErrorMessages(
                            $"Parsing failed on message {messageReadAttempt} in file with exception:\n {ex.Message}. \nMoving to next message.");
                        messageReadAttempt++;
                    }
                }
            }
            finally
            {
                InBufferLoad = false;
            }
        }
        if (timestepsTotal == 0)
        {
            return false;
        }
        // Subset export and live compression can both produce a single still.
        TimeStepSize = timestepsTotal == 1 ? 0 :
            messages[1].CurrentTime.SimTimeElapsed - messages[0].CurrentTime.SimTimeElapsed;
        if (timestepsTotal == 1) PlaybackPaused = true;
        SetVisibleHistoryRanges(replaced: true);

        CurrentIndex = 0;
        return true;
    }

    private static void SetBufferLimitAndIndexSpacing(long bufferLimitSetting, long fileSize, long msgSize, long testBufferSize = 0)
    {
        //Set Buffer Size Limit
        long bufferSizeSetting = bufferLimitSetting;
        if (testBufferSize > 0) //FOR UNIT TEST PURPOSES ONLY
        {
            bufferSizeSetting = testBufferSize;
        }

        if ((bufferSizeSetting < 0) || (bufferSizeSetting > 0.9 * fileSize)) //read in entire file
        {
            bufferLimit = fileSize + 1000;
        }
        else if (bufferSizeSetting > 0)
        {
            bufferLimit = Math.Max(bufferSizeSetting, 10 * msgSize);
        }
        
        //Check that you are not building a List<long> that is larger than C# allows
        while (((fileSize / msgSize) / (countToNextMessagePositionIndex)) >
               1134217728) //max length of List<long> on 64-bit machine
        {
            countToNextMessagePositionIndex *= 10;
            VizardGUISettings.UpdateErrorMessages(
                $"File size is very large, increasing distance between indexed file positions to every {countToNextMessagePositionIndex}th message");
        }
    }

    private static int CalculatePositionIndex(int targetIndex)
    {
        return targetIndex / countToNextMessagePositionIndex;
    }

    private static VizMessage ReadIndexedSample(Stream input, int index)
    {
        // Match the indexing pass when seeking, filling a window or exporting.
        while (input.Position < input.Length)
        {
            var sample = VizMessage.Parser.ParseDelimitedFrom(input);
            if (sample.CurrentTime != null) return sample;
        }
        throw new EndOfStreamException($"Missing timestamped frame at index {index}.");
    }

    // Peek across a file-buffer boundary without evicting the displayed
    // sample while the playback clock is still waiting for its successor.
    private static int lookaheadIndex = -1;
    private static double lookaheadSeconds;

    internal static double PlaybackSecondsAt(int index)
    {
        if (messages.TryGetValue(index, out var sample)) return sample.CurrentTime.SimTimeElapsed / 1e9;
        if (index == lookaheadIndex && filepath != null) return lookaheadSeconds;
        if (DataManager.IsLiveSim || filepath == null) return CurrentMessage.CurrentTime.SimTimeElapsed / 1e9;

        int block = CalculatePositionIndex(index);
        using var input = File.OpenRead(filepath);
        input.Position = messageFilePositions[block];
        for (int i = block * countToNextMessagePositionIndex; i <= index; i++)
            sample = ReadIndexedSample(input, i);
        lookaheadSeconds = sample.CurrentTime.SimTimeElapsed / 1e9;
        lookaheadIndex = index;
        return lookaheadSeconds;
    }

    // The first nonresident sample is due. Search only within this run,
    // then decode at most one seek block regardless of the playback speed.
    internal static int LastDueFileIndex(int first, double elapsed)
    {
        if (DataManager.IsLiveSim || filepath == null) return first;
        var starts = runStarts;
        int pos = Array.BinarySearch(starts, first);
        int following = pos < 0 ? ~pos : pos + 1;
        int end = following < starts.Length ? starts[following] : timestepsTotal;
        int block = CalculatePositionIndex(first);
        int high = CalculatePositionIndex(end - 1);
        while (block < high)
        {
            int mid = block + (high - block + 1) / 2;
            if (blockSeconds[mid] <= elapsed) block = mid;
            else high = mid - 1;
        }

        int start = block * countToNextMessagePositionIndex;
        int last = Math.Max(first, start);
        using var input = File.OpenRead(filepath);
        input.Position = messageFilePositions[block];
        for (int i = start; i < end && i - start < countToNextMessagePositionIndex; ++i)
        {
            var sample = ReadIndexedSample(input, i);
            if (i <= last) continue;
            if (sample.CurrentTime.SimTimeElapsed / 1e9 > elapsed) break;
            last = i;
        }
        return last;
    }

    private static void LoadNextBuffer(int targetIndex)
    {
        if (InBufferLoad) return;
        InBufferLoad = true;
        try
        {
            // A second seek may supersede a pending one. CurrentMessage still
            // owns the displayed sample even after its window has been evicted.
            var displayed = CurrentMessage;
            int block = CalculatePositionIndex(targetIndex);
            using var input = File.OpenRead(filepath);
            input.Position = messageFilePositions[block];
            for (int i = block * countToNextMessagePositionIndex; i < targetIndex; i++)
                ReadIndexedSample(input, i);

            var window = new ConcurrentDictionary<int, VizMessage>();
            int index = targetIndex;
            long bytes = 0;
            int last = targetIndex;
            do
            {
                long offset = input.Position;
                var sample = ReadIndexedSample(input, index);
                bytes += input.Position - offset;
                RestoreParents(index, sample);
                window[index] = index == targetIndex ? WithBoundaryColors(index, sample) : sample;
                last = index;
                if (++index == timestepsTotal)
                {
                    input.Position = messageFilePositions[0];
                    index = 0;
                }
            } while (bytes < bufferLimit && index != targetIndex);

            // Publish only complete windows. A failed read leaves the previous
            // selection and any pending seek intact.
            tempHoldMessage = displayed;
            DesiredNextIndex = targetIndex;
            bufferStartIndex = targetIndex;
            bufferEndIndex = last;
            groundTrackHistories.Clear();
            messages = window;
        }
        finally
        {
            InBufferLoad = false;
        }
    }

    public static int LoadedMessagesCount
    {
        get { return messages.Count; }
    }

    private static void ClearBuffer()
    {
        // Snapshots reference the spacecraft rows in the buffer.
        selectedExposure = null;
        groundTrackHistories.Clear();
        messages.Clear();
    }

    public static void ClearMessages()
    {
        lock (liveHistoryLock)
        {
            liveCameraSettings.Clear();
            cameraHistory.Clear();
            evictedOverlays.Clear();
            ClearEvictedDialogs();
            overlayOffsets.Clear();
            dialogIndices.Clear();
            recordedDialogs.Clear();
            epochHistory.Clear();
            sceneHistory.Clear();
            sceneSetups.Clear();
            spriteStyles.Clear();
            modelOutlines.Clear();
            lineColors.Clear();
            pendingColors = false;
            previousTime = null;
            runStarts = Array.Empty<int>();
            evictedRunStart = 0;
            timestepsTotal = 0;
            ClearBuffer();
        }
    }

    public static void SaveMessages(string filename)
    {
        if (RollingHeadless)
        {
            Debug.Log("In -noDisplay mode, only the twenty most recently received messages are retained in memory. Saving these remaining messages to file.");
        }
        if (TimestepsTotal == 0) return;
        try
        {
            SaveMessageSubset(filename, 0, TimestepsTotal - 1);
        }
        catch (Exception error)
        {
            // A failed automatic save must not interrupt socket cleanup on exit.
            Debug.LogError($"Could not save {filename}. {error.Message}");
        }
    }

    // Restore sparse metadata if compression removed its original frame.
    // Never alter messages that are being displayed or used for capture.
    private static void RestoreBodyMetadata(VizMessage output, VizMessage setup)
    {
        // These fields can appear only on the first packet. Preserve the selected
        // sample's state and any explicit metadata supplied on it.
        for (int i = 0; i < Math.Min(output.Spacecraft.Count, setup.Spacecraft.Count); i++)
        {
            var craft = output.Spacecraft[i];
            var original = setup.Spacecraft[i];
            if (craft.SpacecraftName != original.SpacecraftName) continue;
            if (craft.ModelDictionaryKey.Length == 0) craft.ModelDictionaryKey = original.ModelDictionaryKey;
            if (craft.ParentSpacecraftName.Length == 0) craft.ParentSpacecraftName = original.ParentSpacecraftName;
            if (craft.SpacecraftSprite.Length == 0) craft.SpacecraftSprite = original.SpacecraftSprite;
            if (craft.LogoTexture.Length == 0) craft.LogoTexture = original.LogoTexture;
        }
        for (int i = 0; i < Math.Min(output.CelestialBodies.Count, setup.CelestialBodies.Count); i++)
        {
            var body = output.CelestialBodies[i];
            var original = setup.CelestialBodies[i];
            if (body.BodyName != original.BodyName) continue;
            if (body.Mu == 0) body.Mu = original.Mu;
            if (body.RadiusEq == 0) body.RadiusEq = original.RadiusEq;
            if (body.RadiusRatio == 0) body.RadiusRatio = original.RadiusRatio;
            if (body.ModelDictionaryKey.Length == 0) body.ModelDictionaryKey = original.ModelDictionaryKey;
        }
    }

    // A dense legacy sample can contain a newly published device without a
    // settings block. Keep its own mounts if slot numbers no longer match.
    private static int MatchingSlots(int count, int original) => count == original ? count : 0;

    // Only used on cloned samples at setup boundaries. Use each device's
    // first-message fields, then overlay the readings from the selected frame.
    private static void RestoreDeviceSetup(VizMessage output, VizMessage setup)
    {
        for (int i = 0; i < Math.Min(output.Spacecraft.Count, setup.Spacecraft.Count); i++)
        {
            var craft = output.Spacecraft[i];
            var original = setup.Spacecraft[i];
            if (craft.SpacecraftName != original.SpacecraftName) continue;

            for (int j = 0; j < MatchingSlots(craft.ReactionWheels.Count, original.ReactionWheels.Count); j++)
            {
                var sample = craft.ReactionWheels[j];
                var device = original.ReactionWheels[j].Clone();
                device.WheelSpeed = sample.WheelSpeed;
                device.WheelTorque = sample.WheelTorque;
                craft.ReactionWheels[j] = device;
            }

            for (int j = 0; j < MatchingSlots(craft.Thrusters.Count, original.Thrusters.Count); j++)
            {
                var sample = craft.Thrusters[j];
                var device = original.Thrusters[j].Clone();
                device.CurrentThrust = sample.CurrentThrust;
                device.Color.Clear();
                device.Color.Add(sample.Color);
                craft.Thrusters[j] = device;
            }

            for (int j = 0; j < MatchingSlots(craft.CSS.Count, original.CSS.Count); j++)
            {
                var sample = craft.CSS[j];
                var device = original.CSS[j].Clone();
                device.CurrentMsmt = sample.CurrentMsmt;
                craft.CSS[j] = device;
            }

            for (int j = 0; j < MatchingSlots(craft.GenericSensors.Count, original.GenericSensors.Count); j++)
            {
                var sample = craft.GenericSensors[j];
                var device = original.GenericSensors[j].Clone();
                device.ActivityStatus = sample.ActivityStatus;
                device.IsHidden = sample.IsHidden;
                if (sample.HasLabel) device.Label = sample.Label;
                device.ShowLabel = sample.ShowLabel;
                craft.GenericSensors[j] = device;
            }

            for (int j = 0; j < MatchingSlots(craft.Transceivers.Count, original.Transceivers.Count); j++)
            {
                var sample = craft.Transceivers[j];
                var device = original.Transceivers[j].Clone();
                device.TransmitStatus = sample.TransmitStatus;
                device.IsHidden = sample.IsHidden;
                device.AnimationSpeed = sample.AnimationSpeed;
                craft.Transceivers[j] = device;
            }

            for (int j = 0; j < MatchingSlots(craft.Lights.Count, original.Lights.Count); j++)
            {
                var sample = craft.Lights[j];
                var device = original.Lights[j].Clone();
                device.LightOn = sample.LightOn;
                craft.Lights[j] = device;
            }

            for (int j = 0; j < MatchingSlots(craft.MultiShapes.Count, original.MultiShapes.Count); j++)
            {
                var sample = craft.MultiShapes[j];
                var shape = original.MultiShapes[j].Clone();
                shape.IsOn = sample.IsOn;
                shape.CurrentValue = sample.CurrentValue;
                craft.MultiShapes[j] = shape;
            }

            for (int j = 0; j < MatchingSlots(craft.StorageDevices.Count, original.StorageDevices.Count); j++)
            {
                var sample = craft.StorageDevices[j];
                var device = original.StorageDevices[j].Clone();
                device.CurrentValue = sample.CurrentValue;
                device.MaxValue = sample.MaxValue;
                craft.StorageDevices[j] = device;
            }
        }
    }

    private static VizMessage OverlaySnapshot(int index, VizMessage source)
    {
        var state = new OverlayState();
        int start = RunStartAt(index);
        if (filepath != null && !DataManager.IsLiveSim && messages.Count < timestepsTotal)
        {
            if (overlayOffsets.Count == 0) return null;
            using var input = File.OpenRead(filepath);
            foreach (var entry in overlayOffsets)
            {
                if (entry.index >= index) break;
                if (entry.index < start) continue;
                input.Position = entry.offset;
                state.Apply(entry.index, VizMessage.Parser.ParseDelimitedFrom(input));
            }
        }
        else
        {
            if (RollingHeadless && start < FirstMessageIndexOfPlottedMessages)
            {
                var prior = evictedOverlays.Since(0, index - 1);
                if (prior != null) state.Apply(0, prior);
                start = FirstMessageIndexOfPlottedMessages;
            }
            for (int i = start; i < index; ++i)
                state.Apply(i, messages[i]);
        }
        state.Apply(index, source);
        // If every map on the cut was rejected, replace the raw commands
        // with an empty snapshot even when there was no earlier definition.
        return state.Since(0, index) ??
               (source.QuadMaps.Count > 0 || source.Locations.Count > 0 ? new VizMessage() : null);
    }

    private static readonly Dictionary<string, (double time, VizEventDialog command)> evictedDialogs = new();

    private static double nextDialogExpiry = double.PositiveInfinity;
    private static readonly List<string> expiredDialogIds = new();

    private static void ClearEvictedDialogs()
    {
        evictedDialogs.Clear();
        nextDialogExpiry = double.PositiveInfinity;
    }

    private static void RememberEvictedDialogs(VizMessage sample)
    {
        // No export can start before this sample in the current run. Wall
        // timers have no equivalent on this clock and must survive the cut.
        double now = sample.CurrentTime.SimTimeElapsed; // [ns]
        if (now >= nextDialogExpiry)
        {
            nextDialogExpiry = double.PositiveInfinity;
            foreach (var pair in evictedDialogs)
            {
                var (start, command) = pair.Value;
                if (!command.UseSimElapsedTimeForDuration || command.DurationOfDisplay <= 0) continue;
                double end = start + command.DurationOfDisplay;
                if (now >= end) expiredDialogIds.Add(pair.Key);
                else nextDialogExpiry = Math.Min(nextDialogExpiry, end);
            }
            foreach (string id in expiredDialogIds) evictedDialogs.Remove(id);
            expiredDialogIds.Clear();
        }
        RememberDialogs(evictedDialogs, sample, trackExpiry: true);
    }

    private static void RememberDialogs(Dictionary<string, (double time, VizEventDialog command)> state,
        VizMessage sample, bool trackExpiry = false)
    {
        foreach (var command in sample.VizEventDialogs)
        {
            if (!EventDialogManager.HasUniqueOptions(command)) continue;
            if (trackExpiry && command.UseSimElapsedTimeForDuration && command.DurationOfDisplay > 0)
                nextDialogExpiry = Math.Min(nextDialogExpiry, sample.CurrentTime.SimTimeElapsed + command.DurationOfDisplay);
            if (command.DurationOfDisplay == -1) state.Remove(command.EventHandlerID);
            else state[command.EventHandlerID] = (sample.CurrentTime.SimTimeElapsed, command);
        }
    }

    private static void RestoreDialogs(int index, VizMessage source, ref VizMessage output)
    {
        int start = RunStartAt(index);
        var state = new Dictionary<string, (double time, VizEventDialog command)>();
        if (filepath != null && !DataManager.IsLiveSim)
        {
            ReplayDialogs(start, index - 1, sample => RememberDialogs(state, sample));
        }
        else
        {
            if (RollingHeadless && start < FirstMessageIndexOfPlottedMessages)
            {
                foreach (var pair in evictedDialogs) state.Add(pair.Key, pair.Value);
                start = FirstMessageIndexOfPlottedMessages;
            }
            for (int i = start; i < index; i++) RememberDialogs(state, messages[i]);
        }

        // Only accepted commands supersede a previous dialog. Filter the copy
        // backwards to preserve command order and leave the source unchanged.
        for (int i = source.VizEventDialogs.Count - 1; i >= 0; --i)
        {
            var command = source.VizEventDialogs[i];
            if (EventDialogManager.HasUniqueOptions(command)) state.Remove(command.EventHandlerID);
            else
            {
                if (ReferenceEquals(output, source)) output = source.Clone();
                output.VizEventDialogs.RemoveAt(i);
            }
        }
        foreach (var entry in state.Values)
        {
            var command = entry.command;
            double duration = command.DurationOfDisplay; // [ns]
            if (duration > 0 && command.UseSimElapsedTimeForDuration)
            {
                duration -= source.CurrentTime.SimTimeElapsed - entry.time;
                if (duration <= 0) continue; // Zero means indefinite in the protocol.
            }
            // The file contains no wall-clock timestamps. Replay those timers
            // from their original duration, as on ordinary file playback.
            if (ReferenceEquals(output, source)) output = source.Clone();
            var restored = command.Clone();
            restored.DurationOfDisplay = duration;
            output.VizEventDialogs.Add(restored);
        }
    }

    // A subset can start on a temporary sensor label. In the original run, later
    // omissions still refer to the original setup, not the text at the cut.
    private static void RestoreOmittedSensorLabels(VizMessage source, VizMessage setup, ref VizMessage output)
    {
        for (int i = 0; i < Math.Min(source.Spacecraft.Count, setup.Spacecraft.Count); i++)
        {
            var craft = source.Spacecraft[i];
            var original = setup.Spacecraft[i];
            if (craft.SpacecraftName != original.SpacecraftName) continue;
            for (int j = 0; j < MatchingSlots(craft.GenericSensors.Count, original.GenericSensors.Count); j++)
            {
                if (craft.GenericSensors[j].HasLabel) continue;
                if (output == source) output = source.Clone();
                output.Spacecraft[i].GenericSensors[j].Label = original.GenericSensors[j].Label;
            }
        }
    }

    internal static VizMessage MessageForRecording(int index, int start, VizMessage source = null)
    {
        lock (liveHistoryLock)
        {
            if (RollingHeadless) start = Math.Max(start, FirstMessageIndexOfPlottedMessages);
            source ??= messages[index];
            var output = source;
            // A late broadcast setup is attached to FirstMessage, not the stored telemetry.
            // A trimmed or compressed range may also begin in a later run.
            var settings = sceneHistory.At(index) ?? firstMessage?.Settings;
            bool atBoundary = index == start || IsRunStart(index);
            if (source.Settings == null && settings != null &&
                (atBoundary || settings != (sceneHistory.At(index - 1) ?? firstMessage?.Settings)))
            {
                output = source.Clone();
                output.Settings = settings.Clone();
                output.RequiresSetup = false;
            }
            var epoch = epochHistory.At(index);
            if (source.Epoch == null && epoch != null && (atBoundary || epoch != epochHistory.At(index - 1)))
            {
                if (output == source) output = source.Clone();
                output.Epoch = epoch.Clone();
            }
            foreach (var entry in cameraHistory)
            {
                var setup = entry.Value.At(index);
                if (setup == null || (!atBoundary && setup == entry.Value.At(index - 1))) continue;
                int slot = 0;
                while (slot < source.Cameras.Count && source.Cameras[slot].CameraID != entry.Key) slot++;
                if (slot < source.Cameras.Count && setup.Equals(source.Cameras[slot]) &&
                    (index == start || source.Settings != null || source.Cameras[slot].UpdateCameraParameters)) continue;
                if (output == source) output = source.Clone();
                var update = setup.Clone();
                update.UpdateCameraParameters = true;
                if (slot < source.Cameras.Count) output.Cameras[slot] = update;
                else output.Cameras.Add(update);
            }
            if (atBoundary && firstMessage != null && (source.Settings == null || (index > 0 && !IsRunStart(index))))
            {
                if (output == source) output = source.Clone();
                var setup = sceneSetups.At(index) ?? firstMessage;
                RestoreBodyMetadata(output, setup);
                RestoreDeviceSetup(output, setup);
            }
            if (!atBoundary && firstMessage != null && start > OverlayRunAt(index))
                RestoreOmittedSensorLabels(source, sceneSetups.At(index) ?? firstMessage, ref output);
            if (index == start && index > 0 && !IsRunStart(index))
            {
                RestoreDialogs(index, source, ref output);
                var snapshot = OverlaySnapshot(index, source);
                if (snapshot != null)
                {
                    if (output == source) output = source.Clone();
                    output.QuadMaps.Clear();
                    output.Locations.Clear();
                    foreach (var map in snapshot.QuadMaps) output.QuadMaps.Add(map);
                    foreach (var station in snapshot.Locations) output.Locations.Add(station.Clone());
                }
            }
            return atBoundary ? WithBoundaryColors(index, output) : output;
        }
    }

    // Read buffered files independently of the active playback window. Only
    // the short prefix before the requested range needs to be discarded.
    private static void WriteSubset(Stream output, int start, int end)
    {
        bool buffered = !DataManager.IsLiveSim && filepath != null && messages.Count < timestepsTotal;
        using var input = buffered ? File.OpenRead(filepath) : null;
        if (input != null)
        {
            int block = CalculatePositionIndex(start);
            input.Position = messageFilePositions[block];
            for (int i = block * countToNextMessagePositionIndex; i < start; i++)
                ReadIndexedSample(input, i);
        }

        for (int i = start; i <= end; i++)
        {
            if (input != null && input.Position >= input.Length)
                throw new EndOfStreamException($"Recording ended before sample {i}.");
            var frame = input == null ? null : ReadIndexedSample(input, i);
            Google.Protobuf.MessageExtensions.WriteDelimitedTo(MessageForRecording(i, start, frame), output);
        }
    }

    public static string SaveMessageSubset(string filename, int startingFrame, int endingFrame)
    {
        int start = Math.Max(startingFrame, RollingHeadless ? FirstMessageIndexOfPlottedMessages : 0);
        int end = Math.Min(endingFrame, timestepsTotal - 1);
        if (end < start) throw new ArgumentException("There are no messages in the selected range.");

        string path = $"{Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)}/VizardData/{filename}";
        if (!DataManager.IsLiveSim && filepath != null &&
            string.Equals(Path.GetFullPath(filepath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a different filename from the open recording.");

        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                WriteSubset(output, start, end);

            // Publish only after all frames and the final flush succeeded.
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
            return path;
        }
        finally { File.Delete(temporary); }
    }

    internal static bool TryExpireBroadcastSettings()
    {
        lock (BroadcastSettingsLock)
        {
            if (SettingsMessageReceived || firstMessage?.RequiresSetup == true) return false;
            // Legacy broadcasts can supply full mounts without settings.
            // A telemetry-only packet cannot safely initialize the HUD.
            if (firstMessage?.CurrentTime != null && LiveSceneCompatibility.CheckState(firstMessage, true) != null)
                return false;
            BroadcastSettingsExpired = true;
            return true;
        }
    }

    // A subscriber can rewind or export telemetry from before the first periodic
    // setup. Fill missing definitions without moving measurements or dialogs.
    private static void RestoreBroadcastSetup(VizMessage setup)
    {
        RestoreBodyMetadata(firstMessage, setup);
        RestoreDeviceSetup(firstMessage, setup);
        foreach (var entry in messages) RestoreParents(entry.Key, entry.Value);
        firstMessage.Epoch ??= setup.Epoch;
        if (setup.Epoch != null) epochHistory.FillInitialGap(setup.Epoch);
        foreach (var camera in setup.Cameras)
        {
            if (!firstMessage.Cameras.Any(existing => existing.CameraID == camera.CameraID))
                firstMessage.Cameras.Add(camera.Clone());
            if (cameraHistory.TryGetValue(camera.CameraID, out var history))
                history.FillInitialGap(camera);
        }

        for (int i = 0; i < setup.Spacecraft.Count; i++)
        {
            var craft = setup.Spacecraft[i];
            if (craft.SpriteStyle != null && spriteStyles.TryGetValue(i, out var styles))
                styles.FillInitialGap(craft.SpriteStyle);
            if (craft.ModelOutline != null && modelOutlines.TryGetValue(i, out var outlines))
                outlines.FillInitialGap(craft.ModelOutline);
        }
        firstMessage = WithBoundaryColors(0, firstMessage);

        if (setup.Locations.Count == 0 && setup.QuadMaps.Count == 0) return;
        // Normally the first packet contains no overlays. Share the read-only
        // definitions, including large meshes, unless an earlier command wins.
        var initial = setup;
        if (firstMessage.Locations.Count != 0 || firstMessage.QuadMaps.Count != 0)
        {
            var overlays = new OverlayState();
            overlays.Apply(0, setup);
            overlays.Apply(0, firstMessage);
            initial = overlays.Since(0, 0);
            if (initial == null) return;
        }

        // The location manager chooses marker complexity from FirstMessage,
        // while replay and subset export read commands from the sample buffer.
        SetOverlays(firstMessage);
        if (messages.TryGetValue(0, out var sample)) SetOverlays(sample);

        void SetOverlays(VizMessage target)
        {
            target.Locations.Clear();
            target.Locations.Add(initial.Locations);
            target.QuadMaps.Clear();
            target.QuadMaps.Add(initial.QuadMaps);
        }
    }

    public static void AddSettingsMessageToFirstMessage(VizMessage vizMessage)
    {
        lock (BroadcastSettingsLock)
        {
            if (BroadcastSettingsExpired || vizMessage.Settings == null) return;
            lock (liveHistoryLock)
            {
                firstMessage ??= vizMessage.Clone();
                if (firstMessage.Settings == null) RestoreBroadcastSetup(vizMessage);
                firstMessage.Settings = vizMessage.Settings;
                firstMessage.RequiresSetup = false;
                SettingsMessageReceived = true;
            }
        }
    }

    public static double[,] GetPositionHistoryBSK(bool isSpacecraft, int objectIndex)
    {
        int startIndex = startMsgIndexToPlot; //In live streaming, the static value can change in the middle of this function
        int endIndex = endMsgIndexToPlot; //In live streaming, the static value can change in the middle of this function
        double[,] positions = new double[endIndex - startIndex + 1, 3];
        if (objectIndex != -1)
        {
            int j = 0;
            for (int i = startIndex; i <= endIndex; i++)
            {
                if (isSpacecraft)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        positions[j, k] = messages[i].Spacecraft[objectIndex].Position[k];
                    }
                }
                else
                {
                    for (int k = 0; k < 3; k++)
                    {
                        positions[j, k] = messages[i].CelestialBodies[objectIndex].Position[k];
                    }
                }
                j++;
            }
        }

        return positions;
    }

    public static double[,] GetVelocityHistoryBSK(bool isSpacecraft, int objectIndex)
    {
        int startIndex = startMsgIndexToPlot; //In live streaming, the static value can change in the middle of this function
        int endIndex = endMsgIndexToPlot; //In live streaming, the static value can change in the middle of this function
        double[,] velocities = new double[endIndex - startIndex + 1, 3];

        if (objectIndex != -1)
        {
            int j = 0;
            for (int i = startIndex; i <= endIndex; i++)
            {
                if (isSpacecraft)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        velocities[j, k] = messages[i].Spacecraft[objectIndex].Velocity[k];
                    }
                }
                else
                {
                    for (int k = 0; k < 3; k++)
                    {
                        velocities[j, k] = messages[i].CelestialBodies[objectIndex].Velocity[k];
                    }
                }
                j++;
            }
        }
        return velocities;
    }
    
    public static double[,] GetRotationHistoryDCM_BSK(bool isSpacecraft, int objectIndex)
    {
        int startIndex = startMsgIndexToPlot; //In live streaming, the static value can change in the middle of this function
        int endIndex = endMsgIndexToPlot; //In live streaming, the static value can change in the middle of this function
        double[,] rotations = new double[endIndex - startIndex + 1, 9];

        if (objectIndex != -1)
        {
            int j = 0;
            Span<double> thisRot = stackalloc double[9];
            for (int i = startIndex; i <= endIndex; i++)
            {
                GetRotationDCM_BSK(isSpacecraft, objectIndex, i, thisRot);
                for (int k = 0; k < 9; k++)
                {
                    rotations[j, k] = thisRot[k];
                }

                j++;
            }
        }
        return rotations;
    }

    public static double[] GetRotationDCM_BSK(bool isSpacecraft, int objectIndex, int desiredIndex)
    {
        var rotation = new double[9];
        GetRotationDCM_BSK(isSpacecraft, objectIndex, desiredIndex, rotation);
        return rotation;
    }

    internal static void GetRotationDCM_BSK(bool isSpacecraft, int objectIndex, int desiredIndex, Span<double> rotation)
    {
        var message = messages[desiredIndex];
        if (isSpacecraft)
        {
            var mrp = message.Spacecraft[objectIndex].Rotation;
            OrbitVectorMath.WriteMRPToDCM(mrp[0], mrp[1], mrp[2], rotation);
        }
        else
        {
            var bodyRotation = CelestialBodyStateUtilities.BodyRotationOrIdentity(message.CelestialBodies[objectIndex]);
            for (int i = 0; i < 9; i++) rotation[i] = bodyRotation[i];
        }
    }

    public static void GetTruePathColorHistory(TruePathLinePlotter truePathLinePlotter, int scIndex, bool isOrbitLine)
    {
        if (scIndex != -1)
        {
            truePathLinePlotter.lineColors = new List<Color>();
            truePathLinePlotter.colorChangeIndices = new List<int>();

            Color currentColor = truePathLinePlotter.defaultTruePathColor;
            for (int i = startMsgIndexToPlot; i <= endMsgIndexToPlot; i++)
            {
                bool split = IsRunStart(i);
                if (split) currentColor = truePathLinePlotter.defaultTruePathColor;
                Color newColor = isOrbitLine?
                    SpacecraftStateUtilities.GetTruePathColorFromMessage(messages[i].Spacecraft[scIndex],
                        currentColor):SpacecraftStateUtilities.GetGroundTrackColorFromMessage(messages[i].Spacecraft[scIndex],
                        currentColor);

                if (newColor != currentColor || i == startMsgIndexToPlot || split)
                {
                    truePathLinePlotter.lineColors.Add(newColor);
                    truePathLinePlotter.colorChangeIndices.Add(i);
                    currentColor = newColor;
                }
            }

            if (truePathLinePlotter.lineColors.Count == 0) //Should not be needed anymore
            {
                truePathLinePlotter.lineColors.Add(truePathLinePlotter.defaultTruePathColor);
            }
        }
    }

    public static int NumberOfMessagesInBuffer()
    {
        return messages.Count;
    }

    public static long GetBufferLimit()
    {
        return bufferLimit;
    }

    public static int GetIndexSpacing()
    {
        return countToNextMessagePositionIndex;
    }

    internal static GroundTrackFrame[] GetGroundTrackFrames(int bodyIndex, int first, int last, int version)
    {
        int count = last - first + 1;
        groundTrackHistories.TryGetValue(bodyIndex, out var history);
        var frames = history.frames;
        if (frames == null || frames.Length != count)
            frames = new GroundTrackFrame[count];
        else if (history.version == version && history.first == first)
            return frames;

        for (int i = 0; i < count; i++)
            frames[i] = new GroundTrackFrame(messages[first + i], bodyIndex);
        groundTrackHistories[bodyIndex] = (version, first, frames);
        return frames;
    }

    public static VizMessage GetMessageAtIndex(int desiredIndex)
    {
        messages.TryGetValue(desiredIndex, out var message);
        return message;
    }

    // A lookup can race an eviction. Never send an advancing scan back to a
    // missing index. The caller's for loop increments the returned index once.
    internal static int SkipMissingSample(int index) =>
        System.Math.Max(index, FirstMessageIndexOfPlottedMessages - 1);

    public static void ResetFirstMessage()
    {
        selectedExposure = null;
        BroadcastSettingsExpired = false;
        SettingsMessageReceived = false;
        firstMessage = null;
        firstMessageAdded = false;
    }

    public static void WriteOutCSV(string filename, int startingIndex, int endingBeforeIndex)
    {
        string saveFilePath = $"{Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)}/VizardData/{filename}";
        if (!Directory.Exists(Path.GetDirectoryName(saveFilePath)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(saveFilePath));
        }

        using (var writer = new StreamWriter(saveFilePath, false))
        {
            var content = new StringBuilder();
            for (int i = startingIndex; i < endingBeforeIndex; i++)
            {
                VizMessage.Types.Spacecraft myMsg = messages[i].Spacecraft[1];
                string lineToWrite = $"{myMsg.Rotation[0]}, {myMsg.Rotation[1]}, {myMsg.Rotation[2]}\n";
                content.Append(lineToWrite);
            }
            writer.Write(content);
        }
        Debug.Log($"Wrote CSV file to {saveFilePath}");
    }

    internal static bool PreserveCameraSample
    {
        get
        {
            lock (liveHistoryLock) return !DataManager.SocketIsReceiveOnly &&
                (liveCameraSettings.Count != 0 || cameraHistory.Count != 0);
        }
    }

    internal static event Action<int[]> OverlayHistoryCompressed;

    // Overlay commands are retained, so their remapped indices remain distinct.
    internal static SortedList<int, T> RemapOverlayHistory<T>(IDictionary<int, T> history,
        int[] retainedBefore, ref int first, ref int applied)
    {
        var result = new SortedList<int, T>(history.Count);
        foreach (var item in history) result[retainedBefore[item.Key]] = item.Value;
        if (first >= 0) first = retainedBefore[first];
        if (applied >= 0) applied = retainedBefore[applied];
        return result;
    }

    // Resolve sparse commands against the most recent definition at or before
    // their frame. The visible definition can be from a later frame after a seek.
    internal static int OverlayDefinitionAt(IList<int> keys, int frame)
    {
        int lo = 0, hi = keys.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (keys[mid] <= frame) lo = mid + 1;
            else hi = mid;
        }
        return lo == 0 ? -1 : keys[lo - 1];
    }

    public static void CompressLiveMessages(int numerator, int denominator)
    {
        if (!DataManager.IsLiveSim || numerator <= 0 || numerator >= denominator) return;

        int count;
        int retained = 0;
        lock (liveHistoryLock)
        {
            count = timestepsTotal;
            // A rolling no-display buffer does not contain the entire indexed history.
            if (count <= numerator || messages.Count != count) return;

            // Keep the requested prefix of each block, including a short final block.
            // Compact toward the front so no unread sample is overwritten.
            // A two-way client may request an image of the latest acknowledged frame
            // at any time before its next update, including just after compression.
            int pinned = PreserveCameraSample ? count - 1 : -1;
            // A dropped index maps to the next retained frame. Map the end as well
            // so a pending settings change or dialog cursor survives another compression.
            var retainedBefore = new int[count + 1];
            // The file format identifies a restart by a clock or frame rollback
            // on a setup packet. Preserve both adjacent samples across repeated passes.
            foreach (int start in runStarts)
            {
                if (start > 0 && start < count)
                    retainedBefore[start - 1] = retainedBefore[start] = -1;
            }
            var dialogs = VizInputUtilities.eventDialogManager;
            int unread = dialogs ? Math.Min(count, dialogs.NextUnreadIndex) : count;
            int selected = 0;
            for (int i = 0; i < count; i++)
            {
                bool boundary = retainedBefore[i] == -1;
                retainedBefore[i] = retained;
                if (!boundary && i != pinned && i % denominator >= numerator &&
                    messages[i].VizEventDialogs.Count == 0 &&
                    messages[i].Locations.Count == 0 && messages[i].QuadMaps.Count == 0) continue;
                if (i <= CurrentIndex) selected = retained;
                if (retained != i) messages[retained] = messages[i];
                retained++;
            }
            retainedBefore[count] = retained;
            if (dialogs) dialogs.RemapAfterCompression(retainedBefore[unread]);
            OverlayHistoryCompressed?.Invoke(retainedBefore);
            for (int i = retained; i < count; i++) messages.TryRemove(i, out _);

            if (runStarts.Length > 0)
            {
                runStarts = runStarts.Select(i => retainedBefore[i]).ToArray();
            }
            sceneHistory.Compress(retainedBefore);
            sceneSetups.Compress(retainedBefore);
            if (lineColors.Count != 0 || spriteStyles.Count != 0 || modelOutlines.Count != 0)
            {
                // Restore only samples that inherit a dropped change. A change
                // in the discarded tail belongs on the next live update.
                var moved = new HashSet<int>();
                foreach (var history in lineColors.Values) history.Compress(retainedBefore, moved);
                foreach (var history in spriteStyles.Values) history.Compress(retainedBefore, moved);
                foreach (var history in modelOutlines.Values) history.Compress(retainedBefore, moved);
                foreach (int index in moved)
                {
                    if (index == retained) pendingColors = true;
                    else messages[index] = WithBoundaryColors(index, messages[index]);
                }
            }
            epochHistory.Compress(retainedBefore);
            foreach (var history in cameraHistory.Values) history.Compress(retainedBefore);

            // Stay on the selected sample, or the preceding retained sample if it was removed.
            CurrentIndex = selected;
            timestepsTotal = retained;
            // The next draw can see the original length again if new messages arrive first.
            groundTrackHistories.Clear();
            VisibleHistoryUpdateCount++;
            SetVisibleHistoryRanges();
        }
        Debug.LogFormat("Compressed live history from {0} to {1} messages.", count, retained);
    }

#if UNITY_INCLUDE_TESTS
    // Clear the recording as well as the buffer state, even after a failed load.
    internal static void ResetForTests()
    {
        ResetMessageListVariables();
        ClearMessages();
        ResetFirstMessage();
        messageFilePositions.Clear();
        blockSeconds.Clear();
        filepath = null;
        tempHoldMessage = null;
        InBufferLoad = false;
        CurrentIndex = 0;
        TimeStepSize = 0;
        SettingsMessageReceived = true;
        PlaybackPaused = false;
        LatestBroadcastSyncSettings = null;
    }
#endif

    private static void ResetMessageListVariables()
    {
        lookaheadIndex = -1;
        bufferLimit = DefaultBufferLimit;
        countToNextMessagePositionIndex = DefaultIndexSpacing;
        bufferStartIndex = -1;
        bufferEndIndex = -1;

        startMsgIndexToPlot=0;
        endMsgIndexToPlot =0;
        VisibleHistoryUpdateCount = 0;
        cameraHistory.Clear();
        evictedOverlays.Clear();
        ClearEvictedDialogs();
        overlayOffsets.Clear();
        dialogIndices.Clear();
        recordedDialogs.Clear();
        epochHistory.Clear();
        sceneHistory.Clear();
        sceneSetups.Clear();
        spriteStyles.Clear();
        modelOutlines.Clear();
        lineColors.Clear();
        pendingColors = false;
        previousTime = null;
        runStarts = Array.Empty<int>();
        evictedRunStart = 0;
        firstMessageAdded=false;
        DesiredNextIndex = -1;
        timestepsTotal=0;
    }
}
