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
using System.Collections.Generic;
using VizProtobufferMessage;

/// <summary>Compare the layout used to build the scene with each live frame on the socket thread.</summary>
internal sealed class LiveSceneCompatibility
{
    private readonly VizMessage first;
    private readonly Dictionary<long, string> cameraParents = new Dictionary<long, string>();
    private readonly HashSet<long> seenCameras = new HashSet<long>();

    private static bool HasComponents(Google.Protobuf.Collections.RepeatedField<double> values, int count)
    {
        if (values.Count != count) return false;
        for (int i = 0; i < count; i++)
            if (!double.IsFinite(values[i])) return false;
        return true;
    }

    internal static string CheckState(VizMessage frame, bool requireSensorSetup)
    {
        if (frame.CurrentTime == null || !double.IsFinite(frame.CurrentTime.SimTimeElapsed))
            return "Every live update requires a timestamp with finite elapsed time.";
        for (int i = 0; i < frame.Spacecraft.Count; i++)
        {
            var craft = frame.Spacecraft[i];
            if (!HasComponents(craft.Position, 3) || !HasComponents(craft.Velocity, 3) ||
                !HasComponents(craft.Rotation, 3))
                return $"Spacecraft {i} requires three finite components each for position, velocity and rotation.";
            if (requireSensorSetup)
            {
                // The HUD reads these vectors once. Subsequent samples may contain
                // only the measurements and actuator states.
                for (int j = 0; j < craft.ReactionWheels.Count; j++)
                    if (!HudGeometry.ValidDirection(craft.ReactionWheels[j].SpinAxisVector))
                        return $"Invalid reaction wheel {j} on spacecraft {i}. Supply a nonzero XYZ spin axis.";
                for (int j = 0; j < craft.Thrusters.Count; j++)
                    if (!HudGeometry.ValidMount(craft.Thrusters[j].Position, craft.Thrusters[j].ThrustVector))
                        return MountError("thruster", j, i);
                for (int j = 0; j < craft.CSS.Count; j++)
                    if (!HudGeometry.ValidMount(craft.CSS[j].Position, craft.CSS[j].NormalVector))
                        return MountError("coarse sun sensor", j, i);
                for (int j = 0; j < craft.Transceivers.Count; j++)
                    if (!HudGeometry.ValidMount(craft.Transceivers[j].Position, craft.Transceivers[j].NormalVector))
                        return MountError("transceiver", j, i);
                for (int j = 0; j < craft.Lights.Count; j++)
                    if (!HudGeometry.ValidMount(craft.Lights[j].Position, craft.Lights[j].NormalVector))
                        return MountError("light", j, i);
                for (int j = 0; j < craft.GenericSensors.Count; j++)
                {
                    string problem = HudGeometry.SensorError(craft.GenericSensors[j]);
                    if (problem != null) return $"Generic sensor {j} on spacecraft {i} {problem}";
                }
            }
            for (int j = 0; j < craft.Ellipsoids.Count; j++)
            {
                var shape = craft.Ellipsoids[j];
                if (shape.IsOn == 1 && !HudGeometry.ValidEllipsoid(shape))
                    return $"Ellipsoid {j} on spacecraft {i} requires three finite axes and a valid position.";
            }
        }
        for (int i = 0; i < frame.CelestialBodies.Count; i++)
        {
            var body = frame.CelestialBodies[i];
            if (!HasComponents(body.Position, 3) || !HasComponents(body.Velocity, 3))
                return $"Celestial body {i} requires three finite components each for position and velocity.";
            // Older senders can omit the attitude or supply an all-zero matrix.
            if (body.Rotation.Count != 0 && !HasComponents(body.Rotation, 9))
                return $"Celestial body {i} requires nine finite components for a supplied rotation.";
        }
        return null;
    }

    private static string MountError(string type, int index, int spacecraft) =>
        $"Invalid {type} {index} on spacecraft {spacecraft}. Supply a finite XYZ position and a nonzero XYZ direction.";

    private static string CheckCameraParameters(VizMessage.Types.CameraConfig camera)
    {
        if (!CameraMessageUtilities.SupportsResolution(camera))
            return $"Camera {camera.CameraID} requires a width and height between " +
                   $"{CameraMessageUtilities.MinTextureDimension} and {CameraMessageUtilities.MaxTextureDimension} pixels.";
        if (camera.CameraPosB.Count != 3 || camera.CameraDirB.Count != 3)
            return $"Camera {camera.CameraID} requires three position and three orientation components.";
        for (int axis = 0; axis < 3; axis++)
        {
            if (!float.IsFinite((float)camera.CameraPosB[axis]) || !float.IsFinite((float)camera.CameraDirB[axis]))
                return $"Camera {camera.CameraID} has an invalid position or orientation.";
        }
        if (!float.IsFinite((float)camera.FieldOfView))
            return $"Camera {camera.CameraID} has an invalid field of view.";
        return null;
    }

    internal static string CheckInitialCameras(VizMessage frame)
    {
        if (frame.Cameras.Count == 0) return null;
        var ids = new HashSet<long>();
        var mountCounts = new Dictionary<string, int>();
        for (int i = 0; i < frame.Spacecraft.Count; i++)
        {
            string name = SpacecraftFactory.SceneName(frame.Spacecraft[i].SpacecraftName, i);
            mountCounts.TryGetValue(name, out int count);
            mountCounts[name] = count + 1;
        }
        foreach (var camera in frame.Cameras)
        {
            if (camera.CameraID < 0) return $"Invalid negative camera ID {camera.CameraID}.";
            if (!ids.Add(camera.CameraID)) return $"Repeated camera ID {camera.CameraID}.";
            if (camera.ParentName.Length == 0)
            {
                if (frame.Spacecraft.Count == 0) return $"Camera {camera.CameraID} requires a spacecraft parent.";
            }
            else if (!mountCounts.TryGetValue(camera.ParentName, out int matches))
                return $"Camera {camera.CameraID} refers to unknown spacecraft parent '{camera.ParentName}'.";
            else if (matches > 1)
                return $"Camera {camera.CameraID} refers to ambiguous spacecraft parent '{camera.ParentName}'.";
            string error = CheckCameraParameters(camera);
            if (error != null) return error;
        }
        return null;
    }

    internal LiveSceneCompatibility(VizMessage firstMessage)
    {
        first = firstMessage;
        foreach (var camera in first.Cameras)
            cameraParents[camera.CameraID] = camera.ParentName;
    }

    // Match the overrides applied by UserGUISettings at scene creation. The
    // listener cannot resolve inherited values from mutable Unity preferences.
    private static string ChangedLighting(VizMessage.Types.VizSettingsPb original,
        VizMessage.Types.VizSettingsPb incoming)
    {
        static float Sun(double value) => (float)value > 0 ? (float)value : 0;
        static float Ambient(double value) => value >= 0 ? System.Math.Min((float)value, 1f) : -1;
        static float Shadow(double value) => value is >= 0 and <= 1 ? (float)value : -1;
        static int Attenuation(int value) => value is -1 or 1 ? value : 0;

        if (Sun(original?.SunIntensity ?? 0) != Sun(incoming.SunIntensity))
            return "sun intensity";
        if (Ambient(original?.Ambient ?? -1) != Ambient(incoming.Ambient))
            return "ambient intensity";
        if (Shadow(original?.SpacecraftShadowBrightness ?? -1) != Shadow(incoming.SpacecraftShadowBrightness))
            return "spacecraft shadow brightness";
        if (Attenuation(original?.AttenuateSunLightWithDistance ?? 0) != Attenuation(incoming.AttenuateSunLightWithDistance))
            return "sunlight attenuation";
        return null;
    }

    // Return a short ASCII diagnostic suitable for both the console and the SIM_UPDATE reply.
    // Compare the ordered arrays directly to avoid allocating a second snapshot on each frame.
    internal string GetMismatch(VizMessage frame) => GetMismatch(frame, out _);

    internal string GetMismatch(VizMessage frame, out bool structural)
    {
        structural = true;
        if (first.Spacecraft.Count != frame.Spacecraft.Count)
            return $"Expected {first.Spacecraft.Count} spacecraft, received {frame.Spacecraft.Count}.";
        if (first.CelestialBodies.Count != frame.CelestialBodies.Count)
            return $"Expected {first.CelestialBodies.Count} celestial bodies, received {frame.CelestialBodies.Count}.";

        // Basilisk includes settings on the first update of each run. Later updates may omit
        // first-frame fields such as the parent of an articulated panel or a model key.
        bool initial = frame.Settings != null;
        for (int i = 0; i < first.Spacecraft.Count; i++)
        {
            var expected = first.Spacecraft[i];
            var actual = frame.Spacecraft[i];
            if (expected.SpacecraftName != actual.SpacecraftName)
                return $"The spacecraft name at index {i} changed.";
            if ((initial || actual.ParentSpacecraftName.Length != 0) &&
                expected.ParentSpacecraftName != actual.ParentSpacecraftName)
                return $"The parent of spacecraft at index {i} changed.";
            if ((initial || actual.ModelDictionaryKey.Length != 0) &&
                expected.ModelDictionaryKey != actual.ModelDictionaryKey)
                return $"The spacecraft model at index {i} changed.";

            if (initial && (expected.SpacecraftSprite != actual.SpacecraftSprite ||
                            expected.LogoTexture != actual.LogoTexture))
                return $"The spacecraft sprite or logo at index {i} changed.";

            // HUD components retain indices into these arrays while their telemetry changes.
            if (expected.ReactionWheels.Count != actual.ReactionWheels.Count)
                return $"The number of reaction wheels on spacecraft at index {i} changed.";
            // Wheel mounts and panel limits come from the first setup. Speed and
            // torque are telemetry, and sparse updates may omit all four setup fields.
            if (initial)
            {
                for (int j = 0; j < expected.ReactionWheels.Count; j++)
                {
                    var wheel = expected.ReactionWheels[j];
                    var incomingWheel = actual.ReactionWheels[j];
                    if (!wheel.Position.Equals(incomingWheel.Position) ||
                        !wheel.SpinAxisVector.Equals(incomingWheel.SpinAxisVector) ||
                        wheel.MaxSpeed != incomingWheel.MaxSpeed || wheel.MaxTorque != incomingWheel.MaxTorque)
                        return $"The reaction wheel at index {j} on spacecraft {i} changed its mount or limits.";
                }
            }
            if (expected.Thrusters.Count != actual.Thrusters.Count)
                return $"The number of thrusters on spacecraft at index {i} changed.";
            if (expected.CSS.Count != actual.CSS.Count || expected.GenericSensors.Count != actual.GenericSensors.Count)
                return $"The sensor counts on spacecraft at index {i} changed.";
            if (initial)
            {
                // The HUD builds these mounts once. Thrust and sensor readings remain live.
                for (int j = 0; j < expected.Thrusters.Count; j++)
                {
                    var thruster = expected.Thrusters[j];
                    var incoming = actual.Thrusters[j];
                    if (!thruster.Position.Equals(incoming.Position) ||
                        !thruster.ThrustVector.Equals(incoming.ThrustVector) ||
                        thruster.ThrusterTag != incoming.ThrusterTag || thruster.MaxThrust != incoming.MaxThrust)
                        return $"Thruster {j} on spacecraft {i} changed its mount, group or limit.";
                }
                for (int j = 0; j < expected.CSS.Count; j++)
                {
                    var sensor = expected.CSS[j];
                    var incoming = actual.CSS[j];
                    if (!sensor.Position.Equals(incoming.Position) ||
                        !sensor.NormalVector.Equals(incoming.NormalVector) ||
                        sensor.FieldOfView != incoming.FieldOfView || sensor.CSSGroupID != incoming.CSSGroupID ||
                        sensor.MinMsmt != incoming.MinMsmt || sensor.MaxMsmt != incoming.MaxMsmt)
                        return $"Sun sensor {j} on spacecraft {i} changed its mount, group or calibration.";
                }
            }
            if (expected.Transceivers.Count != actual.Transceivers.Count ||
                expected.StorageDevices.Count != actual.StorageDevices.Count || expected.Lights.Count != actual.Lights.Count)
                return $"The transceiver, storage or light counts on spacecraft at index {i} changed.";
            if (initial)
            {
                // Compare the fields used to build the HUD once. Activity, visibility
                // and animation speed can change on every telemetry packet.
                for (int j = 0; j < expected.GenericSensors.Count; j++)
                {
                    var a = expected.GenericSensors[j];
                    var b = actual.GenericSensors[j];
                    if (!a.Position.Equals(b.Position) || !a.NormalVector.Equals(b.NormalVector) ||
                        !a.FieldOfView.Equals(b.FieldOfView) || a.Size != b.Size ||
                        a.Label != b.Label || !a.Color.Equals(b.Color))
                        return $"Generic sensor {j} on spacecraft {i} changed its mount or configuration.";
                }
                for (int j = 0; j < expected.StorageDevices.Count; j++)
                {
                    var a = expected.StorageDevices[j];
                    var b = actual.StorageDevices[j];
                    if (a.Label != b.Label || a.Units != b.Units || !a.Color.Equals(b.Color) ||
                        !a.Thresholds.Equals(b.Thresholds))
                        return $"Storage device {j} on spacecraft {i} changed its identity, units or display settings.";
                }
                for (int j = 0; j < expected.Transceivers.Count; j++)
                {
                    var a = expected.Transceivers[j];
                    var b = actual.Transceivers[j];
                    if (!a.Position.Equals(b.Position) || !a.NormalVector.Equals(b.NormalVector) ||
                        a.FieldOfView != b.FieldOfView || a.Label != b.Label || !a.Color.Equals(b.Color))
                        return $"Transceiver {j} on spacecraft {i} changed its mount or configuration.";
                }
                for (int j = 0; j < expected.Lights.Count; j++)
                {
                    var a = expected.Lights[j];
                    var b = actual.Lights[j];
                    if (!a.Position.Equals(b.Position) || !a.NormalVector.Equals(b.NormalVector) ||
                        a.FieldOfView != b.FieldOfView || a.Label != b.Label || !a.Color.Equals(b.Color) ||
                        a.Intensity != b.Intensity || a.GammaSaturation != b.GammaSaturation || a.Range != b.Range ||
                        a.ShowLightMarker != b.ShowLightMarker || a.MarkerDiameter != b.MarkerDiameter ||
                        a.ShowLensFlare != b.ShowLensFlare || a.LensFlareBrightness != b.LensFlareBrightness ||
                        a.LensFlareFadeSpeed != b.LensFlareFadeSpeed)
                        return $"Light {j} on spacecraft {i} changed its mount or configuration.";
                }
            }
            if (expected.MultiShapes.Count != actual.MultiShapes.Count || expected.Ellipsoids.Count != actual.Ellipsoids.Count)
                return $"The shape counts on spacecraft at index {i} changed.";
            if (initial)
            {
                // The HUD reads only charge and on/off state after initialization.
                for (int j = 0; j < expected.MultiShapes.Count; j++)
                {
                    var a = expected.MultiShapes[j];
                    var b = actual.MultiShapes[j];
                    if (a.Shape != b.Shape || !a.Position.Equals(b.Position) || !a.Rotation.Equals(b.Rotation) ||
                        !a.Dimensions.Equals(b.Dimensions) || HudGeometry.LegacyRadius(a) != HudGeometry.LegacyRadius(b) ||
                        a.MaxValue != b.MaxValue ||
                        !a.PositiveColor.Equals(b.PositiveColor) || !a.NegativeColor.Equals(b.NegativeColor) ||
                        a.NeutralOpacity != b.NeutralOpacity)
                        return $"Multi-shape {j} on spacecraft {i} changed its geometry or charge display settings.";
                }
            }
        }

        for (int i = 0; i < first.CelestialBodies.Count; i++)
        {
            var expected = first.CelestialBodies[i];
            var actual = frame.CelestialBodies[i];
            if (expected.BodyName != actual.BodyName)
                return $"The celestial body name at index {i} changed.";
            if ((initial || actual.ModelDictionaryKey.Length != 0) &&
                expected.ModelDictionaryKey != actual.ModelDictionaryKey)
                return $"The celestial body model at index {i} changed.";

            // Scene creation consumes these constants once. A full setup must preserve
            // the same overrides, while ordinary telemetry may omit any of them.
            if ((initial || actual.Mu != 0) && expected.Mu != actual.Mu)
                return $"The gravity parameter of celestial body {i} changed.";
            if ((initial || actual.RadiusEq != 0) && expected.RadiusEq != actual.RadiusEq)
                return $"The equatorial radius of celestial body {i} changed.";
            if ((initial || actual.RadiusRatio != 0) && expected.RadiusRatio != actual.RadiusRatio)
                return $"The polar radius ratio of celestial body {i} changed.";
        }

        // Atmosphere materials are selected once. A subscriber awaiting its first
        // settings block can still bind either value before scene construction.
        if (initial && (first.Settings != null || MessageList.SettingsMessageReceived ||
                        MessageList.BroadcastSettingsExpired) &&
            (first.Settings?.AtmospheresOff == 1) != (frame.Settings.AtmospheresOff == 1))
            return "The atmosphere setting changed. Restart Vizard to change the atmosphere.";

        if (initial)
        {
            string lighting = ChangedLighting(first.Settings, frame.Settings);
            if (lighting != null)
                return $"The {lighting} setting changed. Restart Vizard to change lighting.";
        }

        // Custom geometry is imported once. ModelDictionaryKey can be empty for
        // both runs even when a different mesh or transform was supplied.
        if (initial && first.Settings == null && MessageList.BroadcastSettingsExpired &&
            frame.Settings.CustomModels.Count != 0)
            return "Broadcast settings expired before custom models were loaded.";
        if (initial && first.Settings != null)
        {
            var original = first.Settings.CustomModels;
            var incoming = frame.Settings.CustomModels;
            if (original.Count != incoming.Count)
                return $"Expected {original.Count} custom models, received {incoming.Count}.";
            for (int i = 0; i < original.Count; i++)
                if (!original[i].Equals(incoming[i]))
                    return $"The custom model at index {i} changed.";
        }

        // CameraMessageUtilities looks up cameras by ID and can reuse first-frame configuration.
        if (initial && first.Cameras.Count != frame.Cameras.Count)
            return $"Expected {first.Cameras.Count} cameras, received {frame.Cameras.Count}.";
        // Finish checking IDs and mounts even if an earlier camera has bad telemetry.
        string parameterError = null;
        seenCameras.Clear();
        for (int i = 0; i < frame.Cameras.Count; i++)
        {
            var camera = frame.Cameras[i];
            if (!cameraParents.TryGetValue(camera.CameraID, out string parent) || !seenCameras.Add(camera.CameraID))
                return $"Unexpected or repeated camera ID {camera.CameraID}.";
            if (parent != camera.ParentName)
                return $"The parent of camera {camera.CameraID} changed.";
            parameterError ??= CheckCameraParameters(camera);
        }

        structural = false;
        return parameterError;
    }
}
