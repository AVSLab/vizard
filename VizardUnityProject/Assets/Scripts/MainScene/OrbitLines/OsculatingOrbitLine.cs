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

using UnityEngine;
using Unity.Mathematics;
using Unity.Profiling;
/// <summary>
/// Calculates the instantaneous osculating orbit line for a scenario object
/// </summary>
public class OsculatingOrbitLine : MonoBehaviour
{
	public int bodyIndex;
	public int parentBodyIndex=0;
	public double parentBodyMu=1000000;
	public bool isSpacecraft;
	public bool updatePrimaryBody = false;
	
	private int segmentsPer360;
	private float pastOrbitDegreeRangeRadians=-Mathf.PI;
	private float futureOrbitDegreeRangeRadians=Mathf.PI;
	private float fullRange=2*Mathf.PI;
	private int segmentCount = 180;
	private int pastSegmentCount = 90;
	private double TAincrementRad;
	private bool currentTAInsideRange = true;
	
	private double currentScale = 1;
	// The ground track reads the deputy's elements. The chief must never overwrite them.
	private readonly double[] OE = new double[10];
	private readonly OsculatingOrbitSampler sampler = new OsculatingOrbitSampler();
	private Vector3[] relativePoints = System.Array.Empty<Vector3>();
	private GravityParameter bodyGravity;

	// Replaced live messages can have the same index. Compare physical inputs instead.
	private (int parent, double mu, double3 position, double3 velocity)? elementState;
	internal int ElementRevision { get; private set; }
	private static readonly ProfilerMarker ElementsMarker = new ProfilerMarker("Vizard.OsculatingElements");
	private static readonly ProfilerMarker RedrawMarker = new ProfilerMarker("Vizard.RedrawOsculatingOrbit");
	private static readonly ProfilerMarker DeputyMarker = new ProfilerMarker("Vizard.PropagateDeputyOrbit");

	private (int elements, int? chief, int segments, float start, float end) lastSampling;
	private double3 lastOrigin;
	private double lastScale;
	private OrbitLineProjection.DepthProjection lastDepth;
	private double3[] relativeOffsets = System.Array.Empty<double3>(); // [km]
	private int lastSplit;
	private Color lastColor;
	private bool lastUseRenderer;

	// All deputies draw on the main thread and share one chief and sampling range.
	// Keep only the most recent trajectory, independent of the camera and deputy.
	private static ChiefOrbit sharedChief = new ChiefOrbit();
	// Increment only when the shared samples change, including the first draw after a reset.
	private static int chiefRevision;
	private static readonly ProfilerMarker PropagateChiefMarker = new ProfilerMarker("Vizard.PropagateChiefOrbit");

	private sealed class ChiefOrbit
	{
		public GravityParameter gravity;
		public readonly double[] elements = new double[10];
		public ChiefSample[] samples = System.Array.Empty<ChiefSample>();
		public double3x3 initialToInertial;
		public (int chief, int parent, double mu, double3 position, double3 velocity, bool hill)? state;
		public (int count, int split, float start, float end, double step, bool includesCurrent) sampling;
	}

	private readonly struct ChiefSample
	{
		public readonly double deltaT; // [s]
		public readonly double3 position; // [km]
		public readonly double3x3 frame;

		public ChiefSample(double deltaT, in OrbitalMotion.OrbitGeometry geometry, double anomaly, double mu, bool hill)
		{
			this.deltaT = deltaT;
			geometry.State(anomaly, mu, out position, out var velocity);
			frame = OrbitVectorMath.RelativeFrame(position, velocity, hill);
		}
	}

	internal static void ResetChiefOrbit()
	{
		sharedChief = new ChiefOrbit();
	}

	// Reading Unity's object name allocates a string. Gravity is fixed for a scene
	// body, but the selected parent can change as the spacecraft moves.
	private struct GravityParameter
	{
		private GameObject body;
		private double mu; // [km^3/s^2]

		public double ForParent(int index)
		{
			var parent = CelestialBodyStateUtilities.CelestialBodiesList[index];
			if (parent != body)
			{
				body = parent;
				mu = CelestialBodyStateUtilities.GetMu(parent.name);
			}
			return mu;
		}
	}

	private const double PI = System.Math.PI;

	private bool drawThisOrbitLine = true;
	private bool plotRelativeOrbitLine = false;
	
	public OsculatingOrbitLinePlotter osculatingOrbitLinePlotter;
	public TruePathOrbitLine truePathOrbitLine;
	public GroundTrackOsculating groundTrackOsculating;
	public GroundTrackTruePath groundTrackLineTruePath;

	public void InitializeOrbitLine(GameObject body, int BodyIndex, bool bodyIsSpacecraft){//string name, string parentName, bool bodyIsSpacecraft, bool bodyIsMoon, bool updateParentBody){
		isSpacecraft = bodyIsSpacecraft;
		gameObject.name = body.name+"OrbitLine";
		bodyIndex = BodyIndex;
		updatePrimaryBody = (isSpacecraft) || (body.GetComponent<PlanetController>().updateParentBody);
		parentBodyIndex = updatePrimaryBody
			? OrbitVectorMath.PrimaryBodies(bodyIndex, isSpacecraft).primary
			: body.GetComponent<PlanetController>().parentBodyIndex;

		if (isSpacecraft)
		{
			truePathOrbitLine.InitializeTruePathLine(body, bodyIndex);
			groundTrackOsculating.InitializeGroundTrackLine(parentBodyIndex, bodyIndex, this);
			groundTrackLineTruePath.InitializeTruePathGroundTrack(bodyIndex);
		}
		else
		{
			//Remove orbit line prefab components that are not used by celestial bodies
			Destroy(truePathOrbitLine.transform.gameObject);
			Destroy(groundTrackOsculating.gameObject);
			Destroy(groundTrackLineTruePath.gameObject);
		}
		
		parentBodyMu = bodyGravity.ForParent(parentBodyIndex);
		
		UpdateOrbitLineSegmentCountAndOrbitRange();
	}

	void Update () {
		bool showOrbits = VizardGUISettings.OsculatingOrbitLinesVisible &&
		                  (osculatingOrbitLinePlotter.plotWithLineRenderer || osculatingOrbitLinePlotter.plotWithOpenGL);
		if (showOrbits || VizardGUISettings.OsculatingGroundTrackOn)
		{
			CalculateOrbitalElements();
			// Playback can advance during FixedUpdate. The parent and orbital elements
			// are now both current, even when the orbit line itself is hidden.
			if (isSpacecraft && VizardGUISettings.OsculatingGroundTrackOn)
			{
				groundTrackOsculating.RefreshFromOrbit();
			}
		}
		drawThisOrbitLine = false;
		if (showOrbits)
		{
			SetOrbitLineVisibility();
			if (isSpacecraft)
			{
				Color newLineColor = SpacecraftStateUtilities.GetOscOrbitColor(bodyIndex);
				if (newLineColor != Color.black)
				{
					osculatingOrbitLinePlotter.lineColor = newLineColor;
				}
			}
		}

		// Keep a visible plotter enabled across frames. Toggling it every update
		// reconfigures both renderers and their materials even when nothing changed.
		if (osculatingOrbitLinePlotter.enabled != drawThisOrbitLine)
			osculatingOrbitLinePlotter.enabled = drawThisOrbitLine;
		if (!drawThisOrbitLine) return;

		DrawOrbit();
	}

	private void DrawOrbit()
	{
		int? chief = null;
		if (plotRelativeOrbitLine)
		{
			CalculateChiefSpacecraftPositionsAndVelocities();
			chief = chiefRevision;
		}

		// A hidden orbit can miss several element updates while its ground track stays visible.
		var sampling = (ElementRevision, chief, segmentCount, pastOrbitDegreeRangeRadians,
			futureOrbitDegreeRangeRadians);
		bool resample = lastSampling != sampling;
		double unitsPerKm = 1000.0 / currentScale;
		var origin = OrbitLineProjection.ProjectOrigin(parentBodyIndex, OrbitOrigin(), ref unitsPerKm);
		var depth = OrbitLineProjection.GetDepthProjection(parentBodyIndex);
		Camera camera = CelestialBodyStateUtilities.ViewIsSpacecraftLocal ? MainCameraUtilities.MainCamera : null;
		bool redraw = resample || !lastOrigin.Equals(origin) || lastScale != unitsPerKm ||
		              !lastDepth.Matches(depth) || (!plotRelativeOrbitLine && !sampler.MatchesView(camera));
		var plotter = osculatingOrbitLinePlotter;
		if (!redraw && lastColor.Equals(plotter.lineColor) && lastUseRenderer == plotter.plotWithLineRenderer) return;

		if (redraw)
		{
			using (RedrawMarker.Auto())
			{
				lastSplit = plotRelativeOrbitLine
					? ProjectDeputyOrbit(origin, unitsPerKm, resample)
					: sampler.Sample(OE, origin, unitsPerKm, pastOrbitDegreeRangeRadians,
						futureOrbitDegreeRangeRadians, segmentCount, camera, reuseSamples: !resample);
				OrbitLineProjection.ProjectDistantVertices(depth, Vertices, PointCount);
			}
			lastSampling = sampling;
			lastOrigin = origin;
			lastScale = unitsPerKm;
			lastDepth = depth;
		}

		// Switching back from GL-only mode needs an upload even if the vertices did not change.
		plotter.PlotLine(Vertices, lastSplit, PointCount);
		lastColor = plotter.lineColor;
		lastUseRenderer = plotter.plotWithLineRenderer;
	}

	private Vector3[] Vertices => plotRelativeOrbitLine ? relativePoints : sampler.Vertices;
	private int PointCount => plotRelativeOrbitLine ? relativePoints.Length : sampler.PointCount;

	private void SetOrbitLineVisibility(){
		if (isSpacecraft)
		{
			drawThisOrbitLine = true;
			plotRelativeOrbitLine = VizardGUISettings.SpacecraftRelativeOsculatingOrbits;
			if((plotRelativeOrbitLine)&&(VizardGUISettings.ChiefSpacecraftIndex == bodyIndex))
			{
				drawThisOrbitLine = false;
			}
		}else{ // it's a celestial body (not sun, because no orbit line for sun)
			plotRelativeOrbitLine = false;
			if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal){
				drawThisOrbitLine = false;
			}else{
				if (!CelestialBodyStateUtilities.ViewIsLocal){ //draw everybody's orbit line if in solar system view
					drawThisOrbitLine = true;
				}else{
					drawThisOrbitLine = false;
					//check to see if camera target's parent body and my parent body are the same: if yes, show my orbit line
					if (MainCameraUtilities.CameraTarget.CompareTag("Spacecraft"))
					{
						if (MainCameraUtilities.CameraTarget.GetComponent<SpacecraftController> ().spacecraftParentBodyIndex == parentBodyIndex) { //local moon(s) turned on
							drawThisOrbitLine = true;
						}
					} else {
						if (MainCameraUtilities.CameraTarget.GetComponent<PlanetController> ().planetIndex == parentBodyIndex) {
							drawThisOrbitLine = true;
						}
					}
				}
			}
		}
	}

	void CalculateOrbitalElements()
	{
		currentScale = CelestialBodyStateUtilities.GetCurrentScale ();
		if (CelestialBodyStateUtilities.ViewIsSpacecraftLocal)
		{
			currentScale = 1f/currentScale;
		}

		if (isSpacecraft || updatePrimaryBody)
		{
			parentBodyIndex = OrbitVectorMath.PrimaryBodies(bodyIndex, isSpacecraft).primary;
			if (isSpacecraft) parentBodyMu = bodyGravity.ForParent(parentBodyIndex);
		}

		RelativeState(bodyIndex, isSpacecraft, parentBodyIndex, out var position, out var velocity);
		if (elementState is { } state && state.parent == parentBodyIndex && state.mu == parentBodyMu &&
		    state.position.Equals(position) && state.velocity.Equals(velocity)) return;

		using (ElementsMarker.Auto()) OrbitalMotion.WriteElements(parentBodyMu, position, velocity, OE);
		elementState = (parentBodyIndex, parentBodyMu, position, velocity);
		ElementRevision++;
	}

	private static void RelativeState(int index, bool spacecraft, int parentIndex,
		out double3 position, out double3 velocity)
	{
		// Subtract in Basilisk axes before converting metres to kilometres.
		var message = MessageList.CurrentMessage;
		var v = spacecraft ? message.Spacecraft[index].Velocity : message.CelestialBodies[index].Velocity;
		var parentV = message.CelestialBodies[parentIndex].Velocity;
		position = (MainCameraUtilities.ObjectPositionBSK(index, spacecraft)
			- MainCameraUtilities.ObjectPositionBSK(parentIndex, false)) / 1000.0;
		velocity = new double3(v[0] - parentV[0], v[1] - parentV[1], v[2] - parentV[2]) / 1000.0;
	}

	private double3 OrbitOrigin()
	{
		if (plotRelativeOrbitLine)
			return MainCameraUtilities.ScaledObjectOffset(VizardGUISettings.ChiefSpacecraftIndex, true);
		if (CelestialBodyStateUtilities.ViewIsLocal)
			return MainCameraUtilities.ScaledObjectOffset(parentBodyIndex, false);

		var p = MainCameraUtilities.ObjectPositionBSK(parentBodyIndex, false);
		return new double3(p.y, p.z, -p.x) * (1.0 / currentScale);
	}

	public bool CalculateChiefSpacecraftPositionsAndVelocities()
	{
		int chiefIndex = VizardGUISettings.ChiefSpacecraftIndex;
		int parent = OrbitVectorMath.PrimaryBodies(chiefIndex, true).primary;
		double mu = sharedChief.gravity.ForParent(parent);
		RelativeState(chiefIndex, true, parent, out var position, out var velocity);
		bool hill = VizardGUISettings.SpacecraftRelativeOrbitMode == 1;

		// A live buffer can replace the state at an unchanged playback index.
		// Match the physical inputs exactly, including the parent's motion and gravity.
		var sampling = (segmentCount, pastSegmentCount, pastOrbitDegreeRangeRadians,
			futureOrbitDegreeRangeRadians, TAincrementRad, currentTAInsideRange);
		if (sharedChief.state is { } state && state.chief == chiefIndex && state.parent == parent
			&& state.mu == mu && state.hill == hill && state.position.Equals(position)
			&& state.velocity.Equals(velocity) && sharedChief.sampling == sampling)
		{
			return true;
		}

		// Publish the key only after every sample has been overwritten successfully.
		sharedChief.state = null;
		using (PropagateChiefMarker.Auto())
		{
			OrbitalMotion.WriteElements(mu, position, velocity, sharedChief.elements);
			sharedChief.initialToInertial = math.transpose(OrbitVectorMath.RelativeFrame(position, velocity, hill));
			if (sharedChief.samples.Length != segmentCount + 1)
			{
				sharedChief.samples = new ChiefSample[segmentCount + 1];
			}
			PropagateChiefOrbit(mu, hill);
		}
		chiefRevision++;
		sharedChief.sampling = sampling;
		sharedChief.state = (chiefIndex, parent, mu, position, velocity, hill);
		return true;
	}

	private void PropagateChiefOrbit(double chiefParentBodyMu, bool hill)
	{
		var chiefElem = sharedChief.elements;
		var geometry = new OrbitalMotion.OrbitGeometry(chiefElem);
		double currentTA = chiefElem[5];
		double eccentricity = chiefElem[1];

		//Check for ellipticity
		if (1/chiefElem[0]>0){ //Elliptic chief orbit
			double aCubedOverMuSqrtd = System.Math.Sqrt(chiefElem[0]*chiefElem[0]*chiefElem[0]/chiefParentBodyMu);
			double eccentricAnomT0 = OrbitalMotion.CalculateEccentricAnomaly(currentTA, eccentricity);
			double meanAnomT0 = eccentricAnomT0 - eccentricity*System.Math.Sin(eccentricAnomT0);
			double totalPeriod= 2*PI*aCubedOverMuSqrtd;
			//Calculate time of flight, parent position, parent velocity
			double CTA = currentTA + pastOrbitDegreeRangeRadians;
			for (int i = 0; i <= segmentCount; i++)
			{
				if ((currentTAInsideRange)&&(i==pastSegmentCount))
				{
					CTA = currentTA;
				}
				double currentTACalc = CTA;
				int addLoop = 0;
				while (System.Math.Abs(currentTACalc) > 2.0 * PI)
				{
					currentTACalc -= System.Math.Sign(CTA) * 2.0 * PI;
					addLoop += System.Math.Sign(CTA)*1;
				}
				double eccentricAnom = OrbitalMotion
					.CalculateEccentricAnomaly(currentTACalc, eccentricity);
				double meanAnom = eccentricAnom - eccentricity * System.Math.Sin(eccentricAnom);

				double deltaT = aCubedOverMuSqrtd * (meanAnom - meanAnomT0) + addLoop * totalPeriod;

				sharedChief.samples[i] = new ChiefSample(deltaT, geometry, CTA, chiefParentBodyMu, hill);
				CTA += TAincrementRad;
			}
		}
		else
		{
			// hyperbolic orbit
			double aCubedOverMuSqrtd =
				System.Math.Sqrt(-chiefElem[0] * chiefElem[0] * chiefElem[0] / chiefParentBodyMu);

			double minTALimit = -0.9 * PI + System.Math.Acos((1.0 / eccentricity)); //radians
			if (minTALimit < currentTA + pastOrbitDegreeRangeRadians)
			{
				minTALimit = currentTA + pastOrbitDegreeRangeRadians;
			}

			double maxTALimit = 0.9 * (PI - System.Math.Acos(1 / eccentricity));
			if (maxTALimit > currentTA + futureOrbitDegreeRangeRadians)
			{
				maxTALimit = currentTA + futureOrbitDegreeRangeRadians;
			}

			double Hp90 = OrbitalMotion.CalculateHyperbolicAnomaly(maxTALimit, eccentricity);
			double H0 = OrbitalMotion.CalculateHyperbolicAnomaly(currentTA, eccentricity);
			double Hm90 = OrbitalMotion.CalculateHyperbolicAnomaly(minTALimit, eccentricity);

			//Calculate time of flight for hyperbolic anomaly at specified range around current TA
			double timeHp90 = aCubedOverMuSqrtd * (eccentricity * System.Math.Sinh(Hp90) - Hp90);
			double time0 = aCubedOverMuSqrtd * (eccentricity * System.Math.Sinh(H0) - H0);
			double timeHm90 = aCubedOverMuSqrtd * (eccentricity * System.Math.Sinh(Hm90) - Hm90);

			double M0 = OrbitalMotion.HyperbolicAnomalyToMeanAnomaly(H0, eccentricity);

			//Need to account for if time0 is not inside of range and carry that through for loop
			double timeIncrement;
			if (currentTAInsideRange)
			{
				timeIncrement = (time0 - timeHm90) / (pastSegmentCount);
			}
			else
			{
				timeIncrement = (timeHp90 - timeHm90) / segmentCount;
			}

			double deltaT = timeHm90 - time0;
			double CTA = minTALimit;
			for (int i = 0; i <= segmentCount; i++)
			{
				//marching forward user through 90 degrees of true anomaly with time increment
				if ((currentTAInsideRange)&&(i==pastSegmentCount))
				{
					CTA = currentTA;
					deltaT = 0;
					timeIncrement = (timeHp90 - time0) / (segmentCount - pastSegmentCount);
				}

				sharedChief.samples[i] = new ChiefSample(deltaT, geometry, CTA, chiefParentBodyMu, hill);

				//Calculate next time step's TA:
				deltaT += timeIncrement;
				//Calculate mean anomaly at new time (Vallado eqn 2-38):
				double M1 = (deltaT / aCubedOverMuSqrtd) + M0;
				//Calculate the hyperbolic anomaly at new time
				double H1 = OrbitalMotion.MeanAnomalyToHyperbolicAnomaly(M1, eccentricity);
				//Calculate the true anomaly at new time
				CTA = OrbitalMotion.HyperbolicAnomalyToTrueAnomaly(H1, eccentricity);
			}
		}
	}

	// A change of origin or scale only needs a fresh projection. Keep offsets in
	// double precision so repeated zooms cannot compound rounding or depth remapping.
	private int ProjectDeputyOrbit(double3 origin, double unitsPerKm, bool resample)
	{
		if (resample)
		{
			using (DeputyMarker.Auto()) PropagateDeputyOrbit();
		}
		for (int i = 0; i < relativeOffsets.Length; i++)
		{
			ref readonly var offset = ref relativeOffsets[i];
			relativePoints[i] = new Vector3(
				(float)(origin.x + offset.y * unitsPerKm),
				(float)(origin.y + offset.z * unitsPerKm),
				(float)(origin.z - offset.x * unitsPerKm));
		}
		return pastSegmentCount;
	}

	private void PropagateDeputyOrbit()
	{
		var chiefSamples = sharedChief.samples;
		var initialToInertial = sharedChief.initialToInertial;
		if (relativePoints.Length != chiefSamples.Length)
		{
			relativePoints = new Vector3[chiefSamples.Length];
			relativeOffsets = new double3[chiefSamples.Length];
		}

		var deputy = new OrbitalMotion.OrbitGeometry(OE);

		double aCubedOverMuSqrtd;
		double eccentricAnomAtT0;
		double hyperbolicAnomAtT0;
		double meanAnomAtT0;

		double currentTA = OE[5];
		double eccentricity = OE[1];
		double a = OE[0];

		if (1/a > 0){
			//elliptic deputy orbit
			aCubedOverMuSqrtd = System.Math.Sqrt(a*a*a/parentBodyMu);
			eccentricAnomAtT0= OrbitalMotion.CalculateEccentricAnomaly(currentTA, eccentricity);
			meanAnomAtT0 = eccentricAnomAtT0-eccentricity*System.Math.Sin(eccentricAnomAtT0);
		}else{
			aCubedOverMuSqrtd = System.Math.Sqrt(-a*a*a/parentBodyMu);
			hyperbolicAnomAtT0 = OrbitalMotion.CalculateHyperbolicAnomaly(currentTA, eccentricity);
			meanAnomAtT0 = OrbitalMotion.HyperbolicAnomalyToMeanAnomaly(hyperbolicAnomAtT0 , eccentricity);
		}
		
		for (int i = 0; i < chiefSamples.Length; ++i)
		{
			ref readonly var chief = ref chiefSamples[i];
			double deltaT = chief.deltaT;
			double meanAnom;
			double CTA;
			int revCount = 0;
			if (1/a > 0){
				meanAnom = meanAnomAtT0+deltaT/aCubedOverMuSqrtd;
				while (meanAnom > 2 * PI)
				{
					meanAnom -= 2 * PI;
					revCount += 1;
				}
				while (meanAnom < -2 * PI)
				{
					meanAnom += 2 * PI;
					revCount -= 1;
				}
				double eccentricAnom = OrbitalMotion.KepEqnElliptical(meanAnom, eccentricity);
				CTA = 2*PI*revCount + OrbitalMotion.CalculateTrueAnomaly(eccentricAnom, eccentricity);
			}else{
				meanAnom = (deltaT/aCubedOverMuSqrtd)+meanAnomAtT0;
				//Calculate the hyperbolic anomaly at new time
				double H1 = OrbitalMotion.MeanAnomalyToHyperbolicAnomaly(meanAnom, eccentricity);
				//Calculate the true anomaly at new time
				CTA = OrbitalMotion.HyperbolicAnomalyToTrueAnomaly(H1, eccentricity);
			}
			// Express the deputy offset in the instantaneous chief frame, then
			// place it in the orientation that frame has at the current time.
			var relative = math.mul(chief.frame, deputy.Position(CTA) - chief.position);
			relativeOffsets[i] = math.mul(initialToInertial, relative);
		}
	}

	public void UpdateOrbitLineSegmentCountAndOrbitRange()
	{
		segmentsPer360 = PersistentUserSettings.persistentSettingsFromLastSave.OrbitLineSegments;
		if (isSpacecraft)
		{
			if (PersistentUserSettings.persistentSettingsFromLastSave.OsculatingOrbitLineRange.Count >= 2)
			{
				
				pastOrbitDegreeRangeRadians =
					(float) (PersistentUserSettings.persistentSettingsFromLastSave.OsculatingOrbitLineRange[0] * PI /
					         180);
				futureOrbitDegreeRangeRadians =
					(float) (PersistentUserSettings.persistentSettingsFromLastSave.OsculatingOrbitLineRange[1] * PI /
					         180);
			}
			else
			{
				pastOrbitDegreeRangeRadians =
					(float) (-PersistentUserSettings.persistentSettingsFromLastSave.RelativeOrbitRange*PI/180);
				futureOrbitDegreeRangeRadians= (float)(PersistentUserSettings.persistentSettingsFromLastSave.RelativeOrbitRange*PI/180);
			}
		}

		fullRange = futureOrbitDegreeRangeRadians - pastOrbitDegreeRangeRadians;
		segmentCount = Mathf.CeilToInt(fullRange * segmentsPer360 / (2 * Mathf.PI));
		if (pastOrbitDegreeRangeRadians < 0)
		{
			if (futureOrbitDegreeRangeRadians < 0)
			{
				pastSegmentCount = segmentCount;
				currentTAInsideRange = false;
			}
			else
			{
				currentTAInsideRange = true;
				pastSegmentCount = Mathf.CeilToInt(-pastOrbitDegreeRangeRadians * segmentsPer360 / (2 * Mathf.PI));
			}
		}
		else
		{
			pastSegmentCount = 0;
			currentTAInsideRange = false;
		}	

		TAincrementRad = fullRange / segmentCount;
	}

	internal System.ReadOnlySpan<double> CurrentElements => OE;

	// Callers can retain a snapshot across frames, even though the line reuses its storage.
	public double[] GetOrbitalElements() => (double[])OE.Clone();
	
	public void ToggleTruePathLineGameObject(bool toggleOn)
	{
		truePathOrbitLine.gameObject.SetActive(toggleOn);
	}
	
}
