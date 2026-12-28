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
using static System.Math;
/// <summary>
/// Math functions for calculating position and velocity from orbital elements
/// and orbital elements from position and velocity.
/// <remarks> Methods copied from Basilisk Utility orbitalMotion.c
/// </remarks>
/// </summary>
public static class OrbitalMotion
{
	// Below this separation from unity use angular momentum instead of
	// subtracting nearly equal numbers to recover the periapsis.
	private const double NearUnity = 1e-6;

	// Compute the fixed geometry once for an entire arc. Only the anomaly changes
	// between vertices, including the midpoints tested by the adaptive sampler.
	internal readonly struct OrbitGeometry
	{
		private readonly double a, e, p, omega;
		private readonly double cosNode, sinNode, cosI, sinI;
		private readonly bool rectilinear;
		private readonly double periapsisOverAxis;

		internal OrbitGeometry(System.ReadOnlySpan<double> elements)
		{
			a = elements[0]; // [km]
			e = elements[1];
			cosI = Cos(elements[2]);
			sinI = Sin(elements[2]);
			cosNode = Cos(elements[3]);
			sinNode = Sin(elements[3]);
			omega = elements[4]; // [rad]
			// A finite semimajor axis and e rounded to one do not establish radial
			// motion. The measured angular momentum still gives a positive periapsis.
			bool finiteAxis = Abs(a) > OrbitVectorMath.EPS;
			double periapsis = elements.Length > 8 ? elements[8] : 0; // [km]
			bool nearUnity = finiteAxis && Abs(e - 1) < (periapsis > 0 ? NearUnity : OrbitVectorMath.EPS);
			rectilinear = nearUnity && periapsis == 0;
			periapsisOverAxis = nearUnity ? periapsis / a : 0;
			p = periapsis > 0 ? periapsis * (1 + e) : a * (1 - e * e); // [km]
		}

		private double3 Direction(double angle, out double radius, out double sinTheta, out double cosTheta)
		{
			if (rectilinear)
			{
				// In a radial orbit the anomaly determines distance along a fixed axis.
				radius = a * (1 - e * (a > 0 ? Cos(angle) : Cosh(angle)));
				sinTheta = Sin(omega);
				cosTheta = Cos(omega);
			}
			else
			{
				if (periapsisOverAxis != 0)
				{
					// Preserve 1 - e near apoapsis even when cos(f) rounds to -1.
					double halfCos = Cos(angle / 2);
					radius = p / (periapsisOverAxis + 2 * e * halfCos * halfCos);
				}
				else radius = p / (1 + e * Cos(angle));
				sinTheta = Sin(omega + angle);
				cosTheta = Cos(omega + angle);
			}
			return new double3(
				cosNode * cosTheta - sinNode * sinTheta * cosI,
				sinNode * cosTheta + cosNode * sinTheta * cosI,
				sinTheta * sinI);
		}

		internal double OpenOrbitMean(double angle)
		{
			if (a == 0) return ParabolicMeanAnomaly(angle);
			double excess = periapsisOverAxis != 0 ? -periapsisOverAxis : e - 1;
			return HyperbolicMeanAt(angle, e, excess);
		}

		internal double3 Position(double anomaly)
		{
			var direction = Direction(anomaly, out double radius, out _, out _);
			return radius * direction;
		}

		internal void State(double anomaly, double mu, out double3 position, out double3 velocity)
		{
			var direction = Direction(anomaly, out double radius, out double sinTheta, out double cosTheta);
			position = radius * direction;
			if (rectilinear)
			{
				double speed = Sqrt(2 * mu / radius - mu / a); // [km/s]
				velocity = (Sin(anomaly) > 0 ? speed : -speed) * direction;
				return;
			}

			double x = sinTheta + e * Sin(omega);
			double y = cosTheta + e * Cos(omega);
			velocity = (-mu / Sqrt(mu * p)) * new double3(
				cosNode * x + sinNode * y * cosI,
				sinNode * x - cosNode * y * cosI,
				-(y * sinI));
		}
	}

	// Barker's equation gives signed seconds from periapsis as scale * mean.
	internal static double ParabolicTimeScale(double periapsisKm, double mu) =>
		Sqrt(2 * periapsisKm * periapsisKm * periapsisKm / mu);

	// Keep a margin to the asymptote without clipping away a valid current state.
	// Signed anomalies and the returned limit are in radians.
	internal static double OpenOrbitLimit(double eccentricity, double current)
	{
		double asymptote = Acos(-1 / Max(1, eccentricity));
		return Max(0.99 * asymptote, (asymptote + Abs(current)) * 0.5);
	}

	internal static double ParabolicMeanAnomaly(double trueAnomaly)
	{
		double d = Tan(trueAnomaly / 2);
		return d + d * d * d / 3;
	}

	// Evaluate the deputy at the chief's sample times directly in eccentric or
	// hyperbolic anomaly. The scaled perifocal axes are constant for the whole arc.
	internal readonly struct PropagatedOrbit
	{
		private readonly double3 periapsisAxis, transverseAxis; // [km]
		private readonly double a; // [km]
		private readonly double e;
		private readonly double oneMinusE;
		private readonly double initialMeanAnomaly; // [rad]
		private readonly double timeScale; // [s]

		internal PropagatedOrbit(System.ReadOnlySpan<double> elements, double mu)
		{
			a = elements[0]; // [km]
			e = elements[1];
			double current = elements[5]; // [rad]
			double pScale = a; // [km] signed for a hyperbola
			// For almost radial motion 1 - e can round away. Use the measured
			// radius and angular-momentum-derived periapsis instead of dividing
			// by that difference. Element-only callers may omit the radius.
			double periapsis = elements.Length > 8 ? elements[8] : 0; // [km]
			double radius = elements.Length > 6 ? elements[6] : 0; // [km]
			// The signed ratio rp/a also preserves 1 - e on the hyperbolic branch.
			oneMinusE = a != 0 && periapsis > 0 && Abs(1 - e) < NearUnity ? periapsis / a : 1 - e;
			double qScale = periapsis > 0 ? Sqrt(Abs(a) * periapsis * (1 + e))
				: Abs(a) * Sqrt(Abs(1 - e) * (1 + e)); // [km]
			if (a > 0)
			{
				var flight = new EllipticFlightTime(elements, mu);
				initialMeanAnomaly = flight.EpochMean;
				timeScale = flight.Scale;
			}
			else if (a < 0)
			{
				timeScale = Sqrt(-a * a * a / mu);
				bool useRadius = periapsis > 0 && radius > 2 * periapsis && Abs(1 - e) < NearUnity;
				// r - rp = 2 |a| e sinh²(H/2).
				if (useRadius)
				{
					double H = (current < 0 ? -2 : 2) * System.Math.Asinh(Sqrt((radius - periapsis) / (-2 * a * e)));
					initialMeanAnomaly = HyperbolicMean(H, e, -oneMinusE, Sinh(H));
				}
				else initialMeanAnomaly = HyperbolicMeanAt(current, e, -oneMinusE);
			}
			else
			{
				// WriteElements marks a parabola with a = 0. Use Barker's equation
				// so the time step never divides by a zero semimajor axis.
				pScale = elements[8]; // [km] periapsis radius
				qScale = 2 * pScale;
				timeScale = ParabolicTimeScale(pScale, mu);
				initialMeanAnomaly = ParabolicMeanAnomaly(current);
			}

			double inclination = elements[2], node = elements[3], omega = elements[4]; // [rad]
			var ascending = new double3(Cos(node), Sin(node), 0);
			double cosI = Cos(inclination), cosOmega = Cos(omega), sinOmega = Sin(omega);
			var transverse = new double3(-ascending.y * cosI, ascending.x * cosI, Sin(inclination));
			periapsisAxis = pScale * (cosOmega * ascending + sinOmega * transverse);
			transverseAxis = qScale * (cosOmega * transverse - sinOmega * ascending);
		}

		// The same measured epoch and scaled perifocal axes drive both sides
		// of a relative hyperbola. Converting back through true anomaly loses
		// radial distance close to an asymptote.
		internal double HyperbolicElapsed(double angle)
		{
			return timeScale * (HyperbolicMeanAt(angle, e, -oneMinusE) - initialMeanAnomaly); // [s]
		}

		internal void HyperbolicStateAt(double deltaT, out double3 position, out double3 velocity)
		{
			double mean = initialMeanAnomaly + deltaT / timeScale;
			double H = SolveHyperbola(mean, e, -oneMinusE);
			double sinhH = Sinh(H), coshH = Cosh(H);
			double offset = CoshMinusOne(sinhH, coshH);
			position = periapsisAxis * (offset + oneMinusE) + transverseAxis * sinhH; // [km]
			velocity = (periapsisAxis * sinhH + transverseAxis * coshH) /
				(timeScale * (e * offset - oneMinusE)); // [km/s]
		}

		// Use the same perifocal axes as the deputy. Near apoapsis the
		// true-anomaly radius p / (1 + e cos f) amplifies rounding in p.
		internal void EllipticState(double eccentricAnomaly, out double3 position, out double3 velocity)
		{
			double sinE = Sin(eccentricAnomaly), cosE = Cos(eccentricAnomaly);
			double x = cosE - e, derivative = 1 - e * cosE;
			if (e > 0.99 && cosE > 0.99)
			{
				double loss = sinE * sinE / (1 + cosE); // 1 - cos(E)
				x = oneMinusE - loss;
				derivative = oneMinusE + e * loss;
			}
			position = periapsisAxis * x + transverseAxis * sinE;
			velocity = (transverseAxis * cosE - periapsisAxis * sinE) / (timeScale * derivative);
		}

		internal double3 PositionAt(double deltaT, double wholeOrbitSeconds = 0)
		{
			// The chief's complete revolutions can dwarf the partial flight
			// time. Reduce them by the deputy's own period before adding either
			// the short arc or the epoch. Open conics retain the full duration.
			if (wholeOrbitSeconds != 0)
			{
				deltaT += a > 0
					? System.Math.IEEERemainder(wholeOrbitSeconds, 2 * PI * timeScale)
					: wholeOrbitSeconds;
			}
			double mean = initialMeanAnomaly + deltaT / timeScale;
			double x, y;
			if (a > 0)
			{
				SolveEllipse(mean, e, oneMinusE, out y, out double cosE);
				x = e > 0.99 && cosE > 0.99 ? oneMinusE - y * y / (1 + cosE) : cosE - e;
			}
			else if (a < 0)
			{
				double H = SolveHyperbola(mean, e, -oneMinusE);
				y = Sinh(H);
				x = CoshMinusOne(y, Cosh(H)) + oneMinusE;
			}
			else
			{
				y = 2 * Sinh(System.Math.Asinh(1.5 * mean) / 3);
				x = 1 - y * y;
			}
			return new double3(
				periapsisAxis.x * x + transverseAxis.x * y,
				periapsisAxis.y * x + transverseAxis.y * y,
				periapsisAxis.z * x + transverseAxis.z * y);
		}
	}

	public static double[] elem2pos(double desiredTrueAnomaly, double[] OE)
	{
		var r = new OrbitGeometry(OE).Position(desiredTrueAnomaly);
		return new[] { r.x, r.y, r.z };
	}

	public static double[] elem2rv(double desiredTrueAnomaly, double mu, double[] orbElem)
	{
		new OrbitGeometry(orbElem).State(desiredTrueAnomaly, mu, out var r, out var v);
		return new[] { r.x, r.y, r.z, v.x, v.y, v.z };
	}

	// Keep short inbound arcs near zero. Subtracting mean anomalies near
	// 2 pi loses seconds of flight time for very long-period ellipses.
	internal static double SignedAnomaly(double current) => current > PI ? current - 2 * PI : current;

	// Near escape and periapsis, E and e sin(E) can agree to almost every
	// significant digit. Expand E - sin(E) and keep rp/a separately.
	private static double EllipticMean(double angle, double e, double oneMinusE, double sine)
	{
		if (e <= 0.99 || Abs(angle) >= 0.1) return angle - e * sine;
		double z = angle * angle;
		double series = 1.0 / 6 - z * (1.0 / 120 - z * (1.0 / 5040 - z * (1.0 / 362880 - z / 39916800)));
		return angle * (oneMinusE + e * z * series);
	}

	internal readonly struct EllipticFlightTime
	{
		private readonly double eccentricity, current, sinScale, cosScale, epoch, oneMinusE;
		internal readonly double EpochMean; // [rad]
		internal readonly double Scale; // [s]

		internal EllipticFlightTime(System.ReadOnlySpan<double> elements, double mu)
		{
			double a = elements[0]; // [km]
			double e = elements[1];
			current = SignedAnomaly(elements[5]);
			double radius = elements.Length > 6 ? elements[6] : 0; // [km]
			double periapsis = elements.Length > 8 ? elements[8] : 0; // [km]
			bool nearUnity = periapsis > 0 && Abs(1 - e) < NearUnity;
			eccentricity = e;
			Scale = Sqrt(a * a * a / mu);
			oneMinusE = nearUnity ? periapsis / a : 1 - e;
			sinScale = Sqrt(oneMinusE);
			cosScale = Sqrt(1 + e);

			// Near apoapsis the measured radius resolves the epoch more precisely
			// than the true anomaly. r - rp = 2 a e sin²(E/2).
			epoch = nearUnity && radius > 2 * periapsis
				? (current < 0 ? -2 : 2) * Asin(Sqrt(Min(1, (radius - periapsis) / (2 * a * e))))
				: 2 * Atan2(sinScale * Sin(current / 2), cosScale * Cos(current / 2));
			EpochMean = EllipticMean(epoch, e, oneMinusE, Sin(epoch));
		}

		internal double Elapsed(double angle)
		{
			double partial = PartialElapsed(angle, out double wholeOrbitSeconds, out _);
			return partial + wholeOrbitSeconds;
		}

		internal double PartialElapsed(double angle, out double wholeOrbitSeconds, out double sample)
		{
			double turns = Abs(angle) > PI ? Round(angle / (2 * PI)) : 0;
			wholeOrbitSeconds = turns * (2 * PI * Scale);
			if (angle == current)
			{
				sample = epoch;
				return 0;
			}
			double half = (angle - turns * (2 * PI)) / 2;
			sample = 2 * Atan2(sinScale * Sin(half), cosScale * Cos(half));
			double mean = EllipticMean(sample, eccentricity, oneMinusE, Sin(sample));
			return Scale * (mean - EpochMean);
		}
	}

	public static double CalculateEccentricAnomaly(double trueAnom, double e){
		return 2*Atan2(Sqrt(1-e)*Sin(trueAnom/2),Sqrt(1+e)*Cos(trueAnom/2)); //BSK orbitalMotion.c which checks with Vallado p.56 EQN 2-14
	}

	public static double CalculateTrueAnomaly(double eccAnom, double e){
		return 2*Atan2(Sqrt(1+e)*Sin(eccAnom/2), Sqrt(1-e)*Cos(eccAnom/2));//BSK orbitalMotion.c which checks with Vallado p.56 EQN 2-13
	}

	public static double CalculateHyperbolicAnomaly(double trueAnom, double e){
		double H;
		if (e >1){
			H = HyperbolicAnomaly(trueAnom, e, e - 1);
		}
		else{
			H = double.NaN;
			Debug.Log("Hyperbolic anomaly cannot be calculated for eccentricities less than 1");
		}
		return H;
	}

	private static double Atanh(double value){
		if (Abs(value)<1){
			return System.Math.Atanh(value);
		}else{
			Debug.Log("Absolute value of input argument to Atanh must be less than 1");
			return double.NaN;
		}
	}

	public static double Asinh(double value){
		return Log(value+Sqrt(1+value*value));
	}
	
	/*
	 * Function: rv2elem
	 * Ported from: Basilisk/SimCode/Utilities/orbitalMotion.c
	 * Purpose: Translates the orbit elements inertial Cartesian position
	 *   vector rVec and velocity vector vVec into the corresponding
	 *   classical orbit elements where
	 *           a   - semi-major axis           (km)
	 *          orbElem[1]  - eccentricity
	 *           i   - inclination               (rad)
	 *           AN  - ascending node            (rad)
	 *           AP  - argument of periapses     (rad)
	 *           f   - true anomaly angle        (rad)
	 *                 if the orbit is rectilinear, then this will be the
	 *                 eccentric or hyperbolic anomaly
	 *   The attracting body is specified through the supplied
	 *   gravitational constant mu (units of km^3/s^2).
	 * Inputs:
	 *   mu = gravitational parameter
	 *   rVec = position vector
	 *   vVec = velocity vector
	 * Outputs:
	 *   elements = orbital elements
	 */
	public static double[] rv2elem(double mu, double[] rVec, double[] vVec)
	{
		var elements = new double[10];
		TryWriteElements(mu, new double3(rVec[0], rVec[1], rVec[2]), new double3(vVec[0], vVec[1], vVec[2]), elements);
		return elements;
	}

	internal static bool TryWriteElements(double mu, double3 rVec, double3 vVec, double[] elements)
	{
		var n1Hat = new double3(1, 0, 0);
		var n3Hat = new double3(0, 0, 1);

		double r = math.length(rVec); // [km]
		double v = math.length(vVec); // [km/s]

		/* Calculate the specific angular momentum and its magnitude */
		var hVec = math.cross(rVec, vVec);
		double h = math.length(hVec); // [km^2/s]
		// A radial state has a subpoint but no orbital plane. Compare the sine
		// of the flight direction relative to the radius without dividing by r or v.
		if (!(mu > 0) || !double.IsFinite(mu) || !double.IsFinite(h) ||
		    !(h > OrbitVectorMath.EPS * r * v))
		{
			System.Array.Clear(elements, 0, elements.Length);
			return false;
		}
		var irHat = rVec * (1 / r);
		var ihHat = hVec * (1 / h);
		double p = h * h / mu; // [km]

		// Equatorial orbits use the inertial X axis as the line of nodes.
		var nVec = math.cross(n3Hat, hVec);
		var inHat = math.length(nVec) < OrbitVectorMath.EPS ? n1Hat : math.normalize(nVec);

		// Circular orbits measure anomaly from the line of nodes.
		var eVec = rVec * (v * v / mu - 1.0 / r) - vVec * (math.dot(rVec, vVec) / mu);
		double e = math.length(eVec);
		double rPeriap = p / (1 + e); // [km]
		var ieHat = e > OrbitVectorMath.EPS ? eVec * (1 / e) : inHat;

		/* compute semi-major axis */
		double a, rApoap; // [km]
		double alpha = 2.0 / r - v * v / mu; // [1/km]
		// Compare the dimensionless energy residual. A fixed cutoff in 1/km
		// incorrectly classifies heliocentric ellipses and hyperbolas as parabolic.
		if (Abs(alpha) * r > OrbitVectorMath.EPS) {
			/* elliptic or hyperbolic case */
			a = 1.0 / alpha;
			if (a < 0 && e <= 1)
			{
				// An unresolved open branch cannot be propagated with hyperbolic anomaly.
				System.Array.Clear(elements, 0, elements.Length);
				return false;
			}
			// Keep the elliptic solver on its physical branch if rounding erases 1 - e.
			if (a > 0 && e >= 1) e = 0.9999999999999999; // largest double below one
			rApoap = 2 * a - rPeriap;
		} else {
			/* parabolic case */
			a = 0.0;
			rApoap = 0.0;
		}

		/* Calculate the inclination */
		// Retain the transverse component even when the normalized z component
		// rounds to +1 or -1 for an almost equatorial orbit.
		double i = Atan2(math.length(hVec.xy), hVec.z);

		/* Calculate Ascending Node Omega */
		var v3 = math.cross(n1Hat, inHat);
		double OMEGA = Atan2(v3.z, inHat.x);
		if (OMEGA < 0.0) {
			OMEGA += 2 * PI;
		}

		/* Calculate Argument of Periapses omega */
		v3 = math.cross(inHat, ieHat);
		double omega = Atan2(math.dot(ihHat, v3), math.dot(inHat, ieHat));
		if (omega < 0.0) {
			omega += 2 * PI;
		}

		/* Calculate true anomaly angle f */
		v3 = math.cross(ieHat, irHat);
		double f = Atan2(math.dot(ihHat, v3), math.dot(ieHat, irHat));
		if (f < 0.0) {
			f  += 2 * PI;
		}

		// Hyperbolic trajectories use signed true anomaly.
		if (1/a<0){
			if (Abs(f) > 2*PI){
				f = f%(2*PI);
			}
			if (f > PI){
				f-=2 * PI;
			}
			if (f < - PI){
				f+=2 * PI;
			}
		}

		elements[0] = a;
		elements[1] = e;
		elements[2] = i;
		elements[3] = OMEGA;
		elements[4] = omega;
		elements[5] = f;
		elements[6] = r;
		elements[7] = alpha;
		elements[8] = rPeriap;
		elements[9] = rApoap;
		return true;
	}

	public static double CalculateTrueAnomalyFromH(double H, double e){
		if (e > 1){
			return 2*Atan(Sqrt((e+1)/(e-1))*Tanh(H/2));
		}
		Debug.Log("Eccentricity must be greater than 1 to calculate true anomaly from hyperbolic");
		return double.NaN;
	}
	
	public static double KepEqnElliptical(double M, double e) => SolveEllipse(M, e, 1 - e, out _, out _);

	// Halley's method uses the same sine and cosine as a Newton step. Keep them
	// for the Cartesian position instead of evaluating both functions again.
	private static double SolveEllipse(double mean, double e, double oneMinusE, out double sinE, out double cosE)
	{
		// Keep the iteration near zero even when a short-period deputy completes
		// many orbits in one chief revolution. Preserve turns for the public API.
		double original = mean;
		if (Abs(mean) > PI)
		{
			mean %= 2 * PI;
			if (mean > PI) mean -= 2 * PI;
			else if (mean < -PI) mean += 2 * PI;
		}
		double E = mean;
		if (e > 0.8 && mean != 0)
		{
			// Start away from the small derivative at periapsis for eccentric orbits.
			E += mean < 0 ? -e : e;
		}
		for (int i = 0; i < 32; i++)
		{
			sinE = Sin(E);
			cosE = Cos(E);
			double curvature = e * sinE;
			double derivative = 1 - e * cosE;
			double residual = mean - E + curvature;
			if (e > 0.99 && Abs(E) < 0.1)
			{
				derivative = oneMinusE + e * sinE * sinE / (1 + cosE);
				residual = mean - EllipticMean(E, e, oneMinusE, sinE);
			}
			double step = residual / (derivative + 0.5 * curvature * residual / derivative);
			if (Abs(step) <= OrbitVectorMath.EPS)
			{
				// The omitted second-order terms are at most half the squared tolerance.
				double sinBeforeStep = sinE;
				sinE += step * cosE;
				cosE -= step * sinBeforeStep;
				return (original - mean) + (E + step);
			}
			E += step;
		}
		sinE = Sin(E);
		cosE = Cos(E);
		return (original - mean) + E;
	}

	// Preserve the quadratic term at periapsis. Avoid squaring a large sinh.
	private static double CoshMinusOne(double sinhH, double coshH) =>
		coshH < 1.5 ? sinhH * sinhH / (1 + coshH) : coshH - 1;

	// Keep e - 1 separate throughout the anomaly conversion and Newton solve.
	// Recomputing it from the rounded eccentricity can shift periapsis by meters.
	private static double HyperbolicAnomaly(double angle, double e, double excess) =>
		2 * Atanh(Sqrt(excess / (e + 1)) * Tan(angle / 2));

	private static double HyperbolicMeanAt(double angle, double e, double excess)
	{
		double H = HyperbolicAnomaly(angle, e, excess);
		return HyperbolicMean(H, e, excess, Sinh(H));
	}

	private static double HyperbolicMean(double H, double e, double excess, double sinhH)
	{
		if (Abs(H) >= 0.5) return e * sinhH - H;
		// e sinh(H) - H = (e - 1) H + e (sinh(H) - H).
		// Expand the latter difference through H^17 to retain the small cubic term.
		double x = H * H;
		double series = 1.0 / 6 + x * (1.0 / 120 + x * (1.0 / 5040 + x * (1.0 / 362880 +
			x * (1.0 / 39916800 + x * (1.0 / 6227020800 + x * (1.0 / 1307674368000 +
			x / 355687428096000))))));
		return H * (excess + e * (x * series));
	}

	public static double MeanAnomalyToHyperbolicAnomaly(double meanAnom, double e)
	{
		if (!(e > 1))
		{
			Debug.LogFormat("MeanAnomalyToHyperbolicAnomaly function received e of {0}. The value of e must be > 1.", e);
			return double.NaN;
		}
		return SolveHyperbola(meanAnom, e, e - 1);
	}

	private static double SolveHyperbola(double meanAnom, double e, double excess)
	{
		if (meanAnom == 0) return 0;
		// Both bounds start Newton above the positive root. The second limits
		// the number of iterations when e is very close to unity and M is large.
		double mean = Abs(meanAnom);
		double H = System.Math.Asinh(mean / excess);
		if (H > 2) H = Min(H, System.Math.Asinh(mean / e) + 2);
		for (int i = 0; i < 64; i++)
		{
			double sinhH = Sinh(H);
			double derivative = excess + e * CoshMinusOne(sinhH, Cosh(H));
			double step = (HyperbolicMean(H, e, excess, sinhH) - mean) / derivative;
			H -= step;
			if (Abs(step) <= 8e-15 * H) return meanAnom < 0 ? -H : H;
		}
		return double.NaN;
	}

	public static double HyperbolicAnomalyToMeanAnomaly(double H, double e)
	{
		if (e > 1) return HyperbolicMean(H, e, e - 1, Sinh(H));
		Debug.LogFormat("HyperbolicAnomalyToMeanAnomaly requires e > 1 (e equaled {0})", e);
		return double.NaN;
	}

	public static double HyperbolicAnomalyToTrueAnomaly(double H, double e){
		double f;
		if (e>1){
			f = 2*Atan(Sqrt((e+1)/(e-1))*Tanh(H/2));
		}else{
			Debug.LogFormat("HyperbolicAnomalyToTrueAnomaly received e < 1 (e equaled {0})", e);
			f= double.NaN;
		}
		return f;
	}

	public static double[] DCM2PRV(double[] diffDCM)
	{
		var q = DCM2PRV(OrbitVectorMath.ReadMatrix(diffDCM));
		return new[] { q.x, q.y, q.z };
	}

	internal static double3 DCM2PRV(double3x3 dcm)
	{
		// For tiny rotations the trace rounds to three while the skew part
		// still carries both the angle and its direction.
		double cosine = math.clamp((dcm.c0.x + dcm.c1.y + dcm.c2.z - 1) / 2, -1.0, 1.0);
		var skew = new double3(dcm.c2.y - dcm.c1.z, dcm.c0.z - dcm.c2.x, dcm.c1.x - dcm.c0.y) * 0.5;
		double sine = math.length(skew);
		double angle = Atan2(sine, cosine); // [rad]
		if (cosine >= 0 || sine > 1e-7)
			return sine == 0 ? double3.zero : skew * (angle / sine);

		// Near a half-turn the skew part vanishes. The symmetric part minus
		// cos(angle) I is proportional to the outer product of the axis.
		var diagonal = new double3(dcm.c0.x, dcm.c1.y, dcm.c2.z) - cosine;
		double xy = (dcm.c0.y + dcm.c1.x) / 2;
		double xz = (dcm.c0.z + dcm.c2.x) / 2;
		double yz = (dcm.c1.z + dcm.c2.y) / 2;
		var axis = diagonal.x >= diagonal.y && diagonal.x >= diagonal.z
			? new double3(diagonal.x, xy, xz)
			: diagonal.y >= diagonal.z ? new double3(xy, diagonal.y, yz) : new double3(xz, yz, diagonal.z);
		return math.normalize(axis) * (math.dot(axis, skew) < 0 ? -angle : angle);
	}

	public static double[] PRV2DCM(double[] PRV)
	{
		var vector = new double3(PRV[0], PRV[1], PRV[2]);
		var dcm = PRV2DCM(vector, out var axis);
		// Preserve the array API's in-place normalization.
		PRV[0] = axis.x;
		PRV[1] = axis.y;
		PRV[2] = axis.z;
		return OrbitVectorMath.RowMajorValues(dcm);
	}

	internal static double3x3 PRV2DCM(double3 vector, out double3 q)
	{
		double norm = math.length(vector); // [rad]
		q = norm > 0 ? vector / norm : vector;
		double cp = Cos(norm);
		double sp = Sin(norm);
		double d1 = 1 - cp;
		return new double3x3(
			q.x * q.x * d1 + cp, q.x * q.y * d1 + q.z * sp, q.x * q.z * d1 - q.y * sp,
			q.y * q.x * d1 - q.z * sp, q.y * q.y * d1 + cp, q.y * q.z * d1 + q.x * sp,
			q.z * q.x * d1 + q.y * sp, q.z * q.y * d1 - q.x * sp, q.z * q.z * d1 + cp);
	}
}
