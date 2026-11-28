using System;
using System.Collections.Generic;

using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    /// <summary>
    /// Provides scenario and reference navigation through the semantic project index.
    /// </summary>
    public sealed class ScenarioNavigatorWindow : EditorWindow
    {
        private string _search;
        private ScrollView _list;

        [MenuItem("Tools/Scenario Engine/Scenario Navigator")]
        public static void Open()
        {
            ScenarioNavigatorWindow window = GetWindow<ScenarioNavigatorWindow>();
            window.titleContent = new GUIContent("Scenario Navigator");
            window.minSize = new Vector2(420f, 360f);
            window.Show();
        }

        public void CreateGUI()
        {
            rootVisualElement.Clear();
            Toolbar toolbar = new Toolbar();
            ToolbarSearchField search = new ToolbarSearchField {value = _search ?? string.Empty};
            search.RegisterValueChangedCallback(evt =>
            {
                _search = evt.newValue;
                Rebuild();
            });
            toolbar.Add(search);
            toolbar.Add(new ToolbarButton(Rebuild) {text = "Refresh"});
            rootVisualElement.Add(toolbar);
            _list = new ScrollView();
            _list.style.flexGrow = 1f;
            rootVisualElement.Add(_list);
            Rebuild();
        }

        private void Rebuild()
        {
            if (_list == null) return;
            _list.Clear();
            ScenarioProjectIndex index = ScenarioProjectIndex.Refresh();
            List<ScenarioProjectIndexEntry> entries = index.Search(_search);
            for (int entryIndex = 0; entryIndex < entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = entries[entryIndex];
                VisualElement section = new VisualElement();
                section.style.marginBottom = 8f;
                section.style.paddingBottom = 5f;
                section.style.borderBottomWidth = 1f;
                section.style.borderBottomColor = new Color(0.24f, 0.24f, 0.24f);
                Button open = new Button(() => ScenarioEditorWindow.OpenScenario(entry.ScenarioId))
                {
                    text = $"Open {entry.ScenarioId} ({(entry.SourceKind == ScenarioSourceKind.SoScenario ? "Asset" : "Text")})",
                };
                open.style.unityTextAlign = TextAnchor.MiddleLeft;
                section.Add(open);
                AddReferenceRows(section, "Incoming", index.GetIncoming(entry.ScenarioId), incoming: true);
                AddReferenceRows(section, "Outgoing", index.GetOutgoing(entry.ScenarioId), incoming: false);
                _list.Add(section);
            }

            if (entries.Count == 0) _list.Add(new Label("No matching scenarios."));
        }

        private static void AddReferenceRows(VisualElement parent, string heading, IReadOnlyList<ScenarioReference> references,
            bool incoming)
        {
            if (references.Count == 0) return;
            parent.Add(new Label(heading));
            for (int referenceIndex = 0; referenceIndex < references.Count; referenceIndex++)
            {
                ScenarioReference reference = references[referenceIndex];
                string scenarioId = incoming ? reference.SourceId : reference.TargetId;
                int commandIndex = incoming ? reference.Location.CommandIndex : -1;
                string label = string.IsNullOrWhiteSpace(scenarioId)
                    ? $"{reference.EdgeKind}: missing target"
                    : $"{reference.EdgeKind}: {scenarioId}";
                Button button = new Button(() => ScenarioEditorWindow.OpenScenario(scenarioId, commandIndex)) {text = label};
                button.style.unityTextAlign = TextAnchor.MiddleLeft;
                parent.Add(button);
            }
        }
    }
}
