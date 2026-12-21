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
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using Bodies = CelestialBodyStateUtilities;

/// <summary>
/// Resolve links with projected endpoints in inertial meters. A station moves
/// with its parent, but each spacecraft is projected at its own distance.
/// Only use the displayed positions when submitting the line vertices.
/// </summary>
internal sealed class StationLinkGeometry
{
    private struct Receiver
    {
        internal GameObject owner;
        internal double3 position;
        internal Vector3 displayed;
    }

    private struct Obstacle
    {
        internal GameObject owner;
        internal double3 center;
        internal double radiusSquared;
        internal Vector3 extents;
        internal Quaternion inverseRotation;

        internal bool Blocks(double3 start, double3 direction, double length, GameObject source, GameObject target)
        {
            // Subtract in double precision before testing meter-sized vehicles at AU distances.
            double3 delta = center - start;
            double along = math.clamp(math.dot(delta, direction), 0, length);
            double3 closest = direction * along - delta;
            if (math.lengthsq(closest) >= radiusSquared) return false;
            if (ReferenceEquals(owner, null))
            {
                // The station may lie just inside the spherical planet model.
                // Only an interior closest point crosses the horizon.
                return along > 0 && along < length;
            }
            if (owner == source || owner == target) return false;

            // Test the short part of the segment inside the bounding sphere
            // against the oriented model bounds, independent of sprite scale.
            double reach = math.sqrt(radiusSquared);
            double first = math.max(0, along - reach);
            var origin = inverseRotation * (Vector3)(float3)(closest - direction * (along - first));
            var local = inverseRotation * (Vector3)(float3)direction;
            var box = new Bounds(Vector3.zero, 2 * extents);
            return box.Contains(origin) || (box.IntersectRay(new Ray(origin, local), out float hit) &&
                                             hit < length - first);
        }
    }

    private readonly List<Receiver> receivers = new();
    private readonly List<Receiver> projectedReceivers = new();
    private readonly List<Obstacle> obstacles = new();
    private readonly Dictionary<DrawLocationMarker, double3> stations = new();
    private readonly HashSet<GameObject> projected = new();
    private double updatedAt = double.NaN;
    private int messageIndex;

    internal bool IsProjectedReceiver(GameObject obj) => projected.Contains(obj);

    private static double3 Position(int index, bool spacecraft) =>
        OrbitVectorMath.TransformFromBSKCStoUnity(MainCameraUtilities.ObjectPositionBSK(index, spacecraft));

    private double3 StationPosition(DrawLocationMarker site)
    {
        if (stations.TryGetValue(site, out var position)) return position;
        var xyz = site.GetRawAntennaPosition();
        return stations[site] = new double3(xyz[0], xyz[1], xyz[2]);
    }

    private void AddReceiver(Receiver receiver)
    {
        receivers.Add(receiver);
        if (projected.Contains(receiver.owner)) projectedReceivers.Add(receiver);
    }

    // One snapshot per physics step for all communication stations in this scene.
    private void Refresh()
    {
        if (updatedAt == Time.fixedTimeAsDouble && messageIndex == MessageList.CurrentIndex) return;
        updatedAt = Time.fixedTimeAsDouble;
        messageIndex = MessageList.CurrentIndex;
        receivers.Clear();
        projectedReceivers.Clear();
        stations.Clear();
        obstacles.Clear();
        projected.Clear();
        foreach (var obj in SpacecraftStateUtilities.SpacecraftList)
        {
            if (!obj || !obj.activeInHierarchy || !obj.TryGetComponent<SpacecraftController>(out var craft)) continue;
            if (math.abs(craft.GetRatioProjectionToTrueDistanceFromCam() - 1) > 1e-6) projected.Add(obj);
            var position = Position(craft.spacecraftIndex, true);
            var rotation = SpacecraftStateUtilities.GetSpacecraftOrientationUnityCS(craft.spacecraftIndex);
            if (craft.spacecraftModel && craft.spacecraftModel.TryGetComponent<ModelBounds>(out var bounds))
            {
                obstacles.Add(new Obstacle
                {
                    owner = obj, center = position + (float3)(rotation * bounds.unitModelCenter),
                    radiusSquared = bounds.unitModelExtents.sqrMagnitude, extents = bounds.unitModelExtents,
                    inverseRotation = Quaternion.Inverse(rotation)
                });
            }
            var antenna = craft.antennaCollider;
            if (!antenna || !antenna.activeInHierarchy ||
                !antenna.TryGetComponent<Collider>(out var collider) || !collider.enabled) continue;
            AddReceiver(new Receiver
            {
                owner = obj, position = position + (float3)(rotation * antenna.transform.localPosition),
                displayed = antenna.transform.position
            });
        }

        foreach (var obj in Bodies.CelestialBodiesList)
        {
            if (!obj || !obj.activeInHierarchy) continue;
            int index;
            double radius;
            if (obj.TryGetComponent<PlanetController>(out var planet))
            {
                index = planet.planetIndex;
                radius = planet.planetRadius;
            }
            else if (obj.TryGetComponent<SunBuilder>(out var sun))
            {
                index = Bodies.SunIndex;
                radius = sun.sunRadius;
            }
            else continue;
            if (math.abs(OrbitLineProjection.ParentProjectionRatio(index, obj) - 1) > 1e-6) projected.Add(obj);
            obstacles.Add(new Obstacle { center = Position(index, false), radiusSquared = radius * radius });
        }

        if (projected.Count == 0) return;
        foreach (var site in Bodies.LocationsDictionary.Values)
        {
            if (!site || !site.AntennaVisible) continue;
            if (projected.Contains(site.parentBody)) projected.Add(site.gameObject);
            AddReceiver(new Receiver
            {
                owner = site.gameObject, position = StationPosition(site), displayed = site.transform.position
            });
        }
    }

    // For an unprojected transmitter, handle only projected receivers. The
    // existing trigger and collider tests still handle all other pairs.
    internal bool AppendLinks(DrawLocationMarker site, float fov, float range, List<Vector3> result)
    {
        Refresh();
        bool sourceProjected = projected.Contains(site.parentBody);
        var candidates = sourceProjected ? receivers : projectedReceivers;
        if (candidates.Count == 0) return sourceProjected;
        var start = StationPosition(site);
        double3 axis = math.normalize((double3)(float3)site.transform.forward);
        double limit = math.cos(math.radians(0.5 * fov));
        foreach (var receiver in candidates)
        {
            if (receiver.owner == site.gameObject || receiver.owner == site.parentBody) continue;
            var offset = receiver.position - start;
            double distance = math.length(offset);
            if (distance <= 0 || (range > 0 && distance > range)) continue;
            var direction = offset / distance;
            if (math.dot(axis, direction) < limit) continue;
            bool blocked = false;
            foreach (var obstacle in obstacles)
            {
                if (!obstacle.Blocks(start, direction, distance, site.parentBody, receiver.owner)) continue;
                blocked = true;
                break;
            }
            if (!blocked) result.Add(receiver.displayed);
        }
        return sourceProjected;
    }
}
