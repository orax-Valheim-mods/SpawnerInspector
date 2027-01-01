using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SpawnerInspector
{
    // The "Player/Be a creature" setting: the local player is drawn as a creature and carries
    // that creature's collider, so the fires placed around a spawner can be checked against the
    // volume a spawned creature really has. The game's fire damage and its spawn checks read
    // colliders, not models, which is why the collider is the part that has to match. The player
    // object keeps its layer (Character.UpdateLayer maintains it), its rigidbody, its controls
    // and its position; only this client's rendering and collider change, so nothing here reaches
    // the network.
    //
    // The common creature carries one capsule on its root, and that is the volume Character
    // .m_collider points at. That case resizes the player's own capsule instead of replacing it:
    // the component stays enabled, so its bounds stay valid for the game's own reads, and the
    // player is hit, collides and moves as the creature. Any other collider shape is copied onto
    // the player object (the player's own capsule then steps aside) and restored on release.
    //
    // The body is a stripped clone of the prefab, built the way Disguise builds its self view:
    // the prefab is deactivated for the Instantiate, so no Awake runs, and everything but the
    // visuals is removed before the clone is activated - no Character, no AI, no ZNetView, no
    // collider. It is not parented to the player, because every GetComponentsInChildren the game
    // runs on the player would walk a whole creature; its transform is copied every frame instead.
    // The player's own renderers and cloth are switched off and handed back when the setting is
    // unchecked or the mod is switched off.
    internal class PlayerBody : MonoBehaviour
    {
        // A renderer the game spawns later (an equipped item, a new armor piece) is hidden within
        // this delay at most. Nothing else is scanned per frame.
        private const float RendererScanPeriod = 0.1f;

        // A prefab that cannot be worn is retried no sooner than this, so a bad name in the
        // setting does not write a warning on every frame.
        private const float RetryPeriod = 5f;

        private readonly List<Renderer> _hiddenRenderers = new List<Renderer>();
        private readonly List<Cloth> _hiddenCloths = new List<Cloth>();
        private readonly List<Collider> _playerColliders = new List<Collider>();
        private readonly List<Collider> _bodyColliders = new List<Collider>();

        private Player _player;
        private string _prefabName;
        private string _failedName;
        private GameObject _clone;
        private float _retryAt;
        private float _nextScan;

        // The player's own capsule, while the creature's volume borrows it: the values are put
        // back when the body is released.
        private CapsuleCollider _capsule;
        private Vector3 _capsuleCenter;
        private float _capsuleRadius;
        private float _capsuleHeight;
        private int _capsuleDirection;

        private void Update()
        {
            if (!SpawnerInspector.BeCreature.Value)
            {
                if (_player != null)
                    Cut();

                return;
            }

            Player player = Player.m_localPlayer;

            if (player == null)
            {
                if (_player != null)
                    Cut();

                return;
            }

            string name = (SpawnerInspector.PlayerCreaturePrefab.Value ?? "").Trim();

            // Already wearing what the setting asks for: the frame costs two reads and compares.
            if (_player == player && _prefabName == name)
                return;

            if (_player != null)
                Cut();

            if (name == _failedName && Time.unscaledTime < _retryAt)
                return;

            if (Wear(player, name))
            {
                _failedName = null;

                return;
            }

            _failedName = name;
            _retryAt = Time.unscaledTime + RetryPeriod;
        }

        // Every game script has moved the player by LateUpdate, so the body lands exactly on him
        // before the frame is drawn, and the (rare) renderer scan sees what this frame added.
        private void LateUpdate()
        {
            if (_clone == null || _player == null)
                return;

            Transform spot = _player.transform;
            _clone.transform.SetPositionAndRotation(spot.position, spot.rotation);

            if (Time.unscaledTime < _nextScan)
                return;

            _nextScan = Time.unscaledTime + RendererScanPeriod;
            HidePlayer();
        }

        private void OnDestroy() => Cut();

        private bool Wear(Player player, string name)
        {
            ZNetScene scene = ZNetScene.instance;
            GameObject prefab = scene != null && name.Length > 0 ? scene.GetPrefab(name) : null;

            if (prefab == null)
            {
                SpawnerInspector.Log.LogWarning(
                    $"Player body: the game has no prefab named '{name}', so the player keeps "
                        + "his own body."
                );

                return false;
            }

            // The collider(s) on the prefab's root: that is the volume Character.m_collider
            // points at and the one the game's physics queries find, so it is the volume a real
            // creature is hit with.
            Collider[] creatureColliders = prefab.GetComponents<Collider>();

            if (creatureColliders.Length == 0)
            {
                SpawnerInspector.Log.LogWarning(
                    $"Player body: '{name}' carries no collider on its root, so the player keeps "
                        + "his own body."
                );

                return false;
            }

            GameObject clone = Build(prefab);

            if (clone == null)
                return false;

            _player = player;
            _prefabName = name;
            _clone = clone;
            _nextScan = 0f;

            Transform spot = player.transform;
            _clone.transform.SetPositionAndRotation(spot.position, spot.rotation);

            CapsuleCollider creatureCapsule =
                creatureColliders.Length == 1 ? creatureColliders[0] as CapsuleCollider : null;
            CapsuleCollider ownCapsule = player.GetComponent<CapsuleCollider>();

            if (creatureCapsule != null && ownCapsule != null)
            {
                // One capsule on the creature: the player's own component takes its volume, so
                // the game keeps one enabled collider with valid bounds and no hit is counted
                // twice.
                _capsule = ownCapsule;
                _capsuleCenter = ownCapsule.center;
                _capsuleRadius = ownCapsule.radius;
                _capsuleHeight = ownCapsule.height;
                _capsuleDirection = ownCapsule.direction;

                ownCapsule.center = creatureCapsule.center;
                ownCapsule.radius = creatureCapsule.radius;
                ownCapsule.height = creatureCapsule.height;
                ownCapsule.direction = creatureCapsule.direction;

                SpawnerInspector.Log.LogInfo(
                    $"Player body: {name}, the player's own capsule now matches its "
                        + $"{Describe(creatureColliders[0])} (was {Sized(_capsuleCenter, _capsuleRadius, _capsuleHeight)})."
                );
            }
            else
            {
                // Any other shape: the player's colliders step aside (disabled, not destroyed,
                // so the values the many game paths read stay in place) and a copy of each of the
                // creature's takes their place on the player object itself, on the layer the game
                // already maintains there.
                foreach (Collider collider in player.GetComponents<Collider>())
                {
                    if (!collider.enabled)
                        continue;

                    collider.enabled = false;
                    _playerColliders.Add(collider);
                }

                foreach (Collider source in creatureColliders)
                {
                    Collider copy = Copy(source, player.gameObject);

                    if (copy != null)
                        _bodyColliders.Add(copy);
                }

                SpawnerInspector.Log.LogInfo(
                    $"Player body: {name}, the player now carries its "
                        + $"{Describe(creatureColliders)}; his own "
                        + $"{Describe(_playerColliders.ToArray())} is set aside."
                );
            }

            HidePlayer();

            return true;
        }

        private void Cut()
        {
            foreach (Renderer renderer in _hiddenRenderers)
            {
                if (renderer != null)
                    renderer.enabled = true;
            }

            _hiddenRenderers.Clear();

            foreach (Cloth cloth in _hiddenCloths)
            {
                if (cloth != null)
                    cloth.enabled = true;
            }

            _hiddenCloths.Clear();

            foreach (Collider collider in _bodyColliders)
            {
                if (collider != null)
                    Destroy(collider);
            }

            _bodyColliders.Clear();

            foreach (Collider collider in _playerColliders)
            {
                if (collider != null)
                    collider.enabled = true;
            }

            _playerColliders.Clear();

            if (_capsule != null)
            {
                _capsule.center = _capsuleCenter;
                _capsule.radius = _capsuleRadius;
                _capsule.height = _capsuleHeight;
                _capsule.direction = _capsuleDirection;
                _capsule = null;
            }

            if (_clone != null)
                Destroy(_clone);

            _clone = null;

            if (_prefabName != null)
            {
                SpawnerInspector.Log.LogInfo(
                    $"Player body: {_prefabName} off, the player's own body and collider are back."
                );
            }

            _player = null;
            _prefabName = null;
            _failedName = null;
        }

        private void HidePlayer()
        {
            if (_player == null)
                return;

            foreach (Renderer renderer in _player.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null || !renderer.enabled)
                    continue;

                renderer.enabled = false;
                _hiddenRenderers.Add(renderer);
            }

            foreach (Cloth cloth in _player.GetComponentsInChildren<Cloth>(true))
            {
                if (cloth == null || !cloth.enabled)
                    continue;

                cloth.enabled = false;
                _hiddenCloths.Add(cloth);
            }
        }

        // The body itself: an inactive copy of the prefab reduced to its visuals. Instantiating
        // an active prefab would run every Awake at once - ZNetView would mint a ZDO, Character
        // would join s_characters - so the prefab is switched off for the copy and back on right
        // after, and only visuals survive the strip.
        private static GameObject Build(GameObject prefab)
        {
            bool active = prefab.activeSelf;

            if (active)
                prefab.SetActive(false);

            GameObject clone;

            try
            {
                clone = Instantiate(prefab);
            }
            finally
            {
                // The prefab is shared with every real spawn of that creature in the world.
                if (active)
                    prefab.SetActive(true);
            }

            clone.name = prefab.name + " (Spawner Inspector body)";

            // Several passes, in reverse attachment order: Unity refuses to remove a component
            // another one still requires (a Humanoid held by a CharacterDrop, for one), and the
            // next pass finds it free once the dependent is gone. DestroyImmediate, because a
            // component scheduled for the end of the frame would still wake with the clone.
            for (int pass = 0; pass < 10; pass++)
            {
                bool removed = false;

                foreach (Component component in clone.GetComponentsInChildren<Component>(true))
                {
                    if (component == null || Visual(component))
                        continue;

                    DestroyImmediate(component);
                    removed |= component == null;
                }

                if (!removed)
                    break;
            }

            foreach (Component component in clone.GetComponentsInChildren<Component>(true))
            {
                if (component == null || Visual(component))
                    continue;

                SpawnerInspector.Log.LogWarning(
                    $"Player body: {component.GetType().Name} survived the strip of "
                        + $"{prefab.name}, so the body is discarded instead of being activated "
                        + "half alive."
                );

                Destroy(clone);

                return null;
            }

            clone.transform.SetParent(null, false);
            clone.SetActive(true);

            return clone;
        }

        // What the strip keeps: nothing that runs. MeshFilter is data, and a MeshRenderer that
        // loses it draws nothing at all.
        private static bool Visual(Component component)
        {
            return component is Transform
                || component is Animator
                || component is LODGroup
                || component is Renderer
                || component is ParticleSystem
                || component is MeshFilter
                || component is Light;
        }

        private static Collider Copy(Collider source, GameObject target)
        {
            Collider copy;

            switch (source)
            {
                case BoxCollider box:
                    BoxCollider boxCopy = target.AddComponent<BoxCollider>();
                    boxCopy.center = box.center;
                    boxCopy.size = box.size;
                    copy = boxCopy;
                    break;
                case CapsuleCollider capsule:
                    CapsuleCollider capsuleCopy = target.AddComponent<CapsuleCollider>();
                    capsuleCopy.center = capsule.center;
                    capsuleCopy.radius = capsule.radius;
                    capsuleCopy.height = capsule.height;
                    capsuleCopy.direction = capsule.direction;
                    copy = capsuleCopy;
                    break;
                case SphereCollider sphere:
                    SphereCollider sphereCopy = target.AddComponent<SphereCollider>();
                    sphereCopy.center = sphere.center;
                    sphereCopy.radius = sphere.radius;
                    copy = sphereCopy;
                    break;
                case MeshCollider mesh when mesh.sharedMesh != null:
                    MeshCollider meshCopy = target.AddComponent<MeshCollider>();
                    meshCopy.sharedMesh = mesh.sharedMesh;
                    // A rigidbody only accepts convex mesh colliders, and the player has one.
                    meshCopy.convex = true;
                    copy = meshCopy;
                    break;
                default:
                    return null;
            }

            copy.isTrigger = source.isTrigger;
            copy.sharedMaterial = source.sharedMaterial;

            return copy;
        }

        private static string Describe(Collider[] colliders)
        {
            if (colliders.Length == 0)
                return "no collider";

            var parts = new List<string>(colliders.Length);

            foreach (Collider collider in colliders)
                parts.Add(Describe(collider));

            return string.Join(", ", parts);
        }

        // Shared with SpawnZoneShelter, so a collider is named the same way whether the player or
        // the overlay wears the creature.
        internal static string Describe(Collider collider)
        {
            switch (collider)
            {
                case BoxCollider box:
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "box {0:0.##} x {1:0.##} x {2:0.##} m at ({3:0.##}, {4:0.##}, {5:0.##})",
                        box.size.x,
                        box.size.y,
                        box.size.z,
                        box.center.x,
                        box.center.y,
                        box.center.z
                    );
                case CapsuleCollider capsule:
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "capsule r {0:0.##} m, h {1:0.##} m at ({2:0.##}, {3:0.##}, {4:0.##})",
                        capsule.radius,
                        capsule.height,
                        capsule.center.x,
                        capsule.center.y,
                        capsule.center.z
                    );
                case SphereCollider sphere:
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "sphere r {0:0.##} m at ({1:0.##}, {2:0.##}, {3:0.##})",
                        sphere.radius,
                        sphere.center.x,
                        sphere.center.y,
                        sphere.center.z
                    );
                case MeshCollider mesh:
                    return $"mesh {(mesh.sharedMesh != null ? mesh.sharedMesh.name : "none")}";
                default:
                    return collider.GetType().Name;
            }
        }

        private static string Sized(Vector3 center, float radius, float height)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "capsule r {0:0.##} m, h {1:0.##} m at ({2:0.##}, {3:0.##}, {4:0.##})",
                radius,
                height,
                center.x,
                center.y,
                center.z
            );
        }
    }
}
