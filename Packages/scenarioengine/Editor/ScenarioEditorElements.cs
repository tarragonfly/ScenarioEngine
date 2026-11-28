using System;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    /// <summary>Makes the panes, tab lists, section headers, list row buttons, hints and problem text colors that the Scenario Editor's panels share.</summary>
    internal static class ScenarioEditorElements
    {
        internal static readonly Color ErrorTextColor = new Color(1f, 0.42f, 0.42f);

        internal static readonly Color WarningTextColor = new Color(1f, 0.78f, 0.3f);

        internal static ScrollView CreateTabScrollList()
        {
            ScrollView list = new ScrollView(ScrollViewMode.Vertical);
            list.AddToClassList("scenario-editor__tab-list");
            return list;
        }

        internal static Label CreateSectionHeader(string title)
        {
            Label header = new Label(title);
            header.AddToClassList("scenario-editor__section-header");
            return header;
        }

        internal static VisualElement CreatePane(string title, float width)
        {
            VisualElement pane = new VisualElement();
            pane.AddToClassList("scenario-editor__pane");
            if (width > 0f)
            {
                pane.style.width = width;
                pane.style.flexShrink = 0f;
            }

            if (string.IsNullOrEmpty(title)) return pane;
            Label header = new Label(title);
            header.AddToClassList("scenario-editor__pane-header");
            pane.Add(header);
            return pane;
        }

        internal static Button CreateListRowButton(string text, Action action)
        {
            Button button = new Button(action) { text = text };
            button.AddToClassList("scenario-editor__list-row");
            return button;
        }

        internal static Label CreateHintLabel(string text)
        {
            Label label = new Label(text);
            label.AddToClassList("scenario-editor__hint");
            return label;
        }
        /// <summary>Runs the action once the host has been quiet for the delay. Without a panel to schedule on, it runs right away.</summary>
        internal static IVisualElementScheduledItem Debounce(VisualElement host, IVisualElementScheduledItem scheduled,
            Action action, long delayMs)
        {
            if (host == null || host.panel == null)
            {
                action();
                return null;
            }

            scheduled?.Pause();
            scheduled = host.schedule.Execute(action);
            scheduled.ExecuteLater(delayMs);
            return scheduled;
        }
    }
}