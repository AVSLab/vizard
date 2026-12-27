using System.Buffers;
using System.Runtime.CompilerServices;
using UnityEngine;
using VizProtobufferMessage;

/// <summary>Draws the spacecraft history in the selected celestial body's fixed frame.</summary>
public class GroundTrackTruePath : MonoBehaviour
{
    public GameObject markerSphere;
    private TruePathLinePlotter truePathLinePlotter;
    private SpacecraftController sc;
    private OrbitLineVisibility visibility;
    private int scIndex;
    private int bodyIndex = -1;
    private string lastParentBodySetting;
    private Transform parentBody;
    private PlanetController planet;
    private GroundTrackSurface surface;
    private int visibleHistoryUpdateCount = -1;
    private int firstIndex;
    private int lastPlottedIndex = -1;
    private int markerIndex = -1;

    private const int MaxGroupSize = 16;
    private const int GroupVertexBudget = 65_536;
    private const float HelioMarkerScale = 0.02f;
    private const float PlanetMarkerScale = 0.01f;
    private const float SpacecraftMarkerScale = 0.005f;

    private void Awake()
    {
        truePathLinePlotter = GetComponent<TruePathLinePlotter>();
        truePathLinePlotter.isOrbitLine = false;
    }

    public void InitializeTruePathGroundTrack(int mySCIndex)
    {
        scIndex = mySCIndex;
        visibility = GetComponentInParent<OsculatingOrbitLine>().Visibility;
        sc = SpacecraftStateUtilities.GetSpacecraftObject(scIndex).GetComponent<SpacecraftController>();
        truePathLinePlotter.InitializeDrawTruePathLine();
    }

    private void FixedUpdate()
    {
        if (MessageList.InBufferLoad || MessageList.DesiredNextIndex != -1) return;
        var message = MessageList.CurrentMessage;
        bool selected = Selected(message);
        truePathLinePlotter.SetVisible(selected);
        if (markerSphere.activeSelf != selected)
        {
            markerSphere.SetActive(selected);
            if (selected) UpdateMarkerAppearance();
        }
        if (!selected) return;

        int first = MessageList.FirstMessageIndexOfPlottedMessages;
        int current = MessageList.CurrentIndex;
        int last = MessageList.LastMessageIndexOfPlottedMessages;
        if (current < first || current > last) return;

        UpdateParentBody(message.Spacecraft[scIndex].GroundTrackBodyName);

        // Camera motion can move or rescale the projected body while playback is paused.
        transform.position = parentBody.position;
        var scale = parentBody.localScale;
        transform.localScale = scale;
        if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
            truePathLinePlotter.UpdateLineThickness(SpacecraftStateUtilities.GetCurrentGroundTrackLineWidth(scale.x));

        int version = MessageList.VisibleHistoryUpdateCount;
        if (NeedsRebuild(first, last, version))
        {
            RebuildTracks(message, first, last, version);
        }
        else
        {
            // Live messages can arrive in batches, even while the marker is paused on an older sample.
            while (lastPlottedIndex < last)
            {
                int index = lastPlottedIndex + 1;
                var sample = MessageList.GetMessageAtIndex(index);
                var sampleFrame = new GroundTrackFrame(sample, bodyIndex);
                var craft = sampleFrame.Spacecraft[scIndex];
                var point = sampleFrame.BodyFixedPoint(craft, surface);
                truePathLinePlotter.AppendGroundTrackPoint(index, point, craft, surface);
                lastPlottedIndex = index;
            }
            if (markerIndex == current) return;
        }

        // Derive the marker directly from its message so seeks need no second copy of the rendered history.
        var frame = new GroundTrackFrame(message, bodyIndex);
        transform.localRotation = frame.BodyRotation();
        markerSphere.transform.localPosition = frame.BodyFixedPoint(frame.Spacecraft[scIndex], surface);
        markerIndex = current;
    }

    private bool Selected(VizMessage message) => truePathLinePlotter.plotWithLineRenderers &&
        visibility.Visible(OrbitLineVisibility.Kind.TrajectoryTrack, message.Spacecraft[scIndex]);

    private void UpdateParentBody(string setting)
    {
        int selected = sc.spacecraftParentBodyIndex;
        if (!string.IsNullOrEmpty(setting))
        {
            if (setting == lastParentBodySetting) return;
            int requested = CelestialBodyStateUtilities.GetCelestialBodyIndex(setting);
            if (requested >= 0) selected = requested;
        }
        lastParentBodySetting = setting;
        if (selected == bodyIndex) return;

        bodyIndex = selected;
        parentBody = CelestialBodyStateUtilities.GetCelestialBodyObject(bodyIndex).transform;
        parentBody.TryGetComponent(out planet);
        visibleHistoryUpdateCount = -1;
    }

    private bool NeedsRebuild(int first, int last, int version)
    {
        return version != visibleHistoryUpdateCount || first != firstIndex || last < lastPlottedIndex ||
               surface != (planet ? planet.TrackSurface : null);
    }

    private struct PendingTrack
    {
        internal GroundTrackTruePath Track;
        internal Vector3[] Points;
    }

    private int CollectTracks(PendingTrack[] group, VizMessage message, int first, int last, int version)
    {
        // Partition by spacecraft index so callback order cannot change group boundaries.
        // Shrink the group for long histories, down to a single track if needed.
        int width = Mathf.Clamp(GroupVertexBudget / (last - first + 1), 1, MaxGroupSize);
        int start = scIndex / width * width;
        var spacecraft = SpacecraftStateUtilities.SpacecraftList;
        int end = Mathf.Min(start + width, spacecraft.Count);
        group[0].Track = this;
        int size = 1;
        for (int index = start; index < end; index++)
        {
            // Effectors have no orbit line. Only include initialized, visible tracks on this body.
            if (index == scIndex || index >= message.Spacecraft.Count || !spacecraft[index] ||
                !spacecraft[index].TryGetComponent<SpacecraftController>(out var controller) ||
                !controller.orbitLine || !controller.orbitLine.TryGetComponent<OsculatingOrbitLine>(out var orbit))
                continue;
            var peer = orbit.groundTrackLineTruePath;
            if (!peer || !peer.isActiveAndEnabled || peer.sc != controller || peer.scIndex != index ||
                !peer.Selected(message)) continue;

            // A controller can change parent after its track ran. Leave completed tracks and
            // isolated parent changes to their own callback so the line and marker move together.
            if (!peer.NeedsRebuild(first, last, version)) continue;
            peer.UpdateParentBody(message.Spacecraft[index].GroundTrackBodyName);
            if (peer.bodyIndex == bodyIndex) group[size++].Track = peer;
        }
        return size;
    }

    private void RebuildTracks(VizMessage message, int first, int last, int version)
    {
        var currentSurface = planet ? planet.TrackSurface : null;
        var frames = MessageList.GetGroundTrackFrames(bodyIndex, first, last, version);
        var group = ArrayPool<PendingTrack>.Shared.Rent(MaxGroupSize);
        int rented = 0;
        try
        {
            int size = CollectTracks(group, message, first, last, version);
            for (int j = 0; j < size; j++)
            {
                group[j].Points = ArrayPool<Vector3>.Shared.Rent(frames.Length);
                rented++;
                var plotter = group[j].Track.truePathLinePlotter;
                plotter.lineColors.Clear();
                plotter.colorChangeIndices.Clear();
            }

            // Messages store all spacecraft for one time step together. Visit each row once per group.
            for (int i = 0; i < frames.Length; i++)
            {
                ref readonly var frame = ref frames[i];
                for (int j = 0; j < size; j++)
                {
                    var track = group[j].Track;
                    var craft = frame.Spacecraft[track.scIndex];
                    group[j].Points[i] = frame.BodyFixedPoint(craft, currentSurface);
                    track.truePathLinePlotter.RecordLineColor(first + i, craft);
                }
            }

            for (int j = 0; j < size; j++)
            {
                var track = group[j].Track;
                track.truePathLinePlotter.PlotPointsTruePathLineRenderers(
                    group[j].Points, first, frames.Length, currentSurface);
                track.surface = currentSurface;
                track.visibleHistoryUpdateCount = version;
                track.firstIndex = first;
                track.lastPlottedIndex = last;
                // Each track updates its own transform and marker, even if playback is paused.
                track.markerIndex = -1;
            }
        }
        finally
        {
            for (int j = 0; j < rented; j++) ArrayPool<Vector3>.Shared.Return(group[j].Points);
            ArrayPool<PendingTrack>.Shared.Return(group, clearArray: true);
        }
    }

    public void ToggleTruePathGroundTrackLine(bool isOn)
    {
        truePathLinePlotter.ToggleLinePlotters(false, isOn);
        markerSphere.SetActive(isOn);
        if (isOn) UpdateMarkerAppearance();
    }

    public void UpdateMarkerAndLineRendererLineThickness(float newValue)
    {
        UpdateMarkerAppearance();
        truePathLinePlotter.UpdateLineThickness(newValue);
    }

    private void UpdateMarkerAppearance()
    {
        float scale = CelestialBodyStateUtilities.ViewIsSpacecraftLocal ? SpacecraftMarkerScale : PlanetMarkerScale;
        markerSphere.transform.localScale = (CelestialBodyStateUtilities.ViewIsLocal ? scale : HelioMarkerScale) * Vector3.one;
    }
}

/// <summary>Body state and spacecraft at one instant of the visible ground-track history.</summary>
internal readonly struct GroundTrackFrame
{
    internal readonly Google.Protobuf.Collections.RepeatedField<VizMessage.Types.Spacecraft> Spacecraft;
    private readonly double originX, originY, originZ;
    private readonly double r00, r01, r02, r10, r11, r12, r20, r21, r22;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal GroundTrackFrame(VizMessage message, int bodyIndex)
    {
        Spacecraft = message.Spacecraft;
        var body = message.CelestialBodies[bodyIndex];
        var p = body.Position;
        var r = CelestialBodyStateUtilities.BodyRotationOrIdentity(body);
        originX = p[0];
        originY = p[1];
        originZ = p[2];
        r00 = r[0];
        r01 = r[1];
        r02 = r[2];
        r10 = r[3];
        r11 = r[4];
        r12 = r[5];
        r20 = r[6];
        r21 = r[7];
        r22 = r[8];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Quaternion BodyRotation()
    {
        // The DCM rows are body axes in inertial coordinates. Unity forward is -X and up is +Z in Basilisk.
        var forward = new Vector3((float)-r01, (float)-r02, (float)r00);
        var up = new Vector3((float)r21, (float)r22, (float)-r20);
        return forward == Vector3.zero ? Quaternion.identity : Quaternion.LookRotation(forward, up);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Vector3 BodyFixedPoint(VizMessage.Types.Spacecraft craft, GroundTrackSurface surface = null)
    {
        // Keep the inertial subtraction and rotation in double precision before mapping (x, y, z) to (y, z, -x).
        var position = OrbitState.Position(craft);
        double x = position[0] - originX;
        double y = position[1] - originY;
        double z = position[2] - originZ;
        double fixedX = r00 * x + r01 * y + r02 * z;
        double fixedY = r10 * x + r11 * y + r12 * z;
        double fixedZ = r20 * x + r21 * y + r22 * z;
        var direction = new Vector3((float)fixedY, (float)fixedZ, (float)-fixedX).normalized;
        return surface != null ? surface.Project(direction) : GroundTrackSurface.SphereRadius * direction;
    }
}
