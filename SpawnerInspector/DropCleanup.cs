using UnityEngine;

namespace SpawnerInspector
{
    // The "Drops/Remove drops" setting: every configured number of seconds, remove the item drops
    // lying on the ground the way the game's own "removedrops" console command does (Terminal.cs,
    // "remove all item-drops in area"), so a test session does not fill up with resin and
    // greydwarf eyes. Same guards as the command: a fish still in the water stays, an item placed
    // in a piece stays, and a drop this client does not own stays.
    internal class DropCleanup : MonoBehaviour
    {
        private float _elapsed;

        private void Update()
        {
            // Real time, so a paused game holds the countdown instead of bursting through it on
            // resume. Switching the setting off clears the countdown too: switching it back on
            // waits a whole interval rather than sweeping at once.
            if (!SpawnerInspector.RemoveDrops.Value)
            {
                _elapsed = 0f;

                return;
            }

            _elapsed += Time.deltaTime;

            if (_elapsed < SpawnerInspector.RemoveDropsInterval.Value)
                return;

            _elapsed = 0f;
            RemoveDrops();
        }

        private static void RemoveDrops()
        {
            int removed = 0;

            foreach (ItemDrop drop in FindObjectsByType<ItemDrop>(FindObjectsSortMode.None))
            {
                if (!Removable(drop))
                    continue;

                drop.GetComponent<ZNetView>().Destroy();
                removed++;
            }

            if (removed > 0)
                SpawnerInspector.Write(
                    SpawnerInspector.LogDrops,
                    $"Removed {removed} item drop(s) from the ground."
                );
        }

        // The command's own test, in its own order: a drop that is not a fish still in the water
        // and not part of a piece, whose ZNetView is valid and owned here.
        private static bool Removable(ItemDrop drop)
        {
            if (drop == null)
                return false;

            Fish fish = drop.GetComponent<Fish>();

            if (fish != null && !fish.IsOutOfWater())
                return false;

            if (drop.IsPiece())
                return false;

            ZNetView view = drop.GetComponent<ZNetView>();

            return view != null && view.IsValid() && view.IsOwner();
        }
    }
}
