using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace SpawnerInspector
{
    // Shows how deep the terrain is dug under the cursor, comparing the current height to the
    // stored base heights of the heightmap.
    internal class DigDepthHud : MonoBehaviour
    {
        private static readonly FieldInfo _buildDataField = typeof(Heightmap).GetField(
            "m_buildData",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
        );

        private HudPainter _draw;
        private GUIStyle _style;

        private string _text = "0 m";
        private Vector2 _screenPos;
        private bool _show;

        private void Awake()
        {
            _draw = new HudPainter();
        }

        private void OnDestroy()
        {
            _draw?.Dispose();
            _draw = null;
        }

        private void Update()
        {
            _show = false;
            _text = "0 m";

            // Read every frame, so the setting applies without a restart. Off is the default:
            // no ray is cast and no label is drawn.
            if (SpawnerInspector.ShowDigDepth == null || !SpawnerInspector.ShowDigDepth.Value)
                return;

            Camera cam = Camera.main;
            if (cam == null)
                return;

            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            if (!Physics.Raycast(ray, out RaycastHit hit, 500f))
                return;

            Heightmap heightmap = hit.collider.GetComponent<Heightmap>();
            if (heightmap == null)
                heightmap = hit.collider.GetComponentInParent<Heightmap>();
            if (heightmap == null)
                return;

            if (!Heightmap.GetHeight(hit.point, out var currentHeight))
                return;

            float baseHeight = GetBaseHeight(heightmap, hit.point);
            float digDepth = baseHeight - currentHeight;

            _text = digDepth.ToString("F2", CultureInfo.InvariantCulture) + " m";
            _show = true;

            var mouse = Input.mousePosition;
            _screenPos = new Vector2(mouse.x, Screen.height - mouse.y);
        }

        private void OnGUI()
        {
            if (!_show || string.IsNullOrEmpty(_text))
                return;

            if (_style == null)
            {
                _style = HudPainter.CreateLabelStyle(16, TextAnchor.MiddleLeft);
            }

            _draw.DrawOutlinedLabel(
                _style,
                new Vector2(_screenPos.x + 28f, _screenPos.y + 28f),
                _text
            );
        }

        // Height of the heightmap vertex under worldPos, before any digging.
        internal static float GetBaseHeight(Heightmap heightmap, Vector3 worldPos)
        {
            if (heightmap == null || _buildDataField == null)
                return 0f;

            var buildData = _buildDataField.GetValue(heightmap) as HeightmapBuilder.HMBuildData;
            if (buildData == null || buildData.m_baseHeights == null)
                return 0f;

            heightmap.WorldToVertex(worldPos, out var x, out var y);
            int num = heightmap.m_width + 1;
            if (x < 0 || y < 0 || x >= num || y >= num)
                return 0f;

            return buildData.m_baseHeights[y * num + x] + heightmap.transform.position.y;
        }
    }
}
