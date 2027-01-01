using System.Runtime.CompilerServices;
using HarmonyLib;

namespace SpawnerInspector
{
    // The "Spawn/Spawn interval" setting: the seconds between two spawn attempts of a SpawnArea.
    // The game keeps that delay on the spawner itself (m_spawnIntervalSec, 30 s by default, 6 s on
    // a body pile) and reads it on every tick of its own two-second timer, so the setting rewrites
    // the field just before that check reads it. The game's own number is kept per spawner, so -1
    // and a type switched off hand that very number back instead of one written here.
    [HarmonyPatch(typeof(SpawnArea), "UpdateSpawn")]
    internal static class SpawnIntervalPatch
    {
        // Per spawner, and dropped with it: the interval the game put on that spawner.
        private static readonly ConditionalWeakTable<SpawnArea, StrongBox<float>> _vanilla =
            new ConditionalWeakTable<SpawnArea, StrongBox<float>>();

        private static void Prefix(SpawnArea __instance)
        {
            // Read on every tick, so editing the config applies to the next one without a restart.
            float configured =
                SpawnerInspector.SpawnInterval == null ? -1f : SpawnerInspector.SpawnInterval.Value;
            bool applies = SpawnerTypes.Applies(__instance);

            // Never reached by the setting: a type switched off keeps the game's own number, with
            // nothing to write back.
            if (!_vanilla.TryGetValue(__instance, out StrongBox<float> vanilla))
            {
                if (!applies || configured < 0f)
                    return;

                // Captured before the first rewrite, so it stays the prefab's number.
                vanilla = _vanilla.GetValue(
                    __instance,
                    area => new StrongBox<float>(area.m_spawnIntervalSec)
                );
            }

            // The timer already ran on the game's number: a longer delay takes effect from the
            // current value, a shorter one spawns on the next tick when it is already passed.
            __instance.m_spawnIntervalSec =
                applies && configured >= 0f ? configured : vanilla.Value;

            // A tick longer than the delay wins over it, because the attempt waits whole ticks: the
            // delay the spawner really holds is known here, so the warning about a dead setting is
            // written from this prefix.
            if (applies)
            {
                SpawnTickPatch.WarnIfTickBeatsInterval(
                    SpawnTickPatch.TickFor(__instance),
                    __instance.m_spawnIntervalSec
                );
            }
        }
    }
}
