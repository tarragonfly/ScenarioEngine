using System;
using System.Collections.Generic;
using System.IO;

using NUnit.Framework;

using UnityEditor;

using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.TestFramework;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Editor.Tests
{
    /// <summary>Creates a never-shown ScenarioEditorWindow with a fake file store, a temp recovery store and counting prompts for each test.</summary>
    public abstract class ScenarioEditorWindowTestBase : UITestFixture
    {
        private protected readonly List<Object> _created = new List<Object>();
        private protected ScenarioEditorWindow _window;
        private protected FakeFileStore _fileStore;
        private protected ScenarioRecoveryStore _recovery;
        private protected string _recoveryRoot;
        private protected int _closePromptCount;
        private protected int _missingPromptCount;
        private protected int _conflictPromptCount;

        [SetUp]
        public void SetUp()
        {
            _recoveryRoot = Path.Combine(Path.GetTempPath(), "ScenarioWorkspaceTests", Guid.NewGuid().ToString("N"));
            _recovery = new ScenarioRecoveryStore(_recoveryRoot);
            _fileStore = new FakeFileStore();
            _closePromptCount = 0;
            _missingPromptCount = 0;
            _conflictPromptCount = 0;
            _window = ScriptableObject.CreateInstance<ScenarioEditorWindow>();
            _created.Add(_window);
            _window.FileStore = _fileStore;
            _window.RecoveryStore = _recovery;
            _window.ClosePrompt = () =>
            {
                _closePromptCount++;
                return ScenarioBufferCloseChoice.Cancel;
            };
            _window.MissingAssetPrompt = () =>
            {
                _missingPromptCount++;
                return ScenarioBufferMissingChoice.Cancel;
            };
            _window.ConflictPrompt = () =>
            {
                _conflictPromptCount++;
                return ScenarioBufferConflictChoice.Cancel;
            };
        }

        [TearDown]
        public void TearDown()
        {
            if (_window != null)
            {
                _window.DetachTextEditor(_window.TextEditorWindow);
                _window.RecoveryStore = _recovery;
                _window.DisposeTextBuffer();
            }

            // These windows are never shown, so they get destroyed instead of Close(), which needs a native
            // window host. It goes after DisposeTextBuffer so the window's OnDisable finds no open buffer.
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
            if (Directory.Exists(_recoveryRoot)) Directory.Delete(_recoveryRoot, true);
        }

        private protected static ScenarioProjectIndex BuildIndex(params ScenarioProjectIndexEntry[] entries)
        {
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            foreach (ScenarioProjectIndexEntry entry in entries)
            {
                index.AddListedEntry(entry);
            }

            return index;
        }

        private protected ScenarioProjectIndexEntry BuildTextEntry(string scenarioId, string assetPath, string guid,
            string sourceText)
        {
            TextAsset asset = new TextAsset(sourceText);
            _created.Add(asset);
            return new ScenarioProjectIndexEntry
            {
                ScenarioId = scenarioId,
                AssetPath = assetPath,
                AssetGuid = guid,
                SourceKind = ScenarioSourceKind.TextScenario,
                Asset = asset,
                SourceText = sourceText,
            };
        }

        private protected static bool HasWorkingDiagnosticAbout(ScenarioTextEditBuffer buffer, string text)
        {
            ScenarioWorkingBufferValidation validation = buffer.WorkingValidation;
            if (validation == null) return false;
            return ContainsDiagnostic(validation.ContentDiagnostics, text) ||
                   ContainsDiagnostic(validation.BufferReferenceDiagnostics, text) ||
                   ContainsDiagnostic(validation.OverlayGraphDiagnostics, text);
        }

        private protected static bool ContainsDiagnostic(IReadOnlyList<ScenarioDiagnostic> diagnostics, string text)
        {
            for (int diagnosticIndex = 0; diagnosticIndex < diagnostics.Count; diagnosticIndex++)
            {
                if (diagnostics[diagnosticIndex].Message.IndexOf(text, StringComparison.Ordinal) >= 0) return true;
            }

            return false;
        }

        private protected static string ReadListText(VisualElement root)
        {
            List<string> parts = new List<string>();
            List<Label> labels = root.Query<Label>().ToList();
            for (int labelIndex = 0; labelIndex < labels.Count; labelIndex++) parts.Add(labels[labelIndex].text);
            List<Button> buttons = root.Query<Button>().ToList();
            for (int buttonIndex = 0; buttonIndex < buttons.Count; buttonIndex++) parts.Add(buttons[buttonIndex].text);
            return string.Join("\n", parts);
        }

        // TearDown detaches it before destroying it.
        private protected EditorWindow CreateSourceWindow()
        {
            ScenarioEditorWindow.ScenarioTextEditorWindow sourceWindow =
                ScriptableObject.CreateInstance<ScenarioEditorWindow.ScenarioTextEditorWindow>();
            _created.Add(sourceWindow);
            _window.AttachTextEditor(sourceWindow);
            _window.EditAsText.Build(sourceWindow);
            return sourceWindow;
        }

        private protected ScenarioTextEditBuffer CreateTextBuffer(string scenarioId, string assetPath, string savedText)
        {
            string guid = "guid-" + scenarioId.ToLowerInvariant();
            _fileStore.AddScenario(guid, assetPath, savedText);
            TextAsset asset = new TextAsset(savedText);
            _created.Add(asset);
            _window.SetSelectedEntry(new ScenarioProjectIndexEntry
            {
                ScenarioId = scenarioId,
                AssetPath = assetPath,
                SourceKind = ScenarioSourceKind.TextScenario,
                Asset = asset,
            });
            _window.Index = new ScenarioProjectIndex();
            _window.CreateTextBuffer();
            return _window.TextBuffer;
        }

        private protected static string ReadCardLine(VisualElement card)
        {
            return card.Q<TextField>(className: "scenario-editor__line-field")?.value;
        }

        /// <summary>"Step number: line" for every open card.</summary>
        private protected static List<string> DescribeOpenCards(ScrollView commandList)
        {
            List<string> openCards = new List<string>();
            for (int cardIndex = 0; cardIndex < commandList.contentContainer.childCount; cardIndex++)
            {
                if (commandList.contentContainer[cardIndex] is Foldout { value: true } card)
                    openCards.Add($"{cardIndex + 1}: {ReadCardLine(card)}");
            }

            return openCards;
        }

        private protected sealed class FailingRemoveRecoveryStore : ScenarioRecoveryStore
        {
            public Exception RemoveFailure;

            public FailingRemoveRecoveryStore(string rootPath) : base(rootPath)
            {
            }

            public override void Remove(string assetGuid)
            {
                if (RemoveFailure != null) throw RemoveFailure;
                base.Remove(assetGuid);
            }
        }

        private protected sealed class FakeFileStore : ScenarioTextFileStore
        {
            private readonly Dictionary<string, string> _pathsByGuid = new Dictionary<string, string>();
            private readonly Dictionary<string, string> _textByPath = new Dictionary<string, string>();
            private readonly HashSet<string> _existingPaths = new HashSet<string>();

            public Exception WriteFailure;
            public Exception ImportFailure;
            public string LastWrittenPath;
            public string LastWrittenText;

            public void AddScenario(string guid, string path, string text)
            {
                _pathsByGuid[guid] = path;
                _textByPath[path] = text;
                _existingPaths.Add(path);
            }

            public void RemoveScenario(string guid)
            {
                if (!_pathsByGuid.TryGetValue(guid, out string path)) return;
                _pathsByGuid.Remove(guid);
                _existingPaths.Remove(path);
                _textByPath.Remove(path);
            }

            public void SetDiskText(string guid, string text)
            {
                _textByPath[_pathsByGuid[guid]] = text;
            }

            public override string ResolvePath(string assetGuid)
            {
                return assetGuid != null && _pathsByGuid.TryGetValue(assetGuid, out string path) ? path : string.Empty;
            }

            public override string GetGuid(string assetPath)
            {
                foreach (KeyValuePair<string, string> pair in _pathsByGuid)
                {
                    if (string.Equals(pair.Value, assetPath, StringComparison.Ordinal)) return pair.Key;
                }

                return string.Empty;
            }

            public override bool FileExists(string path)
            {
                return !string.IsNullOrEmpty(path) && _existingPaths.Contains(path);
            }

            public override string ReadText(string path)
            {
                return _textByPath.TryGetValue(path, out string text) ? text : string.Empty;
            }

            public override void WriteTextAtomic(string path, string text)
            {
                if (WriteFailure != null) throw WriteFailure;
                LastWrittenPath = path;
                LastWrittenText = text;
                _textByPath[path] = text ?? string.Empty;
                _existingPaths.Add(path);
            }

            public override void ImportAsset(string assetPath)
            {
                if (ImportFailure != null) throw ImportFailure;
            }
        }
    }
}