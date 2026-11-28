using System.Collections.Generic;

using NUnit.Framework;

using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.TestFramework;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioEditorWindowTests : UITestFixture
    {
        private readonly List<Object> _created = new List<Object>();
        private ScenarioEditorWindow _window;
        private TextAsset _asset;
        private TextField _source;

        [SetUp]
        public void SetUp()
        {
            _asset = new TextAsset("@delay time:1");
            _created.Add(_asset);
            _window = ScriptableObject.CreateInstance<ScenarioEditorWindow>();
            _created.Add(_window);
            _window.SetSelectedEntry(new ScenarioProjectIndexEntry
            {
                ScenarioId = "test",
                SourceKind = ScenarioSourceKind.TextScenario,
                Asset = _asset,
            });
            _window.Problems.Build();
            ScenarioEditorWindow.ScenarioTextEditorWindow sourceWindow =
                ScriptableObject.CreateInstance<ScenarioEditorWindow.ScenarioTextEditorWindow>();
            _created.Add(sourceWindow);
            _window.AttachTextEditor(sourceWindow);
            _window.EditAsText.Build(sourceWindow);
            _source = _window.EditAsText.Field;
            rootVisualElement.Add(_source);
            _source.Focus();
        }

        [TearDown]
        public void TearDown()
        {
            if (_window != null)
            {
                _window.DiscardChanges();
                _window.DetachTextEditor(_window.TextEditorWindow);
            }

            // These windows are never shown, so they get destroyed instead of Close(), which needs a native
            // window host.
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
        public void SaveChanges_InvalidBuffer_KeepsUnsavedStateAndSource()
        {
            const string invalidSource = "@delay time:invalid\n# keep my work";
            SetSource(invalidSource);
            ScenarioTextEditBuffer buffer = _window.TextBuffer;

            _window.SaveChanges();

            Assert.That(_window.hasUnsavedChanges, Is.True, "Unity uses this flag to cancel closing.");
            Assert.That(_window.TextBuffer, Is.SameAs(buffer));
            Assert.That(_source.value, Is.EqualTo(invalidSource));
            Assert.That(buffer.Text, Is.EqualTo(invalidSource));
            Assert.That(buffer.SourceText, Is.EqualTo(_asset.text));
        }

        [Test]
        public void Completion_TabAcceptsSelectedSuggestionAndKeepsFocus()
        {
            SetSource("@s");
            List<ScenarioCompletionItem> completions = _window.EditAsText.Completions;
            Assert.That(completions.Count, Is.GreaterThan(1));
            int selectedIndex = _window.EditAsText.SelectedCompletionIndex;
            ScenarioCompletionItem expected = completions[(selectedIndex + 1) % completions.Count];

            simulate.KeyPress(KeyCode.DownArrow);
            simulate.TabKeyPress();

            Assert.That(_source.value, Is.EqualTo("@" + expected.InsertText));
            Assert.That(_source.cursorIndex, Is.EqualTo(_source.value.Length));
            Assert.That(_source.selectIndex, Is.EqualTo(_source.cursorIndex));
            VisualElement focused = _source.panel.focusController.focusedElement as VisualElement;
            Assert.That(focused == _source || _source.Contains(focused), Is.True);
        }

        private void SetSource(string text)
        {
            _source.value = text;
            _source.cursorIndex = text.Length;
            _source.selectIndex = text.Length;
            _window.EditAsText.RebuildCompletions();
        }
    }
}