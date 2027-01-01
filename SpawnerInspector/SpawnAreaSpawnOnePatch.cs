using HarmonyLib;

namespace SpawnerInspector
{
    // Logs each spawn attempt of a SpawnArea and, when it fails, the check that rejected it.
    [HarmonyPatch(typeof(SpawnArea), "SpawnOne")]
    internal static class SpawnAreaSpawnOnePatch
    {
        private static void Prefix(SpawnArea __instance)
        {
            // Opened before the focus is asked: the No creature pushing setting follows every
            // spawner whose attempt runs, not only the one the overlay describes. The creature
            // this attempt makes is caught by CharacterAwakePatch while it is alive.
            CreaturePushing.BeginAttempt();

            // A type switched off, and a spawner that is not the nearest to the player, are left
            // as the mod were not there: their zone never feeds the overlay and their attempt
            // never reaches the log, so the picture stays on the one spawner it describes.
            if (!SpawnerFocus.Shows(__instance))
                return;

            // The attempt starts here: its own reason and whether it samples are known from its
            // own checks and from FindSpawnPoint, not from the attempt before it.
            SpawnPointTrace.BeginAttempt();
            SpawnPrefabFilter.BeginAttempt();

            // Captured here, before FindSpawnPoint runs, so the single attempt line the postfix
            // writes can list the open areas of the very zone this attempt samples from.
            SpawnZoneMap.Capture(
                __instance.transform.position,
                __instance.m_spawnRadius,
                __instance.m_onGroundOnly,
                __instance
            );
        }

        // One "x, z" pair per open area of the zone just captured by SpawnZoneMap, followed by why
        // a free area the overlay paints green was left out, if any was: a green patch without a
        // spawnable point is not an open area.
        private static string DescribeOpenAreas()
        {
            string areas = ForcedSpawnPoints.Describe(SpawnZoneMap.FreeCenters);

            return SpawnZoneMap.UnspawnableNote == null
                ? areas
                : $"{areas} ({SpawnZoneMap.UnspawnableNote})";
        }

        private static void Postfix(SpawnArea __instance, bool __result)
        {
            // Closed whatever the outcome: a refused attempt makes no creature, and a switch
            // flipped during the attempt must not leave the next Awake looking like a spawn.
            CreaturePushing.EndAttempt(__result);

            // Without the capture the prefix skipped, the open areas below would be the ones of
            // whatever spawner ran before this one, and a spawner out of focus logs nothing.
            if (!SpawnerFocus.Shows(__instance))
                return;

            // The open areas were captured by the prefix above, so both outcomes name them on
            // their own single line now that the "is trying" line is gone.
            string open = $"Open areas (X, Z): {DescribeOpenAreas()}.";

            if (__result)
            {
                // Named only when the filter picked it: without the setting the enemy is whatever
                // the game rolled, and the line stays as short as it was.
                string enemy = SpawnPrefabFilter.Pending;
                string chosen = enemy == null ? "" : $", {enemy}";

                SpawnerInspector.Write(
                    SpawnerInspector.LogSpawns,
                    $"{__instance.gameObject.name} spawned an enemy successfully at "
                        + $"{SpawnPointTrace.DescribeAccepted()}{chosen}. {open}"
                );
            }
            else
            {
                string reason = DescribeFailure(__instance);

                // The header line prints it too: an attempt refused before FindSpawnPoint runs
                // would otherwise leave the line blank, as if the spawner had done nothing.
                SpawnPointTrace.RecordFailure(__instance, reason);

                SpawnerInspector.WriteWarning(
                    SpawnerInspector.LogFailures,
                    $"{__instance.gameObject.name} could not spawn an enemy: {reason}. {open}"
                );
            }
        }

        // Mirrors the early-out checks of SpawnArea.SpawnOne, in the same order. The final
        // branch is by elimination because FindSpawnPoint is random and must not be re-run.
        private static string DescribeFailure(SpawnArea area)
        {
            if (SpawnSystem.m_nospawn)
            {
                return "spawning is globally disabled (nospawn command)";
            }

            // The counts are private in the game assembly, so SpawnerInfo reads them by
            // reflection, like the spawner hover does.
            if (!SpawnerInfo.TryGetInstances(area, out int near, out int total))
            {
                return "unknown reason (GetInstances lookup failed)";
            }

            if (near >= area.m_maxNear)
            {
                return $"too many creatures nearby ({near}/{area.m_maxNear})";
            }

            if (total >= area.m_maxTotal)
            {
                return $"too many creatures in the area ({total}/{area.m_maxTotal})";
            }

            if (area.m_prefabs.Count == 0)
            {
                return "no prefab configured on the spawner";
            }

            // Only deterministic (config parse + distance test), so safe to re-run here,
            // unlike FindSpawnPoint's random loop.
            if (ForcedSpawnPoints.For(area).Count > 0)
            {
                // Recorded by the forcing prefix during this very attempt, so it names the
                // check that actually rejected each coordinate.
                string detail = SpawnAreaFindSpawnPointPatch.ForcedFailure;

                return detail == null
                    ? "no forced coordinate passed the ground check"
                    : $"no forced coordinate passed the ground check ({detail})";
            }

            return $"no valid spawn point found (ground check: {SpawnPointTrace.Describe()})";
        }
    }
}
