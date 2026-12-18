using System.Buffers;
using UnityEngine;
using VizProtobufferMessage;

/// <summary>Draws the spacecraft history in the selected celestial body's fixed frame.</summary>
public class GroundTrackTruePath : MonoBehaviour
{
    public GameObject markerSphere;
    private TruePathLinePlotter truePathLinePlotter;
    private SpacecraftController sc;
    private int scIndex;
    private int bodyIndex = -1;
    private string lastParentBodySetting;
    private Transform parentBody;
    private int visibleHistoryUpdateCount = -1;
    private int firstIndex;
    private int lastPlottedIndex = -1;
    private int markerIndex = -1;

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
        sc = SpacecraftStateUtilities.GetSpacecraftObject(scIndex).GetComponent<SpacecraftController>();
        truePathLinePlotter.InitializeDrawTruePathLine();
    }

    private void FixedUpdate()
    {
        if (!VizardGUISettings.TruePathGroundTrackOn || !truePathLinePlotter.plotWithLineRenderers ||
            MessageList.InBufferLoad || MessageList.DesiredNextIndex != -1) return;

        int first = MessageList.FirstMessageIndexOfPlottedMessages;
        int current = MessageList.CurrentIndex;
        int last = MessageList.LastMessageIndexOfPlottedMessages;
        if (current < first || current > last) return;

        var message = MessageList.CurrentMessage;
        UpdateParentBody(message.Spacecraft[scIndex].GroundTrackBodyName);

        // Camera motion can move or rescale the projected body while playback is paused.
        transform.position = parentBody.position;
        transform.localScale = parentBody.localScale;

        int version = MessageList.VisibleHistoryUpdateCount;
        if (version != visibleHistoryUpdateCount || first != firstIndex || last < lastPlottedIndex)
        {
            RebuildTrack(first, last, version);
            visibleHistoryUpdateCount = version;
            firstIndex = first;
            lastPlottedIndex = last;
        }
        else
        {
            // Live messages can arrive in batches, even while the marker is paused on an older sample.
            while (lastPlottedIndex < last)
            {
                int index = lastPlottedIndex + 1;
                var sample = MessageList.GetMessageAtIndex(index);
                truePathLinePlotter.AppendGroundTrackPoint(index, BodyFixedPoint(sample), sample.Spacecraft[scIndex]);
                lastPlottedIndex = index;
            }
            if (markerIndex == current) return;
        }

        // Derive the marker directly from its message so seeks need no second copy of the rendered history.
        transform.localRotation = BodyRotation(message.CelestialBodies[bodyIndex]);
        markerSphere.transform.localPosition = BodyFixedPoint(message);
        markerIndex = current;
    }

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
        visibleHistoryUpdateCount = -1;
    }

    private void RebuildTrack(int first, int last, int version)
    {
        // Capture colors and positions together over the same range, even if another message arrives.
        var frames = MessageList.GetGroundTrackFrames(bodyIndex, first, last, version);
        int count = frames.Length;
        var points = ArrayPool<Vector3>.Shared.Rent(count);
        try
        {
            truePathLinePlotter.lineColors.Clear();
            truePathLinePlotter.colorChangeIndices.Clear();
            for (int i = 0; i < count; i++)
            {
                ref readonly var frame = ref frames[i];
                var craft = frame.Spacecraft[scIndex];
                points[i] = frame.BodyFixedPoint(craft);
                truePathLinePlotter.RecordGroundTrackColor(first + i, craft);
            }
            truePathLinePlotter.PlotPointsTruePathLineRenderers(points, first, count);
        }
        finally
        {
            ArrayPool<Vector3>.Shared.Return(points);
        }
    }

    private Vector3 BodyFixedPoint(VizMessage message)
    {
        var frame = new GroundTrackFrame(message, bodyIndex);
        return frame.BodyFixedPoint(frame.Spacecraft[scIndex]);
    }

    private static Quaternion BodyRotation(VizMessage.Types.CelestialBody body)
    {
        // The DCM rows are body axes in inertial coordinates. Unity forward is -X and up is +Z in Basilisk.
        var r = body.Rotation;
        var forward = new Vector3((float)-r[1], (float)-r[2], (float)r[0]);
        var up = new Vector3((float)r[7], (float)r[8], (float)-r[6]);
        return forward == Vector3.zero ? Quaternion.identity : Quaternion.LookRotation(forward, up);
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
    private const float BodyOffsetFactor = 1.001f; // body radii
    internal readonly Google.Protobuf.Collections.RepeatedField<VizMessage.Types.Spacecraft> Spacecraft;
    private readonly double originX, originY, originZ;
    private readonly double r00, r01, r02, r10, r11, r12, r20, r21, r22;

    internal GroundTrackFrame(VizMessage message, int bodyIndex)
    {
        Spacecraft = message.Spacecraft;
        var body = message.CelestialBodies[bodyIndex];
        var p = body.Position;
        var r = body.Rotation;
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

    internal Vector3 BodyFixedPoint(VizMessage.Types.Spacecraft craft)
    {
        // Keep the inertial subtraction and rotation in double precision before mapping (x, y, z) to (y, z, -x).
        var position = craft.Position;
        double x = position[0] - originX;
        double y = position[1] - originY;
        double z = position[2] - originZ;
        double fixedX = r00 * x + r01 * y + r02 * z;
        double fixedY = r10 * x + r11 * y + r12 * z;
        double fixedZ = r20 * x + r21 * y + r22 * z;
        return BodyOffsetFactor * new Vector3((float)fixedY, (float)fixedZ, (float)-fixedX).normalized;
    }
}
