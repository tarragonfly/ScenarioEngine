using System;
using System.Collections.Generic;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    /// <summary>
    /// Unified designer-facing workspace for asset and text scenarios. Both existing
    /// formats remain authoritative; this window only edits them through safe Unity
    /// asset operations or an undoable text buffer.
    /// </summary>
    public sealed partial class ScenarioEditorWindow : EditorWindow, IHasCustomMenu
    {
        private const string WindowTitle = "Scenario Editor";
        private const string PaneWidthKeyPrefix = "ScenarioEditor.PaneWidth.";
        private const int ParseDebounceMs = 200;
        private const int RecoveryDebounceMs = 600;

        // Styles/ScenarioEditorWindow.uss, set as the script's default reference. Only newly opened windows get it;
        // a window that was already open when the reference changed stays unstyled until it's reopened.
        [SerializeField] private StyleSheet _styleSheet;
        [SerializeField] private string _selectedScenarioId;
        [SerializeField] private int _selectedCommandIndex = -1;
        [SerializeField] private string _searchQuery;

        private ScenarioProjectIndex _index;
        private ScenarioProjectIndexEntry _selectedEntry;
        private ScenarioTextEditBuffer _textBuffer;
        private bool _recoveryAvailable;

        private ScrollView _commandList;
        [SerializeField] private ScenarioPreviewStartMode _previewStartMode;
        private VisualElement _recoveryBanner;
        private VisualElement _conflictBanner;
        private Label _selectionLabel;
        private Label _statusLabel;
        private ToolbarMenu _addCommandMenu;
        private ToolbarButton _saveScenarioButton;
        private ToolbarButton _editSourceButton;
        private ToolbarButton _backButton;
        private ToolbarButton _forwardButton;
        private ScenarioTextEditorWindow _textEditorWindow;
        private TwoPaneSplitView _workspaceSplit;
        private TwoPaneSplitView _contentSplit;
        private readonly List<Foldout> _commandCards = new List<Foldout>();
        private readonly ScenarioNavigationHistory _navigationHistory = new ScenarioNavigationHistory();
        private ScenarioTextFileStore _fileStore;
        private ScenarioRecoveryStore _recoveryStore;
        private bool _semanticRefreshQueued;
        private bool _parsePending;
        private bool _flushingParse;
        private bool _navigatingHistory;
        private bool _projectRefreshQueued;
        private int _selfImportDepth;
        private IVisualElementScheduledItem _parseScheduled;
        private IVisualElementScheduledItem _recoveryScheduled;
        private TabView _sidePanelTabs;
        private Tab _errorsTab;
        private Tab _searchTab;
        private Label _unsavedMarker;
        private int _newLineFocusIndex = -1;
        private ScenarioTestPlayTab _testPlay;
        private ScenarioTreePane _treePane;
        private ScenarioProblemsTab _problems;
        private ScenarioLinksTab _links;
        private ScenarioSearchTab _search;
        private ScenarioEditAsTextPanel _editAsText;
        private ScenarioStepInspector _stepInspector;
        private ScenarioOpenStepCards _openStepCards;
        private ScenarioStepDragAndInsert _stepDragAndInsert;
        private ScenarioStepCardFields _stepCardFields;

        internal static bool ShowTechnicalDetails
        {
            get => EditorPrefs.GetBool(ShowTechnicalDetailsKey, false);
            set => EditorPrefs.SetBool(ShowTechnicalDetailsKey, value);
        }

        private static string ShowTechnicalDetailsKey => ProjectEditorPrefs.Key("ScenarioEditor.", "ShowTechnicalDetails");

        private static string PaneWidthScenariosKey => ProjectEditorPrefs.Key(PaneWidthKeyPrefix, "Scenarios");

        private static string PaneWidthNavigationKey => ProjectEditorPrefs.Key(PaneWidthKeyPrefix, "Navigation");

        internal Func<ScenarioBufferCloseChoice> ClosePrompt;
        internal Func<ScenarioBufferMissingChoice> MissingAssetPrompt;
        internal Func<ScenarioBufferConflictChoice> ConflictPrompt;
        internal Func<ScenarioRecoveryDivergenceChoice> RecoveryDivergencePrompt;
        internal Func<ScenarioProjectIndex> IndexRefresh = ScenarioProjectIndex.QuickRefresh;

        internal ScenarioTextFileStore FileStore
        {
            get => _fileStore ?? ScenarioTextFileStore.Current;
            set => _fileStore = value;
        }

        internal ScenarioRecoveryStore RecoveryStore
        {
            get => _recoveryStore ??= new ScenarioRecoveryStore();
            set => _recoveryStore = value;
        }

        internal ScenarioNavigationHistory NavigationHistory => _navigationHistory;

        internal ScenarioTextEditBuffer TextBuffer => _textBuffer;

        internal ScenarioTestPlayTab TestPlay => _testPlay ??= new ScenarioTestPlayTab(this);
        internal ScenarioProjectIndex Index { get => _index; set => _index = value; }
        internal ScenarioPreviewStartMode PreviewStartMode { get => _previewStartMode; set => _previewStartMode = value; }
        internal int SelectedCommandIndex => _selectedCommandIndex;
        internal ScenarioProjectIndexEntry SelectedEntry => _selectedEntry;

        internal ScenarioTreePane TreePane => _treePane ??= new ScenarioTreePane(this);
        internal string SelectedScenarioId => _selectedScenarioId;

        internal ScenarioProblemsTab Problems => _problems ??= new ScenarioProblemsTab(this);

        internal ScenarioLinksTab Links => _links ??= new ScenarioLinksTab(this);

        internal ScenarioSearchTab Search => _search ??= new ScenarioSearchTab(this);
        internal string SearchQuery { get => _searchQuery; set => _searchQuery = value; }

        internal ScenarioEditAsTextPanel EditAsText => _editAsText ??= new ScenarioEditAsTextPanel(this);

        internal ScenarioStepInspector StepInspector => _stepInspector ??= new ScenarioStepInspector(this);

        internal ScenarioOpenStepCards OpenStepCards => _openStepCards ??= new ScenarioOpenStepCards();

        internal ScenarioStepDragAndInsert StepDragAndInsert => _stepDragAndInsert ??= new ScenarioStepDragAndInsert(this);
        internal List<Foldout> CommandCards => _commandCards;
        internal ScrollView CommandList => _commandList;
        internal ScenarioTextEditorWindow TextEditorWindow => _textEditorWindow;
        internal bool IsSemanticRefreshQueued => _semanticRefreshQueued;

        internal ScenarioStepCardFields StepCardFields => _stepCardFields ??= new ScenarioStepCardFields(this);

        [MenuItem("Tools/Scenario Engine/Scenario Editor")]
        public static void Open()
        {
            ScenarioEditorWindow window = GetWindow<ScenarioEditorWindow>();
            window.titleContent = new GUIContent(WindowTitle);
            window.minSize = new Vector2(960f, 580f);
            window.Show();
        }

        public static void OpenScenario(string scenarioId, int commandIndex = -1)
        {
            ScenarioEditorWindow window = GetWindow<ScenarioEditorWindow>();
            window.titleContent = new GUIContent(WindowTitle);
            window.SetScenarioSelection(scenarioId, commandIndex);
            window.Show();
            window.Focus();
            window.RefreshWorkspace();
        }

        internal void SetScenarioSelection(string scenarioId, int commandIndex)
        {
            if (!string.Equals(_selectedScenarioId, scenarioId, StringComparison.Ordinal))
            {
                if (!TryCloseTextBuffer()) return;
                CloseTextEditor();
                StepInspector.CloseSerializedScenario();
                DisposeTextBuffer();
            }

            _selectedScenarioId = scenarioId;
            _selectedCommandIndex = commandIndex;
        }

        // Makes the entry the open scenario with no step selected. Callers have already run the close decision.
        internal void SetSelectedEntry(ScenarioProjectIndexEntry entry)
        {
            _selectedScenarioId = entry.ScenarioId;
            _selectedEntry = entry;
            _selectedCommandIndex = -1;
        }

        private void OnEnable()
        {
            Undo.undoRedoEvent += HandleUndoRedo;
            EditorApplication.projectChanged += HandleProjectChanged;
            ScenarioRuntimeTraceBridge.Changed += TestPlay.Rebuild;
            ScenarioDatabaseUpdater.LookupRefreshed += HandleLookupRefreshed;
            AssemblyReloadEvents.beforeAssemblyReload += HandleBeforeAssemblyReload;
            EditorApplication.playModeStateChanged += HandlePlayModeStateChanged;
        }

        private void OnDisable()
        {
            Undo.undoRedoEvent -= HandleUndoRedo;
            EditorApplication.projectChanged -= HandleProjectChanged;
            ScenarioRuntimeTraceBridge.Changed -= TestPlay.Rebuild;
            ScenarioDatabaseUpdater.LookupRefreshed -= HandleLookupRefreshed;
            AssemblyReloadEvents.beforeAssemblyReload -= HandleBeforeAssemblyReload;
            EditorApplication.playModeStateChanged -= HandlePlayModeStateChanged;
            if (_treePane != null) _treePane.Detach();
            PersistRecoverySnapshot(force: true);
            SavePaneWidths();
            CloseTextEditor();
            StepInspector.CloseSerializedScenario();
            if (_textBuffer == null || !_textBuffer.IsDirty) DisposeTextBuffer();
        }

        public override void SaveChanges()
        {
            SaveTextScenario();
            // Unity cancels closing when a refused or cancelled save leaves this flag set.
            if (_textBuffer != null && _textBuffer.IsDirty) return;
            base.SaveChanges();
        }

        public override void DiscardChanges()
        {
            DiscardTextBuffer();
            base.DiscardChanges();
        }

        public void CreateGUI()
        {
            rootVisualElement.Clear();
            rootVisualElement.AddToClassList("scenario-editor");
            if (_styleSheet != null) rootVisualElement.styleSheets.Add(_styleSheet);
            else Debug.LogWarning("[ScenarioEditorWindow] Style sheet missing. Set it as the default reference on ScenarioEditorWindow.cs.");

            BuildToolbar();
            BuildRecoveryBanner();
            BuildWorkspace();
            RefreshWorkspace();
            RefreshRecoveryBanner();
        }

        internal void BuildToolbar()
        {
            Toolbar toolbar = new Toolbar();
            _backButton = new ToolbarButton(GoBack) { text = "<" };
            _backButton.tooltip = "Back: return to where you were before.";
            toolbar.Add(_backButton);
            _forwardButton = new ToolbarButton(GoForward) { text = ">" };
            _forwardButton.tooltip = "Forward: undo the last Back.";
            toolbar.Add(_forwardButton);

            ToolbarSearchField search = new ToolbarSearchField();
            search.value = _searchQuery ?? string.Empty;
            search.AddToClassList("scenario-editor__search");
            TextField searchText = search.Q<TextField>();
            if (searchText != null) searchText.textEdition.placeholder = "Search lines, choices, characters, scenarios...";
            search.tooltip = "Search dialogue, choice text, characters, variables, scenario names and comments.";
            search.RegisterValueChangedCallback(evt =>
            {
                _searchQuery = evt.newValue;
                Search.Schedule();
                if (!string.IsNullOrWhiteSpace(evt.newValue)) ShowSidePanelTab(_searchTab);
            });
            toolbar.Add(search);

            ToolbarButton validateButton = new ToolbarButton(ValidateProject) { text = "Check for Errors" };
            validateButton.tooltip = "Check every scenario, character and variable, then list anything that needs fixing.";
            toolbar.Add(validateButton);

            _statusLabel = new Label();
            _statusLabel.AddToClassList("scenario-editor__status");
            _statusLabel.tooltip = "Click to see the error list.";
            _statusLabel.RegisterCallback<ClickEvent>(_ => ShowSidePanelTab(_errorsTab));
            toolbar.Add(_statusLabel);
            rootVisualElement.Add(toolbar);
        }

        public void AddItemsToMenu(GenericMenu menu)
        {
            menu.AddItem(new GUIContent("Show Technical Details"), ShowTechnicalDetails, ToggleTechnicalDetails);
            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent("Reload Scenario List"), false, RequestProjectRefresh);
            menu.AddItem(new GUIContent("Open Link Navigator"), false, OpenNavigator);
            menu.AddSeparator(string.Empty);
            AddScenarioMenuItem(menu, "Add Stable IDs to This Scenario", _selectedEntry != null,
                () => ChangeStableIds(ScenarioStableIdAction.Add));
            AddScenarioMenuItem(menu, "Remove Stable IDs from This Scenario", _selectedEntry != null,
                () => ChangeStableIds(ScenarioStableIdAction.Remove));
            AddScenarioMenuItem(menu, "Add @voice Keys to This Scenario", _selectedEntry != null,
                () => WriteVoiceKeys(VoiceKeyAction.AddVoiceKeys));
            AddScenarioMenuItem(menu, "Freeze Autovoice Keys in This Scenario", _selectedEntry != null,
                () => WriteVoiceKeys(VoiceKeyAction.FreezeAutovoiceKeys));
            AddScenarioMenuItem(menu, "Open in External Text Editor",
                _selectedEntry?.SourceKind == ScenarioSourceKind.TextScenario, OpenTextScenarioExternally);
        }

        private static void AddScenarioMenuItem(GenericMenu menu, string label, bool enabled, GenericMenu.MenuFunction action)
        {
            if (enabled) menu.AddItem(new GUIContent(label), false, action);
            else menu.AddDisabledItem(new GUIContent(label));
        }

        internal void ToggleTechnicalDetails()
        {
            ShowTechnicalDetails = !ShowTechnicalDetails;
            RebuildCommandArea();
            Links.Rebuild();
            Problems.Rebuild();
            Search.Rebuild(rebuildUnfilteredTree: true);
            TestPlay.Rebuild();
        }

        private void ShowSidePanelTab(Tab tab)
        {
            if (_sidePanelTabs != null && tab != null) _sidePanelTabs.activeTab = tab;
        }

        internal void BuildWorkspace()
        {
            _workspaceSplit = new TwoPaneSplitView(0, RestorePaneWidth(PaneWidthScenariosKey, 280f),
                TwoPaneSplitViewOrientation.Horizontal);
            _workspaceSplit.style.flexGrow = 1f;
            _workspaceSplit.style.minHeight = 0f;
            _workspaceSplit.style.marginTop = 6f;
            rootVisualElement.Add(_workspaceSplit);

            VisualElement scenariosPane = ScenarioEditorElements.CreatePane("Scenarios", 0f);
            scenariosPane.style.minWidth = 180f;
            Toolbar scenarioActions = new Toolbar();
            ToolbarMenu newScenarioMenu = new ToolbarMenu { text = "New Scenario" };
            newScenarioMenu.tooltip = "Create a scenario in the selected folder.";
            newScenarioMenu.menu.AppendAction("Text Scenario (script file)", _ => CreateTextScenario());
            newScenarioMenu.menu.AppendAction("Asset Scenario (Unity asset)", _ => CreateSoScenario());
            scenarioActions.Add(newScenarioMenu);
            scenariosPane.Add(scenarioActions);
            scenariosPane.Add(TreePane.Build());
            _workspaceSplit.Add(scenariosPane);

            _contentSplit = new TwoPaneSplitView(1, RestorePaneWidth(PaneWidthNavigationKey, 320f),
                TwoPaneSplitViewOrientation.Horizontal);
            _contentSplit.style.flexGrow = 1f;
            _contentSplit.style.minWidth = 0f;
            _contentSplit.style.minHeight = 0f;
            _workspaceSplit.Add(_contentSplit);

            VisualElement stepsPane = ScenarioEditorElements.CreatePane("Steps", 0f);
            stepsPane.style.flexGrow = 1f;
            stepsPane.style.minWidth = 300f;
            stepsPane.style.minHeight = 0f;
            BuildCommandToolbar(stepsPane);
            Label header = new Label();
            header.AddToClassList("scenario-editor__scenario-header");
            stepsPane.Add(header);
            ScrollView commandList = new ScrollView(ScrollViewMode.Vertical);
            commandList.AddToClassList("scenario-editor__step-list");
            stepsPane.Add(commandList);
            BindStepsPane(commandList, header);
            _contentSplit.Add(stepsPane);

            _contentSplit.Add(BuildSidePanel());
            RestorePaneWidths();
        }

        // The step list and the scenario header above it. Edit Mode tests hand in their own elements, since they
        // never build the workspace.
        internal void BindStepsPane(ScrollView commandList, Label header)
        {
            _commandList = commandList;
            _selectionLabel = header;
        }

        /// <summary>Right-hand tabs: one job per tab so each list gets the full height.</summary>
        internal VisualElement BuildSidePanel()
        {
            VisualElement sidePane = ScenarioEditorElements.CreatePane(null, 0f);
            sidePane.style.minWidth = 240f;
            _sidePanelTabs = new TabView();
            _sidePanelTabs.AddToClassList("scenario-editor__side-tabs");
            sidePane.Add(_sidePanelTabs);

            _errorsTab = new Tab("Errors");
            _errorsTab.Add(Problems.Build());
            _sidePanelTabs.Add(_errorsTab);

            Tab linksTab = new Tab("Links");
            linksTab.Add(Links.Build());
            _sidePanelTabs.Add(linksTab);

            _searchTab = new Tab("Search");
            _searchTab.Add(Search.BuildResultList());
            _sidePanelTabs.Add(_searchTab);

            Tab testPlayTab = new Tab("Test");
            ScrollView testPlayScroll = ScenarioEditorElements.CreateTabScrollList();
            TestPlay.Build(testPlayScroll);
            testPlayTab.Add(testPlayScroll);
            _sidePanelTabs.Add(testPlayTab);
            return sidePane;
        }

        internal static float RestorePaneWidth(string key, float fallback)
        {
            return EditorPrefs.GetFloat(key, fallback);
        }

        internal void RestorePaneWidths()
        {
            if (_workspaceSplit != null)
                _workspaceSplit.fixedPaneInitialDimension = RestorePaneWidth(PaneWidthScenariosKey, 280f);
            if (_contentSplit != null)
                _contentSplit.fixedPaneInitialDimension = RestorePaneWidth(PaneWidthNavigationKey, 320f);
        }

        internal void SavePaneWidths()
        {
            if (_workspaceSplit != null)
                EditorPrefs.SetFloat(PaneWidthScenariosKey, ReadPaneWidth(_workspaceSplit, 280f));
            if (_contentSplit != null)
                EditorPrefs.SetFloat(PaneWidthNavigationKey, ReadPaneWidth(_contentSplit, 320f));
        }

        private static float ReadPaneWidth(TwoPaneSplitView split, float fallback)
        {
            if (split == null || split.fixedPane == null) return fallback;
            float width = split.fixedPane.style.width.value.value;
            if (float.IsNaN(width) || width <= 0f) width = split.fixedPane.resolvedStyle.width;
            return width > 0f ? width : fallback;
        }

        internal void BuildCommandToolbar(VisualElement parent)
        {
            Toolbar toolbar = new Toolbar();
            _saveScenarioButton = new ToolbarButton(SaveSelectedScenario)
            {
                name = "saveScenario",
                text = "Save Changes",
                tooltip = "Save this scenario.",
            };
            _saveScenarioButton.AddToClassList("scenario-editor__save-button");
            toolbar.Add(_saveScenarioButton);
            UpdateSaveButtonState();
            _addCommandMenu = new ToolbarMenu { text = "Add Command" };
            _addCommandMenu.tooltip = "Add a command after the selected step.";
            toolbar.Add(_addCommandMenu);

            ToolbarButton playButton = new ToolbarButton(TestPlay.PlayFromSelectedCommand) { text = "Test From Selected Step" };
            playButton.tooltip = "Play this scenario in a test scene from the selected step. Options are on the Test tab.";
            toolbar.Add(playButton);
            _editSourceButton = new ToolbarButton(OpenTextEditor) { text = "Edit as Text" };
            _editSourceButton.tooltip = "Edit the whole scenario as a script in a separate window.";
            toolbar.Add(_editSourceButton);
            toolbar.Add(new ToolbarSpacer { flex = true });
            ToolbarButton expandButton = new ToolbarButton(ExpandAllCommands) { text = "Expand All" };
            expandButton.tooltip = "Open every step to edit its details.";
            toolbar.Add(expandButton);
            ToolbarButton collapseButton = new ToolbarButton(CollapseAllCommands) { text = "Collapse All" };
            collapseButton.tooltip = "Close every step to see the whole scenario at a glance.";
            toolbar.Add(collapseButton);
            parent.Add(toolbar);
        }

        internal void RequestProjectRefresh()
        {
            ParsePendingText();
            if (_textBuffer != null && _textBuffer.IsDirty && !TryCloseTextBuffer()) return;
            RefreshWorkspace();
        }

        /// <summary>Drops the cached project scan and rebuilds every view from a fresh one.</summary>
        internal void RescanProject()
        {
            ScenarioProjectIndex.Invalidate();
            RefreshWorkspace();
        }

        internal void RefreshWorkspace(ScenarioProjectIndex validatedIndex = null)

        {
            if (TreePane.Tree == null) return;

            _index = validatedIndex ?? IndexRefresh();
            ScenarioProjectIndexEntry selected;
            if (_textBuffer != null)
            {
                // Identity is the open buffer's GUID-resolved asset, never the scenario ID
                // alone: a different asset that reused the name must not capture the buffer.
                selected = FindEntryForOpenBufferAsset();
            }
            else if (!string.IsNullOrEmpty(_selectedScenarioId) &&
                     _index.TryGetEntry(_selectedScenarioId, out ScenarioProjectIndexEntry entry))
            {
                selected = entry;
            }
            else
            {
                selected = null;
            }

            if (selected != null)
            {
                _selectedEntry = selected;
                if (_selectedEntry.SourceKind == ScenarioSourceKind.TextScenario) CreateTextBuffer();
            }
            else if (_textBuffer != null && _textBuffer.IsDirty)
            {
                // An orphan dirty buffer stays usable even when no valid index entry exists.
                // The missing-asset workflow owns the Save As / Discard / Cancel decision.
                _selectedEntry = null;
                RebuildCommandArea();
                Links.Rebuild();
                Problems.Rebuild();
                Search.Rebuild(rebuildUnfilteredTree: true);
                TestPlay.Rebuild();
                UpdateRecoveryState();
                UpdateStatusLabel();
                return;
            }
            else
            {
                _selectedEntry = null;
                _selectedScenarioId = null;
                _selectedCommandIndex = -1;
                DisposeTextBuffer();
            }

            if (_textBuffer != null) RefreshWorkingBufferSemantics();

            RebuildCommandArea();
            Links.Rebuild();
            Problems.Rebuild();
            Search.Rebuild(rebuildUnfilteredTree: true);
            TestPlay.Rebuild();
            UpdateRecoveryState();
            UpdateStatusLabel();
        }

        internal void UpdateStatusLabel()
        {
            if (_statusLabel == null) return;
            int errorCount = _index == null ? 0 : CountErrors(_index.Diagnostics);

            string counts = _index == null
                ? string.Empty
                : $"{_index.Entries.Count} scenarios, {DescribeErrorCount(errorCount)}";
            string badges = BuildStateBadges();
            _statusLabel.text = string.IsNullOrEmpty(badges) ? counts : $"{counts}  |  {badges}";
            _statusLabel.EnableInClassList("scenario-editor__status--errors", errorCount > 0);
            if (_errorsTab != null)
                _errorsTab.label = errorCount > 0 ? $"Errors ({errorCount})" : "Errors";
            if (_unsavedMarker != null)
                _unsavedMarker.style.display = IsSelectedScenarioUnsaved() ? DisplayStyle.Flex : DisplayStyle.None;
        }

        internal static string DescribeErrorCount(int count)
        {
            if (count == 0) return "no errors";
            return count == 1 ? "1 error" : $"{count} errors";
        }

        internal string BuildStateBadges()
        {
            List<string> badges = new List<string>();
            if (_textBuffer != null)
            {
                badges.Add(_textBuffer.IsTextDirty ? "Unsaved changes" : "All changes saved");
                if (_textBuffer.HasPendingSourceImport) badges.Add("Waiting for Unity to import");
                if (_textBuffer.HasExternalConflict) badges.Add("File changed outside Unity");
                if (_recoveryAvailable) badges.Add("Recovery copy available");
                if (_textBuffer.HasErrors) badges.Add("Has errors");

            }
            else if (_recoveryAvailable)
            {
                badges.Add("Recovery copy available");
            }

            return string.Join(", ", badges);
        }

        internal void HandleUndoRedo(in UndoRedoInfo undo)
        {
            OpenStepCards.ShiftForUndo(undo.undoGroup, undo.isRedo);
            if (_textBuffer != null)
            {
                UpdateUnsavedState();
                RefreshTextViews();
                return;
            }

            RescanProject();
        }

        internal void HandleBeforeAssemblyReload()
        {
            PersistRecoverySnapshot(force: true);
        }

        internal void HandlePlayModeStateChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.ExitingEditMode) return;
            // Recovery must be flushed before any unavoidable teardown. With domain reload
            // disabled, beforeAssemblyReload does not fire on Play entry, so this is the
            // primary persistence hook.
            PersistRecoverySnapshot(force: true);
            if (ScenarioPreviewSettings.IsPreviewStartPending) return;
            if (_textBuffer == null || !_textBuffer.IsDirty) return;
            ParsePendingText();
            ScenarioBufferCloseChoice choice = ClosePrompt != null ? ClosePrompt() : PromptCloseDialog();
            switch (choice)
            {
                case ScenarioBufferCloseChoice.Cancel:
                    EditorApplication.isPlaying = false;
                    break;
                case ScenarioBufferCloseChoice.Discard:
                    DiscardTextBuffer();
                    break;
                default:
                    if (!SaveTextScenario()) EditorApplication.isPlaying = false;
                    break;
            }
        }

        internal static int CountErrors(IReadOnlyList<ScenarioDiagnostic> diagnostics)
        {
            int count = 0;
            for (int diagnosticIndex = 0; diagnosticIndex < diagnostics.Count; diagnosticIndex++)
            {
                if (diagnostics[diagnosticIndex].Severity == ScenarioDiagnosticSeverity.Error) count++;
            }

            return count;
        }
    }
}