using System;
using System.Collections.Generic;
using System.Linq;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    internal sealed class VoiceOverWindow : EditorWindow
    {
        private const string StyleSheetPath = "Packages/scenarioengine/Editor/Styles/VoiceOverWindow.uss";
        private const double ScanMillisecondsPerUpdate = 8;

        private static readonly string[] TabTitles = { "Missing clips", "New clips", "Unused clips", "Coverage" };

        [SerializeField] private VoiceOverTab _tab = VoiceOverTab.MissingClips;
        [SerializeField] private string _search = string.Empty;
        [SerializeField] private string _folderFilter = string.Empty;
        [SerializeField] private List<string> _hiddenSpeakers = new List<string>();

        private VoiceOverScan _scan;
        private bool _isStale;
        private bool _projectChangedWhileUnfocused;
        private readonly List<VoiceOverRow> _shownRows = new List<VoiceOverRow>();
        private readonly List<ToolbarToggle> _tabToggles = new List<ToolbarToggle>();
        private Label _header;
        private VisualElement _staleBanner;
        private ListView _list;
        private ScrollView _details;
        private ToolbarMenu _speakerMenu;
        private VoiceOverRow _selected;

        [MenuItem("Tools/Scenario Engine/Voice Over")]
        public static void Open()
        {
            VoiceOverWindow window = GetWindow<VoiceOverWindow>();
            window.titleContent = new GUIContent("Voice Over");
            window.Show();
        }

        private void OnEnable()
        {
            EditorApplication.projectChanged += OnProjectChanged;
            Undo.undoRedoPerformed += OnUndoRedo;
        }

        private void OnDisable()
        {
            EditorApplication.projectChanged -= OnProjectChanged;
            Undo.undoRedoPerformed -= OnUndoRedo;
            EditorApplication.update -= StepScan;
            if (_list != null) _list.selectionChanged -= OnSelectionChanged;
            EditorClipPreview.Stop();
        }

        private void CreateGUI()
        {
            VisualElement root = rootVisualElement;
            StyleSheet styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(StyleSheetPath);
            if (styleSheet != null) root.styleSheets.Add(styleSheet);
            root.AddToClassList("voice-over");

            root.Add(BuildToolbar());
            _header = new Label();
            _header.AddToClassList("voice-over__header");
            root.Add(_header);
            root.Add(BuildStaleBanner());
            root.Add(BuildTabs());
            root.Add(BuildFilters());

            TwoPaneSplitView split = new TwoPaneSplitView(1, 360f, TwoPaneSplitViewOrientation.Horizontal);
            split.AddToClassList("voice-over__split");
            _list = new ListView(_shownRows, 38f, MakeRowElement, BindRowElement) { selectionType = SelectionType.Single };
            _list.AddToClassList("voice-over__list");
            _list.selectionChanged += OnSelectionChanged;
            _details = new ScrollView();
            _details.AddToClassList("voice-over__details");
            split.Add(_list);
            split.Add(_details);
            root.Add(split);
            Rescan();
        }

        private VisualElement BuildToolbar()
        {
            Toolbar toolbar = new Toolbar();
            toolbar.Add(new ToolbarButton(Rescan) { text = "Rescan" });
            toolbar.Add(new ToolbarButton(RebuildLibrary) { text = "Rebuild library from folder" });
            toolbar.Add(new ToolbarButton(LinkAllExactMatches) { text = "Link all exact matches" });
            toolbar.Add(new ToolbarButton(RelinkMovedLines) { text = "Relink all moved lines" });
            toolbar.Add(new ToolbarButton(ExportRecordingScript) { text = "Export recording script (CSV)" });
            return toolbar;
        }

        private VisualElement BuildStaleBanner()
        {
            _staleBanner = new VisualElement();
            _staleBanner.AddToClassList("voice-over__stale");
            _staleBanner.Add(new Label("Scenarios or clips changed after this scan."));
            _staleBanner.Add(new Button(Rescan) { text = "Rescan" });
            _staleBanner.style.display = DisplayStyle.None;
            return _staleBanner;
        }

        private VisualElement BuildTabs()
        {
            Toolbar tabs = new Toolbar();
            tabs.AddToClassList("voice-over__tabs");
            for (int index = 0; index < TabTitles.Length; index++)
            {
                VoiceOverTab tab = (VoiceOverTab)index;
                ToolbarToggle toggle = new ToolbarToggle { text = TabTitles[index], value = tab == _tab };
                toggle.RegisterValueChangedCallback(changed =>
                {
                    if (!changed.newValue) return;
                    _tab = tab;
                    foreach (ToolbarToggle other in _tabToggles) other.SetValueWithoutNotify(other == toggle);
                    RefreshList();
                });
                _tabToggles.Add(toggle);
                tabs.Add(toggle);
            }

            return tabs;
        }

        private VisualElement BuildFilters()
        {
            Toolbar filters = new Toolbar();
            ToolbarSearchField search = new ToolbarSearchField { value = _search, tooltip = "Search scenario, key, speaker and text." };
            search.AddToClassList("voice-over__search");
            search.RegisterValueChangedCallback(changed =>
            {
                _search = changed.newValue ?? string.Empty;
                RefreshList();
            });
            filters.Add(search);
            _speakerMenu = new ToolbarMenu { text = "Speakers" };
            filters.Add(_speakerMenu);
            TextField folder = new TextField { value = _folderFilter, tooltip = "Show only scenarios under this folder, such as Assets/Scenarios/Chapter 1." };
            folder.AddToClassList("voice-over__folder");
            folder.isDelayed = true;
            folder.RegisterValueChangedCallback(changed =>
            {
                _folderFilter = changed.newValue ?? string.Empty;
                RefreshList();
            });
            filters.Add(new Label("Folder") { tooltip = folder.tooltip });
            filters.Add(folder);
            return filters;
        }

        private void Rescan()
        {
            EditorClipPreview.Stop();
            _scan = VoiceOverScan.ForProject();
            _isStale = false;
            _selected = null;
            EditorApplication.update -= StepScan;
            EditorApplication.update += StepScan;
            RefreshList();
        }

        private void StepScan()
        {
            if (_scan == null || _scan.Step(ScanMillisecondsPerUpdate))
            {
                EditorApplication.update -= StepScan;
                RefreshSpeakerMenu();
            }

            RefreshList();
        }

        private void OnProjectChanged()
        {
            if (_scan == null || !_scan.IsComplete) return;
            if (!hasFocus)
            {
                _projectChangedWhileUnfocused = true;
                return;
            }

            RefreshAfterProjectChange();
        }

        private void OnFocus()
        {
            if (!_projectChangedWhileUnfocused || _scan == null || !_scan.IsComplete) return;
            RefreshAfterProjectChange();
        }

        private void RefreshAfterProjectChange()
        {
            _projectChangedWhileUnfocused = false;
            _scan.RefreshRows();
            _isStale = _scan.IsStale();
            RefreshList();
        }

        private void OnUndoRedo()
        {
            if (_scan == null || !_scan.IsComplete) return;
            _scan.RefreshRows();
            RefreshList();
        }

        private void RefreshList()
        {
            if (_list == null) return;
            _shownRows.Clear();
            if (_scan != null && _scan.IsComplete) _shownRows.AddRange(_scan.Rows.Where(IsShown));
            _list.RefreshItems();
            _header.text = HeaderText();
            _staleBanner.style.display = _isStale ? DisplayStyle.Flex : DisplayStyle.None;
            VoiceOverRow keep = _selected == null ? null : _shownRows.Find(row => IsSameRow(row, _selected));
            _selected = keep;
            if (keep != null) _list.SetSelectionWithoutNotify(new[] { _shownRows.IndexOf(keep) });
            else _list.ClearSelection();
            ShowDetails(keep);
        }

        private string HeaderText()
        {
            if (_scan == null) return string.Empty;
            if (_scan.Library == null) return "The scenario database has no voice library. Create one with Assets > Create > Scenario Engine > Voice Library and assign it to the database's Voices field.";
            if (!_scan.IsComplete) return $"Scanning {Mathf.RoundToInt(_scan.Progress * 100f)}%";
            if (!_scan.HasCompleteScenarioList) return VoiceLibraryEdits.IncompleteScenarioListProblem;
            string total = $"{_scan.TotalLinesWithClip} of {_scan.TotalLinesNeedingVoice} lines voiced, {VoiceOverRow.Percent(_scan.TotalLinesWithClip, _scan.TotalLinesNeedingVoice)}%";
            return _scan.Facts.ClipsLoadedByGame ? total + ". Clips come from a game loader, so lines with a key count as voiced." : total;
        }

        private bool IsShown(VoiceOverRow row) => row.Tab == _tab && PassesFilters(row);

        private bool PassesFilters(VoiceOverRow row)
        {
            if (!string.IsNullOrEmpty(row.Speaker) && _hiddenSpeakers.Contains(row.Speaker, StringComparer.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(row.Speaker) && _scan.Facts.NeverVoicedSpeakers.Contains(row.Speaker)) return false;
            if (!string.IsNullOrWhiteSpace(_folderFilter) && (row.AssetPath == null ||
                !row.AssetPath.StartsWith(_folderFilter.Trim().TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase))) return false;
            if (string.IsNullOrWhiteSpace(_search)) return true;
            string term = _search.Trim();
            return Contains(row.ScenarioId, term) || Contains(row.Key, term) || Contains(row.Speaker, term) || Contains(row.Text, term) ||
                   Contains(row.ClipPath, term);
        }

        private static bool Contains(string value, string term) => value != null && value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;

        private void RefreshSpeakerMenu()
        {
            if (_speakerMenu == null || _scan == null) return;
            DropdownMenu menu = _speakerMenu.menu;
            menu.ClearItems();
            List<string> speakers = _scan.Rows.Select(row => row.Speaker).Where(speaker => !string.IsNullOrEmpty(speaker) &&
                    !_scan.Facts.NeverVoicedSpeakers.Contains(speaker)).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(speaker => speaker, StringComparer.Ordinal).ToList();
            menu.AppendAction("All", _ => SetHiddenSpeakers(Array.Empty<string>()));
            menu.AppendAction("None", _ => SetHiddenSpeakers(speakers));
            menu.AppendSeparator();
            foreach (string speaker in speakers)
                menu.AppendAction("Only/" + speaker, _ => SetHiddenSpeakers(speakers.Where(other => other != speaker)));
            menu.AppendSeparator();
            foreach (string speaker in speakers)
                menu.AppendAction(speaker, _ => ToggleSpeaker(speaker),
                    _ => _hiddenSpeakers.Contains(speaker, StringComparer.OrdinalIgnoreCase) ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Checked);
        }

        private void SetHiddenSpeakers(IEnumerable<string> speakers)
        {
            _hiddenSpeakers = speakers.ToList();
            RefreshList();
        }

        private void ToggleSpeaker(string speaker)
        {
            if (_hiddenSpeakers.RemoveAll(hidden => string.Equals(hidden, speaker, StringComparison.OrdinalIgnoreCase)) == 0) _hiddenSpeakers.Add(speaker);
            RefreshList();
        }

        private static VisualElement MakeRowElement()
        {
            VisualElement element = new VisualElement();
            element.AddToClassList("voice-over__row");
            Label title = new Label { name = "title" };
            title.AddToClassList("voice-over__row-title");
            Label subtitle = new Label { name = "subtitle" };
            subtitle.AddToClassList("voice-over__row-subtitle");
            element.Add(title);
            element.Add(subtitle);
            return element;
        }

        private void BindRowElement(VisualElement element, int index)
        {
            VoiceOverRow row = _shownRows[index];
            element.Q<Label>("title").text = row.Title;
            element.Q<Label>("subtitle").text = RowSubtitle(row);
            element.EnableInClassList("voice-over__row--indented", row.Kind == VoiceOverRowKind.SpeakerCoverage);
        }

        private static string RowSubtitle(VoiceOverRow row)
        {
            string[] parts = { Location(row), row.Speaker, row.Key, row.ClipPath, Shorten(row.Text) };
            return string.Join("  ·  ", parts.Where(part => !string.IsNullOrEmpty(part)).Distinct());
        }

        private static string Location(VoiceOverRow row)
        {
            if (row.ScenarioId == null) return null;
            return row.Step < 0 ? row.ScenarioId : $"{row.ScenarioId}, {LineLabel(row)}";
        }

        private static string LineLabel(VoiceOverRow row) => row.IsTextScenario ? $"line {row.SourceLine}" : $"step {row.Step + 1}";

        private static string Shorten(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string single = text.Replace('\n', ' ');
            return single.Length <= 80 ? single : single.Substring(0, 77) + "...";
        }

        private void OnSelectionChanged(IEnumerable<object> selection)
        {
            _selected = selection.FirstOrDefault() as VoiceOverRow;
            ShowDetails(_selected);
        }

        private static bool IsSameRow(VoiceOverRow left, VoiceOverRow right) =>
            left.Kind == right.Kind && left.Step == right.Step && string.Equals(left.ScenarioId, right.ScenarioId, StringComparison.Ordinal) &&
            string.Equals(left.Key, right.Key, StringComparison.Ordinal) && string.Equals(left.ClipPath, right.ClipPath, StringComparison.Ordinal) &&
            string.Equals(left.Speaker, right.Speaker, StringComparison.Ordinal);

        private void ShowDetails(VoiceOverRow row)
        {
            if (_details == null) return;
            _details.Clear();
            if (row == null)
            {
                _details.Add(Note(_scan != null && _scan.IsComplete ? "Select a row." : string.Empty));
                return;
            }

            Label title = new Label(row.Title);
            title.AddToClassList("voice-over__details-title");
            _details.Add(title);
            _details.Add(Note("Next step: " + row.NextStep));
            AddField("Key", row.Key);
            AddField("Speaker", row.Speaker);
            AddField("Scenario", Location(row));
            AddField("Text", row.Text);
            if (!string.IsNullOrEmpty(row.LinkedText) && row.LinkedText != row.Text) AddField("Recorded text", row.LinkedText);
            AddField("Clip", row.ClipPath);
            AddExcerpt(row);
            AddCommonButtons(row);
            AddEditButtons(row);
        }

        private void AddField(string label, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            VisualElement field = new VisualElement();
            field.AddToClassList("voice-over__field");
            Label name = new Label(label);
            name.AddToClassList("voice-over__field-label");
            Label text = new Label(value) { selection = { isSelectable = true } };
            text.AddToClassList("voice-over__field-value");
            field.Add(name);
            field.Add(text);
            _details.Add(field);
        }

        private void AddExcerpt(VoiceOverRow row)
        {
            if (row.Step < 0 || row.ScenarioId == null) return;
            VoiceOverScenarioSource source = _scan.FindScenario(row.ScenarioId);
            if (source == null) return;
            bool hasSourceText = source.IsText && !string.IsNullOrEmpty(source.SourceText) && row.SourceLine > 0;
            List<string> lines = hasSourceText ? SourceExcerpt(source.SourceText, row.SourceLine) : StepExcerpt(source.Commands, row.Step);
            if (lines.Count == 0) return;
            Label excerpt = new Label(string.Join("\n", lines));
            excerpt.AddToClassList("voice-over__excerpt");
            _details.Add(excerpt);
        }

        private static List<string> SourceExcerpt(string sourceText, int sourceLine)
        {
            List<string> lines = new List<string>();
            string[] sourceLines = sourceText.Replace("\r\n", "\n").Split('\n');
            for (int number = Math.Max(1, sourceLine - 2); number <= Math.Min(sourceLines.Length, sourceLine + 2); number++)
                lines.Add($"{(number == sourceLine ? ">" : " ")} {number,4}  {sourceLines[number - 1]}");
            return lines;
        }

        private static List<string> StepExcerpt(IReadOnlyList<CommandBase> commands, int step)
        {
            List<string> lines = new List<string>();
            if (commands == null) return lines;
            for (int index = Math.Max(0, step - 2); index <= Math.Min(commands.Count - 1, step + 2); index++)
                lines.Add($"{(index == step ? ">" : " ")} {index + 1,4}  {DescribeStep(commands[index])}");
            return lines;
        }

        private static string DescribeStep(CommandBase command) => command switch
        {
            CommandTextDialogue dialogue => $"{dialogue.SpeakerId}: {dialogue.DialogueLine}",
            CommandVoice voice => $"@voice {voice.Key}",
            null => "(empty step)",
            _ => command.ToString(),
        };

        private void AddCommonButtons(VoiceOverRow row)
        {
            VisualElement buttons = ButtonRow();
            if (row.Clip != null)
            {
                Button play = new Button(() => EditorClipPreview.Play(row.Clip)) { text = "Play" };
                Button stop = new Button(EditorClipPreview.Stop) { text = "Stop" };
                play.SetEnabled(EditorClipPreview.IsAvailable);
                stop.SetEnabled(EditorClipPreview.IsAvailable);
                if (!EditorClipPreview.IsAvailable) play.tooltip = stop.tooltip = EditorClipPreview.UnavailableMessage;
                buttons.Add(play);
                buttons.Add(stop);
                buttons.Add(new Button(() => EditorGUIUtility.PingObject(row.Clip)) { text = "Show clip in Project" });
            }

            if (row.ScenarioId != null && row.Step >= 0)
                buttons.Add(new Button(() => ScenarioEditorWindow.OpenScenario(row.ScenarioId, row.Step)) { text = "Open scenario at this line" });
            if (!string.IsNullOrEmpty(row.Key))
            {
                buttons.Add(new Button(() => EditorGUIUtility.systemCopyBuffer = row.Key) { text = "Copy key" });
                buttons.Add(new Button(() => EditorGUIUtility.systemCopyBuffer = "@voice " + row.Key) { text = "Copy @voice <key>" });
            }

            _details.Add(buttons);
            if (row.Clip != null && !EditorClipPreview.IsAvailable) _details.Add(Note(EditorClipPreview.UnavailableMessage + "."));
        }

        private void AddEditButtons(VoiceOverRow row)
        {
            VoiceLibrary library = _scan.Library;
            if (library == null) return;
            switch (row.Kind)
            {
                case VoiceOverRowKind.LineWithoutClip:
                case VoiceOverRowKind.KeptVoiceWithoutClip:
                    AddLinkClipField(row, library);
                    break;
                case VoiceOverRowKind.NewClip:
                    if (row.MatchingLine != null)
                        _details.Add(new Button(() => LinkClip(library, row.Key, row.Clip, row.MatchingLine.SpeakerId, row.MatchingLine.Text))
                            { text = $"Link to {row.ScenarioId} {LineLabel(row)}" });
                    else if (!row.HasInvalidFileName)
                        _details.Add(new Button(() => LinkClip(library, row.Key, row.Clip, null, null)) { text = $"Add to the library as '{row.Key}'" });
                    break;
                case VoiceOverRowKind.TextChanged:
                    _details.Add(new Button(() => RememberCurrentText(library, row.Key)) { text = "Remember current text" });
                    break;
                case VoiceOverRowKind.UnusedEntry:
                    AddRemoveEntryButton(row, library);
                    break;
                case VoiceOverRowKind.LoadTypeFinding:
                    _details.Add(new Button(UseStreamingLoadType) { text = "Use Streaming load type" });
                    break;
            }

            AddTextNotRecordedButton(row, library);
            AddVoiceKeyButtons(row);
        }

        private void AddVoiceKeyButtons(VoiceOverRow row)
        {
            bool isScenarioRow = row.Kind is VoiceOverRowKind.ScenarioCoverage or VoiceOverRowKind.LineWithoutKey or
                VoiceOverRowKind.LineWithoutClip or VoiceOverRowKind.TextChanged;
            if (!isScenarioRow || row.ScenarioId == null || _scan.FindScenario(row.ScenarioId) == null) return;
            VisualElement buttons = ButtonRow();
            buttons.Add(new Button(() => WriteVoiceKeys(row.ScenarioId, VoiceKeyAction.AddVoiceKeys))
                { text = "Add @voice keys", tooltip = $"Writes a suggested @voice key above every line of {row.ScenarioId} that needs one." });
            if (_scan.Facts.AutoVoicing)
                buttons.Add(new Button(() => WriteVoiceKeys(row.ScenarioId, VoiceKeyAction.FreezeAutovoiceKeys))
                    { text = "Freeze autovoice keys", tooltip = $"Writes @voice <current autovoice key> above every autovoiced line of {row.ScenarioId} with a clip." });
            _details.Add(buttons);
        }

        private void WriteVoiceKeys(string scenarioId, VoiceKeyAction action)
        {
            VoiceOverScenarioSource source = _scan.FindScenario(scenarioId);
            if (source == null) return;
            string title = action == VoiceKeyAction.AddVoiceKeys ? "Add @voice keys" : "Freeze autovoice keys";
            HashSet<string> takenKeys = VoiceKeySuggestions.CollectTakenKeys(_scan.Scenarios.Select(scenario => scenario.Commands), _scan.Facts);
            bool Confirm(VoiceKeyPlan plan) => EditorUtility.DisplayDialog(title, $"{scenarioId}: {plan.Summary(action)}", "Write", "Cancel");
            bool written;
            string message;
            if (source.IsText)
                written = ScenarioVoiceKeyWriter.TryWriteSavedTextScenario(source.AssetPath, action, _scan.Facts, takenKeys, Confirm, out message);
            else
            {
                SoScenario asset = AssetDatabase.LoadAssetAtPath<SoScenario>(source.AssetPath);
                if (asset == null || EditorUtility.IsDirty(asset))
                {
                    EditorUtility.DisplayDialog(title, $"{scenarioId} has unsaved changes. Save the project first.", "OK");
                    return;
                }

                written = ScenarioVoiceKeyWriter.TryWriteAssetScenario(asset, action, _scan.Facts, takenKeys, Confirm, true, out message);
            }

            if (!written)
            {
                if (message != null) EditorUtility.DisplayDialog(title, message, "OK");
                return;
            }

            ScenarioProjectIndex.Invalidate();
            Rescan();
        }

        private void RelinkMovedLines()
        {
            if (_scan == null || !_scan.IsComplete || _scan.Library == null) return;
            const string Title = "Relink all moved lines";
            if (!_scan.Facts.AutoVoicing)
            {
                EditorUtility.DisplayDialog(Title, "This relinks autovoice keys, and autovoicing is off in the voice library.", "OK");
                return;
            }

            if (_scan.IsStale())
            {
                _isStale = true;
                RefreshList();
                EditorUtility.DisplayDialog(Title, "Rescan first. Scenarios or clips changed after this scan.", "OK");
                return;
            }

            VoiceRelinkPlan plan = VoiceLibraryEdits.PlanRelinkMovedLines(_scan);
            if (plan.Moves.Count == 0 && plan.EntriesToReview.Count == 0)
            {
                EditorUtility.DisplayDialog(Title, "Every autovoice clip with recorded text still matches its line.", "OK");
                return;
            }

            if (!EditorUtility.DisplayDialog(Title,
                    $"Change the keys of {plan.Moves.Count} clips to the lines they were recorded for? {plan.EntriesToReview.Count} clips have no single matching line and are listed in Missing clips for review.",
                    "Relink", "Cancel")) return;
            if (!VoiceLibraryEdits.TryRelinkMovedLines(_scan.Library, _scan, plan, out string problem))
                EditorUtility.DisplayDialog(Title, problem, "OK");
            _tab = VoiceOverTab.MissingClips;
            for (int index = 0; index < _tabToggles.Count; index++) _tabToggles[index].SetValueWithoutNotify(index == (int)_tab);
            RefreshList();
        }

        private void ExportRecordingScript()
        {
            if (_scan == null || !_scan.IsComplete || _scan.Library == null) return;
            const string Title = "Export recording script";
            string path = EditorUtility.SaveFilePanel(Title, string.Empty, "recording-script.csv", "csv");
            if (string.IsNullOrEmpty(path)) return;
            if (VoiceRecordingScript.IsInsideAssets(path))
            {
                EditorUtility.DisplayDialog(Title, "Save the recording script outside the Assets folder, so Unity doesn't import it.", "OK");
                return;
            }

            VoiceRecordingScript.Write(path, VoiceRecordingScript.Build(_scan.Rows.Where(PassesFilters), _scan.Facts.ClipsLoadedByGame));
            string loaderNote = _scan.Facts.ClipsLoadedByGame
                ? " Clips come from a game loader, so the script lists only new lines and lines whose text changed."
                : string.Empty;
            EditorUtility.DisplayDialog(Title, $"Saved {path}.{loaderNote}", "OK");
        }

        private void AddLinkClipField(VoiceOverRow row, VoiceLibrary library)
        {
            VoiceOverRow sameName = _scan.Rows.Find(candidate => candidate.Kind == VoiceOverRowKind.NewClip && !candidate.HasDuplicateFileName &&
                                                                  ScenarioVoiceKeys.KeyComparer.Equals(candidate.Key, row.Key));
            ObjectField clipField = new ObjectField("Clip") { objectType = typeof(AudioClip), allowSceneObjects = false, value = sameName?.Clip };
            _details.Add(clipField);
            _details.Add(new Button(() =>
            {
                if (clipField.value is AudioClip clip) LinkClip(library, row.Key, clip, row.Speaker, row.Text);
            }) { text = "Link clip" });
        }

        private void AddRemoveEntryButton(VoiceOverRow row, VoiceLibrary library)
        {
            Button remove = new Button(() =>
            {
                if (!VoiceLibraryEdits.TryRemoveEntry(library, _scan, row.Key, out string problem))
                    EditorUtility.DisplayDialog("Remove entry", problem, "OK");
                AfterEdit();
            }) { text = "Remove entry" };
            remove.SetEnabled(_scan.IsComplete && !_isStale);
            if (_isStale) remove.tooltip = "Rescan first. The project changed after this scan.";
            _details.Add(remove);
        }

        private void AddTextNotRecordedButton(VoiceOverRow row, VoiceLibrary library)
        {
            if (string.IsNullOrEmpty(row.Key) || row.Kind == VoiceOverRowKind.TextChanged) return;
            VoiceClipEntry entry = library.Entries.Find(candidate => candidate != null && ScenarioVoiceKeys.KeyComparer.Equals(candidate.Key, row.Key));
            if (entry == null || !string.IsNullOrEmpty(entry.LinkedText) || _scan.LinesPlaying(row.Key).Count == 0) return;
            _details.Add(Note("Text not recorded."));
            _details.Add(new Button(() => RememberCurrentText(library, row.Key)) { text = "Remember current text" });
        }

        private bool RefuseStaleScan(string title)
        {
            if (VoiceLibraryEdits.IsScanCurrent(_scan, out string problem)) return false;
            _isStale = true;
            RefreshList();
            EditorUtility.DisplayDialog(title, problem, "OK");
            return true;
        }

        private void LinkClip(VoiceLibrary library, string key, AudioClip clip, string speakerId, string text)
        {
            if (clip == null || RefuseStaleScan("Link clip")) return;
            if (library.TryFind(key, out VoiceClipEntry existing) && existing.Clip != null && existing.Clip != clip &&
                !EditorUtility.DisplayDialog("Replace clip",
                    $"Key '{key}' already plays '{AssetDatabase.GetAssetPath(existing.Clip)}'. Replace it with '{AssetDatabase.GetAssetPath(clip)}'? The recorded text of the key changes too.",
                    "Replace", "Cancel"))
                return;
            bool namesDiffer = !ScenarioVoiceKeys.KeyComparer.Equals(clip.name, key);
            if (namesDiffer && !EditorUtility.DisplayDialog("Link clip",
                    $"The clip is named '{clip.name}' and the key is '{key}'. The library entry will keep key '{key}' for this clip. Link it?", "Link", "Cancel"))
                return;
            VoiceLibraryEdits.LinkClip(library, key, clip, speakerId, text);
            AfterEdit();
        }

        private void RememberCurrentText(VoiceLibrary library, string key)
        {
            if (RefuseStaleScan("Remember current text")) return;
            List<(ScenarioVoiceScenario Scenario, ScenarioVoiceLine Line)> lines = _scan.LinesPlaying(key);
            if (lines.Count == 1)
            {
                VoiceLibraryEdits.RememberCurrentText(library, key, lines[0].Line.SpeakerId, lines[0].Line.Text);
                AfterEdit();
                return;
            }

            GenericMenu menu = new GenericMenu();
            foreach ((ScenarioVoiceScenario scenario, ScenarioVoiceLine line) in lines)
                menu.AddItem(new GUIContent($"{scenario.ScenarioId} {line.LineNumber}: {Shorten(line.Text)?.Replace('/', '∕')}"), false, () =>
                {
                    VoiceLibraryEdits.RememberCurrentText(library, key, line.SpeakerId, line.Text);
                    AfterEdit();
                });
            menu.ShowAsContext();
        }

        private void LinkAllExactMatches()
        {
            if (_scan == null || !_scan.IsComplete || _scan.Library == null || RefuseStaleScan("Link all exact matches")) return;
            int count = VoiceLibraryEdits.FindExactMatches(_scan).Count;
            if (count == 0)
            {
                EditorUtility.DisplayDialog("Link all exact matches", "No key without a clip has exactly one new clip with the same file name.", "OK");
                return;
            }

            if (!EditorUtility.DisplayDialog("Link all exact matches",
                    $"Link {count} clips to the keys that match their file names? Clips that share a file name are skipped.", "Link", "Cancel")) return;
            if (RefuseStaleScan("Link all exact matches")) return;
            VoiceLibraryEdits.LinkAllExactMatches(_scan.Library, _scan);
            AfterEdit();
        }

        private void RebuildLibrary()
        {
            if (_scan == null || !_scan.IsComplete || _scan.Library == null || RefuseStaleScan("Rebuild library from folder")) return;
            VoiceLibraryRebuild rebuild = VoiceLibraryFolder.PlanRebuild(_scan.Library);
            if (rebuild.FolderProblem != null)
            {
                EditorUtility.DisplayDialog("Rebuild library from folder", rebuild.FolderProblem, "OK");
                return;
            }

            if (!EditorUtility.DisplayDialog("Rebuild library from folder",
                    $"Add {rebuild.AddedCount} entries and remove {rebuild.RemovedCount}? Every clip under {_scan.Library.VoiceFolder} gets its file name as its key.",
                    "Rebuild", "Cancel")) return;
            if (RefuseStaleScan("Rebuild library from folder")) return;
            VoiceLibraryEdits.ApplyRebuild(_scan.Library, rebuild, _scan);
            AfterEdit();
        }

        private void UseStreamingLoadType()
        {
            List<string> paths = _scan.Facts.ClipsNotStreaming.ToList();
            if (!EditorUtility.DisplayDialog("Use Streaming load type", $"Reimport {paths.Count} clips with the Streaming load type?", "Reimport", "Cancel")) return;
            VoiceLibraryEdits.UseStreamingLoadType(paths);
            AfterEdit();
        }

        private void AfterEdit()
        {
            _scan.RefreshRows();
            RefreshSpeakerMenu();
            RefreshList();
        }

        private static VisualElement ButtonRow()
        {
            VisualElement row = new VisualElement();
            row.AddToClassList("voice-over__buttons");
            return row;
        }

        private static Label Note(string text)
        {
            Label note = new Label(text);
            note.AddToClassList("voice-over__note");
            return note;
        }
    }
}
