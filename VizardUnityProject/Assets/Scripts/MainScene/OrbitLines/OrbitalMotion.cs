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
	// Compute the fixed geometry once for an entire arc. Only the anomaly changes
	// between vertices, including the midpoints tested by the adaptive sampler.
	internal readonly struct OrbitGeometry
	{
		private readonly double a, e, p, omega;
		private readonly double cosNode, sinNode, cosI, sinI;
		private readonly bool rectilinear;

		internal OrbitGeometry(System.ReadOnlySpan<double> elements)
		{
			a = elements[0]; // [km]
			e = elements[1];
			cosI = Cos(elements[2]);
			sinI = Sin(elements[2]);
			cosNode = Cos(elements[3]);
			sinNode = Sin(elements[3]);
			omega = elements[4]; // [rad]
			rectilinear = Abs(e - 1) < OrbitVectorMath.EPS && Abs(a) > OrbitVectorMath.EPS;
			p = Abs(a) > OrbitVectorMath.EPS ? a * (1 - e * e) : 2 * elements[8]; // [km]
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
				radius = p / (1 + e * Cos(angle));
				sinTheta = Sin(omega + angle);
				cosTheta = Cos(omega + angle);
			}
			return new double3(
				cosNode * cosTheta - sinNode * sinTheta * cosI,
				sinNode * cosTheta + cosNode * sinTheta * cosI,
				sinTheta * sinI);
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

	public static double CalculateEccentricAnomaly(double trueAnom, double e){
		return 2*Atan2(Sqrt(1-e)*Sin(trueAnom/2),Sqrt(1+e)*Cos(trueAnom/2)); //BSK orbitalMotion.c which checks with Vallado p.56 EQN 2-14
	}

	public static double CalculateTrueAnomaly(double eccAnom, double e){
		return 2*Atan2(Sqrt(1+e)*Sin(eccAnom/2), Sqrt(1-e)*Cos(eccAnom/2));//BSK orbitalMotion.c which checks with Vallado p.56 EQN 2-13
	}

	public static double CalculateHyperbolicAnomaly(double trueAnom, double e){
		double H;
		if (e >1){
			H= 2 * Atanh(Sqrt((e-1)/(e+1))*Tan(trueAnom/2)); //THIS DOESN'T WORK FOR A LARGE RANGE OF TRUE ANOMALY VALUES
			//H = Asinh((Sin(trueAnom)*Sqrt(e*e-1))/(1+e*Cos(trueAnom)));
		}
		else{
			H = double.NaN;
			Debug.Log("Hyperbolic anomaly cannot be calculated for eccentricities less than 1");
		}
		return H;
	}

	private static double Atanh(double value){
		if (Abs(value)<1){
			return (0.5*Log((1+value)/(1-value)));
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
		WriteElements(mu, new double3(rVec[0], rVec[1], rVec[2]), new double3(vVec[0], vVec[1], vVec[2]), elements);
		return elements;
	}

	internal static void WriteElements(double mu, double3 rVec, double3 vVec, double[] elements)
	{
		var n1Hat = new double3(1, 0, 0);
		var n3Hat = new double3(0, 0, 1);

		double r = math.length(rVec); // [km]
		double v = math.length(vVec); // [km/s]
		var irHat = rVec * (1 / r);

		/* Calculate the specific angular momentum and its magnitude */
		var hVec = math.cross(rVec, vVec);
		double h = math.length(hVec); // [km^2/s]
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
		if(Abs(alpha) > OrbitVectorMath.EPS) {
			/* elliptic or hyperbolic case */
			a = 1.0 / alpha;
			rApoap = p / (1.0 - e);
		} else {
			/* parabolic case */
			a = 0.0;
			rApoap = 0.0;
		}

		/* Calculate the inclination */
		double i = Acos(hVec.z / h);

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
	}

	public static double CalculateTrueAnomalyFromH(double H, double e){
		if (e > 1){
			return 2*Atan(Sqrt((e+1)/(e-1))*Tanh(H/2));
		}
		Debug.Log("Eccentricity must be greater than 1 to calculate true anomaly from hyperbolic");
		return double.NaN;
	}
	
	public static double KepEqnElliptical(double M, double e){
		//From p. 73 in Vallado
		double eccAnom;
		double eccAnomOld = 0;
		if (-PI<M && M<0 || M>PI){
			eccAnom = M -e;
		}else{
			eccAnom = M + e;
		}
		while (Abs(eccAnom - eccAnomOld) > OrbitVectorMath.EPS){
			eccAnomOld = eccAnom;
			eccAnom += (M-eccAnom+e*Sin(eccAnom))/(1-e*Cos(eccAnom));
		}
		return eccAnom;
	}	

	public static double MeanAnomalyToHyperbolicAnomaly(double meanAnom, double e){
		//From Basilisk orbitalMotion.c N2H function
		double dH = OrbitVectorMath.EPS;
		double H1 = meanAnom;
		int max =400;
		int count = 0;

		if (Abs(H1)>7.0){
			H1 = meanAnom/Abs(meanAnom)*7.0;
		}

		if (e> 1){
			while (Abs(dH) > OrbitVectorMath.EPS/10){
				dH = (e* Sinh(H1)-H1-meanAnom)/(e+Cosh(H1)-1);
				H1 -= dH;
				if(++count > max){
					Debug.LogFormat("Iteration Error in MeanAnomalyToHyperbolicAnomaly function. N = {0}, e = {1}", meanAnom, e);
					dH = 0;
				}
			}
		}else{
			Debug.LogFormat("MeanAnomalyToHyperbolicAnomaly function received e of {0}. The value of e must be > 1.", e);
			H1 = double.NaN;
		}
		return H1;
	}

	public static double HyperbolicAnomalyToMeanAnomaly(double H, double e){
		double N;
		if (e>1){
			N = e* Sinh(H) - H;
		}else{
			Debug.LogFormat("HyperbolicAnomalyToMeanAnomaly received e < 1 (e equaled {0})", e);
			N = double.NaN;
		}
		return N;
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
		double angle = Acos((dcm.c0.x + dcm.c1.y + dcm.c2.z - 1) / 2); // [rad]
		double scale = angle / 2.0 / Sin(angle);
		return new double3(dcm.c2.y - dcm.c1.z, dcm.c0.z - dcm.c2.x, dcm.c1.x - dcm.c0.y) * scale;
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
