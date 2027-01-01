using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace SpawnerInspector
{
    // The "Spawn/Spawn timer tick" setting: how often a SpawnArea checks its own spawn timer. The
    // game's grain is two seconds in two places, and both have to change for a spawn interval
    // under two seconds to mean anything: SpawnArea.Awake starts the check with
    // InvokeRepeating("UpdateSpawn", 2f, 2f), and UpdateSpawn adds that same two seconds to
    // m_spawnTimer before comparing it with m_spawnIntervalSec.
    //
    // This patch lowers both. The repeating rate is re-installed on the spawner (CancelInvoke,
    // then InvokeRepeating with the configured number), and the 2 in UpdateSpawn is replaced by
    // the same number through a transpiler, the way the attempt count replaces its loop literal.
    // The game's own two seconds stay the default and the value a type switched off gets back.
    [HarmonyPatch(typeof(SpawnArea), "UpdateSpawn")]
    internal static class SpawnTickPatch
    {
        private const float VanillaTick = 2f;

        // The rate this mod installed on a spawner, so a change, or the setting back to -1, is
        // told apart from the game's own two seconds and re-installed once.
        private static readonly ConditionalWeakTable<SpawnArea, StrongBox<float>> _installed =
            new ConditionalWeakTable<SpawnArea, StrongBox<float>>();

        // Set by the transpiler: without the 2 in UpdateSpawn rewritten, lowering the rate alone
        // would add two seconds to the timer many times a second, which spawns far more often
        // than asked, so no rate is re-installed when the literal was not found.
        private static bool _timerFound;

        // The two numbers the warning below was last written for: every spawner ticks, so the
        // same pair is met again and again, while an edited combination prints one new line.
        private static float _warnedTick = float.NaN;
        private static float _warnedInterval = float.NaN;

        // The step the spawner adds to its timer, i.e. how often it checks: the configured tick,
        // and the game's two seconds for -1 and for a type switched off.
        internal static float TickFor(SpawnArea area)
        {
            if (area == null || !SpawnerTypes.Applies(area))
                return VanillaTick;

            float configured =
                SpawnerInspector.SpawnTimerTick == null
                    ? -1f
                    : SpawnerInspector.SpawnTimerTick.Value;

            return configured > 0f ? configured : VanillaTick;
        }

        // A tick longer than the delay wins over a shorter one: the game tests its timer only on a
        // tick and starts it from zero after a spawn, so the attempt waits whole ticks and an
        // interval under the tick does nothing. Called on every tick with the delay the spawner
        // really holds, and written once per combination, since a warning on every tick of every
        // spawner would bury the log.
        internal static void WarnIfTickBeatsInterval(float tick, float interval)
        {
            if (SpawnerInspector.Log == null || tick <= interval)
                return;

            if (tick == _warnedTick && interval == _warnedInterval)
                return;

            _warnedTick = tick;
            _warnedInterval = interval;

            float wait = (float)(Math.Floor(interval / tick) + 1.0) * tick;

            SpawnerInspector.WriteWarning(
                null,
                $"Spawn timer tick {tick} s is longer than the spawn interval {interval} s: "
                    + $"the spawner tries once every {wait} s, so lower the tick for the "
                    + "interval to apply."
            );
        }

        // The mod is switched off: every spawner this setting hurried goes back to the game's own
        // two seconds, so none keeps checking its timer many times a second.
        internal static void Forget()
        {
            SpawnArea[] spawners = UnityEngine.Object.FindObjectsByType<SpawnArea>(
                UnityEngine.FindObjectsSortMode.None
            );

            for (int i = 0; i < spawners.Length; i++)
            {
                if (
                    !_installed.TryGetValue(spawners[i], out StrongBox<float> installed)
                    || installed.Value == VanillaTick
                )
                {
                    continue;
                }

                installed.Value = VanillaTick;
                Install(spawners[i], VanillaTick);
            }
        }

        private static void Prefix(SpawnArea __instance)
        {
            bool tracked = _installed.TryGetValue(__instance, out StrongBox<float> installed);
            float wanted = _timerFound ? TickFor(__instance) : VanillaTick;
            float current = tracked ? installed.Value : VanillaTick;

            // Nothing to do on the ticks that are already the right length, which is every tick in
            // the default state.
            if (wanted == current)
                return;

            Install(__instance, wanted);

            if (tracked)
                installed.Value = wanted;
            else
                _installed.Add(__instance, new StrongBox<float>(wanted));
        }

        // The rate is re-installed rather than patched: InvokeRepeating keeps it inside the
        // engine, and the method doing the check is the game's own private UpdateSpawn.
        private static void Install(SpawnArea area, float rate)
        {
            area.CancelInvoke("UpdateSpawn");
            area.InvokeRepeating("UpdateSpawn", rate, rate);
        }

        private static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions
        )
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);

            // m_spawnTimer += 2f is the only constant added to the timer, so the pair "a float of
            // two seconds, then an addition" names the step exactly.
            int index = -1;

            for (int i = codes.Count - 2; i >= 0; i--)
            {
                if (codes[i].opcode != OpCodes.Ldc_R4 || (float)codes[i].operand != VanillaTick)
                    continue;

                if (codes[i + 1].opcode != OpCodes.Add)
                    continue;

                index = i;

                break;
            }

            if (index < 0)
            {
                // A game update can reshape the method; without this the setting would silently
                // stop applying to that game version.
                SpawnerInspector.Log.LogWarning(
                    "UpdateSpawn's timer step was not found: the spawn timer tick setting does "
                        + "not apply to this game version."
                );

                return codes;
            }

            CodeInstruction constant = codes[index];

            // The spawner is pushed for the lookup, so the setting is read for the spawner that is
            // ticking, and its own two seconds are handed back to a type switched off or to -1.
            var loadSpawner = new CodeInstruction(OpCodes.Ldarg_0);
            loadSpawner.labels.AddRange(constant.labels);
            loadSpawner.blocks.AddRange(constant.blocks);

            codes[index] = loadSpawner;
            codes.Insert(
                index + 1,
                new CodeInstruction(
                    OpCodes.Call,
                    AccessTools.Method(
                        typeof(SpawnTickPatch),
                        nameof(TickFor),
                        new[] { typeof(SpawnArea) }
                    )
                )
            );

            _timerFound = true;

            return codes;
        }
    }
}
