using System.Collections.Generic;
using UnityEngine;

namespace SpawnerInspector
{
    // The one spawner the overlay speaks about: the nearest to the player. Several spawners can
    // stand within a stone's throw of each other, and each of them captures its zone, traces its
    // points and logs its attempts when it tries to spawn, so without this the overlay jumped
    // from one to the next as they took turns, every attempt overwriting what the spawner before
    // it had drawn. Only the nearest one feeds the overlay now, and the overlay is only drawn
    // while that spawner is still the nearest, so walking away from it clears the picture instead
    // of leaving it behind under another spawner.
    internal static class SpawnerFocus
    {
        // Spawners do not move and are created with their location, so the list is rebuilt now
        // and then rather than searched for on every frame. SpawnArea keeps no registry of its
        // own, so finding them all means asking the scene.
        private const float RefreshInterval = 2f;

        private static readonly List<SpawnArea> _spawners = new List<SpawnArea>();

        private static float _refreshedAt = -1000f;

        // The nearest is asked for by several HUDs in the same frame (the two lines, the zone
        // fill, the point markers), so it is worked out once per frame and shared.
        private static int _frame = -1;
        private static SpawnArea _nearest;

        // The spawner closest to the player, or null when there is no player (a dedicated
        // server) or no spawner at all.
        internal static SpawnArea Nearest()
        {
            if (_frame == Time.frameCount)
                return _nearest;

            _frame = Time.frameCount;
            _nearest = Find();

            return _nearest;
        }

        // Whether the mod works on this spawner: its type is switched on and it is the nearest
        // one. Called before a spawner attempts and before anything of it is drawn.
        internal static bool Shows(SpawnArea spawner)
        {
            if (spawner == null)
                return false;

            // Applies() first, so a type met for the first time still gets its switch bound in
            // the config even while another spawner holds the focus.
            if (!SpawnerTypes.Applies(spawner))
                return false;

            return spawner == Nearest();
        }

        private static SpawnArea Find()
        {
            Player player = Player.m_localPlayer;
            if (player == null)
                return null;

            // SpawnArea keeps no registry, and the focus is needed on the first attempt of a
            // session, before the interval has passed.
            Refresh(_spawners.Count == 0);

            Vector3 from = player.transform.position;
            SpawnArea nearest = null;
            float best = float.MaxValue;

            for (int i = 0; i < _spawners.Count; i++)
            {
                SpawnArea spawner = _spawners[i];

                if (spawner == null)
                    continue;

                float distance = (spawner.transform.position - from).sqrMagnitude;

                // The first of two equally distant spawners keeps the focus, so the choice does
                // not flicker between them while the player stands between both.
                if (distance >= best)
                    continue;

                best = distance;
                nearest = spawner;
            }

            return nearest;
        }

        private static void Refresh(bool force)
        {
            if (!force && Time.time - _refreshedAt < RefreshInterval)
                return;

            _refreshedAt = Time.time;
            _spawners.Clear();
            // The order means nothing here: the nearest one is picked by distance, and sorting
            // the whole scene's components by instance id would only cost time.
            _spawners.AddRange(
                UnityEngine.Object.FindObjectsByType<SpawnArea>(FindObjectsSortMode.None)
            );
        }
    }
}
