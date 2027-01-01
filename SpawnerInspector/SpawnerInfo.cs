using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace SpawnerInspector
{
    // What a spawner's own settings say about it, shown while the cursor points at one. The lines
    // are the ones the ESP mod prints for a SpawnArea: the spawn timer against the interval it
    // waits for, the disc FindSpawnPoint draws from, the distance a player has to come within for
    // the spawner to run, and the two creature limits with the radius each counts in.
    internal static class SpawnerInfo
    {
        // SpawnArea.GetInstances is private, so the near / total counts are read by reflection.
        private static readonly MethodInfo _getInstances = typeof(SpawnArea).GetMethod(
            "GetInstances",
            BindingFlags.Instance | BindingFlags.NonPublic
        );

        internal static bool TryGetInstances(SpawnArea area, out int near, out int total)
        {
            near = 0;
            total = 0;

            if (area == null || _getInstances == null)
                return false;

            object[] counts = { 0, 0 };
            _getInstances.Invoke(area, counts);
            near = (int)counts[0];
            total = (int)counts[1];

            return true;
        }

        // One line per setting, read from the component each frame so the timer advances while the
        // cursor stays on the spawner. The limits are plain fields and are always shown; the counts
        // need the reflection lookup, so they are printed as `?` when the game no longer has it.
        internal static string Describe(SpawnArea area, string coordinates)
        {
            if (area == null)
                return null;

            string near = "?";
            string total = "?";

            if (TryGetInstances(area, out int nearCount, out int totalCount))
            {
                near = nearCount.ToString(CultureInfo.InvariantCulture);
                total = totalCount.ToString(CultureInfo.InvariantCulture);
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} {1}\nTimer: {2}/{3} seconds ({4})\nArea: {5} m radius\nTrigger: {6} m\n"
                    + "Near limit: {7}/{8} within {9} m\nFar limit: {10}/{11} within {12} m",
                area.gameObject.name,
                coordinates,
                Seconds(area.m_spawnTimer),
                Seconds(area.m_spawnIntervalSec),
                Percent(area.m_spawnTimer, area.m_spawnIntervalSec),
                Amount(area.m_spawnRadius),
                Amount(area.m_triggerDistance),
                near,
                area.m_maxNear.ToString(CultureInfo.InvariantCulture),
                Amount(area.m_nearRadius),
                total,
                area.m_maxTotal.ToString(CultureInfo.InvariantCulture),
                Amount(area.m_farRadius)
            );
        }

        // Whole seconds: a timer counts up in units no smaller than a frame, so the fraction is
        // noise in a line that must be readable at a glance.
        private static string Seconds(double value) =>
            value.ToString("F0", CultureInfo.InvariantCulture);

        // Radii keep their decimals when they have any, so a 2.5 m trigger stays 2.5.
        private static string Amount(double value) =>
            value.ToString("0.##", CultureInfo.InvariantCulture);

        private static string Percent(double value, double limit)
        {
            return limit <= 0.0
                ? "no interval"
                : (value / limit * 100.0).ToString("F0", CultureInfo.InvariantCulture) + " %";
        }
    }
}
