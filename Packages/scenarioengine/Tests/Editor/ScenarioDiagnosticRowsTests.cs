using System;
using System.Collections.Generic;

using NUnit.Framework;

using UnityEngine;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioDiagnosticRowsTests
    {
        private ScenarioProjectIndex _index;
        private readonly List<Object> _created = new List<Object>();
        private ScenarioTextEditBuffer _buffer;

        [SetUp]
        public void SetUp()
        {
            _index = new ScenarioProjectIndex();
            _buffer = null;
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
        }

        [Test]
        public void Build_SelectedOnly_KeepsGlobalAndSelectedRows()
        {
            ScenarioProjectIndexEntry intro = AddTextEntry("Intro", "Assets/Scenarios/Intro.scn");
            ScenarioProjectIndexEntry other = AddTextEntry("Other", "Assets/Scenarios/Other.scn");
            intro.AnalysisDiagnostics.Add(Diag("SCN-PARSE", "intro", "Assets/Scenarios/Intro.scn", 1));
            other.AnalysisDiagnostics.Add(Diag("SCN-PARSE", "other", "Assets/Scenarios/Other.scn", 1));
            _index.Diagnostics.Add(Diag("SCN-ROOT-SO", "config", null, 0));

            List<ScenarioDiagnosticRow> rows = ScenarioDiagnosticRows.Build(_index, null, "Intro",
                selectedOnly: true);

            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows, Has.Some.Matches<ScenarioDiagnosticRow>(r => r.ScenarioId == "Intro"));
            Assert.That(rows, Has.Some.Matches<ScenarioDiagnosticRow>(r => r.IsGlobal));
            Assert.That(rows, Has.None.Matches<ScenarioDiagnosticRow>(r => r.ScenarioId == "Other"));
        }

        [Test]
        public void Build_MissingTargetRemainsVisibleWhenCleanTextScenarioIsOpened()
        {
            AddTextEntry("Intro", "Assets/Scenarios/Intro.scn");
            // Last validation recorded a missing target on this scenario.
            _index.Diagnostics.Add(Diag("SCN-TARGET", "text scenario target 'Harbor' does not exist.",
                "Assets/Scenarios/Intro.scn", 1));
            // Opening a clean scenario runs working-buffer validation exactly like the window does.
            _buffer = CreateBuffer("Intro", "Assets/Scenarios/Intro.scn", "@goto scenario:\"Harbor\"");
            _buffer.WorkingValidation = ScenarioProjectValidator.ValidateWorkingBuffer("Intro",
                "Assets/Scenarios/Intro.scn", _buffer.Commands, _buffer.Document?.Diagnostics,
                new ScenarioProjectInputs(), Array.Empty<ScenarioReference>());

            List<ScenarioDiagnosticRow> rows = ScenarioDiagnosticRows.Build(_index, _buffer, "Intro", false);

            Assert.That(rows, Has.Some.Matches<ScenarioDiagnosticRow>(r =>
                    r.Diagnostic.Code == "SCN-TARGET" &&
                    r.Diagnostic.Message.Contains("Harbor")),
                "Opening a clean text scenario must not hide its project-level missing-target error.");
        }

        [Test]
        public void Build_WithoutWorkingValidation_KeepsOutdatedValidationRowsForTheOpenScenario()
        {
            AddTextEntry("Intro", "Assets/Scenarios/Intro.scn");
            _index.Diagnostics.Add(Diag("SCN-TARGET", "text scenario target 'Harbor' does not exist.",
                "Assets/Scenarios/Intro.scn", 1));
            _buffer = CreateBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: clean line");

            List<ScenarioDiagnosticRow> rows = ScenarioDiagnosticRows.Build(_index, _buffer, "Intro", false);

            Assert.That(rows, Has.Some.Matches<ScenarioDiagnosticRow>(r =>
                    r.Diagnostic.Code == "SCN-TARGET" &&
                    r.Freshness == ScenarioDiagnosticFreshness.StaleValidation),
                "Without working-buffer replacements nothing may be dropped.");
        }

        [Test]
        public void Build_WorkingBufferValidation_ReplacesStaleContentAndReferenceRows()
        {
            AddTextEntry("Intro", "Assets/Scenarios/Intro.scn");
            _index.Diagnostics.Add(Diag("SCN-TARGET", "text scenario target 'Old' does not exist.",
                "Assets/Scenarios/Intro.scn", 1));
            _index.Diagnostics.Add(Diag("SCN-PARSE", "stale parse error", "Assets/Scenarios/Intro.scn", 9));
            _buffer = CreateBuffer("Intro", "Assets/Scenarios/Intro.scn", "@goto scenario:\"New\"");
            ScenarioProjectInputs inputs = new ScenarioProjectInputs();
            _buffer.WorkingValidation = ScenarioProjectValidator.ValidateWorkingBuffer("Intro",
                "Assets/Scenarios/Intro.scn", _buffer.Commands, _buffer.Document?.Diagnostics, inputs,
                Array.Empty<ScenarioReference>());

            List<ScenarioDiagnosticRow> rows = ScenarioDiagnosticRows.Build(_index, _buffer, "Intro", false);

            Assert.That(rows, Has.None.Matches<ScenarioDiagnosticRow>(r =>
                    r.Diagnostic.Message == "stale parse error"),
                "Stale content diagnostics must be replaced by working-buffer equivalents.");
            Assert.That(rows, Has.Some.Matches<ScenarioDiagnosticRow>(r =>
                    r.Diagnostic.Code == "SCN-TARGET" && r.Diagnostic.Message.Contains("New") &&
                    r.Freshness == ScenarioDiagnosticFreshness.WorkingBuffer),
                "Working-buffer target errors must appear with Working Buffer freshness.");
            Assert.That(rows, Has.None.Matches<ScenarioDiagnosticRow>(r =>
                    r.Diagnostic.Message.Contains("Old")),
                "Replaced reference diagnostics must not linger as Last Validation rows.");
        }

        [Test]
        public void Build_BlockingProjectErrorsAreNeverReplacedByWorkingBuffer()
        {
            AddTextEntry("Intro", "Assets/Scenarios/Intro.scn");
            _index.Diagnostics.Add(Diag("SCN-ROOT-TEXT", "Configured text scenario root does not exist.", null, 0));
            _index.Diagnostics.Add(Diag("SCN-DATABASE", "Configured scenario database asset was not found.",
                "Assets/Scenarios/Database/_ScenarioDatabase.asset", 0));
            _index.Diagnostics.Add(Diag("SCN-ID-DUPLICATE", "Scenario ID 'Intro' is duplicated.",
                "Assets/Scenarios/Intro.scn", 0));
            _buffer = CreateBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: clean line");
            _buffer.WorkingValidation = ScenarioProjectValidator.ValidateWorkingBuffer("Intro",
                "Assets/Scenarios/Intro.scn", _buffer.Commands, _buffer.Document?.Diagnostics,
                new ScenarioProjectInputs(), Array.Empty<ScenarioReference>());

            List<ScenarioDiagnosticRow> rows = ScenarioDiagnosticRows.Build(_index, _buffer, "Intro", true);

            Assert.That(rows, Has.Some.Matches<ScenarioDiagnosticRow>(r => r.Diagnostic.Code == "SCN-ROOT-TEXT"));
            Assert.That(rows, Has.Some.Matches<ScenarioDiagnosticRow>(r => r.Diagnostic.Code == "SCN-DATABASE"));
            Assert.That(rows, Has.Some.Matches<ScenarioDiagnosticRow>(r => r.Diagnostic.Code == "SCN-ID-DUPLICATE"));
        }

        private ScenarioTextEditBuffer CreateBuffer(string scenarioId, string assetPath, string text)
        {
            ScenarioTextEditBuffer buffer = ScriptableObject.CreateInstance<ScenarioTextEditBuffer>();
            _created.Add(buffer);
            buffer.hideFlags = HideFlags.HideAndDontSave;
            buffer.Load("guid-1", assetPath, scenarioId, "NAR: baseline");
            buffer.ApplyText(text);
            buffer.Reparse();
            return buffer;
        }

        private ScenarioProjectIndexEntry AddTextEntry(string scenarioId, string assetPath)
        {
            ScenarioProjectIndexEntry entry = new ScenarioProjectIndexEntry
            {
                ScenarioId = scenarioId,
                AssetPath = assetPath,
                SourceKind = ScenarioSourceKind.TextScenario,
                SourceText = "NAR: baseline",
            };
            _index.Entries.Add(entry);
            return entry;
        }

        private static ScenarioDiagnostic Diag(string code, string message, string assetPath, int line)
        {
            return new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error, code, message, assetPath, line);
        }
    }
}