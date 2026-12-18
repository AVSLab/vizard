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

    private const float BodyOffsetFactor = 1.001f; // body radii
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
            RebuildTrack(first, last);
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

    private void RebuildTrack(int first, int last)
    {
        // Capture colors and positions together over the same range, even if another message arrives.
        int count = last - first + 1;
        var points = ArrayPool<Vector3>.Shared.Rent(count);
        try
        {
            truePathLinePlotter.lineColors.Clear();
            truePathLinePlotter.colorChangeIndices.Clear();
            for (int i = 0; i < count; i++)
            {
                var sample = MessageList.GetMessageAtIndex(first + i);
                points[i] = BodyFixedPoint(sample);
                truePathLinePlotter.RecordGroundTrackColor(first + i, sample.Spacecraft[scIndex]);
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
        var craft = message.Spacecraft[scIndex].Position;
        var body = message.CelestialBodies[bodyIndex];
        var rotation = body.Rotation;
        // Keep the inertial subtraction and rotation in double precision before mapping (x, y, z) to (y, z, -x).
        double x = craft[0] - body.Position[0];
        double y = craft[1] - body.Position[1];
        double z = craft[2] - body.Position[2];
        double fixedX = rotation[0] * x + rotation[1] * y + rotation[2] * z;
        double fixedY = rotation[3] * x + rotation[4] * y + rotation[5] * z;
        double fixedZ = rotation[6] * x + rotation[7] * y + rotation[8] * z;
        return BodyOffsetFactor * new Vector3((float)fixedY, (float)fixedZ, (float)-fixedX).normalized;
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
