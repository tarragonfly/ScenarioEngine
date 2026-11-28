using System;
using System.Collections.Generic;

using UnityEditor;
using UnityEditor.Toolbars;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    [InitializeOnLoad]
    internal static class ScenarioDebugToolbar
    {
        private const string ToolbarPath = "Scenario Engine/Debug Controls";

        private static bool s_lastOverrideEnabled;
        private static string s_lastScenarioId;

        static ScenarioDebugToolbar()
        {
            s_lastOverrideEnabled = ScenarioDebugSettings.IsEnabled;
            s_lastScenarioId = ScenarioDebugSettings.EntryScenarioId;
            EditorApplication.projectChanged += HandleProjectChanged;
            EditorApplication.update += RefreshIfSettingsChanged;
        }

        [MainToolbarElement(ToolbarPath, defaultDockPosition = MainToolbarDockPosition.Middle)]
        public static IEnumerable<MainToolbarElement> CreateControls()
        {
            bool overrideEnabled = ScenarioDebugSettings.IsEnabled;
            string overrideIconName = overrideEnabled ? "d_Animation.Record" : "d_DebuggerDisabled";
            Texture2D overrideIcon = EditorGUIUtility.IconContent(overrideIconName).image as Texture2D;
            string overrideTooltip = overrideEnabled
                ? "Scenario override is active for the next Play Mode start"
                : "Use the selected scenario on the next Play Mode start";
            yield return new MainToolbarToggle(
                new MainToolbarContent("Override", overrideIcon, overrideTooltip),
                overrideEnabled,
                SetOverrideEnabled);

            string scenarioId = ScenarioDebugSettings.EntryScenarioId;
            string scenarioLabel = string.IsNullOrEmpty(scenarioId) ? "Scenario: None" : $"Scenario: {scenarioId}";
            yield return new MainToolbarDropdown(
                new MainToolbarContent(scenarioLabel, "Select the scenario debug entry point"),
                ShowScenarioMenu);
        }

        private static void SetOverrideEnabled(bool isEnabled)
        {
            ScenarioDebugSettings.IsEnabled = isEnabled;
            RefreshIfSettingsChanged();
        }

        private static void ShowScenarioMenu(Rect dropdownRect)
        {
            ScenarioProjectIndex.Refresh();
            string currentId = ScenarioDebugSettings.EntryScenarioId;
            GenericMenu menu = new GenericMenu();
            menu.AddItem(new GUIContent("None"), string.IsNullOrEmpty(currentId), () => SelectScenario(string.Empty));
            menu.AddSeparator(string.Empty);

            List<ScenarioDebugSettings.ScenarioEntry> entries = ScenarioDebugSettings.GetAllEntriesCombined();
            if (entries.Count == 0)
            {
                menu.AddDisabledItem(new GUIContent("No scenarios found"));
            }
            else
            {
                for (int entryIndex = 0; entryIndex < entries.Count; entryIndex++)
                {
                    ScenarioDebugSettings.ScenarioEntry entry = entries[entryIndex];
                    string scenarioId = entry.Id;
                    menu.AddItem(new GUIContent(entry.MenuPath), currentId == scenarioId,
                        () => SelectScenario(scenarioId));
                }
            }

            menu.DropDown(dropdownRect);
        }

        private static void SelectScenario(string scenarioId)
        {
            ScenarioDebugSettings.EntryScenarioId = scenarioId;
            RefreshIfSettingsChanged();
        }

        private static void HandleProjectChanged()
        {
            ScenarioProjectIndex.Invalidate();
            Refresh();
        }

        private static void RefreshIfSettingsChanged()
        {
            bool overrideEnabled = ScenarioDebugSettings.IsEnabled;
            string scenarioId = ScenarioDebugSettings.EntryScenarioId;
            if (overrideEnabled == s_lastOverrideEnabled &&
                string.Equals(scenarioId, s_lastScenarioId, StringComparison.Ordinal)) return;

            s_lastOverrideEnabled = overrideEnabled;
            s_lastScenarioId = scenarioId;
            Refresh();
            RepaintDebugWindows();
        }

        private static void RepaintDebugWindows()
        {
            ScenarioDebugWindow[] windows = Resources.FindObjectsOfTypeAll<ScenarioDebugWindow>();
            for (int windowIndex = 0; windowIndex < windows.Length; windowIndex++) windows[windowIndex].Repaint();
        }

        private static void Refresh()
        {
            MainToolbar.Refresh(ToolbarPath);
        }
    }
}
