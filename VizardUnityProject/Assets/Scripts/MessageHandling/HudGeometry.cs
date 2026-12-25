/*
 ISC License

 Copyright (c) 2026, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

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
using Google.Protobuf.Collections;
using UnityEngine;
using VizProtobufferMessage;

/// <summary>Geometry consumed by both the live receiver and recorded HUD playback.</summary>
internal static class HudGeometry
{
    private static bool FiniteVector3(RepeatedField<double> values) =>
        values.Count == 3 && float.IsFinite((float)values[0]) &&
        float.IsFinite((float)values[1]) && float.IsFinite((float)values[2]);

    internal static bool ValidDirection(RepeatedField<double> axis)
    {
        if (!FiniteVector3(axis)) return false;
        float x = (float)axis[0], y = (float)axis[1], z = (float)axis[2];
        float squared = x * x + y * y + z * z;
        return squared > 0 && float.IsFinite(squared);
    }

    internal static bool ValidMount(RepeatedField<double> position, RepeatedField<double> axis) =>
        FiniteVector3(position) && ValidDirection(axis);

    internal static string SensorError(VizMessage.Types.GenericSensor sensor)
    {
        if (!FiniteVector3(sensor.Position)) return "requires a three-component position.";
        var normal = sensor.NormalVector;
        if (!FiniteVector3(normal) || ((float)normal[0] == 0 && (float)normal[1] == 0 && (float)normal[2] == 0))
            return "requires a nonzero three-component normal vector.";
        // The first angle determines the mesh ring count for a circular sensor.
        // Some Basilisk configurations use a negative second angle for a cone.
        var angles = sensor.FieldOfView;
        const float fullCircle = 360; // [deg]
        if (angles.Count is < 1 or > 2 || !float.IsFinite((float)angles[0]) ||
            (float)angles[0] <= 0 || (float)angles[0] > fullCircle ||
            (angles.Count == 2 && (!float.IsFinite((float)angles[1]) || (float)angles[1] > fullCircle)))
            return "requires a valid field of view with one or two angles.";
        if (!float.IsFinite((float)sensor.Size)) return "requires a finite size.";
        return null;
    }

    // Old recordings and live streams can still specify size with field 3.
#pragma warning disable CS0612
    internal static double LegacyRadius(VizMessage.Types.MultiShape shape) => shape.Radius;
#pragma warning restore CS0612

    internal static Vector3 MultiShapeScale(VizMessage.Types.MultiShape shape, Vector3 defaultScale)
    {
        var dimensions = shape.Dimensions;
        if (dimensions.Count == 3)
        {
            // Lengths follow the same axis permutation as positions, without a sign flip.
            var scale = new Vector3((float)dimensions[1], (float)dimensions[2], (float)dimensions[0]);
            if (scale != Vector3.zero) return scale;
        }

        // Older writers may supply three zero dimensions alongside a radius.
        double radius = LegacyRadius(shape);
        return radius > 0 ? Vector3.one * (2f * (float)radius) : defaultScale;
    }

    internal static bool ValidEllipsoid(VizMessage.Types.Ellipsoid shape)
    {
        var axes = shape.SemiMajorAxes;
        // The mesh scales by the diameters. An omitted center defaults to the origin.
        return axes.Count == 3 && float.IsFinite(2f * (float)axes[0]) &&
            float.IsFinite(2f * (float)axes[1]) && float.IsFinite(2f * (float)axes[2]) &&
            (shape.Position.Count == 0 || FiniteVector3(shape.Position));
    }
}
