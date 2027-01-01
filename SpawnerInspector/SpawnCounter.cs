using System.Collections.Generic;
using UnityEngine;

namespace SpawnerInspector
{
    // How each spawner has fared since the game started: how many FindSpawnPoint calls handed a
    // point back and how many found none, kept apart per spawner object. Keying by the name would
    // merge spawners that share a prefab, which is most of them, so the tally is keyed by the
    // spawner itself and two spawners of the same creature never add to each other. Session only,
    // on purpose: the tallies live in this static dictionary and nothing is bound in the config,
    // so closing the game starts them over while the world's own spawners keep them, as the
    // objects do.
    internal static class SpawnCounter
    {
        internal struct Tally
        {
            internal int Accepted;
            internal int Blocked;

            internal int Total => Accepted + Blocked;

            // A share of the attempts, 0 when none has run yet, so the first frame shows 0% rather
            // than a division by zero.
            internal float AcceptedShare => Total > 0 ? (float)Accepted / Total : 0f;

            // The whole readout on one token, e.g. "5/10 (50%)": accepted out of every attempt,
            // with that share rounded to whole per cent.
            internal string Describe()
            {
                int share = Mathf.RoundToInt(AcceptedShare * 100f);

                return $"{Accepted}/{Total} ({share}%)";
            }
        }

        // One entry per spawner object met since the game started, keyed by its instance id: the id
        // tells two world spawners of the same prefab apart, which their shared name cannot.
        private static readonly Dictionary<int, Tally> _tallies = new Dictionary<int, Tally>();

        // The tally of one spawner, an empty one before its first attempt and while no spawner has
        // been traced at all, so a line can always be formatted.
        internal static Tally For(SpawnArea spawner)
        {
            if (spawner == null)
                return new Tally();

            return _tallies.TryGetValue(spawner.GetInstanceID(), out Tally tally)
                ? tally
                : new Tally();
        }

        internal static void Record(SpawnArea spawner, bool success)
        {
            if (spawner == null)
                return;

            int id = spawner.GetInstanceID();
            _tallies.TryGetValue(id, out Tally tally);

            if (success)
                tally.Accepted++;
            else
                tally.Blocked++;

            _tallies[id] = tally;
        }
    }
}
