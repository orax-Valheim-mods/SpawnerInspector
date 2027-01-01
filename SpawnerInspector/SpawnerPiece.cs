using System.Globalization;
using UnityEngine;

namespace SpawnerInspector
{
    // Creates a piece at the centre of a spawner, standing on the terrain. The centre is the
    // spawner's own (x, z), the point its zone is captured around, so the piece lands under the
    // overlay; the height is the terrain's rather than the spawner's, which floats above the
    // ground, so a piece whose pivot sits at its foot stands on the ground instead of in it.
    internal static class SpawnerPiece
    {
        internal static bool Create(SpawnArea spawner, string prefabName, Vector3 offset)
        {
            if (spawner == null)
                return false;

            ZNetScene scene = ZNetScene.instance;
            ZoneSystem zone = ZoneSystem.instance;

            if (scene == null || zone == null)
                return false;

            string name = (prefabName ?? "").Trim();
            GameObject prefab = name.Length == 0 ? null : scene.GetPrefab(name);

            if (prefab == null)
            {
                SpawnerInspector.Log.LogWarning(
                    $"No piece created: the game has no prefab named '{name}', so Piece/Piece "
                        + "prefab names something this game version does not have."
                );

                return false;
            }

            Vector3 at = spawner.transform.position;
            // The offset is applied before the height is read, so a piece moved sideways follows
            // the ground it is moved over instead of floating at the spawner's own height. A Y
            // offset is added on top of it: 0 stands the piece on the ground.
            float x = at.x + offset.x;
            float z = at.z + offset.z;
            // GetGroundHeight raycasts the terrain only, so a floor or a piece next to the spawner
            // does not lift the new piece onto it.
            var spot = new Vector3(x, zone.GetGroundHeight(new Vector3(x, 0f, z)) + offset.y, z);

            // The prefab carries the components a placed piece has (ZNetView, Piece,
            // WearNTear), so instantiating it is how the game builds one, apart from the
            // placement ghost and the resource cost.
            GameObject created = Object.Instantiate(prefab, spot, Quaternion.identity);
            created.name = name;

            SpawnerInspector.Log.LogInfo(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Created {0} at ({1:0.##}, {2:0.##}, {3:0.##}), the centre of {4} on the terrain",
                    name,
                    spot.x,
                    spot.y,
                    spot.z,
                    spawner.gameObject.name
                )
            );

            return true;
        }
    }
}
