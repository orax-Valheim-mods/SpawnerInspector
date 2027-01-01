using UnityEngine;

namespace SpawnerInspector
{
    // Immediate-mode GUI helpers shared by the HUD overlays: the 1x1 texture used for solid
    // fills, the label style and the box / label / line drawing.
    internal sealed class HudPainter
    {
        private static readonly System.Collections.Generic.List<Vector3> _clipScratch =
            new System.Collections.Generic.List<Vector3>();

        private readonly Texture2D _pixel;
        private readonly GUIContent _content = new GUIContent();

        private GUIStyle _outlineStyle;

        // Both overlays live as long and fade the same way, so they age together.
        internal const float MarkerLifetime = 20f;
        internal const float FadeDuration = 3f;

        internal static float Fade(float age)
        {
            return age > MarkerLifetime - FadeDuration
                ? Mathf.Clamp01((MarkerLifetime - age) / FadeDuration)
                : 1f;
        }

        internal HudPainter()
        {
            _pixel = new Texture2D(1, 1);
            _pixel.SetPixel(0, 0, Color.white);
            _pixel.Apply();
        }

        // Must be called inside OnGUI, where GUI.skin is available.
        internal static GUIStyle CreateLabelStyle(int fontSize, TextAnchor alignment)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = fontSize,
                alignment = alignment,
                wordWrap = false,
                stretchWidth = false,
                stretchHeight = false,
                padding = new RectOffset(0, 0, 0, 0),
            };
            style.normal.textColor = Color.white;

            return style;
        }

        internal void Dispose()
        {
            if (_pixel != null)
            {
                UnityEngine.Object.Destroy(_pixel);
            }

            _outlineStyle = null;
        }

        // Cuts a world-space polygon against the camera's near plane, so a shape the player stands
        // in can still be projected: WorldToScreenPoint has no answer for points behind the eye.
        // Call it before TryProject.
        internal static void ClipToNearPlane(
            Camera cam,
            System.Collections.Generic.List<Vector3> polygon
        )
        {
            if (polygon.Count < 3)
                return;

            Transform transform = cam.transform;
            Vector3 eye = transform.position + transform.forward * (cam.nearClipPlane + 0.05f);
            Vector3 normal = transform.forward;

            _clipScratch.Clear();

            Vector3 previous = polygon[polygon.Count - 1];
            float previousDistance = Vector3.Dot(previous - eye, normal);

            for (int i = 0; i < polygon.Count; i++)
            {
                Vector3 current = polygon[i];
                float distance = Vector3.Dot(current - eye, normal);

                if ((previousDistance >= 0f) != (distance >= 0f))
                {
                    float t = previousDistance / (previousDistance - distance);
                    _clipScratch.Add(Vector3.Lerp(previous, current, t));
                }

                if (distance >= 0f)
                {
                    _clipScratch.Add(current);
                }

                previous = current;
                previousDistance = distance;
            }

            polygon.Clear();
            polygon.AddRange(_clipScratch);
        }

        // World to GUI (top-left origin) projection, rejecting only points behind the camera, for
        // shapes that have to be rasterized even when they run off the screen.
        internal static bool TryProject(Camera cam, Vector3 world, out Vector2 gui)
        {
            gui = Vector2.zero;

            Vector3 screen = cam.WorldToScreenPoint(world);
            if (screen.z <= 0f)
                return false;

            gui = new Vector2(screen.x, Screen.height - screen.y);

            return true;
        }

        // World to GUI (top-left origin) projection, rejecting points behind or far outside the
        // screen so the overlays do not draw off-screen markers.
        internal static bool Project(Camera cam, Vector3 world, out Vector2 gui)
        {
            if (!TryProject(cam, world, out gui))
                return false;

            return gui.x > -32f
                && gui.x < Screen.width + 32f
                && gui.y > -32f
                && gui.y < Screen.height + 32f;
        }

        internal void DrawSolid(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rect, _pixel);
            GUI.color = Color.white;
        }

        internal void DrawLine(Vector2 from, Vector2 to, Color color)
        {
            DrawThickLine(from, to, color, 1f);
        }

        internal void DrawThickLine(Vector2 from, Vector2 to, Color color, float width)
        {
            Vector2 delta = to - from;
            float length = delta.magnitude;
            if (length < 0.5f)
                return;

            Matrix4x4 matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, from);
            DrawSolid(new Rect(from.x, from.y - width * 0.5f, length, width), color);
            GUI.matrix = matrix;
        }

        // Text on a dark box. Returns the height the text was drawn at, so a caller stacking
        // labels below it can step past every line.
        internal float DrawLabel(GUIStyle style, Vector2 position, string text, float alpha)
        {
            _content.text = text;
            Vector2 size = style.CalcSize(_content);

            DrawSolid(
                new Rect(position.x - 3f, position.y - 2f, size.x + 6f, size.y + 4f),
                new Color(0f, 0f, 0f, 0.55f * alpha)
            );

            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Label(new Rect(position.x, position.y, size.x, size.y), _content, style);
            GUI.color = Color.white;

            return size.y;
        }

        // White text with a black outline, used for the small floating readouts.
        internal void DrawOutlinedLabel(GUIStyle style, Vector2 position, string text)
        {
            _content.text = text;
            Vector2 size = style.CalcSize(_content);

            const float pad = 6f;
            DrawSolid(
                new Rect(position.x - pad, position.y - pad, size.x + pad * 2f, size.y + pad * 2f),
                new Color(0f, 0f, 0f, 0.65f)
            );

            if (_outlineStyle == null)
            {
                _outlineStyle = new GUIStyle(style);
                _outlineStyle.normal.textColor = new Color(0f, 0f, 0f, 0.9f);
            }

            var rect = new Rect(position.x, position.y, size.x, size.y);
            GUI.Label(
                new Rect(rect.x - 1f, rect.y, rect.width, rect.height),
                _content,
                _outlineStyle
            );
            GUI.Label(
                new Rect(rect.x + 1f, rect.y, rect.width, rect.height),
                _content,
                _outlineStyle
            );
            GUI.Label(
                new Rect(rect.x, rect.y - 1f, rect.width, rect.height),
                _content,
                _outlineStyle
            );
            GUI.Label(
                new Rect(rect.x, rect.y + 1f, rect.width, rect.height),
                _content,
                _outlineStyle
            );
            GUI.Label(rect, _content, style);
        }
    }
}
