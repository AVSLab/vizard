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
using Unity.Mathematics;
using UnityEngine;
using Unity.Profiling;
using VizProtobufferMessage;
/// <summary>
/// Calculates the instantaneous osculating orbit
/// ground track in the fixed frame
/// </summary>
public class GroundTrackOsculating : MonoBehaviour
{
	public GameObject markerSphere;
    private GameObject parentBody;
    private OsculatingOrbitLine oscOrbitLine;
    public int parentBodyIndex;
    private int spacecraftIndex;
    private double parentBodyMu;
    private LineRenderer groundTrackLine;
    private PlanetController planet;
    private GroundTrackSurface surface;
    private readonly float helioMarkerScale = 0.02f;
    private readonly float planetMarkerScale = 0.01f;
    private readonly float scMarkerScale = 0.005f;
    private Vector3[] groundTrackPoints = Array.Empty<Vector3>();
    private double[] timesOfFlight = Array.Empty<double>();
    private double currentTimeOfFlight;

    private int segmentsPer360 = 180;
    private int pastOrbitDegreeRange=-180;
    private int futureOrbitDegreeRange=180;
    private int fullRange;
    private int segmentCount = 180;
    private double TAincrementRad;
    
    private double3? parentAngularVelocity; // [rad/s] null until two distinct attitudes are available
    private int rateEndIndex; // Index of the second attitude sample used for parentAngularVelocity
    private int firstHeldIndex;
    private int lastHeldIndex;
    private int lastIndex;
    private int visibleHistoryUpdateCount = -1;
    private const double Deg2Rad = Math.PI / 180.0;

    private static readonly ProfilerMarker RedrawMarker = new ProfilerMarker("Vizard.RedrawOsculatingGroundTrack");
    private int lastElementRevision;
    private int lastAvailable = -1;
    private double3x3 lastAttitude;
    private Color? lastColor;
    private bool forceGroundTrackUpdate;
    

    void Awake()
    {
        groundTrackLine = GetComponent<LineRenderer>();
    }
    
    public void InitializeGroundTrackLine(int scParentBodyIndex, int scIndex, OsculatingOrbitLine ooL)
    {
	    parentBodyIndex = scParentBodyIndex;
	    spacecraftIndex = scIndex;
	    oscOrbitLine = ooL;
	    
	    SetParentBody();
	    ToggleOsculatingGroundTrackLine(ooL.Visibility.Visible(OrbitLineVisibility.Kind.OrbitTrack,
	        MessageList.CurrentMessage.Spacecraft[scIndex]));
    }

    void FixedUpdate()
    {
	    if (!groundTrackLine.enabled) return;

	    // Camera motion can reproject the body even when the simulation sample is unchanged.
	    MatchParentTransform();
    }

    private void MatchParentTransform()
    {
	    if (parentBody == null) return;
	    transform.position = parentBody.transform.position;
	    var scale = parentBody.transform.localScale;
	    transform.localScale = scale;
	    if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
	    {
		    float width = SpacecraftStateUtilities.GetCurrentGroundTrackLineWidth(scale.x);
		    if (groundTrackLine.startWidth != width) groundTrackLine.startWidth = groundTrackLine.endWidth = width;
	    }
    }

    internal void RefreshFromOrbit()
    {
	    if (!isActiveAndEnabled || oscOrbitLine == null || !groundTrackLine.enabled) return;

	    if (MessageList.InBufferLoad || MessageList.DesiredNextIndex != -1) return;

	    // Compression can replace attitude samples without changing the selected index.
	    if (visibleHistoryUpdateCount != MessageList.VisibleHistoryUpdateCount)
	    {
		    visibleHistoryUpdateCount = MessageList.VisibleHistoryUpdateCount;
		    ResetRotationHistory();
		    forceGroundTrackUpdate = true;
		    if (MessageList.TimestepsTotal < 2) ClearTrack();
	    }
	    if (MessageList.TimestepsTotal < 2) return;

	    if (segmentsPer360 != PersistentUserSettings.persistentSettingsFromLastSave.OrbitLineSegments)
	    {
		    UpdateOrbitLineSegmentCountAndGroundTrackRange();
	    }
	    if (oscOrbitLine.parentBodyIndex != parentBodyIndex ||
	        parentBody != CelestialBodyStateUtilities.GetCelestialBodyObject(parentBodyIndex))
	    {
		    parentBodyIndex = oscOrbitLine.parentBodyIndex;
		    SetParentBody();
		    MatchParentTransform();
	    }

	    var currentSurface = planet ? planet.TrackSurface : null;
	    if (surface != currentSurface)
	    {
		    surface = currentSurface;
		    forceGroundTrackUpdate = true;
	    }
	    UpdateColor();

	    // Even at the same index an arriving live sample can supply the next distinct
	    // attitude. Recheck the rate without rebuilding the arc if the rate is unchanged.
	    int available = MessageList.LastMessageIndexOfPlottedMessages;
	    var attitude = OrbitVectorMath.ReadMatrix(CelestialBodyStateUtilities.BodyRotationOrIdentity(MessageList.CurrentMessage.CelestialBodies[parentBodyIndex]));
	    bool newIndex = lastIndex != MessageList.CurrentIndex;
	    bool attitudeChanged = !lastAttitude.Equals(attitude);
	    if (attitudeChanged && !newIndex) ResetRotationHistory();
	    var previousRate = parentAngularVelocity;
	    if (newIndex || attitudeChanged || lastAvailable != available || forceGroundTrackUpdate)
	    {
		    lastIndex = MessageList.CurrentIndex;
		    lastAvailable = available;
		    lastAttitude = attitude;
		    UpdateParentAngularVelocity();
	    }

	    if (!forceGroundTrackUpdate && lastElementRevision == oscOrbitLine.ElementRevision &&
	        !attitudeChanged && Nullable.Equals(previousRate, parentAngularVelocity)) return;

	    using (RedrawMarker.Auto()) UpdateGroundTrack();
	    lastElementRevision = oscOrbitLine.ElementRevision;
	    forceGroundTrackUpdate = false;
    }

    private void UpdateGroundTrack()
    {
	    // Irregular tracks share the history's body frame. Leave spherical geometry
	    // in its original inertial axes, including the stationary-body fast path.
	    transform.localRotation = surface == null ? Quaternion.identity :
		    new GroundTrackFrame(MessageList.CurrentMessage, parentBodyIndex).BodyRotation();
	    if (!oscOrbitLine.HasOrbit)
	    {
		    ClearTrack();
		    if (pastOrbitDegreeRange <= 0 && futureOrbitDegreeRange >= 0)
		    {
			    var offset = OrbitState.Position(MessageList.CurrentMessage.Spacecraft[spacecraftIndex]) -
			                 MainCameraUtilities.ObjectPositionBSK(parentBodyIndex, false);
			    var direction = math.normalizesafe(OrbitVectorMath.TransformFromBSKCStoUnity(offset));
			    var unit = (Vector3)(float3)direction;
			    markerSphere.transform.localPosition = surface == null
				    ? GroundTrackSurface.SphereRadius * unit
				    : surface.Project(Quaternion.Inverse(transform.localRotation) * unit);
		    }
		    return;
	    }
	    if (!TrySampleOrbit(out int currentTAIndex))
	    {
		    // The requested arc lies entirely beyond the open orbit's display limits.
		    ClearTrack();
		    return;
	    }
	    ProjectGroundTrack();
	    PlotGroundTrack(currentTAIndex);
    }
    
    private void ClearTrack()
    {
	    groundTrackLine.positionCount = 0;
	    markerSphere.transform.localPosition = Vector3.zero;
    }

    private void SetParentBody()
    {
	    parentBody = CelestialBodyStateUtilities.GetCelestialBodyObject(parentBodyIndex);
	    parentBody.TryGetComponent(out planet);
	    parentBodyMu = CelestialBodyStateUtilities.GetMu(parentBody.name);
	    forceGroundTrackUpdate = true;
	    ResetRotationHistory();
    }

    private void ResetRotationHistory()
    {
	    parentAngularVelocity = null;
	    rateEndIndex = -1;
	    firstHeldIndex = lastHeldIndex = -1;
    }

    private void UpdateColor()
    {
	    Color newColor = VizardGUISettings.CreateColorFromIntArray(MessageList.CurrentGroundTrackColor(spacecraftIndex));
	    if (lastColor is { } color && color.Equals(newColor)) return;
	    lastColor = newColor;
	    groundTrackLine.startColor = newColor;
	    groundTrackLine.endColor = newColor;
    }


    // Sample into the line buffer in Basilisk coordinates, then project in place.
    // A clipped arc can be drawable without containing the current sample (index -1).
    private bool TrySampleOrbit(out int currentTAIndex)
    {
	    if (groundTrackPoints.Length != segmentCount + 1)
	    {
		    groundTrackPoints = new Vector3[segmentCount + 1];
		    // Reserve both buffers together. A later live frame may reveal rotation.
		    timesOfFlight = new double[groundTrackPoints.Length];
	    }

	    var elements = oscOrbitLine.CurrentElements;
	    var geometry = new OrbitalMotion.OrbitGeometry(elements);
	    double currentTA = elements[5];
	    bool parabolic = elements[0] == 0;
	    if (elements[0] >= 0) currentTA = OrbitalMotion.SignedAnomaly(currentTA);
	    double startTA = currentTA + pastOrbitDegreeRange * Deg2Rad;
	    double endTA = currentTA + futureOrbitDegreeRange * Deg2Rad;
	    double eccentricity = elements[1];
	    double a = elements[0];
	    currentTAIndex = -1;

	    if (a > 0)
	    {
		    //Closed orbit
		    bool currentTAWithinDegreeRange = currentTA >= startTA && currentTA <= endTA;
		    var flight = new OrbitalMotion.EllipticFlightTime(elements, parentBodyMu);
		    double cta = startTA;
		    for (int i = 0; i <= segmentCount; i++)
		    {

			    groundTrackPoints[i] = PositionMeters(geometry, cta);
			    if ((currentTAWithinDegreeRange)&&(Math.Abs(cta - currentTA) < 0.001))
			    {
				    currentTAIndex = i;
			    }

			    if (parentAngularVelocity != null)
			    {
				    //Calculate time of flight (this is set up to work for multiple orbits)
				    timesOfFlight[i] = flight.Elapsed(cta);
			    }

			    cta += TAincrementRad;
			    if (cta > endTA)
			    {
				    cta = endTA;
			    }
		    }
		    if (parentAngularVelocity != null)
		    {
			    currentTimeOfFlight = currentTAIndex >= 0
				    ? timesOfFlight[currentTAIndex]
				    : 0;
		    }
	    }
	    else
	    {
		    // Stay inside the asymptotes. Only the clipped interval can contain the marker.
		    double limit = OrbitalMotion.OpenOrbitLimit(parabolic ? 1 : eccentricity, currentTA); // [rad]
		    startTA = Math.Max(startTA, -limit);
		    endTA = Math.Min(endTA, limit);
		    if (startTA > endTA) return false;

		    double timeScale = parabolic
			    ? OrbitalMotion.ParabolicTimeScale(elements[8], parentBodyMu)
			    : Math.Sqrt(-a * a * a / parentBodyMu); // [s]
		    double step = (endTA - startTA) / segmentCount; // [rad]
		    currentTAIndex = OpenOrbitCurrentIndex(startTA, currentTA, endTA);
		    for (int i = 0; i <= segmentCount; i++)
		    {
			    // Snapping the current sample must not shift the rest of the arc.
			    double cta = i == segmentCount ? endTA : startTA + i * step;
			    if (i == currentTAIndex) cta = currentTA;
			    groundTrackPoints[i] = PositionMeters(geometry, cta);
			    if (parentAngularVelocity != null)
			    {
				    timesOfFlight[i] = timeScale * geometry.OpenOrbitMean(cta);
			    }
		    }
		    if (parentAngularVelocity != null)
		    {
			    currentTimeOfFlight = currentTAIndex >= 0
				    ? timesOfFlight[currentTAIndex]
				    : timeScale * geometry.OpenOrbitMean(currentTA);
		    }
	    }
	    return true;
    }

    private static Vector3 PositionMeters(in OrbitalMotion.OrbitGeometry geometry, double anomaly)
    {
	    var position = geometry.Position(anomaly); // [km] Basilisk axes
	    const double metersPerKm = 1000.0; // [m/km]
	    return new Vector3((float)(position.x * metersPerKm), (float)(position.y * metersPerKm),
		    (float)(position.z * metersPerKm));
    }

    private int OpenOrbitCurrentIndex(double startTA, double currentTA, double endTA)
    {
	    if (currentTA < startTA || currentTA > endTA) return -1;
	    if (currentTA == startTA) return 0;
	    if (currentTA == endTA) return segmentCount;

	    // A range spanning the current anomaly has at least one segment on each side.
	    double fraction = (currentTA - startTA) / (endTA - startTA);
	    return Mathf.Clamp((int)Math.Round(fraction * segmentCount), 1, segmentCount - 1);
    }

    private bool SameParentRotation(VizMessage a, VizMessage b)
    {
	    var first = CelestialBodyStateUtilities.BodyRotationOrIdentity(a.CelestialBodies[parentBodyIndex]);
	    var second = CelestialBodyStateUtilities.BodyRotationOrIdentity(b.CelestialBodies[parentBodyIndex]);
	    for (int i = 0; i < 9; i++)
	    {
		    if (Math.Abs(first[i] - second[i]) > OrbitVectorMath.EPS) return false;
	    }
	    return true;
    }

    // History can contain several simulations. Never measure rotation across a
    // clock or frame counter reset, even when the boundary attitudes are identical.
    private static bool AdvancesTime(int index, VizMessage before, VizMessage after) =>
        !MessageList.IsRunStart(index) && before?.CurrentTime != null && after?.CurrentTime != null &&
        after.CurrentTime.SimTimeElapsed > before.CurrentTime.SimTimeElapsed;

    private int FirstIndexOfAttitude(int index, int first)
    {
	    VizMessage sample = MessageList.GetMessageAtIndex(index);
	    if (sample == null) return index;
	    while (index > first)
	    {
		    VizMessage earlier = MessageList.GetMessageAtIndex(index - 1);
		    if (!AdvancesTime(index, earlier, MessageList.GetMessageAtIndex(index)) ||
		        !SameParentRotation(earlier, sample)) break;
		    --index;
		    // Reuse a known run of identical attitudes when live playback skips frames.
		    if (index == lastHeldIndex) index = Math.Max(first, firstHeldIndex);
	    }
	    return index;
    }

    private void UpdateParentAngularVelocity()
    {
	    int first = MessageList.FirstMessageIndexOfPlottedMessages;
	    int last = Math.Min(MessageList.LastMessageIndexOfPlottedMessages, MessageList.TimestepsTotal - 1);
	    if (first >= last || lastIndex < first || lastIndex > last) return;

	    // Prefer the next update in playback and the preceding pair at the live edge.
	    // Cache the span of repeated samples so stationary bodies only need one scan.
	    int start = lastIndex;
	    if (start == last && AdvancesTime(start, MessageList.GetMessageAtIndex(start - 1), MessageList.CurrentMessage))
		    --start;
	    if (start < firstHeldIndex || start > lastHeldIndex)
	    {
		    firstHeldIndex = FirstIndexOfAttitude(start, first);
		    lastHeldIndex = start;
	    }

	    int fromIndex = Math.Max(first, firstHeldIndex);
	    VizMessage from = MessageList.GetMessageAtIndex(fromIndex);
	    if (from == null) return;
	    while (lastHeldIndex < last)
	    {
		    VizMessage next = MessageList.GetMessageAtIndex(lastHeldIndex + 1);
		    if (!AdvancesTime(lastHeldIndex + 1, MessageList.GetMessageAtIndex(lastHeldIndex), next)) break;
		    if (!SameParentRotation(from, next))
		    {
			    EstimateParentRate(from, next, lastHeldIndex + 1);
			    return;
		    }
		    lastHeldIndex++;
	    }

	    // A redraw can skip the update that began this hold. Reuse the cached rate
	    // only if it was measured up to that update, including after a parent change.
	    if (fromIndex == first || !AdvancesTime(fromIndex, MessageList.GetMessageAtIndex(fromIndex - 1), from))
	    {
		    parentAngularVelocity = null;
		    rateEndIndex = -1;
	    }
	    else if (rateEndIndex != fromIndex)
	    {
		    int previous = FirstIndexOfAttitude(fromIndex - 1, first);
		    VizMessage earlier = MessageList.GetMessageAtIndex(previous);
		    if (earlier != null) EstimateParentRate(earlier, from, fromIndex);
	    }
    }

    private void EstimateParentRate(VizMessage from, VizMessage to, int toIndex)
    {
	    double dt = (to.CurrentTime.SimTimeElapsed - from.CurrentTime.SimTimeElapsed) * 1e-9; // [s]
	    if (dt <= 0) return;
	    var before = OrbitVectorMath.ReadMatrix(CelestialBodyStateUtilities.BodyRotationOrIdentity(from.CelestialBodies[parentBodyIndex]));
	    var after = OrbitVectorMath.ReadMatrix(CelestialBodyStateUtilities.BodyRotationOrIdentity(to.CelestialBodies[parentBodyIndex]));
	    var delta = math.mul(after, math.transpose(before));
	    var rate = OrbitalMotion.DCM2PRV(delta) * (1 / dt);
	    if (!double.IsFinite(math.length(rate))) return;
	    parentAngularVelocity = rate;
	    rateEndIndex = toIndex;
    }

    private void ProjectGroundTrack()
    {
	    if (parentAngularVelocity is double3 rate)
	    {
		    double speed = math.length(rate); // [rad/s]
		    var axis = speed > 0 ? rate / speed : double3.zero;
		    // Keep the attitude columns and spin axis fixed for the whole arc.
		    // Scalar components avoid per-vertex matrix products in the Mono player.
		    var x = lastAttitude.c0;
		    var y = lastAttitude.c1;
		    var z = lastAttitude.c2;
		    for (int i = 0; i < groundTrackPoints.Length; i++)
		    {
			    var point = groundTrackPoints[i];
			    double bx = x.x * point.x + y.x * point.y + z.x * point.z;
			    double by = x.y * point.x + y.y * point.y + z.y * point.z;
			    double bz = x.z * point.x + y.z * point.y + z.z * point.z;

			    // The signed time offset reverses the rotation for past positions.
			    double angle = speed * (timesOfFlight[i] - currentTimeOfFlight); // [rad]
			    double c = Math.Cos(angle);
			    double s = Math.Sin(angle);
			    // Passive Rodrigues rotation in body axes uses position cross axis.
			    double parallel = (bx * axis.x + by * axis.y + bz * axis.z) * (1 - c);
			    double rx = bx * c + (by * axis.z - bz * axis.y) * s + axis.x * parallel;
			    double ry = by * c + (bz * axis.x - bx * axis.z) * s + axis.y * parallel;
			    double rz = bz * c + (bx * axis.y - by * axis.x) * s + axis.z * parallel;

			    if (surface != null)
			    {
				    // The spin correction already put this sample in body-fixed axes.
				    groundTrackPoints[i] = surface.Project(new Vector3((float)ry, (float)rz, (float)-rx).normalized);
				    continue;
			    }
			    // Return through the transpose of the current attitude, in Unity axes.
			    var position = new Vector3(
				    (float)(y.x * rx + y.y * ry + y.z * rz),
				    (float)(z.x * rx + z.y * ry + z.z * rz),
				    (float)-(x.x * rx + x.y * ry + x.z * rz));
			    groundTrackPoints[i] = GroundTrackSurface.SphereRadius * position.normalized;
		    }
	    }
	    else
	    {
		    var toBody = surface == null ? Quaternion.identity : Quaternion.Inverse(transform.localRotation);
		    for (int i = 0; i < groundTrackPoints.Length; i++)
		    {
			    var point = groundTrackPoints[i];
			    var unit = new Vector3(point.y, point.z, -point.x).normalized;
			    groundTrackPoints[i] = surface == null ? GroundTrackSurface.SphereRadius * unit :
				    surface.Project(toBody * unit);
		    }
	    }
    }

    private void PlotGroundTrack(int currentTAIndex)
    {
	    markerSphere.transform.localPosition = currentTAIndex >= 0 ? groundTrackPoints[currentTAIndex] : Vector3.zero;
	    if (surface != null) surface.Draw(groundTrackLine, groundTrackPoints, 0, groundTrackPoints.Length);
	    else groundTrackLine.SetPositionRange(groundTrackPoints, 0, groundTrackPoints.Length);
    }

    public void UpdateOrbitLineSegmentCountAndGroundTrackRange()
    {
	    var previous = (segmentsPer360, pastOrbitDegreeRange, futureOrbitDegreeRange);
	    segmentsPer360 = PersistentUserSettings.persistentSettingsFromLastSave.OrbitLineSegments;
	    if (PersistentUserSettings.persistentSettingsFromLastSave.OsculatingGroundTrackRange.Count >= 2)
	    {
		    pastOrbitDegreeRange = PersistentUserSettings.persistentSettingsFromLastSave.OsculatingGroundTrackRange[0];
		    futureOrbitDegreeRange = PersistentUserSettings.persistentSettingsFromLastSave.OsculatingGroundTrackRange[1];
	    }
	    else
	    {
		    pastOrbitDegreeRange = -PersistentUserSettings.persistentSettingsFromLastSave.RelativeOrbitRange;
		    futureOrbitDegreeRange = PersistentUserSettings.persistentSettingsFromLastSave.RelativeOrbitRange;
	    }

	    if ((pastOrbitDegreeRange>=0)||(futureOrbitDegreeRange<=0))
	    {
		    
		    fullRange = futureOrbitDegreeRange - pastOrbitDegreeRange;
		    segmentCount = Mathf.CeilToInt(fullRange / 360.0f * segmentsPer360);
		    TAincrementRad = fullRange * Deg2Rad / segmentCount;
	    }
	    else
	    {
		    int pastAbsoluteDegreeRange = Mathf.Abs(pastOrbitDegreeRange);
		    int pastSegmentCount = Mathf.CeilToInt( pastAbsoluteDegreeRange/ 360.0f * segmentsPer360);
		    TAincrementRad = pastAbsoluteDegreeRange * Deg2Rad / pastSegmentCount;
		    double futureSegments = futureOrbitDegreeRange * Deg2Rad / TAincrementRad;
		    int futureSegmentCount = Mathf.CeilToInt( (float) futureSegments);
		    segmentCount = pastSegmentCount + futureSegmentCount;
	    }

	    if (previous != (segmentsPer360, pastOrbitDegreeRange, futureOrbitDegreeRange))
		    forceGroundTrackUpdate = true;
    }
    

	internal void SetVisible(bool visible)
	{
		if (groundTrackLine.enabled != visible) ToggleOsculatingGroundTrackLine(visible);
	}

	public void ToggleOsculatingGroundTrackLine(bool isOn)
	{
		if (isOn)
		{
			// The track may have been hidden during the last camera move.
			MatchParentTransform();
			UpdateOrbitLineSegmentCountAndGroundTrackRange();
			UpdateMarkerAndLineRendererLineThickness(SpacecraftStateUtilities.GetCurrentGroundTrackLineWidth(transform.localScale.x));
		}
		groundTrackLine.enabled = isOn;
		markerSphere.SetActive(isOn);
	}

	public void UpdateMarkerAndLineRendererLineThickness(float newValue)
	{
		markerSphere.transform.localScale = (CelestialBodyStateUtilities.ViewIsLocal?(CelestialBodyStateUtilities.ViewIsSpacecraftLocal?scMarkerScale:planetMarkerScale):helioMarkerScale)*Vector3.one;
		groundTrackLine.startWidth = newValue;
		groundTrackLine.endWidth = newValue;
	}
}
