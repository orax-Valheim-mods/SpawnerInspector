using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SpawnerInspector
{
    // The world points of the "Spawn/Forced spawn points" setting. A spawner only keeps the
    // points inside its own spawn disc, so one setting can drive several spawners at once.
    internal static class ForcedSpawnPoints
    {
        // "x, z; x, y, z" entries in invariant culture. The y of a three-number entry is
        // ignored: like the vanilla sampling, the spawn height comes from the floor check.
        internal static List<Vector3> Parse(string raw)
        {
            List<Vector3> points = new List<Vector3>();

            if (string.IsNullOrWhiteSpace(raw))
            {
                return points;
            }

            foreach (string entry in raw.Split(';'))
            {
                string[] parts = entry.Split(',');

                if (parts.Length != 2 && parts.Length != 3)
                {
                    continue;
                }

                // The last number is the z in both accepted shapes.
                if (
                    float.TryParse(
                        parts[0],
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out float x
                    )
                    && float.TryParse(
                        parts[parts.Length - 1],
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out float z
                    )
                )
                {
                    points.Add(new Vector3(x, 0f, z));
                }
            }

            return points;
        }

        // The parsed points that fall inside this spawner's spawn disc. The vanilla sampling
        // only offsets horizontally from the spawner, so the zone test is an XZ distance.
        internal static List<Vector3> For(SpawnArea area)
        {
            List<Vector3> result = new List<Vector3>();
            Vector3 center = area.transform.position;
            float radiusSq = area.m_spawnRadius * area.m_spawnRadius;

            foreach (
                Vector3 point in Parse(
                    SpawnerInspector.ForcedPoints != null ? SpawnerInspector.ForcedPoints.Value : ""
                )
            )
            {
                float dx = point.x - center.x;
                float dz = point.z - center.z;

                if (dx * dx + dz * dz <= radiusSq)
                {
                    result.Add(point);
                }
            }

            return result;
        }

        // Startup check: a silently broken format would force nothing, which would otherwise
        // only show up as an unchanged spawn behaviour in-game.
        internal static void SelfCheck()
        {
            List<Vector3> points = Parse("12.3, 46.7; 14.0, 10.0, 45.1; not a point");
            bool ok =
                points.Count == 2
                && points[0].x == 12.3f
                && points[0].z == 46.7f
                && points[1].x == 14.0f
                && points[1].z == 45.1f
                && RoundTrips(points);

            if (!ok)
            {
                SpawnerInspector.Log.LogError("ForcedSpawnPoints self-check failed.");
            }
        }

        // The listed coordinates promise to be the checked ones, so the log's own text has to
        // parse back to the very floats it was made from: a shorter or rounded format would hand
        // out a different point than the one validated.
        private static bool RoundTrips(List<Vector3> points)
        {
            string[] parts = Describe(points).Split(new[] { "), (" }, StringSplitOptions.None);

            if (parts.Length != points.Count)
                return false;

            for (int i = 0; i < points.Count; i++)
            {
                string[] numbers = parts[i].Trim('(', ')').Split(',');

                if (
                    !float.TryParse(
                        numbers[0],
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out float x
                    )
                    || !float.TryParse(
                        numbers[1],
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out float z
                    )
                )
                    return false;

                if (x != points[i].x || z != points[i].z)
                    return false;
            }

            return true;
        }

        // One "(x, z)" pair per point, matching the open areas format of the attempt log: the open
        // area centres the log hands out and the echo of the forced setting.
        internal static string Describe(List<Vector3> points)
        {
            if (points.Count == 0)
            {
                return "none";
            }

            string[] parts = new string[points.Count];

            for (int i = 0; i < points.Count; i++)
            {
                parts[i] = Describe(points[i]);
            }

            return string.Join(", ", parts);
        }

        // A point the game itself sampled is printed with all its digits: "G9" is the shortest
        // form that always parses back to the very same float, where "R" stops at 7 digits on
        // Mono. A tenth of a metre is far too coarse to explain a rejection, a point one
        // centimetre from an obstacle edge being exactly the interesting case.
        internal static string Describe(Vector3 point)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "({0:G9}, {1:G9})",
                point.x,
                point.z
            );
        }

        // A full world position, for the attempt log's own spawner: the height matters there
        // because the sampled points are tested at the spawner's height, so a spawner above the
        // ground tries different points than one standing on it.
        internal static string DescribeWorld(Vector3 point)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "({0:G9}, {1:G9}, {2:G9})",
                point.x,
                point.y,
                point.z
            );
        }
    }
}
