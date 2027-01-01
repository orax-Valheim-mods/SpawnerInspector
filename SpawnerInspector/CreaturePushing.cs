using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace SpawnerInspector
{
    // The "Spawn/No creature pushing" setting: the creatures a spawner spawns stop pushing each
    // other. Every creature carries the capsule Character.m_collider on its root and moves through
    // its Rigidbody, so two bodies that overlap shove each other apart as soon as they stand
    // closer than their two radii; a spawner places its points without looking at the creatures
    // already there, so its own spawns can land on top of each other. The bodies of the creatures
    // it made are then told to ignore one another (Physics.IgnoreCollision), which leaves them
    // free to overlap instead of being pushed away. Terrain, pieces, boats and the player are
    // other layers and still collide with them.
    //
    // Only the creatures the mod has seen a spawner make are tracked, and only while the setting
    // is checked; it is a local physics setting, so nothing reaches the ZDO or the network: the
    // client that simulates a body is the one whose physics changes, and in multiplayer the
    // bodies the server simulates keep pushing each other.
    internal static class CreaturePushing
    {
        // The bodies a spawner made while the setting was checked, oldest first.
        private static readonly List<Character> _spawned = new List<Character>();

        // The bodies the attempt now running made. SpawnOne instantiates one creature and activates
        // it, so that creature's Awake runs inside the call, see CharacterAwakePatch below.
        private static readonly List<Character> _fresh = new List<Character>();

        private static bool _spawning;

        // Called by the SpawnOne prefix, before any of its own checks: a refused attempt makes no
        // creature, so the list it fills must start empty every time.
        internal static void BeginAttempt()
        {
            _fresh.Clear();
            _spawning = true;
        }

        internal static void Awoke(Character character)
        {
            if (!_spawning || character == null)
                return;

            _fresh.Add(character);
        }

        // The attempt is over: the bodies it made now ignore the bodies the spawner made before
        // them, and each other, since each one is paired with every body already listed.
        internal static void EndAttempt(bool spawned)
        {
            _spawning = false;

            if (
                !spawned
                || SpawnerInspector.NoCreaturePushing == null
                || !SpawnerInspector.NoCreaturePushing.Value
            )
            {
                _fresh.Clear();

                return;
            }

            Prune();

            for (int i = 0; i < _fresh.Count; i++)
            {
                Character fresh = _fresh[i];
                Collider body = Collider(fresh);

                if (body == null)
                    continue;

                for (int j = 0; j < _spawned.Count; j++)
                {
                    Collider other = Collider(_spawned[j]);

                    if (other != null)
                    {
                        Physics.IgnoreCollision(body, other, true);
                    }
                }

                _spawned.Add(fresh);
            }

            _fresh.Clear();
        }

        // The setting was unchecked, or the mod switched off: every pair the mod ignored collides
        // again, so the bodies push each other as they did before the feature was used.
        internal static void Forget()
        {
            _spawning = false;
            _fresh.Clear();

            for (int i = 0; i < _spawned.Count; i++)
            {
                Collider body = Collider(_spawned[i]);

                if (body == null)
                    continue;

                for (int j = i + 1; j < _spawned.Count; j++)
                {
                    Collider other = Collider(_spawned[j]);

                    if (other != null)
                    {
                        Physics.IgnoreCollision(body, other, false);
                    }
                }
            }

            _spawned.Clear();
        }

        // A creature the game removed takes its collider with it, so its entry is only a cost: the
        // pair it was part of is gone with it.
        private static void Prune()
        {
            for (int i = _spawned.Count - 1; i >= 0; i--)
            {
                if (_spawned[i] == null)
                {
                    _spawned.RemoveAt(i);
                }
            }
        }

        // The volume the physics engine pushes with: the capsule Character.Awake caches as
        // m_collider, on the creature's own object. A prefab whose collider is not a capsule on the
        // root keeps whatever collider the root carries.
        private static Collider Collider(Character character)
        {
            if (character == null)
                return null;

            CapsuleCollider capsule = character.GetComponent<CapsuleCollider>();

            return capsule != null ? capsule : character.GetComponent<Collider>();
        }
    }

    // The creature an attempt makes is caught as it wakes: SpawnOne activates the object it
    // instantiates, so this runs inside that call, before the attempt's own postfix. Any other
    // character waking in the game (the player at world load) finds no attempt running and is
    // left alone.
    [HarmonyPatch(typeof(Character), "Awake")]
    internal static class CharacterAwakePatch
    {
        private static void Postfix(Character __instance)
        {
            CreaturePushing.Awoke(__instance);
        }
    }
}
