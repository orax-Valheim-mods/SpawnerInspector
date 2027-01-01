using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace SpawnerInspector
{
    [HarmonyPatch(typeof(SpawnArea), "FindSpawnPoint")]
    internal static class SpawnAreaFindSpawnPointPatch
    {
        // Which check rejected each forced coordinate, set by the prefix below during the
        // attempt and printed by SpawnAreaSpawnOnePatch when that attempt fails.
        internal static string ForcedFailure;

        // When the setting names coordinates inside this spawner's zone, only they are tried:
        // returning false skips the vanilla random loop entirely, pass or fail.
        private static bool Prefix(SpawnArea __instance, ref Vector3 point, ref bool __result)
        {
            // BeginFind arms the trace, and the FindFloor/IsBlocked patches below only record
            // while it is armed, so a type switched off traces nothing and lets the vanilla loop
            // run untouched. Neither does a spawner out of focus: several spawners can be near
            // the player at once, and only the nearest one feeds the overlay.
            if (!SpawnerFocus.Shows(__instance))
                return true;

            SpawnPointTrace.BeginFind(__instance.transform.position, __instance);

            List<Vector3> forced = ForcedSpawnPoints.For(__instance);
            if (forced.Count == 0)
            {
                return true;
            }

            SpawnerInspector.Write(
                SpawnerInspector.LogSpawns,
                $"{__instance.gameObject.name} is forcing spawn at "
                    + $"{ForcedSpawnPoints.Describe(forced)}."
            );

            Vector3 center = __instance.transform.position;
            var rejections = new List<string>();

            foreach (Vector3 candidate in forced)
            {
                // Same checks as the vanilla loop, sampled at the spawner's height.
                Vector3 sample = new Vector3(candidate.x, center.y, candidate.z);

                if (!ZoneSystem.instance.FindFloor(sample, out float height))
                {
                    rejections.Add($"{ForcedSpawnPoints.Describe(candidate)}: no floor");
                    continue;
                }

                if (__instance.m_onGroundOnly && ZoneSystem.instance.IsBlocked(sample))
                {
                    // The object the block ray met, and why the overlay left the ground under it
                    // green: the same branch the hover prints, so a forced coordinate read back
                    // from the log says where the footprint was lost.
                    Collider blocker = SpawnZoneObstacles.Blocker(sample);
                    SpawnZoneObstacles.Missing(blocker, sample, out string detail);

                    rejections.Add(
                        $"{ForcedSpawnPoints.Describe(candidate)}: blocked by "
                            + $"{SpawnZoneObstacles.Name(blocker)} ({detail})"
                    );
                    continue;
                }

                ForcedFailure = null;
                point = new Vector3(candidate.x, height + 0.1f, candidate.z);
                __result = true;
                return false;
            }

            // No random fallback: a forced coordinate that fails the check fails the attempt.
            ForcedFailure = string.Join("; ", rejections);
            point = Vector3.zero;
            __result = false;
            return false;
        }

        // The zone capture moved to the SpawnOne prefix: the attempt log prints its open areas
        // before FindSpawnPoint runs, so capturing here would always be one attempt late.
        private static void Postfix(SpawnArea __instance, bool __result)
        {
            // Always closed: a switch flipped while the attempt ran would leave the trace armed
            // for the next FindFloor call otherwise.
            SpawnPointTrace.EndFind(__result);

            // A type switched off, or a spawner out of focus, logged no attempt of its own, so
            // the line would print the points of whichever spawner was traced before this one.
            if (!SpawnerFocus.Shows(__instance))
                return;

            if (SpawnerInspector.LogAttemptedPoints.Value)
            {
                // The spawner's own position, so a line in the log can be matched to a
                // spawner on the map when several of the same type are near each other.
                SpawnerInspector.Log.LogInfo(
                    $"{__instance.gameObject.name} at "
                        + $"{ForcedSpawnPoints.DescribeWorld(__instance.transform.position)} "
                        + $"tried spawn points (X, Z): {SpawnPointTrace.DescribePoints()}."
                );
            }
        }
    }

    // __0 is the sampled point handed to the ground check, see SpawnPointTrace.
    [HarmonyPatch(typeof(ZoneSystem), "FindFloor")]
    internal static class ZoneSystemFindFloorPatch
    {
        private static void Prefix(Vector3 __0)
        {
            SpawnPointTrace.AddAttempt(__0);
        }

        private static void Postfix(bool __result)
        {
            SpawnPointTrace.SetGroundResult(__result);
        }
    }

    [HarmonyPatch(typeof(ZoneSystem), "IsBlocked")]
    internal static class ZoneSystemIsBlockedPatch
    {
        private static void Postfix(bool __result)
        {
            SpawnPointTrace.SetBlocked(__result);
        }
    }
}
