using System.Runtime.CompilerServices;
using HarmonyLib;

namespace SpawnerInspector
{
    // The "Spawn/Maximum creatures" setting: how many creatures a SpawnArea may keep before it
    // stops spawning. The game guards a spawn with two limits of its own (GetInstances, then
    // SpawnOne): m_maxNear counts the creatures of the spawner's own kinds within m_nearRadius
    // (2 on a body pile, 3 by default), m_maxTotal counts them within m_farRadius (100 on a pile,
    // 20 by default). The setting writes the same number to both, so the count that stops the
    // spawner is the one asked for: reaching it near the spawner stops it first, and the wider
    // count only stops it when that many of its kinds stand in the loaded area.
    //
    // The limits are fields of the spawner, read on every tick of its own two-second timer and by
    // the hover, so they are rewritten just before that check reads them. The game's own pair is
    // kept per spawner, so -1 and a type switched off hand that very pair back instead of numbers
    // written here.
    [HarmonyPatch(typeof(SpawnArea), "UpdateSpawn")]
    internal static class MaxCreaturesPatch
    {
        // Per spawner, and dropped with it: the limits the game put on that spawner.
        private static readonly ConditionalWeakTable<SpawnArea, Limits> _vanilla =
            new ConditionalWeakTable<SpawnArea, Limits>();

        private sealed class Limits
        {
            internal int Near;
            internal int Total;
        }

        private static void Prefix(SpawnArea __instance)
        {
            // Read on every tick, so editing the config applies to the next one without a restart.
            int configured =
                SpawnerInspector.MaxCreatures == null ? -1 : SpawnerInspector.MaxCreatures.Value;
            bool applies = SpawnerTypes.Applies(__instance);

            // Never reached by the setting: a type switched off keeps the game's own pair, with
            // nothing to write back.
            if (!_vanilla.TryGetValue(__instance, out Limits vanilla))
            {
                if (!applies || configured < 1)
                    return;

                // Captured before the first rewrite, so it stays the prefab's pair.
                vanilla = _vanilla.GetValue(
                    __instance,
                    area => new Limits { Near = area.m_maxNear, Total = area.m_maxTotal }
                );
            }

            bool rewrites = applies && configured >= 1;

            __instance.m_maxNear = rewrites ? configured : vanilla.Near;
            __instance.m_maxTotal = rewrites ? configured : vanilla.Total;
        }
    }
}
