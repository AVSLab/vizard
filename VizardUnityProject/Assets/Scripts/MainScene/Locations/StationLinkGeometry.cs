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
/// Resolve links in inertial meters whenever the display changes physical
/// distances or model sizes. Only line vertices use the displayed positions.
/// </summary>
internal sealed class StationLinkGeometry
{
    private struct Receiver
    {
        internal GameObject owner;
        internal double3 position;
        internal Vector3 displayed;
        internal SpacecraftController craft;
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
    private bool spacecraftView;

    internal bool ShowInherited { get; set; } = true;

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
        bool local = Bodies.ViewIsLocal && Bodies.ViewIsSpacecraftLocal;
        if (updatedAt == Time.fixedTimeAsDouble && messageIndex == MessageList.CurrentIndex &&
            spacecraftView == local) return;
        spacecraftView = local;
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
            if (local && math.abs(craft.GetRatioProjectionToTrueDistanceFromCam() - 1) > 1e-6)
                projected.Add(obj);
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
                displayed = antenna.transform.position, craft = craft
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
            if (local && math.abs(OrbitLineProjection.ParentProjectionRatio(index, obj) - 1) > 1e-6)
                projected.Add(obj);
            obstacles.Add(new Obstacle { center = Position(index, false), radiusSquared = radius * radius });
        }

        if (local && projected.Count == 0) return;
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

    // Group small, distant spacecraft by direction from this station. A ray
    // needs to test only its own cell and the obstacles that span cells.
    // Reuse the lists across stations. Each obstacle belongs to just one list.
    private const int DirectionScale = 32;
    private const int MinIndexedObstacles = 32;
    private const int DirectRayCount = 8;
    private readonly Dictionary<int3, int> heads = new();
    private readonly List<int> next = new();
    private int commonHead;

    private void IndexObstacles(double3 start)
    {
        heads.Clear();
        next.Clear();
        commonHead = -1;
        for (int i = 0; i < obstacles.Count; ++i)
        {
            var obstacle = obstacles[i];
            var delta = obstacle.center - start;
            double distance = math.length(delta);
            if (!ReferenceEquals(obstacle.owner, null) && distance > 0)
            {
                var scaled = delta * (DirectionScale / distance);
                var cell = (int3)math.round(scaled);
                // For sphere radius r and center distance d, any intersecting
                // ray differs from the center direction by at most 2r/d.
                double margin = 2 * DirectionScale * math.sqrt(obstacle.radiusSquared) / distance;
                if (math.cmax(math.abs(scaled - cell)) + margin < 0.5)
                {
                    next.Add(heads.TryGetValue(cell, out int head) ? head : -1);
                    heads[cell] = i;
                    continue;
                }
            }
            // Planets and bodies near a cell boundary always get an exact test.
            next.Add(commonHead);
            commonHead = i;
        }
    }

    private bool Blocked(double3 start, double3 direction, double length, GameObject source,
                         GameObject target, bool indexed)
    {
        if (!indexed)
        {
            foreach (var obstacle in obstacles)
                if (obstacle.Blocks(start, direction, length, source, target)) return true;
            return false;
        }
        for (int i = commonHead; i >= 0; i = next[i])
            if (obstacles[i].Blocks(start, direction, length, source, target)) return true;
        var cell = (int3)math.round(direction * DirectionScale);
        if (heads.TryGetValue(cell, out int head))
            for (int i = head; i >= 0; i = next[i])
                if (obstacles[i].Blocks(start, direction, length, source, target)) return true;
        return false;
    }

    // Only nearby pairs in spacecraft view can use the original collider path.
    // Planet and heliocentric views exaggerate spacecraft sizes independently
    // from distances and may show sprites instead of the physical hulls.
    internal bool AppendLinks(DrawLocationMarker site, float fov, float range, FullLocationMethods result)
    {
        Refresh();
        bool allReceivers = !spacecraftView || projected.Contains(site.parentBody);
        var candidates = allReceivers ? receivers : projectedReceivers;
        if (candidates.Count == 0) return allReceivers;
        var start = StationPosition(site);
        double3 axis = math.normalize((double3)(float3)site.transform.forward);
        double limit = math.cos(math.radians(0.5 * fov));
        int rays = 0;
        bool indexed = false;
        foreach (var receiver in candidates)
        {
            if (receiver.owner == site.gameObject || receiver.owner == site.parentBody) continue;
            if (!result.TryLinkStyle(receiver.craft, out var color, out int pulseState)) continue;
            var offset = receiver.position - start;
            double distance = math.length(offset);
            if (distance <= 0 || (range > 0 && distance > range)) continue;
            var direction = offset / distance;
            if (math.dot(axis, direction) < limit) continue;
            // Avoid building an index for small fleets or narrow station cones.
            if (++rays > DirectRayCount && !indexed && obstacles.Count >= MinIndexedObstacles)
            {
                IndexObstacles(start);
                indexed = true;
            }
            if (!Blocked(start, direction, distance, site.parentBody, receiver.owner, indexed))
                result.AddLink(receiver.displayed, color, pulseState);
        }
        return allReceivers;
    }
}
