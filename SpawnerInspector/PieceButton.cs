using UnityEngine;

namespace SpawnerInspector
{
    // A button on the HUD that creates the configured piece at the centre of the spawner the
    // overlay speaks about, so it lands where the drawn zone is. Its position is read every frame,
    // so moving the setting moves the button, and it says so instead of vanishing while no spawner
    // holds the focus.
    internal class PieceButton : MonoBehaviour
    {
        private const float ButtonWidth = 180f;
        private const float ButtonHeight = 22f;

        private readonly GUIContent _content = new GUIContent();

        private GUIStyle _button;
        private int _fontSize;

        private void OnGUI()
        {
            // A dedicated server has no player and no screen: there is nothing to build from, and
            // the button would only be drawn into a camera that is not there.
            if (Player.m_localPlayer == null)
                return;

            // GUI.skin exists only inside OnGUI, so the style is built here and kept until the
            // font size changes.
            int fontSize = SpawnerInspector.PieceButtonFontSize.Value;
            if (_button == null || _fontSize != fontSize)
            {
                _fontSize = fontSize;
                _button = new GUIStyle(GUI.skin.button) { fontSize = fontSize };
            }

            SpawnArea spawner = SpawnerFocus.Nearest();

            if (spawner == null)
            {
                Rect empty = Layout("No spawner in focus");

                GUI.enabled = false;
                GUI.Button(empty, _content, _button);
                GUI.enabled = true;

                return;
            }

            string prefab = SpawnerInspector.PiecePrefab.Value;
            // {prefab} is the only placeholder the label knows: it names whatever the prefab
            // setting holds, so the button says what it will build instead of a fixed word.
            Rect rect = Layout(SpawnerInspector.PieceButtonText.Value.Replace("{prefab}", prefab));

            if (GUI.Button(rect, _content, _button))
            {
                SpawnerPiece.Create(
                    spawner,
                    prefab,
                    new Vector3(
                        SpawnerInspector.PieceOffsetX.Value,
                        SpawnerInspector.PieceOffsetY.Value,
                        SpawnerInspector.PieceOffsetZ.Value
                    )
                );
            }
        }

        // The configured spot, grown past its own size when the label needs more room, so a large
        // font is drawn whole instead of clipped by the button.
        private Rect Layout(string text)
        {
            _content.text = text;
            Vector2 size = _button.CalcSize(_content);

            return new Rect(
                SpawnerInspector.PieceButtonX.Value,
                SpawnerInspector.PieceButtonY.Value,
                Mathf.Max(ButtonWidth, size.x + 16f),
                Mathf.Max(ButtonHeight, size.y + 8f)
            );
        }
    }
}
