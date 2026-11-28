using System;
using System.Collections.Generic;
using System.Globalization;

using UnityEditor;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    /// <summary>Editor window for the Scenario Debug Panel. Open via Tools > Scenario Engine > Debug Panel.</summary>
    public class ScenarioDebugWindow : EditorWindow
    {
        private const int MaxHistoryEntries = 500;

        private readonly List<HistoryEntry> _history = new();
        private Vector2 _historyScroll;
        private bool _autoScroll = true;
        private bool _subscribedToEngine;
        private ScenarioRunner _cachedRunner;

        // Blackboard section state
        private bool _blackboardFoldout = true;
        private Vector2 _blackboardScroll;
        private string _newVarKey = string.Empty;
        private string _newVarValue = string.Empty;
        private int _newVarType;
        private static readonly string[] s_typeLabels = {"bool", "int", "float", "string"};

        private static string GetHistorySymbol(HistoryEntryKind kind)
        {
            switch (kind)
            {
                case HistoryEntryKind.CommandStart:
                    return "\u25B6";
                case HistoryEntryKind.CommandDone:
                    return "\u2713";
                case HistoryEntryKind.Error:
                    return "\u2717";
                default:
                    return "\u00B7";
            }
        }

        // Variable Registry section state
        private bool _registryFoldout;
        private string _registryFilter = string.Empty;
        private Vector2 _registryScroll;
        private List<ScenarioDebugSettings.BlackboardKeyInfo> _registryCache;
        private readonly Dictionary<string, bool> _registryCategoryFoldouts = new();

        [MenuItem("Tools/Scenario Engine/Debug Panel")]
        public static void Open()
        {
            var window = GetWindow<ScenarioDebugWindow>("Scenario Debug");
            window.minSize = new Vector2(340, 400);
            window.Show();
        }

        private void OnEnable()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

            // If already in play mode when window opens, subscribe immediately
            if (EditorApplication.isPlaying) SubscribeToEngine();
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            UnsubscribeFromEngine();
        }

        private void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            switch (state)
            {
                // Subscribe here, before Awake/Start fire, so no command events are missed.
                case PlayModeStateChange.ExitingEditMode:
                    _history.Clear();
                    SubscribeToEngine();
                    break;
                case PlayModeStateChange.ExitingPlayMode:
                    UnsubscribeFromEngine();
                    break;
            }
        }

        private ScenarioRunner GetEngine()
        {
            if (_cachedRunner == null) _cachedRunner = FindAnyObjectByType<ScenarioRunner>();
            return _cachedRunner;
        }

        private void SubscribeToEngine()
        {
            if (_subscribedToEngine) return;
            ScenarioRunner engine = GetEngine();
            if (engine == null)
            {
                Debug.LogWarning("[ScenarioDebugWindow] No ScenarioEngine found in scene.");
                return;
            }

            engine.OnBeforeCommandExecute += HandleBeforeCommand;
            engine.OnAfterCommandExecute += HandleAfterCommand;
            engine.OnCommandError += HandleCommandError;
            engine.Blackboard.OnVariableChanged += HandleVariableChanged;
            engine.Blackboard.OnCleared += HandleBlackboardCleared;
            _subscribedToEngine = true;
        }

        private void UnsubscribeFromEngine()
        {
            if (!_subscribedToEngine) return;
            ScenarioRunner engine = GetEngine();
            if (engine != null)
            {
                engine.OnBeforeCommandExecute -= HandleBeforeCommand;
                engine.OnAfterCommandExecute -= HandleAfterCommand;
                engine.OnCommandError -= HandleCommandError;
                engine.Blackboard.OnVariableChanged -= HandleVariableChanged;
                engine.Blackboard.OnCleared -= HandleBlackboardCleared;
            }

            _subscribedToEngine = false;
            _cachedRunner = null;
        }

        private void HandleBeforeCommand(string scenarioId, int index, CommandBase command) =>
            AddEntry($"[{scenarioId}] #{index} {command}", kind: HistoryEntryKind.CommandStart);

        private void HandleAfterCommand(string scenarioId, int index, CommandBase command) =>
            AddEntry($"[{scenarioId}] #{index} {command} done", kind: HistoryEntryKind.CommandDone);

        private void HandleCommandError(string scenarioId, int index, CommandBase command) =>
            AddEntry($"[{scenarioId}] #{index} {command} -- {command.ErrorMessage}", kind: HistoryEntryKind.Error);

        private void HandleVariableChanged(string key, object oldValue, object newValue)
        {
            string oldStr = oldValue?.ToString() ?? "(none)";
            string newStr = newValue?.ToString() ?? "(removed)";
            AddEntry($"[BB] \"{key}\" {TypeLabel(newValue ?? oldValue)}: {oldStr} -> {newStr}");
        }

        /// <summary>The variable type as the panel shows it; a value the blackboard should never hold shows its CLR type.</summary>
        private static string TypeLabel(object value)
        {
            VariableType? type = VariableTypes.Of(value);
            if (type != null) return VariableTypes.Name(type.Value);
            return value == null ? "?" : value.GetType().Name;
        }

        private void HandleBlackboardCleared() => AddEntry("[BB] Blackboard cleared.");

        private void AddEntry(string message, bool isError = false, HistoryEntryKind kind = HistoryEntryKind.Normal)
        {
            if (_history.Count >= MaxHistoryEntries) _history.RemoveAt(0);
            _history.Add(new HistoryEntry
            {
                Timestamp = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
                Message = message,
                IsError = isError || kind == HistoryEntryKind.Error,
                Kind = kind,
            });
            if (_autoScroll) _historyScroll.y = float.MaxValue;
            Repaint();
        }

        private void OnGUI()
        {
            DrawOverrideSection();
            EditorGUILayout.Space(4);
            DrawBlackboardSection();
            EditorGUILayout.Space(4);
            if (!EditorApplication.isPlaying) DrawRegistrySection();
            EditorGUILayout.Space(6);
            DrawHistorySection();
        }

        private void DrawBlackboardSection()
        {
            _blackboardFoldout = EditorGUILayout.BeginFoldoutHeaderGroup(_blackboardFoldout, "Blackboard");
            if (_blackboardFoldout)
            {
                if (EditorApplication.isPlaying)
                    DrawBlackboardPlayMode();
                else
                    DrawBlackboardEditMode();
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        private void DrawBlackboardEditMode()
        {
            ScenarioRunner engine = GetEngine();
            if (engine == null)
            {
                EditorGUILayout.HelpBox("No ScenarioEngine found in the active scene.", MessageType.Warning);
                return;
            }

            using SerializedObject so = new SerializedObject(engine);
            SerializedProperty preset = so.FindProperty("_defaultPreset");
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(preset, new GUIContent("Default Preset"));
            if (EditorGUI.EndChangeCheck()) so.ApplyModifiedProperties();
            ScenarioBlackboardPreset presetAsset = engine.DefaultPreset;
            if (presetAsset == null)
            {
                EditorGUILayout.HelpBox(
                    "No preset assigned. Variables will start empty unless set by a command or loaded from save data.",
                    MessageType.Info);
                return;
            }

            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField("Preset Entries (read-only preview)", EditorStyles.boldLabel);
            if (presetAsset.Entries == null || presetAsset.Entries.Count == 0)
            {
                EditorGUILayout.LabelField("(preset is empty)", EditorStyles.centeredGreyMiniLabel);
            }
            else
            {
                Dictionary<string, List<BlackboardPresetEntry>> byCategory =
                    GroupPresetEntriesByCategory(presetAsset.Entries);
                using (new EditorGUI.DisabledScope(true))
                {
                    DrawPresetCategories(byCategory);
                }
            }

            EditorGUILayout.Space(2);
            if (GUILayout.Button("Edit Preset Asset", EditorStyles.miniButton)) Selection.activeObject = presetAsset;
        }

        private static Dictionary<string, List<BlackboardPresetEntry>> GroupPresetEntriesByCategory(
            List<BlackboardPresetEntry> entries)
        {
            // Group entries by category
            Dictionary<string, List<BlackboardPresetEntry>> byCategory =
                new Dictionary<string, List<BlackboardPresetEntry>>(StringComparer.Ordinal);
            foreach (BlackboardPresetEntry entry in entries)
            {
                if (entry == null) continue;
                string cat = string.IsNullOrWhiteSpace(entry.Category) ? string.Empty : entry.Category;
                if (!byCategory.TryGetValue(cat, out List<BlackboardPresetEntry> bucket))
                {
                    bucket = new List<BlackboardPresetEntry>();
                    byCategory[cat] = bucket;
                }

                bucket.Add(entry);
            }

            return byCategory;
        }

        private static void DrawPresetCategories(Dictionary<string, List<BlackboardPresetEntry>> byCategory)
        {
            // Uncategorized first, then alphabetical categories
            if (byCategory.TryGetValue(string.Empty, out List<BlackboardPresetEntry> uncategorized))
                DrawPresetEntryRows(uncategorized);
            foreach (KeyValuePair<string, List<BlackboardPresetEntry>> kvp in byCategory)
            {
                if (string.IsNullOrEmpty(kvp.Key)) continue;
                EditorGUILayout.LabelField(kvp.Key, EditorStyles.boldLabel);
                EditorGUI.indentLevel++;
                DrawPresetEntryRows(kvp.Value);
                EditorGUI.indentLevel--;
            }
        }

        private static void DrawPresetEntryRows(List<BlackboardPresetEntry> entries)
        {
            foreach (BlackboardPresetEntry entry in entries)
            {
                if (entry == null) continue;
                string tooltip = string.IsNullOrWhiteSpace(entry.Description) ? entry.Key : entry.Description;
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(new GUIContent(entry.Key ?? "(no key)", tooltip), GUILayout.Width(120));
                GUILayout.Label(entry.Type.ToString().ToLowerInvariant(), EditorStyles.miniLabel, GUILayout.Width(44));
                EditorGUILayout.LabelField(entry.Value ?? string.Empty, GUILayout.ExpandWidth(true));
                EditorGUILayout.EndHorizontal();
            }
        }

        private void DrawBlackboardPlayMode()
        {
            ScenarioRunner engine = GetEngine();
            if (engine == null)
            {
                EditorGUILayout.HelpBox("No ScenarioEngine found in the active scene.", MessageType.Warning);
                return;
            }

            ScenarioBlackboard blackboard = engine.Blackboard;

            // Snapshot into a list before iterating. Any Set* call fires OnVariableChanged
            // which triggers Repaint() mid-layout, causing GUILayout state corruption and
            // "Collection was modified" exceptions on the live dictionary enumerator.
            List<KeyValuePair<string, object>> snapshot = new List<KeyValuePair<string, object>>(blackboard.Variables);
            List<Action> mutations = new List<Action>();
            List<string> keysToDelete = new List<string>();

            if (snapshot.Count == 0)
            {
                EditorGUILayout.LabelField("(no variables set)", EditorStyles.centeredGreyMiniLabel);
            }
            else
            {
                DrawBlackboardVariableRows(snapshot, blackboard, mutations, keysToDelete);
            }

            foreach (Action mutation in mutations) mutation();
            foreach (string key in keysToDelete) blackboard.Remove(key);

            DrawAddVariableRow(blackboard);

            DrawClearAndResetButtons(engine, blackboard);
            Repaint();
        }

        private void DrawBlackboardVariableRows(List<KeyValuePair<string, object>> snapshot,
            ScenarioBlackboard blackboard, List<Action> mutations, List<string> keysToDelete)
        {
            float scrollHeight = Mathf.Min(snapshot.Count * 22f + 6f, 160f);
            _blackboardScroll = EditorGUILayout.BeginScrollView(_blackboardScroll, GUILayout.Height(scrollHeight));
            foreach (KeyValuePair<string, object> kvp in snapshot)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(kvp.Key, GUILayout.Width(120));
                GUILayout.Label(TypeLabel(kvp.Value), EditorStyles.miniLabel, GUILayout.Width(44));
                DrawVariableValueField(kvp, blackboard, mutations);
                if (GUILayout.Button("x", EditorStyles.miniButton, GUILayout.Width(20))) keysToDelete.Add(kvp.Key);
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.EndScrollView();
        }

        private static void DrawVariableValueField(KeyValuePair<string, object> kvp, ScenarioBlackboard blackboard,
            List<Action> mutations)
        {
            // Capture key for closure -- kvp.Key changes each iteration.
            string capturedKey = kvp.Key;

            // Collect mutations instead of calling Set* inline -- applying Set*
            // here fires OnVariableChanged mid-layout which breaks GUILayout state.
            switch (kvp.Value)
            {
                case bool b:
                    {
                        bool newVal = EditorGUILayout.Toggle(b, GUILayout.ExpandWidth(true));
                        if (newVal != b) mutations.Add(() => blackboard.SetBool(capturedKey, newVal));
                        break;
                    }
                case int i:
                    {
                        int newVal = EditorGUILayout.IntField(i, GUILayout.ExpandWidth(true));
                        if (newVal != i) mutations.Add(() => blackboard.SetInt(capturedKey, newVal));
                        break;
                    }
                case float f:
                    {
                        float newVal = EditorGUILayout.FloatField(f, GUILayout.ExpandWidth(true));
                        // Exact compare on purpose: any edit typed into the field is a change to apply.
                        // ReSharper disable once CompareOfFloatsByEqualityOperator
#pragma warning disable TF2003
                        if (newVal != f) mutations.Add(() => blackboard.SetFloat(capturedKey, newVal));
#pragma warning restore TF2003
                        break;
                    }
                case string s:
                    {
                        string newVal = EditorGUILayout.TextField(s, GUILayout.ExpandWidth(true));
                        if (newVal != s) mutations.Add(() => blackboard.SetString(capturedKey, newVal));
                        break;
                    }
                default:
                    EditorGUILayout.LabelField(kvp.Value?.ToString() ?? "(null)", GUILayout.ExpandWidth(true));
                    break;
            }
        }

        private void DrawAddVariableRow(ScenarioBlackboard blackboard)
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Add Variable", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            _newVarKey = EditorGUILayout.TextField(_newVarKey, GUILayout.Width(100));
            _newVarType = EditorGUILayout.Popup(_newVarType, s_typeLabels, GUILayout.Width(56));
            _newVarValue = EditorGUILayout.TextField(_newVarValue, GUILayout.ExpandWidth(true));
            bool canAdd = !string.IsNullOrWhiteSpace(_newVarKey);
            using (new EditorGUI.DisabledScope(!canAdd))
            {
                if (GUILayout.Button("Add", GUILayout.Width(36))) AddEnteredVariable(blackboard);
            }

            EditorGUILayout.EndHorizontal();
        }

        private void AddEnteredVariable(ScenarioBlackboard blackboard)
        {
            string key = _newVarKey.Trim();
            VariableType type = (VariableType)_newVarType;
            // An empty value still adds the type's default, so a quick add without typing a value keeps working.
            object value = VariableTypes.DefaultValue(type);
            if (!string.IsNullOrWhiteSpace(_newVarValue) && !VariableTypes.TryParseText(type, _newVarValue, out value))
            {
                Debug.LogWarning($"[ScenarioDebugWindow] '{_newVarValue}' is not a valid {VariableTypes.Name(type)}, so '{key}' was not added.");
                return;
            }

            blackboard.Set(key, value);
            _newVarKey = string.Empty;
            _newVarValue = string.Empty;
            GUI.FocusControl(null);
        }

        private static void DrawClearAndResetButtons(ScenarioRunner engine, ScenarioBlackboard blackboard)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Clear All", EditorStyles.miniButton, GUILayout.Width(70))) blackboard.Clear();
            if (engine.DefaultPreset != null &&
                GUILayout.Button("Reset to Preset", EditorStyles.miniButton, GUILayout.Width(90)))
            {
                blackboard.Clear();
                engine.DefaultPreset.ApplyTo(blackboard);
            }

            EditorGUILayout.EndHorizontal();
        }

        private void DrawOverrideSection()
        {
            EditorGUILayout.LabelField("Override Entry Point", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;
            bool isEnabled = ScenarioDebugSettings.IsEnabled;
            bool newEnabled = EditorGUILayout.Toggle("Enabled", isEnabled);
            if (newEnabled != isEnabled) ScenarioDebugSettings.IsEnabled = newEnabled;
            using (new EditorGUI.DisabledScope(!ScenarioDebugSettings.IsEnabled))
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.PrefixLabel("Entry Scenario");
                string currentId = ScenarioDebugSettings.EntryScenarioId;
                string displayLabel = string.IsNullOrEmpty(currentId) ? "(none)" : currentId;
                if (GUILayout.Button(displayLabel, EditorStyles.popup))
                {
                    GenericMenu menu = new GenericMenu();
                    menu.AddItem(new GUIContent("(none)"), string.IsNullOrEmpty(currentId), () =>
                    {
                        ScenarioDebugSettings.EntryScenarioId = string.Empty;
                        Repaint();
                    });
                    menu.AddSeparator("");
                    List<ScenarioDebugSettings.ScenarioEntry> ids = ScenarioDebugSettings.GetAllEntriesCombined();
                    foreach (ScenarioDebugSettings.ScenarioEntry entry in ids)
                    {
                        string captured = entry.Id;
                        menu.AddItem(new GUIContent(entry.MenuPath), currentId == entry.Id, () =>
                        {
                            ScenarioDebugSettings.EntryScenarioId = captured;
                            Repaint();
                        });
                    }

                    menu.ShowAsContext();
                }

                EditorGUILayout.EndHorizontal();
            }

            if (ScenarioDebugSettings.IsEnabled && !string.IsNullOrEmpty(ScenarioDebugSettings.EntryScenarioId))
            {
                EditorGUILayout.HelpBox(
                    $"Override active: will play \"{ScenarioDebugSettings.EntryScenarioId}\" instead of the default scenario.",
                    MessageType.Info);
            }

            EditorGUI.indentLevel--;
        }

        private void DrawHistorySection()
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"Playback History ({_history.Count}/{MaxHistoryEntries})",
                EditorStyles.boldLabel);
            _autoScroll = GUILayout.Toggle(_autoScroll, "Auto-scroll", GUILayout.Width(90));
            if (GUILayout.Button("Clear", GUILayout.Width(50))) _history.Clear();
            EditorGUILayout.EndHorizontal();
            float remainingHeight = position.height - GUILayoutUtility.GetLastRect().yMax - 8f;
            _historyScroll = EditorGUILayout.BeginScrollView(_historyScroll,
                GUILayout.Height(Mathf.Max(remainingHeight, 60)));
            if (_history.Count == 0)
            {
                EditorGUILayout.LabelField("No commands recorded yet.", EditorStyles.centeredGreyMiniLabel);
            }
            else
            {
                foreach (HistoryEntry entry in _history)
                {
                    EditorGUILayout.BeginHorizontal();
                    GUILayout.Label(GetHistorySymbol(entry.Kind), EditorStyles.miniLabel, GUILayout.Width(28));
                    Color previousColor = GUI.contentColor;
                    if (entry.IsError) GUI.contentColor = new Color(1f, 0.35f, 0.35f);
                    else if (entry.Kind == HistoryEntryKind.CommandDone) GUI.contentColor = new Color(0.55f, 1f, 0.55f);
                    EditorGUILayout.LabelField($"[{entry.Timestamp}] {entry.Message}", EditorStyles.miniLabel);
                    GUI.contentColor = previousColor;
                    EditorGUILayout.EndHorizontal();
                }
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawRegistrySection()
        {
            _registryFoldout = EditorGUILayout.BeginFoldoutHeaderGroup(_registryFoldout, "Variable Registry");
            if (_registryFoldout) DrawRegistryKeyList();
            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        private void DrawRegistryKeyList()
        {
            EditorGUILayout.BeginHorizontal();
            _registryFilter = EditorGUILayout.TextField("Filter", _registryFilter);
            if (GUILayout.Button("Refresh", EditorStyles.miniButton, GUILayout.Width(56))) _registryCache = null;
            EditorGUILayout.EndHorizontal();
            if (_registryCache == null) _registryCache = ScenarioDebugSettings.BuildBlackboardKeyRegistry();
            if (_registryCache.Count == 0)
            {
                EditorGUILayout.LabelField("No blackboard keys found.", EditorStyles.centeredGreyMiniLabel);
                return;
            }

            string filter = _registryFilter?.Trim() ?? string.Empty;
            Dictionary<string, List<ScenarioDebugSettings.BlackboardKeyInfo>> grouped =
                GroupRegistryKeysByCategory(filter);

            float scrollHeight = Mathf.Min(grouped.Count * 120f + 20f, 300f);
            _registryScroll = EditorGUILayout.BeginScrollView(_registryScroll, GUILayout.Height(scrollHeight));

            // Sort: uncategorized last
            List<string> sortedCats = new List<string>(grouped.Keys);
            sortedCats.Sort((a, b) =>
            {
                if (a == "(uncategorized)") return 1;
                if (b == "(uncategorized)") return -1;
                return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
            foreach (string cat in sortedCats) DrawRegistryCategory(cat, grouped[cat]);

            EditorGUILayout.EndScrollView();
        }

        private Dictionary<string, List<ScenarioDebugSettings.BlackboardKeyInfo>> GroupRegistryKeysByCategory(
            string filter)
        {
            Dictionary<string, List<ScenarioDebugSettings.BlackboardKeyInfo>> grouped =
                new Dictionary<string, List<ScenarioDebugSettings.BlackboardKeyInfo>>(StringComparer.Ordinal);
            foreach (ScenarioDebugSettings.BlackboardKeyInfo info in _registryCache)
            {
                if (!MatchesRegistryFilter(info, filter)) continue;
                string cat = string.IsNullOrWhiteSpace(info.Category) ? "(uncategorized)" : info.Category;
                if (!grouped.TryGetValue(cat, out List<ScenarioDebugSettings.BlackboardKeyInfo> bucket))
                {
                    bucket = new List<ScenarioDebugSettings.BlackboardKeyInfo>();
                    grouped[cat] = bucket;
                }

                bucket.Add(info);
            }

            return grouped;
        }

        private static bool MatchesRegistryFilter(ScenarioDebugSettings.BlackboardKeyInfo info, string filter)
        {
            if (string.IsNullOrEmpty(filter)) return true;
            bool matchKey = info.Key.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
            bool matchCat = !string.IsNullOrEmpty(info.Category) &&
                            info.Category.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
            return matchKey || matchCat;
        }

        private void DrawRegistryCategory(string cat, List<ScenarioDebugSettings.BlackboardKeyInfo> keys)
        {
            if (!_registryCategoryFoldouts.TryGetValue(cat, out bool expanded)) expanded = true;
            expanded = EditorGUILayout.BeginFoldoutHeaderGroup(expanded, $"{cat} ({keys.Count})");
            _registryCategoryFoldouts[cat] = expanded;
            if (expanded)
            {
                DrawRegistryColumnHeader();
                foreach (ScenarioDebugSettings.BlackboardKeyInfo info in keys) DrawRegistryKeyRow(info);
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        private static void DrawRegistryColumnHeader()
        {
            // Column header
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Key", EditorStyles.miniLabel, GUILayout.Width(130));
            EditorGUILayout.LabelField("Type", EditorStyles.miniLabel, GUILayout.Width(48));
            EditorGUILayout.LabelField("Default", EditorStyles.miniLabel, GUILayout.Width(60));
            EditorGUILayout.LabelField("Sources", EditorStyles.miniLabel, GUILayout.ExpandWidth(true));
            EditorGUILayout.EndHorizontal();
        }

        private static void DrawRegistryKeyRow(ScenarioDebugSettings.BlackboardKeyInfo info)
        {
            EditorGUILayout.BeginHorizontal();
            string keyTooltip = string.IsNullOrWhiteSpace(info.Description)
                ? info.Key
                : info.Description;
            EditorGUILayout.LabelField(new GUIContent(info.Key, keyTooltip), GUILayout.Width(130));
            EditorGUILayout.LabelField(info.Type ?? "?", EditorStyles.miniLabel, GUILayout.Width(48));
            EditorGUILayout.LabelField(info.DefaultValue ?? "--", EditorStyles.miniLabel,
                GUILayout.Width(60));

            // Sources as clickable mini-buttons
            if (info.Sources.Count > 0)
                DrawSourceAssetButtons(info.Sources);
            else
                EditorGUILayout.LabelField("--", EditorStyles.miniLabel);

            EditorGUILayout.EndHorizontal();
        }

        private static void DrawSourceAssetButtons(List<ScenarioDebugSettings.BlackboardKeySource> sources)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ScenarioDebugSettings.BlackboardKeySource src in sources)
            {
                if (!seen.Add(src.AssetPath)) continue;
                string kindPrefix = src.SourceKind switch
                {
                    ScenarioDebugSettings.BlackboardKeySource.Kind.Preset => "[P]",
                    ScenarioDebugSettings.BlackboardKeySource.Kind.SoScenario => "[S]",
                    ScenarioDebugSettings.BlackboardKeySource.Kind.TextScenario => "[T]",
                    _ => "[?]",
                };
                if (GUILayout.Button($"{kindPrefix} {src.Label}", EditorStyles.miniButton))
                {
                    UnityEngine.Object asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(src.AssetPath);
                    if (asset != null) EditorGUIUtility.PingObject(asset);
                }
            }
        }

        [MenuItem("Tools/Scenario Engine/Validate Blackboard")]
        public static void ValidateBlackboard()
        {
            List<ScenarioDebugSettings.BlackboardKeyInfo> registry = ScenarioDebugSettings.BuildBlackboardKeyRegistry();
            HashSet<string> writeKeys = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> readKeys = new HashSet<string>(StringComparer.Ordinal);
            CollectKeyReadsAndWrites(registry, writeKeys, readKeys);

            int issueCount = 0;
            foreach (ScenarioDebugSettings.BlackboardKeyInfo info in registry)
            {
                // Keys that .scn text cannot name, or that use the reserved g_ prefix
                if (!ScenarioProjectValidator.IsValidVariableKey(info.Key, out string keyProblem))
                {
                    Debug.LogWarning($"[ValidateBlackboard] Key '{info.Key}' {keyProblem}");
                    issueCount++;
                }
            }

            issueCount += LogWriteOnlyKeyWarnings(writeKeys, readKeys);

            if (issueCount == 0)
                Debug.Log("[ValidateBlackboard] No issues found.");
            else
                Debug.LogWarning(
                    $"[ValidateBlackboard] Validation complete. {issueCount} issue(s) found -- see warnings above.");
        }

        private static void CollectKeyReadsAndWrites(List<ScenarioDebugSettings.BlackboardKeyInfo> registry,
            HashSet<string> writeKeys, HashSet<string> readKeys)
        {
            // Classify each key as written or read based on source kind
            foreach (ScenarioDebugSettings.BlackboardKeyInfo info in registry)
            {
                foreach (ScenarioDebugSettings.BlackboardKeySource src in info.Sources)
                {
                    if (src.SourceKind == ScenarioDebugSettings.BlackboardKeySource.Kind.Preset)
                        writeKeys.Add(info.Key);
                    else if (src.SourceKind == ScenarioDebugSettings.BlackboardKeySource.Kind.SoScenario ||
                             src.SourceKind == ScenarioDebugSettings.BlackboardKeySource.Kind.TextScenario)
                    {
                        writeKeys.Add(info.Key);
                        readKeys.Add(info.Key);
                    }
                }
            }
        }

        private static int LogWriteOnlyKeyWarnings(HashSet<string> writeKeys, HashSet<string> readKeys)
        {
            int issueCount = 0;

            // Keys only ever written, never read
            foreach (string key in writeKeys)
            {
                if (!readKeys.Contains(key))
                {
                    Debug.LogWarning(
                        $"[ValidateBlackboard] Key '{key}' is set but never read by any condition or branch.");
                    issueCount++;
                }
            }

            return issueCount;
        }

        private enum HistoryEntryKind
        {
            Normal,
            CommandStart,
            CommandDone,
            Error
        }

        private struct HistoryEntry
        {
            public string Timestamp;
            public string Message;
            public bool IsError;
            public HistoryEntryKind Kind;
        }
    }
}