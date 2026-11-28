using System;
using System.Collections.Generic;

using UnityEditor;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    /// <summary>The Problems tab: lists problems in the open scenario or in every scenario, copies them for bug reports and jumps to each one.</summary>
    internal sealed class ScenarioProblemsTab
    {
        private readonly ScenarioEditorWindow _owner;
        private const string ProblemsFilterThisScenario = "This scenario";
        private const string ProblemsFilterAll = "All scenarios";
        private ScrollView _diagnosticList;
        private bool _diagnosticsSelectedOnly = true;

        internal ScrollView List => _diagnosticList;

        internal ScenarioProblemsTab(ScenarioEditorWindow owner)
        {
            _owner = owner;
        }

        internal VisualElement Build()
        {
            VisualElement section = new VisualElement();
            section.AddToClassList("scenario-editor__tab-content");
            VisualElement headerRow = new VisualElement();
            headerRow.AddToClassList("scenario-editor__row");
            PopupField<string> problemFilter = new PopupField<string>(
                new List<string> { ProblemsFilterThisScenario, ProblemsFilterAll },
                _diagnosticsSelectedOnly ? 0 : 1);
            problemFilter.AddToClassList("scenario-editor__grow");
            problemFilter.tooltip = "Show problems in the open scenario (plus project-wide ones), or in every scenario.";
            problemFilter.RegisterValueChangedCallback(evt =>
            {
                _diagnosticsSelectedOnly = string.Equals(evt.newValue, ProblemsFilterThisScenario, StringComparison.Ordinal);
                Rebuild();
            });
            headerRow.Add(problemFilter);
            headerRow.Add(new Button(() =>
            {
                List<ScenarioDiagnosticRow> rows = ScenarioDiagnosticRows.Build(_owner.Index, _owner.TextBuffer,
                    _owner.SelectedScenarioId, _diagnosticsSelectedOnly);
                EditorGUIUtility.systemCopyBuffer = string.Join("\n", rows.ConvertAll(FormatDiagnosticRow));
            })
            {
                text = "Copy",
                name = "copyDiagnostics",
                tooltip = "Copy the listed problems with full details, for a bug report. Right-click a problem to copy only that one."
            });
            section.Add(headerRow);
            _diagnosticList = ScenarioEditorElements.CreateTabScrollList();
            section.Add(_diagnosticList);
            return section;
        }

        internal void Rebuild()
        {
            if (_diagnosticList == null) return;
            _diagnosticList.Clear();
            if (_owner.Index != null && !_owner.Index.HasCurrentFullValidation)
            {
                _diagnosticList.Add(new HelpBox(
                    "This list only covers quick checks. Check every scenario before testing or building.",
                    HelpBoxMessageType.Info));
                _diagnosticList.Add(new Button(_owner.ValidateProject) { text = "Check All Scenarios" });
            }

            List<ScenarioDiagnosticRow> rows = ScenarioDiagnosticRows.Build(_owner.Index, _owner.TextBuffer, _owner.SelectedScenarioId,
                _diagnosticsSelectedOnly);
            for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            {
                ScenarioDiagnosticRow captured = rows[rowIndex];
                _diagnosticList.Add(BuildProblemRow(captured));
            }

            if (rows.Count == 0)
                _diagnosticList.Add(ScenarioEditorElements.CreateHintLabel(_diagnosticsSelectedOnly
                    ? "No problems found in this scenario."
                    : "No problems found."));
        }

        /// <summary>Message first, then where it is. Codes and file paths only with technical details on.</summary>
        private Button BuildProblemRow(ScenarioDiagnosticRow row)
        {
            ScenarioDiagnostic diagnostic = row.Diagnostic;
            Button button = new Button(() => _owner.NavigateDiagnosticRow(row));
            button.AddToClassList("scenario-editor__problem");
            button.tooltip = FormatDiagnosticRow(row);
            button.AddManipulator(new ContextualMenuManipulator(evt => evt.menu.AppendAction("Copy Problem Details",
                _ => EditorGUIUtility.systemCopyBuffer = FormatDiagnosticRow(row))));

            bool isError = diagnostic.Severity == ScenarioDiagnosticSeverity.Error;
            Image icon = new Image
            {
                image = EditorGUIUtility.IconContent(isError ? "console.erroricon.sml" : "console.warnicon.sml").image,
            };
            icon.AddToClassList("scenario-editor__problem-icon");
            button.Add(icon);

            VisualElement text = new VisualElement();
            text.AddToClassList("scenario-editor__grow");
            Label message = new Label(diagnostic.Message);
            message.AddToClassList("scenario-editor__problem-message");
            message.style.color = isError ? ScenarioEditorElements.ErrorTextColor : ScenarioEditorElements.WarningTextColor;
            text.Add(message);
            Label location = new Label(DescribeProblemLocation(row));
            location.AddToClassList("scenario-editor__hint");
            text.Add(location);
            button.Add(text);
            return button;
        }

        internal static string DescribeProblemLocation(ScenarioDiagnosticRow row)
        {
            ScenarioDiagnostic diagnostic = row.Diagnostic;
            string location = string.IsNullOrEmpty(row.ScenarioId) ? "Project setup" : row.ScenarioId;
            if (diagnostic.CommandIndex >= 0) location += $", step {diagnostic.CommandIndex + 1}";
            else if (diagnostic.Line > 0) location += $", line {diagnostic.Line}";
            if (row.Freshness == ScenarioDiagnosticFreshness.WorkingBuffer) location += " (unsaved changes)";
            else if (row.Freshness == ScenarioDiagnosticFreshness.StaleValidation) location += " (from an older check)";
            if (!ScenarioEditorWindow.ShowTechnicalDetails) return location;
            string path = string.IsNullOrEmpty(diagnostic.AssetPath) ? string.Empty : $" {diagnostic.AssetPath}";
            return $"{location}  [{diagnostic.Code}{path}]";
        }

        internal static string FormatDiagnosticRow(ScenarioDiagnosticRow row)
        {
            ScenarioDiagnostic diagnostic = row.Diagnostic;
            string scenario = string.IsNullOrEmpty(row.ScenarioId) ? string.Empty : $" ({row.ScenarioId})";
            string line = diagnostic.Line > 0 ? $" L{diagnostic.Line}" : string.Empty;
            string column = diagnostic.StartColumn > 0 ? $":C{diagnostic.StartColumn}" : string.Empty;
            string command = diagnostic.CommandIndex >= 0 ? $" #{diagnostic.CommandIndex}" : string.Empty;
            string path = string.IsNullOrEmpty(diagnostic.AssetPath) ? "(project)" : diagnostic.AssetPath;
            string source = row.Freshness switch
            {
                ScenarioDiagnosticFreshness.WorkingBuffer => "Your current edits",
                ScenarioDiagnosticFreshness.SavedAsset => "Saved scenario",
                ScenarioDiagnosticFreshness.QuickCheck => "Current quick check",
                ScenarioDiagnosticFreshness.StaleValidation => "Last full check (out of date)",
                _ => "Last project check",
            };
            return $"{source}: {diagnostic.Severity} {diagnostic.Code}{line}{column}{command} {path}{scenario}: " +
                   $"{diagnostic.Message}";
        }
    }
}