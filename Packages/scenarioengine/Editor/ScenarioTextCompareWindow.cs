using UnityEditor;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    /// <summary>
    /// Read-only side-by-side view used by the external conflict and recovery workflows.
    /// Shows every preserved version so a writer can choose without losing text.
    /// </summary>
    internal sealed class ScenarioTextCompareWindow : EditorWindow
    {
        public static void Open(string title, string leftLabel, string leftText, string middleLabel, string middleText,
            string rightLabel, string rightText)
        {
            ScenarioTextCompareWindow window = CreateInstance<ScenarioTextCompareWindow>();
            window.titleContent = new GUIContent(title);
            window.minSize = new Vector2(720f, 360f);
            window.position = new Rect(120f, 120f, 980f, 560f);
            window._leftLabel = leftLabel;
            window._leftText = leftText ?? string.Empty;
            window._middleLabel = middleLabel;
            window._middleText = middleText ?? string.Empty;
            window._rightLabel = rightLabel;
            window._rightText = rightText ?? string.Empty;
            window.ShowUtility();
            window.Focus();
        }

        private string _leftLabel;
        private string _leftText;
        private string _middleLabel;
        private string _middleText;
        private string _rightLabel;
        private string _rightText;

        public void CreateGUI()
        {
            VisualElement root = rootVisualElement;
            root.Clear();
            root.style.flexDirection = FlexDirection.Column;
            root.style.paddingLeft = 6f;
            root.style.paddingRight = 6f;
            root.style.paddingTop = 6f;
            root.style.paddingBottom = 6f;

            VisualElement columns = new VisualElement();
            columns.style.flexDirection = FlexDirection.Row;
            columns.style.flexGrow = 1f;
            columns.style.minHeight = 0f;
            root.Add(columns);
            columns.Add(CreateColumn(_leftLabel, _leftText));
            columns.Add(CreateColumn(_middleLabel, _middleText));
            columns.Add(CreateColumn(_rightLabel, _rightText));
        }

        private static VisualElement CreateColumn(string label, string text)
        {
            VisualElement column = new VisualElement();
            column.style.flexGrow = 1f;
            column.style.flexShrink = 1f;
            column.style.minWidth = 0f;
            column.style.minHeight = 0f;
            column.style.marginRight = 4f;

            Label header = new Label(label);
            header.style.unityFontStyleAndWeight = FontStyle.Bold;
            column.Add(header);

            TextField field = new TextField { value = text ?? string.Empty, isReadOnly = true, multiline = true };
            field.style.flexGrow = 1f;
            field.style.minHeight = 0f;
            field.style.whiteSpace = WhiteSpace.Normal;
            field.verticalScrollerVisibility = ScrollerVisibility.Auto;
            column.Add(field);
            return column;
        }
    }
}