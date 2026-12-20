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
#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Assertions.Comparers;

public class TestOrbitVectorMath : PlaybackTestFixture
{
    private readonly double[] vec1 = { 10, 20, 30 };
    private readonly double[] vec2 = { 45, 55, 65 };
    private readonly double[] testMatrix = { 1, 2, 3, -4, 5, -6, 7, 8, -9 };
    private const double EarthMu = 398600.436; // [km^3/s^2]
    private const double MoonMu = 4902.799; // [km^3/s^2]

    [Test]
    public void Test_OsculatingOrbitSampling()
    {
        // Circular equatorial orbit. The spacecraft is at the origin with velocity along +X.
        const double radius = 7000.0; // [km]
        const double step = System.Math.PI / 90.0; // [rad]
        double[] elements = { radius, 0, 0, 0, 0, 0, radius, 1 / radius, radius, radius };
        var parent = new Unity.Mathematics.double3(0, 0, 1000 * radius); // [m]
        var sampler = new OsculatingOrbitSampler();
        var camera = new GameObject("Orbit sampling test").AddComponent<Camera>();
        var target = new RenderTexture(2366, 1472, 0);
        try
        {
            camera.enabled = false;
            camera.targetTexture = target;
            camera.aspect = (float)target.width / target.height;
            camera.fieldOfView = 60f; // [deg]
            camera.nearClipPlane = 10f; // [m]
            camera.farClipPlane = 2e7f; // [m]
            camera.transform.forward = new Vector3(0.768f, 0.335f, 0.546f);
            camera.transform.position = -29.3f * camera.transform.forward; // [m]

            int split = sampler.Sample(elements, parent, 1000, -step, step, 2, camera);
            var points = sampler.Vertices;
            Assert.IsTrue(split > 0 && split < sampler.PointCount - 2);
            Assert.AreEqual(Vector3.zero, points[split]);
            // A point inside the first 2 degrees projects beyond the original chord.
            double angle = step / 16;
            var turn = new Vector3((float)(radius * 1000 * System.Math.Sin(angle)), 0,
                (float)(radius * 1000 * (1 - System.Math.Cos(angle))));
            Vector2 expected = camera.WorldToScreenPoint(turn);
            float nearest = float.PositiveInfinity;
            for (int i = split + 1; i < sampler.PointCount; ++i)
            {
                Vector2 vertex = camera.WorldToScreenPoint(points[i]);
                nearest = Mathf.Min(nearest, Vector2.Distance(vertex, expected));
            }
            Assert.IsTrue(nearest < 0.5f); // [pixels]

            // Return to uniform angular spacing, including both endpoints and exactly one current point.
            split = sampler.Sample(elements, parent, 1000, (float)(-45 * step), (float)(90 * step), 135, null);
            Assert.AreEqual(45, split);
            points = sampler.Vertices;
            Assert.AreEqual(136, sampler.PointCount);
            for (int i = 0; i < sampler.PointCount; ++i)
            {
                double actual = System.Math.Atan2(points[i].x, parent.z - points[i].z);
                double error = System.Math.IEEERemainder(actual - (i - split) * step, 2 * System.Math.PI);
                Assert.IsTrue(System.Math.Abs(error) < 1e-6); // [rad]
            }
            Assert.AreEqual(0, sampler.Sample(elements, parent, 1000, step, 2 * step, 1, null));
            Assert.AreEqual(1, sampler.Sample(elements, parent, 1000, -2 * step, -step, 1, null));
        }
        finally
        {
            camera.targetTexture = null;
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(camera.gameObject);
        }
    }

    [TestCase(0.25)]
    [TestCase(1.0)]
    [TestCase(1.5)]
    public void InclinedStateMatchesPerifocalAxes(double eccentricity)
    {
        // Node and inclination are both 90 degrees. The perifocal axes are +Y and +Z.
        const double periapsis = 7000; // [km]
        const double rightAngle = System.Math.PI / 2; // [rad]
        const double anomaly = -0.6; // [rad]
        double a = eccentricity == 1 ? 0 : periapsis / (1 - eccentricity); // [km]
        double[] elements = { a, eccentricity, rightAngle, rightAngle, 0, anomaly, 0, 0, periapsis, 0 };
        double p = periapsis * (1 + eccentricity); // [km]
        double c = System.Math.Cos(anomaly);
        double s = System.Math.Sin(anomaly);
        double radius = p / (1 + eccentricity * c); // [km]
        double speed = System.Math.Sqrt(EarthMu / p); // [km/s]
        double[] position = { 0, radius * c, radius * s }; // [km]
        double[] velocity = { 0, -speed * s, speed * (eccentricity + c) }; // [km/s]

        var state = OrbitalMotion.elem2rv(anomaly, EarthMu, elements);
        Assert.That(OrbitalMotion.elem2pos(anomaly, elements), Is.EqualTo(position).Within(1e-9));
        for (int i = 0; i < 3; i++)
        {
            Assert.AreEqual(position[i], state[i], 1e-9);
            Assert.AreEqual(velocity[i], state[i + 3], 1e-12);
        }
        var recovered = OrbitalMotion.rv2elem(EarthMu, position, velocity);
        Assert.AreEqual(eccentricity, recovered[1], 1e-12);
        Assert.That(OrbitalMotion.elem2pos(recovered[5], recovered), Is.EqualTo(position).Within(1e-9));
    }

    [TestCase(7000.0, 0.6)]
    [TestCase(-7000.0, -0.6)]
    public void RectilinearStatePreservesRadialVelocitySign(double a, double anomaly)
    {
        double[] elements = { a, 1, 0, 0, System.Math.PI / 2, anomaly, 0, 0, 0, 0 };
        double radius = a * (1 - (a > 0 ? System.Math.Cos(anomaly) : System.Math.Cosh(anomaly))); // [km]
        double speed = System.Math.Sqrt(EarthMu * (2 / radius - 1 / a)); // [km/s]
        var state = OrbitalMotion.elem2rv(anomaly, EarthMu, elements);
        Assert.That(OrbitalMotion.elem2pos(anomaly, elements),
            Is.EqualTo(new[] { 0.0, radius, 0.0 }).Within(1e-9));
        Assert.AreEqual(radius, state[1], 1e-9);
        Assert.AreEqual(System.Math.Sign(anomaly) * speed, state[4], 1e-12);
    }

    [Test]
    public void Test_Cross()
    {
        double[] result = OrbitVectorMath.Cross(vec1, vec2);
        Assert.AreEqual(-350, result[0]);
        Assert.AreEqual(700, result[1]);
        Assert.AreEqual(-350, result[2]);
    }

    [Test]
    public void Test_Dot()
    {
        double result = OrbitVectorMath.Dot(vec1, vec2);
        Assert.AreEqual(3500, result);
    }

    [Test]
    public void Test_Add()
    {
        double[] result = OrbitVectorMath.Add(vec1, vec2);
        Assert.AreEqual(55, result[0]);
        Assert.AreEqual(75, result[1]);
        Assert.AreEqual(95, result[2]);
    }

    [Test]
    public void Test_Subtract()
    {
        double[] result = OrbitVectorMath.Subtract(vec1, vec2);
        Assert.AreEqual(-35, result[0]);
        Assert.AreEqual(-35, result[1]);
        Assert.AreEqual(-35, result[2]);
    }

    [Test]
    public void Test_ScaleVector()
    {
        double[] result = OrbitVectorMath.ScaleVector(vec1, 1350);
        Assert.AreEqual(13500, result[0]);
        Assert.AreEqual(27000, result[1]);
        Assert.AreEqual(40500, result[2]);
    }

    [Test]
    public void Test_Magnitude()
    {
        double expectedResult = System.Math.Sqrt(vec1[0] * vec1[0] + vec1[1]*vec1[1] + vec1[2] * vec1[2]);
        double result = OrbitVectorMath.Magnitude(vec1);
        Assert.AreEqual(expectedResult, result);
    }

    [Test]
    public void Test_Normalized()
    {
        double magnitude = System.Math.Sqrt(vec1[0] * vec1[0] + vec1[1]*vec1[1] + vec1[2] * vec1[2]);
        double[] expectedResult =  {vec1[0] / magnitude, vec1[1] / magnitude, vec1[2] / magnitude};
        double[] result = OrbitVectorMath.Normalized(vec1);

        Assert.That(result, Is.EqualTo(expectedResult).Within(FloatComparer.kEpsilon));
    }

    [Test]
    public void Test_ReturnVector3()
    {
        Vector3 result = OrbitVectorMath.ReturnVector3(vec1);
        Assert.AreEqual(new Vector3((float)vec1[0], (float)vec1[1], (float)vec1[2]), result);
    }

    [Test]
    public void Test_ReturnDoubleArray()
    {
        Vector3 testVector = new Vector3(1, 2, 3);
        double[] result = OrbitVectorMath.ReturnDoubleArray(testVector);
        Assert.AreEqual(1, result[0]);
        Assert.AreEqual(2, result[1]);
        Assert.AreEqual(3, result[2]);
    }

    [Test]
    public void Test_ReturnAngleBetweenVectorsInRadians()
    {
        double[] testVec1 =  {1, 0, 0};
        double[] testVec2 =  {0, 1, 0};
        double result = OrbitVectorMath.ReturnAngleBetweenVectorsInRadians(testVec1, testVec2);
        Assert.AreEqual(System.Math.PI / 2, result, FloatComparer.kEpsilon);
    }

    [Test]
    public void Test_ApplyTransformationMatrixToVector()
    {
        double[] result = OrbitVectorMath.ApplyTransformationMatrixToVector(testMatrix, vec1);

        Assert.AreEqual(140,result[0]);
        Assert.AreEqual(-120,result[1]);
        Assert.AreEqual(-40,result[2]);
    }

    [Test]
    public void Test_TransposeMatrix()
    {
        double[] result = OrbitVectorMath.TransposeMatrix(testMatrix);
        Assert.AreEqual(testMatrix[0],result[0]);
        Assert.AreEqual(testMatrix[3],result[1]);
        Assert.AreEqual(testMatrix[6],result[2]);
        Assert.AreEqual(testMatrix[1],result[3]);
        Assert.AreEqual(testMatrix[4],result[4]);
        Assert.AreEqual(testMatrix[7],result[5]);
        Assert.AreEqual(testMatrix[2],result[6]);
        Assert.AreEqual(testMatrix[5],result[7]);
        Assert.AreEqual(testMatrix[8],result[8]);
    }

    [Test]
    public void Test_Dot3x3Matrix()
    {
        double[] m1 = new double[] {0, 1, 2, 3, 4, 5, 6, 7, 8};
        double[] m2 = new double[] {-10, -20, -30, -45, -55, -65, -700, -800, -900};
        double[] result = OrbitVectorMath.Dot3x3Matrix(m1, m2);
        double[] expectedResult = new double[] {-1445, -1655, -1865, -3710, -4280, -4850, -5975, -6905, -7835};
        Assert.AreEqual(expectedResult, result);
    }

    [Test]
    public void Test_CalculateHillFrame()
    {
        double[] result = OrbitVectorMath.CalculateHillFrame(vec1, vec2);
        double[] ri = OrbitVectorMath.Normalized(vec1);
        double[] hi = OrbitVectorMath.Normalized(OrbitVectorMath.Cross(ri, vec2));
        double[] ti = OrbitVectorMath.Normalized(OrbitVectorMath.Cross(hi, ri));
        Assert.AreEqual(ri[0],result[0]);
        Assert.AreEqual(ri[1],result[1]);
        Assert.AreEqual(ri[2],result[2]);
        Assert.AreEqual(ti[0],result[3]);
        Assert.AreEqual(ti[1],result[4]);
        Assert.AreEqual(ti[2],result[5]);
        Assert.AreEqual(hi[0],result[6]);
        Assert.AreEqual(hi[1],result[7]);
        Assert.AreEqual(hi[2],result[8]);
    }

    [Test]
    public void Test_CalculateVelocityFrame()
    {
        double[] result = OrbitVectorMath.CalculateVelocityFrame(vec1, vec2);
        double[] vi = OrbitVectorMath.Normalized(vec2);
        double[] hi = OrbitVectorMath.Normalized(OrbitVectorMath.Cross(vec1, vec2));
        double[] ri = OrbitVectorMath.Normalized(OrbitVectorMath.Cross(vi, hi));
        Assert.AreEqual(ri[0],result[0]);
        Assert.AreEqual(ri[1],result[1]);
        Assert.AreEqual(ri[2],result[2]);
        Assert.AreEqual(vi[0],result[3]);
        Assert.AreEqual(vi[1],result[4]);
        Assert.AreEqual(vi[2],result[5]);
        Assert.AreEqual(hi[0],result[6]);
        Assert.AreEqual(hi[1],result[7]);
        Assert.AreEqual(hi[2],result[8]);
    }

    [Test]
    public void Test_TransformFromUnityCStoBSK()
    {
        double[] result = OrbitVectorMath.TransformFromUnityCStoBSK( vec2);
        Assert.AreEqual(-vec2[2],result[0]);
        Assert.AreEqual(vec2[0],result[1]);
        Assert.AreEqual(vec2[1],result[2]);

        Vector3 input = new Vector3(-1.5f, 6, 7);
        Vector3 resultVec = OrbitVectorMath.TransformFromUnityCStoBSK(input);
        Assert.AreEqual(-input.z,resultVec.x);
        Assert.AreEqual(input.x,resultVec.y);
        Assert.AreEqual(input.y,resultVec.z);
    }

    [Test]
    public void Test_TransformFromBSKCStoUnity()
    {
        double[] result = OrbitVectorMath.TransformFromBSKCStoUnity(vec2);
        Assert.AreEqual(vec2[1],result[0]);
        Assert.AreEqual(vec2[2],result[1]);
        Assert.AreEqual(-vec2[0],result[2]);

        Vector3 input = new Vector3(-1.5f, 6, 7);
        Vector3 resultVec = OrbitVectorMath.TransformFromBSKCStoUnity(input);
        Assert.AreEqual(input.y,resultVec.x);
        Assert.AreEqual(input.z,resultVec.y);
        Assert.AreEqual(-input.x,resultVec.z);
    }

    [Test]
    public void Test_ConvertRightHandedMRPtoLeftHandedQuaternion()
    {
        double[] testMRP = {-0.580354, -0.6371734, 0.0866201};
        double qm = 1 + OrbitVectorMath.Dot(testMRP, testMRP);
        //Below is the right handed quaternion
        double[] q = new[]
        {
             2 * testMRP[0] / qm, 2 * -testMRP[1] / qm,
            2 * -testMRP[2] / qm, (1 - OrbitVectorMath.Dot(testMRP, testMRP)) / qm
        };

        Quaternion result = OrbitVectorMath.ConvertRightHandedMRPtoLeftHandedQuaternion(testMRP);

        Assert.AreEqual((float)q[1], result.x, FloatComparer.kEpsilon);
        Assert.AreEqual((float)q[2], result.y, FloatComparer.kEpsilon);
        Assert.AreEqual((float)q[0], result.z, FloatComparer.kEpsilon);
        Assert.AreEqual((float)q[3], result.w, FloatComparer.kEpsilon);
    }

    [Test]
    public void Test_ConvertRightHandedDCMtoLeftHandedQuaternion()
    {
        double[,] testDCM = new double[,]
                {{1, 0, 0},
                {0, 0.998512978939763, 0.0545145016380063},
                {0, -0.0545145016380063, 0.998512978939763}};

        float[] expectedResult = {0, 0, 0.02726739f, 0.9996282f};

        Quaternion result = OrbitVectorMath.ConvertRightHandedDCMtoLeftHandedQuaternion(testDCM);

        Assert.AreEqual(expectedResult[0], result.x, FloatComparer.kEpsilon);
        Assert.AreEqual(expectedResult[1], result.y, FloatComparer.kEpsilon);
        Assert.AreEqual(expectedResult[2], result.z, FloatComparer.kEpsilon);
        Assert.AreEqual(expectedResult[3], result.w, FloatComparer.kEpsilon);
    }

    [Test]
    public void Test_ConvertRightHandedMRPToRightHandedDCM()
    {
        double[] testMRP =  {-0.5, -0.6, 0.01};
        double[] expectedResult = new double[]
        {
            -0.111238829514489, 0.931791193980798, 0.345530163123403,
            0.919759202322156, 0.228212076474385, -0.31931529542908,
            -0.376389336395119, 0.282284287503021, -0.88240956957467
        };
        double[] result = OrbitVectorMath.ConvertRightHandedMRPToRightHandedDCM(testMRP);

        Assert.That(result, Is.EqualTo(expectedResult).Within(FloatComparer.kEpsilon));
    }

    [Test]
    public void Test_CalculateStationOffsetJ2000_UnityCS()
    {
        LoadRecording(BufferRecording, FullBufferSize);
        MessageList.SetNextIndex(10);
        Assert.AreEqual(10, MessageList.CurrentIndex);

        //Test for spacecraft:
        double[] expectedResult =  {5506962.92494235, -1037506.55297854, -7042518.61666084};
        double[] result = OrbitVectorMath.CalculateStationOffsetJ2000_UnityCS(0, true,  new double[]{-1, 2, 3});
        Assert.That(result, Is.EqualTo(expectedResult).Within(FloatComparer.kEpsilon));

        //Test for planet:
        double[] expectedResult2 = {0, 0, -6378136.5};
        double[] result2 = OrbitVectorMath.CalculateStationOffsetJ2000_UnityCS(0, false, new double[] {CelestialBodyStateUtilities.GetCelestialBodyRadiusInMeters("earth"),0,0});
        Assert.That(result2, Is.EqualTo(expectedResult2).Within(FloatComparer.kEpsilon));
    }

    [Test]
    public void Test_SphereOfInfluence()
    {
        LoadOrbitRecording();
        int body1Index = 0;
        int body2Index = 1;
        double[] scPosition = SpacecraftStateUtilities.GetAbsSpacecraftPositionUnityCS(0);

        System.Tuple<int, double> result =
            OrbitVectorMath.SphereOfInfluence(scPosition, body1Index, EarthMu, body2Index, MoonMu);
        Assert.AreEqual(body2Index, result.Item1);
        Assert.AreEqual(MoonMu, result.Item2);
    }

    [Test]
    public void Test_FindPrimaryBody()
    {
        LoadOrbitRecording();
        int[] result = OrbitVectorMath.FindPrimaryBody(0, true, true);

        Assert.AreEqual(1, result[0]);
        //The parent body is the moon
        Assert.AreEqual("Moon",MessageList.CurrentMessage.CelestialBodies[result[0]].BodyName);
    }

    [Test]
    public void Test_CalculateCenterOfMass()
    {
        LoadOrbitRecording();
        double[] earthVector = CelestialBodyStateUtilities.GetAbsolutePlanetPositionUnityCS(0);
        double[] moonVector = CelestialBodyStateUtilities.GetAbsolutePlanetPositionUnityCS(1);

        double[] expectedResult = {0, 0, -226.667942722749};
        double[] result = OrbitVectorMath.CalculateCenterOfMass(earthVector, moonVector, EarthMu, MoonMu);
        Assert.That(result, Is.EqualTo(expectedResult).Within(FloatComparer.kEpsilon));
    }

    [Test]
    public void Test_CalculateRotatingFrame()
    {
        LoadOrbitRecording();
        double[] earthVector = CelestialBodyStateUtilities.GetAbsolutePlanetPositionUnityCS(0);
        double[] moonVector = CelestialBodyStateUtilities.GetAbsolutePlanetPositionUnityCS(1);

        double[] earthVelocity = CelestialBodyStateUtilities.GetAbsPlanetVelocityUnityCS(0);
        double[] moonVelocity = CelestialBodyStateUtilities.GetAbsPlanetVelocityUnityCS(1);

        double[] expectedResultPosition = {0, 0, -226.667942722749};
        double[] resultPosition = OrbitVectorMath.CalculateCenterOfMass(earthVector, moonVector, EarthMu, MoonMu);
        Assert.That(resultPosition, Is.EqualTo(expectedResultPosition).Within(FloatComparer.kEpsilon));
        double[] expectedResultVelocity = {0.000591851665544461, 0, 0};
        double[] resultVelocity = OrbitVectorMath.CalculateCenterOfMass(earthVelocity, moonVelocity, EarthMu, MoonMu);
        Assert.That(resultVelocity, Is.EqualTo(expectedResultVelocity).Within(FloatComparer.kEpsilon));

        double[] expectedRotatingFrame = {0, 0, -1, 1, 0, 0, 0, -1, 0};
        double[] resultRotatingFrame = OrbitVectorMath.CalculateRotatingFrame(resultPosition, resultVelocity);
        Assert.That(resultRotatingFrame, Is.EqualTo(expectedRotatingFrame).Within(FloatComparer.kEpsilon));
    }

    [Test]
    public void Test_HSL2RGB()
    {
        double h_input = 0;
        double sl_input = 1f;
        double l_input = 0.5f;

        Color expectedResult = Color.red;
        Color result = OrbitVectorMath.HSL2RGB(h_input, sl_input, l_input);
        Assert.AreEqual(expectedResult, result);
    }

    [Test]
    public void Test_CalculateRightHandedMRPFromEulerAngles()
    {
        double angle1 = System.Math.PI / 6;
        double angle2 = -System.Math.PI / 30;
        double angle3 = System.Math.PI - .1;

        double[] result = OrbitVectorMath.CalculatedRightHandedMRPFromEulerAngles(angle1, angle2, angle3);
        double[] expectedResult = new[] {0.931758854496826, 0.247046821352327, 0.0612819632376562};
        Assert.That(result, Is.EqualTo(expectedResult).Within(FloatComparer.kEpsilon));
    }

    [TestCase(3, 4, 5, 1.0)]
    [TestCase(7, 8, 9, -1.0)]
    [TestCase(2, 3, 7, 1.0)]
    [TestCase(3, 4, 5, 0.1)]
    public void RadialMotionUsesInertialAxesInBothFrames(double x, double y, double z, double rate)
    {
        double[] position = { x * 1e6, y * 1e6, z * 1e6 }; // [m]
        double[] velocity = { x * rate, y * rate, z * rate }; // [m/s]
        double[] identity = { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
        CollectionAssert.AreEqual(identity, OrbitVectorMath.CalculateHillFrame(position, velocity));
        CollectionAssert.AreEqual(identity, OrbitVectorMath.CalculateVelocityFrame(position, velocity));
    }

    [TestCase(1, 0.000001)]
    [TestCase(-1, 0.000001)]
    [TestCase(1, 0.001)]
    [TestCase(-1, 0.001)]
    [TestCase(11, 0.01)]
    [TestCase(-11, 0.01)]
    [TestCase(1, 1000)]
    public void NearRadialDeputyStaysCloseToMeasuredState(double radialKmPerSec, double transverseMetersPerSec)
    {
        var r = new Unity.Mathematics.double3(7000, 0, 0); // [km]
        var v = new Unity.Mathematics.double3(radialKmPerSec, transverseMetersPerSec / 1000, 0); // [km/s]
        var elements = new double[10];
        Assert.IsTrue(OrbitalMotion.TryWriteElements(EarthMu, r, v, elements));
        var deputy = new OrbitalMotion.PropagatedOrbit(elements, EarthMu);
        // The first omitted Taylor term is below a micrometer at these short intervals.
        var acceleration = -EarthMu / (r.x * r.x * r.x) * r; // [km/s^2]
        foreach (double dt in new[] { -0.01, 0, 0.01 }) // [s]
        {
            var expected = r + dt * v + 0.5 * dt * dt * acceleration;
            double error = Unity.Mathematics.math.distance(deputy.PositionAt(dt), expected); // [km]
            Assert.Less(error, 1e-5, $"Position error in km at {dt} s");
        }
    }

    [TestCase("earth", 0)]
    [TestCase("Earth", 0)]
    [TestCase("earth", -1)]
    [TestCase("earth", 1)]
    public void EscapeBoundaryUsesUnroundedGravity(string key, int side)
    {
        const double radius = 7000; // [km]
        // Use the table value independently of the code under test.
        double escape = System.Math.Sqrt(2 * EarthMu / radius); // [km/s]
        double speed = escape * (1 + side * 1e-8); // [km/s]
        double mu = CelestialBodyStateUtilities.GetMu(key); // [km^3/s^2]
        double[] orbit = OrbitalMotion.rv2elem(mu, new[] { radius, 0, 0 }, new[] { 0, speed, 0 });
        Assert.AreEqual(-side, System.Math.Sign(orbit[0]), "Sign of the semimajor axis");
        Assert.AreEqual(EarthMu, mu);
    }

    [TestCase(0.01)]
    [TestCase(0.001)]
    [TestCase(0.00001)]
    public void NearlyRadialGeometryPreservesApoapsis(double transverseMetersPerSec)
    {
        var r = new Unity.Mathematics.double3(7000, 0, 0); // [km]
        var v = new Unity.Mathematics.double3(1, transverseMetersPerSec / 1000, 0); // [km/s]
        var elements = new double[10];
        Assert.IsTrue(OrbitalMotion.TryWriteElements(EarthMu, r, v, elements));
        var geometry = new OrbitalMotion.OrbitGeometry(elements);
        double radius = Unity.Mathematics.math.length(geometry.Position(System.Math.PI)); // [km]
        Assert.AreEqual(elements[9], radius, 1e-5, "Apoapsis from orbital energy in km");
        // At eccentric anomaly pi/2 the radius equals a. Compute sin(f) from h.
        double sinF = r.x * v.y / System.Math.Sqrt(EarthMu * elements[0]);
        var position = geometry.Position(System.Math.Atan2(sinF, -elements[1]));
        Assert.AreEqual(elements[0], Unity.Mathematics.math.length(position), 0.001, "Quadrature radius in km");
    }

    // Reference values use 64 decimal digits and the actual binary64 eccentricity.
    private const double EscapeEccentricity = 1.00000000001;
    private const double EscapeMean = 1.0166667494072052e-17; // [rad] at H = 1e-6 rad

    [TestCase(1e-11)]
    [TestCase(1e-9)]
    [TestCase(1e-7)]
    [TestCase(-1e-11)]
    [TestCase(0.2)]
    public void MeasuredEscapeStatePreservesDeputyOffset(double excess)
    {
        // A circular chief one meter inside the deputy avoids cancellation
        // between identical reconstruction errors in the two orbits.
        const double radius = 7000; // [km]
        const double chiefRadius = radius - 0.001; // [km]
        var r = new Unity.Mathematics.double3(radius, 0, 0); // [km]
        var v = new Unity.Mathematics.double3(0, System.Math.Sqrt(EarthMu * (2 + excess) / radius), 0); // [km/s]
        var elements = new double[10];
        Assert.IsTrue(OrbitalMotion.TryWriteElements(EarthMu, r, v, elements));
        var deputy = new OrbitalMotion.PropagatedOrbit(elements, EarthMu);
        double n = System.Math.Sqrt(EarthMu / (chiefRadius * chiefRadius * chiefRadius)); // [rad/s]
        foreach (double dt in new[] { -0.01, 0, 0.01 }) // [s]
        {
            var chief = chiefRadius * new Unity.Mathematics.double3(System.Math.Cos(n * dt), System.Math.Sin(n * dt), 0);
            var expected = r + dt * v - 0.5 * dt * dt * EarthMu / (radius * radius * radius) * r;
            double error = Unity.Mathematics.math.distance(deputy.PositionAt(dt) - chief, expected - chief);
            Assert.Less(error, 1e-6, $"Relative position error in km at {dt} s");
        }
    }

    [TestCase(-0.3)]
    [TestCase(0.3)]
    [TestCase(-0.9)]
    [TestCase(0.9)]
    public void MeasuredEscapeStateRecoversInboundAndOutboundEpochs(double radialFraction)
    {
        // Exercise both sides of the switch between true anomaly and measured radius.
        const double radius = 7000; // [km]
        double speed = System.Math.Sqrt(EarthMu * (2 + 1e-11) / radius); // [km/s]
        var r = new Unity.Mathematics.double3(radius, 0, 0); // [km]
        var v = speed * new Unity.Mathematics.double3(
            radialFraction, System.Math.Sqrt(1 - radialFraction * radialFraction), 0); // [km/s]
        var elements = new double[10];
        Assert.IsTrue(OrbitalMotion.TryWriteElements(EarthMu, r, v, elements));
        var orbit = new OrbitalMotion.PropagatedOrbit(elements, EarthMu);
        orbit.HyperbolicStateAt(0, out var position, out var velocity);
        Assert.Less(Unity.Mathematics.math.distance(position, r), 1e-6); // [km]
        Assert.Less(Unity.Mathematics.math.distance(velocity, v), 1e-9); // [km/s]
        Assert.AreEqual(0, orbit.HyperbolicElapsed(elements[5]), 1e-8); // [s]
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void MeasuredEscapeStatePreservesChiefVelocityAndFlightTime(int sign)
    {
        const double radius = 7000; // [km]
        const double excess = 1e-11;
        var r = new Unity.Mathematics.double3(radius, 0, 0); // [km]
        var v = new Unity.Mathematics.double3(0, System.Math.Sqrt(EarthMu * (2 + excess) / radius), 0); // [km/s]
        var elements = new double[10];
        Assert.IsTrue(OrbitalMotion.TryWriteElements(EarthMu, r, v, elements));
        var orbit = new OrbitalMotion.PropagatedOrbit(elements, EarthMu);
        // At this energy the parabolic limit at +/-90 degrees differs by less than a microsecond.
        double expected = sign * (4.0 / 3) * System.Math.Sqrt(2 * radius * radius * radius / EarthMu); // [s]
        Assert.AreEqual(expected, orbit.HyperbolicElapsed(sign * System.Math.PI / 2), 1e-6); // [s]
        orbit.HyperbolicStateAt(0, out var position, out var velocity);
        Assert.Less(Unity.Mathematics.math.distance(position, r), 1e-6); // [km]
        Assert.Less(Unity.Mathematics.math.distance(velocity, v), 1e-9); // [km/s]
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void NearEscapeMeanAnomalyRetainsTheCubicTerm(int sign)
    {
        double mean = OrbitalMotion.HyperbolicAnomalyToMeanAnomaly(sign * 1e-6, EscapeEccentricity);
        Assert.AreEqual(sign * EscapeMean, mean, 1e-30); // [rad]
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void NearEscapeSolverResolvesSmallSignedAnomalies(int sign)
    {
        double h = OrbitalMotion.MeanAnomalyToHyperbolicAnomaly(sign * EscapeMean, EscapeEccentricity);
        Assert.AreEqual(sign * 1e-6, h, 1e-18); // [rad]
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void NearEscapePropagationPreservesThePeriapsisAndElapsedTime(int sign)
    {
        const double periapsis = 7000; // [km]
        double a = -periapsis / (EscapeEccentricity - 1); // [km]
        var orbit = new OrbitalMotion.PropagatedOrbit(
            new[] { a, EscapeEccentricity, 0, 0, 0, 0, periapsis, 0, periapsis }, EarthMu);
        double dt = sign * EscapeMean * System.Math.Sqrt(-a * a * a / EarthMu); // [s]
        var expected = new Unity.Mathematics.double3(6650.000028959098, sign * 3130.495038998896, 0); // [km]
        Assert.Less(Unity.Mathematics.math.distance(expected, orbit.PositionAt(dt)), 1e-8); // [km]
        orbit.HyperbolicStateAt(dt, out var position, out var velocity);
        Assert.Less(Unity.Mathematics.math.distance(expected, position), 1e-8); // [km]
        double momentum = System.Math.Sqrt(EarthMu * periapsis * (1 + EscapeEccentricity)); // [km^2/s]
        Assert.AreEqual(momentum, position.x * velocity.y - position.y * velocity.x, 1e-7);
        Assert.AreEqual(dt, orbit.HyperbolicElapsed(System.Math.Atan2(expected.y, expected.x)), 1e-9); // [s]
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void OrdinaryFlybyAnomaliesKeepTheirDirection(int sign)
    {
        double mean = sign * 0.5321589732814345; // [rad]
        double h = sign * 0.8; // [rad]
        Assert.AreEqual(mean, OrbitalMotion.HyperbolicAnomalyToMeanAnomaly(h, 1.5), 1e-14);
        Assert.AreEqual(h, OrbitalMotion.MeanAnomalyToHyperbolicAnomaly(mean, 1.5), 1e-14);
    }
}
#endif
