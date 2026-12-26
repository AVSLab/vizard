// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using Unity.Mathematics;
using VizProtobufferMessage;
using Spacecraft = VizProtobufferMessage.VizMessage.Types.Spacecraft;

/// <summary>Inertial state of the aggregate center of mass for each plotted sample.</summary>
internal static class OrbitState
{
    // Rotate the body-frame displacement with this sample's attitude, including for history and seeks.
    // A present zero is valid. Older files and effectors use their reported origin.
    internal static bool TryOffset(Spacecraft craft, out double3 offset)
    {
        offset = default;
        var c = craft.CenterOfMassB;
        if (c == null || craft.ParentSpacecraftName.Length != 0) return false;
        if (c.X == 0 && c.Y == 0 && c.Z == 0) return true;
        var mrp = craft.Rotation;
        if (mrp.Count != 3) return false;
        System.Span<double> bn = stackalloc double[9];
        OrbitVectorMath.WriteMRPToDCM(mrp[0], mrp[1], mrp[2], bn);
        // Transpose [BN] to rotate c_B into inertial axes.
        var delta = new double3(
            bn[0] * c.X + bn[3] * c.Y + bn[6] * c.Z,
            bn[1] * c.X + bn[4] * c.Y + bn[7] * c.Z,
            bn[2] * c.X + bn[5] * c.Y + bn[8] * c.Z);
        if (!math.all(math.isfinite(delta))) return false;
        offset = delta;
        return true;
    }

    private static double3 Vector(Google.Protobuf.Collections.RepeatedField<double> values) =>
        new double3(values[0], values[1], values[2]);

    // A body-fixed frame follows its physical origin even when the mass distribution changes.
    internal static double3 BodyOrigin(VizMessage message, int index, bool spacecraft) =>
        Vector(spacecraft ? message.Spacecraft[index].Position : message.CelestialBodies[index].Position);

    internal static double3 Position(Spacecraft craft)
    {
        TryOffset(craft, out var offset);
        return Vector(craft.Position) + offset;
    }

    internal static double3 Position(VizMessage message, int index, bool spacecraft) =>
        spacecraft ? Position(message.Spacecraft[index]) : Vector(message.CelestialBodies[index].Position);

    internal static (double3 position, double3 velocity) State(Spacecraft craft)
    {
        // An articulated C can move through B with a different velocity, even at zero offset.
        bool hasCenter = TryOffset(craft, out var offset);
        var velocity = Vector(craft.Velocity);
        if (hasCenter && craft.CenterOfMassVelocity.Count == 3)
        {
            var centerVelocity = Vector(craft.CenterOfMassVelocity);
            if (math.all(math.isfinite(centerVelocity))) velocity = centerVelocity;
        }
        return (Vector(craft.Position) + offset, velocity);
    }

    // Orbital frames and elements always use the same parent-relative state, in meters and m/s.
    internal static (double3 position, double3 velocity) RelativeToParent(
        VizMessage message, int index, int parentIndex, bool spacecraft = true)
    {
        var parent = message.CelestialBodies[parentIndex];
        var (position, velocity) = spacecraft
            ? State(message.Spacecraft[index])
            : (Vector(message.CelestialBodies[index].Position), Vector(message.CelestialBodies[index].Velocity));
        return (position - Vector(parent.Position), velocity - Vector(parent.Velocity));
    }
}
