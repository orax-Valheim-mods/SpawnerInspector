using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;

namespace SpawnerInspector
{
    // The "Spawn/Allowed enemies" setting: the prefab and level pairs a SpawnArea is allowed to
    // spawn. Vanilla picks the prefab by weight and then rolls the level upward with a chance
    // (SpawnArea.SpawnOne), so a level could only be observed by waiting for the roll; naming the
    // pairs takes both rolls out and leaves exactly the enemies asked for.
    internal static class SpawnPrefabFilter
    {
        internal struct Entry
        {
            internal string Name;
            internal int Level;
        }

        // The enemy the attempt now running picked, set by Apply and printed by the success line
        // in SpawnAreaSpawnOnePatch. One attempt runs to its end on the main thread before the
        // next one starts, so that line reads its own attempt's pick and no other's.
        internal static string Pending;

        internal static void BeginAttempt()
        {
            Pending = null;
        }

        // "Name, level" entries separated by semicolons, e.g. "Greydwarf,1;Greydwarf,2". The name
        // is the prefab's own name, as the spawner lists it, compared without case. A malformed
        // entry is dropped rather than guessed at: a silently misread level would spawn the very
        // thing the setting meant to keep out.
        internal static List<Entry> Parse(string raw)
        {
            var entries = new List<Entry>();

            if (string.IsNullOrWhiteSpace(raw))
                return entries;

            foreach (string part in raw.Split(';'))
            {
                string[] fields = part.Split(',');

                if (fields.Length != 2)
                    continue;

                string name = fields[0].Trim();

                if (
                    name.Length > 0
                    && int.TryParse(
                        fields[1].Trim(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int level
                    )
                    && level >= 1
                )
                {
                    entries.Add(new Entry { Name = name, Level = level });
                }
            }

            return entries;
        }

        internal static List<Entry> Entries() =>
            Parse(
                SpawnerInspector.AllowedEnemies != null ? SpawnerInspector.AllowedEnemies.Value : ""
            );

        // One "(name, level)" pair per entry, for the startup log echo of the setting.
        internal static string Describe(List<Entry> entries)
        {
            if (entries.Count == 0)
                return "none (vanilla prefab and level rolls)";

            string[] parts = new string[entries.Count];

            for (int i = 0; i < entries.Count; i++)
            {
                parts[i] = $"({entries[i].Name}, {entries[i].Level})";
            }

            return string.Join(", ", parts);
        }

        // Called from the SelectWeightedPrefab postfix. An empty setting leaves the game's pick
        // alone; otherwise the pick becomes one of the listed pairs, or nothing at all when this
        // spawner lists no allowed prefab, which makes SpawnOne return false.
        internal static void Apply(SpawnArea area, ref SpawnArea.SpawnData result)
        {
            List<Entry> entries = Entries();

            if (entries.Count == 0)
                return;

            // The same per-type switch as every other rewrite of the mod: a type switched off
            // spawns exactly what the game rolls.
            if (!SpawnerTypes.Applies(area))
                return;

            // The listed levels of one prefab share that prefab's weight instead of adding to it,
            // so listing an enemy twice weights its levels and not the enemy itself: the spawner's
            // own mix of creatures survives the filter.
            var sources = new List<SpawnArea.SpawnData>();
            var levels = new List<int>();
            var weights = new List<float>();
            float total = 0f;

            foreach (SpawnArea.SpawnData prefab in area.m_prefabs)
            {
                if (prefab == null || prefab.m_prefab == null)
                    continue;

                var matches = new List<int>();

                foreach (Entry entry in entries)
                {
                    if (
                        string.Equals(
                            entry.Name,
                            prefab.m_prefab.name,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    {
                        matches.Add(entry.Level);
                    }
                }

                if (matches.Count == 0)
                    continue;

                float weight = prefab.m_weight / matches.Count;

                foreach (int level in matches)
                {
                    sources.Add(prefab);
                    levels.Add(level);
                    weights.Add(weight);
                    total += weight;
                }
            }

            if (sources.Count == 0)
            {
                Pending = null;
                result = null;

                return;
            }

            int pick = 0;

            // A spawner whose listed prefabs all carry a weight of zero would never roll anything:
            // the listed levels are then picked evenly instead of spawning nothing.
            if (total > 0f)
            {
                float roll = UnityEngine.Random.Range(0f, total);
                float covered = 0f;

                for (int i = 0; i < weights.Count; i++)
                {
                    covered += weights[i];

                    if (roll <= covered)
                    {
                        pick = i;
                        break;
                    }
                }
            }
            else
            {
                pick = UnityEngine.Random.Range(0, sources.Count);
            }

            SpawnArea.SpawnData source = sources[pick];
            int chosen = levels[pick];

            // A copy, never the prefab list's own object: SpawnOne only reads the prefab and the
            // level range from it, so the range forces the level without the level-up roll, and
            // the spawner's list keeps the values the game shipped with.
            result = new SpawnArea.SpawnData
            {
                m_prefab = source.m_prefab,
                m_weight = source.m_weight,
                m_minLevel = chosen,
                m_maxLevel = chosen,
            };

            Pending = $"{source.m_prefab.name} at level {chosen}";
        }

        // Startup check: a silently broken format would filter nothing, which would otherwise
        // only show up as an unchanged spawn behaviour in-game.
        internal static void SelfCheck()
        {
            List<Entry> entries = Parse("Greydwarf,1; Greydwarf, 2;no level;Draugr,0;Draugr,x;");

            bool ok =
                entries.Count == 2
                && entries[0].Name == "Greydwarf"
                && entries[0].Level == 1
                && entries[1].Name == "Greydwarf"
                && entries[1].Level == 2;

            if (!ok)
            {
                SpawnerInspector.Log.LogError("SpawnPrefabFilter self-check failed.");
            }
        }
    }

    // __result is the chosen SpawnData, replaced by the filtered copy. SpawnOne reads it right
    // after the call, so the copy is what it instantiates and what it takes the level from.
    [HarmonyPatch(typeof(SpawnArea), "SelectWeightedPrefab")]
    internal static class SpawnAreaSelectWeightedPrefabPatch
    {
        private static void Postfix(SpawnArea __instance, ref SpawnArea.SpawnData __result)
        {
            SpawnPrefabFilter.Apply(__instance, ref __result);
        }
    }
}
