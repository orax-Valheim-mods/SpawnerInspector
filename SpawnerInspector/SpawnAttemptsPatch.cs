using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace SpawnerInspector
{
    // The retry count of FindSpawnPoint is a literal in its loop condition (a constant / blt).
    // Swapping that literal for the configured value changes how many candidates are tested,
    // without re-implementing the sampling loop or the random draw. The literal's value is never
    // written down in the mod: it is read from the method itself, so a game update changing it
    // changes the count the mod hands back, and the setting's -1 keeps it exactly as the game
    // wrote it.
    [HarmonyPatch(typeof(SpawnArea), "FindSpawnPoint")]
    internal static class SpawnAttemptsPatch
    {
        // The count the game's own method carries, read from it at startup: the log line and the
        // zone line's odds need it before a spawn attempt has compiled the loop.
        internal static int VanillaTries;

        // Called at startup, before any patch is applied, so the scan sees the method as the game
        // shipped it.
        internal static void Bind()
        {
            VanillaTries = FindVanillaTries();

            if (VanillaTries <= 0)
            {
                SpawnerInspector.Log.LogWarning(
                    "FindSpawnPoint's own attempt count could not be read: the attempt count "
                        + "setting has no fallback, and the spawner runs whatever the game runs."
                );
            }
        }

        // The count this spawner attempts with. `vanilla` is the constant the game's own method
        // carries, so a negative setting hands it back untouched instead of trusting a number
        // written in the mod, and a type the mod does not apply to keeps it as well.
        internal static int AttemptsFor(SpawnArea area, int vanilla)
        {
            if (!SpawnerTypes.Applies(area))
                return vanilla;

            // The block switch stands for a count of 0 and overrides the count setting.
            if (SpawnerInspector.BlockSpawns != null && SpawnerInspector.BlockSpawns.Value)
                return 0;

            int configured =
                SpawnerInspector.SpawnAttempts == null ? -1 : SpawnerInspector.SpawnAttempts.Value;

            return configured < 0 ? vanilla : configured;
        }

        // The same answer for a caller without the method's constant at hand, the zone line's
        // odds.
        internal static int AttemptsFor(SpawnArea area)
        {
            return AttemptsFor(area, VanillaTries);
        }

        private static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions
        )
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);

            // The retry loop is the last branch on a constant, so the last match is the one to
            // rewrite; a game update that adds another such loop above it changes nothing here.
            int index = -1;
            int vanilla = 0;

            for (int i = codes.Count - 2; i >= 0; i--)
            {
                if (!TryGetCount(codes[i], out int count) || !IsLoopBranch(codes[i + 1]))
                    continue;

                index = i;
                vanilla = count;

                break;
            }

            if (index < 0)
            {
                // A game update can reshape the loop; without this the setting would silently
                // stop applying to that game version.
                SpawnerInspector.Log.LogWarning(
                    "FindSpawnPoint's retry loop was not found: the attempt count setting "
                        + "does not apply to this game version."
                );

                return codes;
            }

            // The count belongs to the spawner the call runs for, so the instance is pushed for
            // the lookup: the loop sits at the bottom of the method body, where argument 0 is the
            // SpawnArea itself. The game's own count is pushed after it, so the setting can hand
            // the very number it replaced back. Both instructions are inside the sequence the
            // replaced constant stood for, so a branch landing on it lands before the loads.
            CodeInstruction constant = codes[index];

            var loadSpawner = new CodeInstruction(OpCodes.Ldarg_0);
            loadSpawner.labels.AddRange(constant.labels);
            loadSpawner.blocks.AddRange(constant.blocks);

            var loadVanilla = new CodeInstruction(OpCodes.Ldc_I4, vanilla);

            // Read the setting at call time, so editing the config file applies to the next spawn
            // attempt without a restart.
            var replacement = new CodeInstruction(
                OpCodes.Call,
                AccessTools.Method(
                    typeof(SpawnAttemptsPatch),
                    nameof(AttemptsFor),
                    new[] { typeof(SpawnArea), typeof(int) }
                )
            );

            codes[index] = loadSpawner;
            codes.Insert(index + 1, loadVanilla);
            codes.Insert(index + 2, replacement);

            // The same instruction names the count when the startup scan ran before the game had
            // the method: keeping it here leaves no path where the fallback stays unknown.
            VanillaTries = vanilla;

            return codes;
        }

        // The retry count the game's method carries, or 0 when its loop could not be found. The
        // instructions are the original ones, read before this class patches anything.
        private static int FindVanillaTries()
        {
            MethodInfo method = AccessTools.Method(typeof(SpawnArea), "FindSpawnPoint");

            if (method == null)
                return 0;

            List<CodeInstruction> codes;

            try
            {
                codes = PatchProcessor.GetOriginalInstructions(method);
            }
            catch (Exception exception)
            {
                // A method the reader cannot walk is the same case as a reshaped loop: nothing is
                // known, and nothing is claimed.
                SpawnerInspector.Log.LogWarning(
                    $"FindSpawnPoint's own attempt count could not be read: {exception.Message}"
                );

                return 0;
            }

            for (int i = codes.Count - 2; i >= 0; i--)
            {
                if (TryGetCount(codes[i], out int count) && IsLoopBranch(codes[i + 1]))
                    return count;
            }

            return 0;
        }

        // A count is any positive integer the method loads, in every form the compiler emits for
        // one: the game's count is not assumed to still be ten, nor to be the only one it uses.
        private static bool TryGetCount(CodeInstruction instruction, out int count)
        {
            count = 0;
            OpCode opcode = instruction.opcode;

            if (opcode == OpCodes.Ldc_I4_S)
                count = (sbyte)instruction.operand;
            else if (opcode == OpCodes.Ldc_I4)
                count = (int)instruction.operand;
            else if (opcode == OpCodes.Ldc_I4_1)
                count = 1;
            else if (opcode == OpCodes.Ldc_I4_2)
                count = 2;
            else if (opcode == OpCodes.Ldc_I4_3)
                count = 3;
            else if (opcode == OpCodes.Ldc_I4_4)
                count = 4;
            else if (opcode == OpCodes.Ldc_I4_5)
                count = 5;
            else if (opcode == OpCodes.Ldc_I4_6)
                count = 6;
            else if (opcode == OpCodes.Ldc_I4_7)
                count = 7;
            else if (opcode == OpCodes.Ldc_I4_8)
                count = 8;
            else
                return false;

            return count > 0;
        }

        private static bool IsLoopBranch(CodeInstruction instruction)
        {
            return instruction.opcode == OpCodes.Blt || instruction.opcode == OpCodes.Blt_S;
        }
    }
}
