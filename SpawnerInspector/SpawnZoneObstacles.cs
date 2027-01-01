using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace SpawnerInspector
{
    // Finds what blocks a spawn point inside the zone. ZoneSystem.IsBlocked raycasts straight down
    // the whole column on m_blockRayMask ("Default", "static_solid", "Default_small", "piece", the
    // terrain is not in it), so a spot is blocked exactly when a collider on that mask stands above
    // it. Collecting those colliders and reducing them to their ground footprint gives the blocked
    // area as outlines instead of sampling it point by point.
    internal static class SpawnZoneObstacles
    {
        // Same layer mask as ZoneSystem.Awake gives m_blockRayMask.
        private const string BlockMaskLayers = "Default,static_solid,Default_small,piece";

        // The exact column IsBlocked raycasts: its ray starts 2000 m above the point and reaches
        // 10000 m down (see ZoneSystem.IsBlocked), so every collider in that range blocks — a
        // floor piece buried below the zone included. The query must also follow the game's
        // global trigger setting, which the raycast uses by default.
        private const float QueryAbove = 2000f;
        private const float QueryBelow = 8000f;

        // ZoneSystem.FindFloor starts its ray one metre above the point it is given, so this is
        // where a floor check leaves from.
        private const float FloorClearance = 1f;

        private const int CircleSegments = 12;
        private const int MaxMeshVertices = 4000;

        // Length of one segment of the column the collection asks in. A single ten-kilometre
        // capsule stops reporting colliders near its axis — measured in game, a piece 3.9 m from
        // the axis was lost at 8000 m and found again at 4000 m and every shorter length — so the
        // reach is asked in pieces that stay well inside that reliable range. Consecutive segments
        // share an endpoint, and each capsule's end cap reaches a radius beyond it, so nothing
        // falls between two of them.
        private const float SegmentLength = 1000f;

        private static readonly Comparison<Vector2> ByXThenY = (a, b) =>
            a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y);

        private static readonly FieldInfo _blockMaskField = typeof(ZoneSystem).GetField(
            "m_blockRayMask",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
        );

        private static int _blockMask;

        // Instance ids already gathered in the current column, so a collider found by two
        // consecutive segments is only painted once.
        private static readonly HashSet<int> _seen = new HashSet<int>();

        // One footprint per collider overlapped by the zone's column; the caller clips them to the
        // disc, since a large piece can stick out of the spawn area. `owners` receives the collider
        // of each footprint, index for index, so a painted area can name the object it stands for.
        internal static void Collect(
            ZoneSystem zone,
            Vector3 origin,
            float radius,
            List<List<Vector2>> footprints,
            List<Collider> owners
        )
        {
            int mask = BlockMask(zone);
            if (mask == 0)
                return;

            var hits = new List<Collider>();
            Gather(mask, origin, radius, hits);

            for (int i = 0; i < hits.Count; i++)
            {
                var footprint = new List<Vector2>();
                if (TryBuildFootprint(hits[i], footprint))
                {
                    footprints.Add(footprint);
                    owners.Add(hits[i]);
                }
            }
        }

        // Every collider standing in the column the game's block check covers, asked in segments
        // (see SegmentLength) and kept once each, so a collider lying on a seam is not counted
        // twice.
        internal static void Gather(int mask, Vector3 origin, float radius, List<Collider> into)
        {
            into.Clear();
            _seen.Clear();

            for (float from = QueryAbove; from > -QueryBelow; from -= SegmentLength)
            {
                float to = Mathf.Max(from - SegmentLength, -QueryBelow);

                Collider[] hits = Physics.OverlapCapsule(
                    origin + Vector3.up * from,
                    origin + Vector3.up * to,
                    radius,
                    mask,
                    QueryTriggerInteraction.UseGlobal
                );

                for (int i = 0; i < hits.Length; i++)
                {
                    if (hits[i] != null && _seen.Add(hits[i].GetInstanceID()))
                        into.Add(hits[i]);
                }
            }
        }

        // Read once: the mask is set in ZoneSystem.Awake and never changes. Also used to name
        // what IsBlocked hit, so both stay on the exact same mask.
        internal static int BlockMask(ZoneSystem zone)
        {
            if (_blockMask != 0)
                return _blockMask;

            if (_blockMaskField != null && zone != null)
            {
                object value = _blockMaskField.GetValue(zone);
                if (value is int mask && mask != 0)
                {
                    _blockMask = mask;

                    return _blockMask;
                }
            }

            // Fallback when the field is renamed by a game update.
            _blockMask = LayerMask.GetMask(BlockMaskLayers.Split(','));

            return _blockMask;
        }

        // The first collider IsBlocked's own ray meets at this point: what rejected the point, and
        // the object SpawnZoneMap paints when the overlap collection above missed it.
        internal static Collider Blocker(Vector3 point)
        {
            Vector3 from = point;
            from.y += 2000f;

            return Physics.Raycast(
                from,
                Vector3.down,
                out RaycastHit hit,
                10000f,
                BlockMask(ZoneSystem.instance)
            )
                ? hit.collider
                : null;
        }

        // The object the floor check's ray starts inside at this point, if an object is what takes
        // the spot. That ray leaves from one metre above the point and meets nothing when it begins
        // inside a collider, so something solid is above the point — and the block ray names it
        // when it is an object rather than the terrain. The collider only counts when it spans the
        // start's own height: a piece reaching it from below or above (a rock the point is buried
        // in) rather than a roof standing over it, which the floor ray passes under. Null therefore
        // means the terrain is what stands above the point.
        internal static Collider Enclosing(Vector3 point)
        {
            int mask = BlockMask(ZoneSystem.instance);
            if (mask == 0)
                return null;

            Vector3 start = point + Vector3.up * FloorClearance;

            if (
                !Physics.Raycast(
                    start + Vector3.up * QueryAbove,
                    Vector3.down,
                    out RaycastHit hit,
                    QueryAbove + QueryBelow,
                    mask,
                    QueryTriggerInteraction.UseGlobal
                )
            )
            {
                return null;
            }

            return hit.point.y > start.y && hit.collider.bounds.min.y < start.y
                ? hit.collider
                : null;
        }

        internal static string Name(Collider collider)
        {
            if (collider == null)
                return "an unidentified collider";

            Transform owner = collider.transform;
            string path = owner.parent != null ? $"{owner.parent.name}/{owner.name}" : owner.name;
            string layer = LayerMask.LayerToName(collider.gameObject.layer);

            return $"\"{path}\" ({layer}{(collider.isTrigger ? ", trigger" : "")})";
        }

        // Why the ground under this point stays green although the game's block ray meets an
        // object there. The collection's own query is replayed in the pointed-at column: when it
        // does not return the collider, the overlap query is what misses it; when it does, the
        // footprint the collider reduces to is the part that loses the point. Naming that branch is
        // what a missing footprint is found from, instead of widening the mask on a guess.
        // The returned text is short enough for the hover label; `detail` carries the measurement
        // for the log, where the exact query that lost the collider is read from.
        internal static string Missing(Collider collider, Vector3 point, out string detail)
        {
            detail = "nothing";

            if (collider == null)
                return "nothing";

            int mask = BlockMask(ZoneSystem.instance);

            // The collection's own query, replayed exactly as the capture runs it. When even that
            // misses the collider the block ray meets, the query is what loses it; asking the same
            // radius once as a single long capsule and once on the point says how far off that is.
            if (mask != 0 && SpawnZoneMap.Radius > 0f)
            {
                var gathered = new List<Collider>();

                Gather(mask, SpawnZoneMap.Origin, SpawnZoneMap.Radius, gathered);

                if (!gathered.Contains(collider))
                {
                    bool single = Returns(
                        mask,
                        SpawnZoneMap.Origin,
                        QueryAbove,
                        QueryBelow,
                        SpawnZoneMap.Radius,
                        collider,
                        out int singleCount
                    );
                    bool onPoint = Returns(
                        mask,
                        point,
                        QueryAbove,
                        QueryBelow,
                        SpawnZoneMap.Radius,
                        collider,
                        out int pointCount
                    );
                    Bounds bounds = collider.bounds;
                    float axis = new Vector2(
                        bounds.center.x - SpawnZoneMap.Origin.x,
                        bounds.center.z - SpawnZoneMap.Origin.z
                    ).magnitude;

                    detail = string.Format(
                        CultureInfo.InvariantCulture,
                        "the collection's {0:0} m segments miss it ({1} collider(s) gathered; the "
                            + "same radius as one {2:0} m capsule returns {3} and {4} it, on the "
                            + "point {5} and {6} it; its bounds sit {7:0.##} m from the axis, "
                            + "{8:0.##} x {9:0.##} m wide)",
                        SegmentLength,
                        gathered.Count,
                        QueryAbove + QueryBelow,
                        singleCount,
                        single ? "returns" : "loses",
                        pointCount,
                        onPoint ? "returns" : "loses",
                        axis,
                        bounds.size.x,
                        bounds.size.z
                    );

                    return "the collection misses it";
                }
            }

            var footprint = new List<Vector2>();

            if (!TryBuildFootprint(collider, footprint))
            {
                detail = "its footprint is empty";

                return "no footprint";
            }

            if (!Covers(footprint, point.x, point.z))
            {
                detail = "its footprint does not cover this point";

                return "footprint off the point";
            }

            // Painted outlines name the collider they were made from, so the map itself says
            // whether the footprint survived the clip to the disc. A painted footprint that covers
            // the point is the map agreeing with the game: the coordinate is blocked on purpose.
            if (Painted(collider))
            {
                detail = "its footprint is painted over this point";

                return "painted";
            }

            detail = "the capture dropped its footprint after building it";

            return "collection lost it";
        }

        // Whether an overlap capsule of this radius, spanning this much above and below the given
        // point, reports the collider.
        private static bool Returns(
            int mask,
            Vector3 around,
            float above,
            float below,
            float radius,
            Collider collider,
            out int count
        )
        {
            Collider[] hits = Physics.OverlapCapsule(
                around + Vector3.up * above,
                around - Vector3.up * below,
                radius,
                mask,
                QueryTriggerInteraction.UseGlobal
            );

            count = hits.Length;

            return Array.IndexOf(hits, collider) >= 0;
        }

        private static bool Painted(Collider collider)
        {
            for (int i = 0; i < SpawnZoneMap.ObstacleOwners.Count; i++)
            {
                if (SpawnZoneMap.ObstacleOwners[i] == collider)
                    return true;
            }

            return false;
        }

        private static bool Covers(List<Vector2> polygon, float x, float z)
        {
            bool inside = false;

            for (int i = 0, previous = polygon.Count - 1; i < polygon.Count; previous = i++)
            {
                Vector2 a = polygon[i];
                Vector2 b = polygon[previous];

                if (a.y > z == b.y > z)
                    continue;

                float cross = (b.x - a.x) * (z - a.y) / (b.y - a.y) + a.x;

                if (x < cross)
                    inside = !inside;
            }

            return inside;
        }

        internal static bool TryBuildFootprint(Collider collider, List<Vector2> footprint)
        {
            switch (collider)
            {
                case BoxCollider box:
                    AddBox(box, footprint);
                    break;
                case SphereCollider sphere:
                    AddCircle(
                        sphere.transform.TransformPoint(sphere.center),
                        ScaledRadius(sphere.transform, sphere.radius),
                        footprint
                    );
                    break;
                case CapsuleCollider capsule:
                    AddCapsule(capsule, footprint);
                    break;
                case MeshCollider mesh when mesh.sharedMesh != null:
                    AddMesh(mesh, footprint);
                    break;
                default:
                    AddBounds(collider.bounds, footprint);
                    break;
            }

            if (footprint.Count < 3)
                return false;

            ConvexHull(footprint);

            return footprint.Count >= 3;
        }

        // The eight corners projected on the ground: a rotated box keeps its exact outline.
        private static void AddBox(BoxCollider box, List<Vector2> footprint)
        {
            Transform transform = box.transform;
            Vector3 half = box.size * 0.5f;
            Vector3 center = box.center;

            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Vector3 local = center + new Vector3(half.x * sx, half.y * sy, half.z * sz);
                        Vector3 world = transform.TransformPoint(local);
                        footprint.Add(new Vector2(world.x, world.z));
                    }
                }
            }
        }

        // A capsule seen from above is a circle (standing) or a stadium (lying); both ends sampled
        // and hulled give the right outline either way.
        private static void AddCapsule(CapsuleCollider capsule, List<Vector2> footprint)
        {
            Transform transform = capsule.transform;
            Vector3 axis = Vector3.up;
            if (capsule.direction == 0)
            {
                axis = Vector3.right;
            }
            else if (capsule.direction == 2)
            {
                axis = Vector3.forward;
            }

            float radius = ScaledRadius(transform, capsule.radius);
            float length = Mathf.Max(0f, capsule.height * 0.5f - capsule.radius);
            Vector3 center = transform.TransformPoint(capsule.center);
            Vector3 offset = transform.TransformVector(axis * length);

            AddCircle(center - offset, radius, footprint);
            AddCircle(center + offset, radius, footprint);
        }

        // Convex hull of the projected mesh: the silhouette of a rock or a tree, which is what
        // hides the ground underneath it.
        private static void AddMesh(MeshCollider collider, List<Vector2> footprint)
        {
            Mesh mesh = collider.sharedMesh;
            if (mesh == null || mesh.vertexCount < 3 || mesh.vertexCount > MaxMeshVertices)
            {
                AddBounds(collider.bounds, footprint);

                return;
            }

            Transform transform = collider.transform;
            Vector3[] vertices = mesh.vertices;

            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 world = transform.TransformPoint(vertices[i]);
                footprint.Add(new Vector2(world.x, world.z));
            }
        }

        private static void AddBounds(Bounds bounds, List<Vector2> footprint)
        {
            Vector3 center = bounds.center;
            Vector3 extents = bounds.extents;

            footprint.Add(new Vector2(center.x - extents.x, center.z - extents.z));
            footprint.Add(new Vector2(center.x + extents.x, center.z - extents.z));
            footprint.Add(new Vector2(center.x + extents.x, center.z + extents.z));
            footprint.Add(new Vector2(center.x - extents.x, center.z + extents.z));
        }

        private static void AddCircle(Vector3 center, float radius, List<Vector2> footprint)
        {
            if (radius <= 0f)
            {
                footprint.Add(new Vector2(center.x, center.z));

                return;
            }

            float step = Mathf.PI * 2f / CircleSegments;

            for (int i = 0; i < CircleSegments; i++)
            {
                float angle = i * step;

                footprint.Add(
                    new Vector2(
                        center.x + Mathf.Cos(angle) * radius,
                        center.z + Mathf.Sin(angle) * radius
                    )
                );
            }
        }

        private static float ScaledRadius(Transform transform, float radius)
        {
            Vector3 scale = transform.lossyScale;

            return radius
                * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        }

        // Monotone chain; the outline only needs to be convex to be drawn and clipped as one
        // polygon, and an object blocks the ground under its silhouette anyway.
        private static void ConvexHull(List<Vector2> points)
        {
            points.Sort(ByXThenY);

            var hull = new List<Vector2>(points.Count * 2);

            for (int i = 0; i < points.Count; i++)
            {
                while (
                    hull.Count >= 2
                    && Cross(hull[hull.Count - 2], hull[hull.Count - 1], points[i]) <= 0f
                )
                {
                    hull.RemoveAt(hull.Count - 1);
                }

                hull.Add(points[i]);
            }

            int lowerCount = hull.Count + 1;

            for (int i = points.Count - 2; i >= 0; i--)
            {
                while (
                    hull.Count >= lowerCount
                    && Cross(hull[hull.Count - 2], hull[hull.Count - 1], points[i]) <= 0f
                )
                {
                    hull.RemoveAt(hull.Count - 1);
                }

                hull.Add(points[i]);
            }

            hull.RemoveAt(hull.Count - 1);

            points.Clear();
            points.AddRange(hull);
        }

        private static float Cross(Vector2 a, Vector2 b, Vector2 c)
        {
            return (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
        }
    }
}
