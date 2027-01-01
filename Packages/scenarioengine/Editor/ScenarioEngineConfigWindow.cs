using System;
using System.Collections.Generic;
using System.IO;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    public sealed class ScenarioEngineConfigWindow : EditorWindow
    {
        private const string GeneralSection = "General";
        private const string CharactersSection = "Characters";
        private static readonly string[] Sections = { GeneralSection, CharactersSection };
        private static readonly Color ProblemColor = new Color(1f, 0.45f, 0.4f);
        private static readonly Color SelectedSectionColor = new Color(0.17f, 0.36f, 0.53f);

        [SerializeField] private string _section = CharactersSection;
        [SerializeField] private int _selectedCharacter = -1;
        [SerializeField] private string _characterSearch = string.Empty;

        private VisualElement _sectionList;
        private ScrollView _content;
        private SerializedObject _settingsObject;
        private SerializedObject _castObject;
        private ListView _characterList;
        private VisualElement _characterDetails;
        private VisualElement _problemList;
        private int _shownCharacter = -2;
        private readonly List<int> _visibleCharacters = new List<int>();
        private readonly List<ScenarioDiagnostic> _castProblems = new List<ScenarioDiagnostic>();

        [MenuItem("Tools/Scenario Engine/Configuration")]
        public static void Open()
        {
            ScenarioEngineConfigWindow window = GetWindow<ScenarioEngineConfigWindow>();
            window.titleContent = new GUIContent("Scenario Engine Configuration");
            window.minSize = new Vector2(720f, 420f);
            window.Show();
        }

        public void CreateGUI()
        {
            rootVisualElement.Clear();
            VisualElement body = new VisualElement();
            body.style.flexDirection = FlexDirection.Row;
            body.style.flexGrow = 1f;
            _sectionList = new VisualElement();
            _sectionList.style.width = 150f;
            _sectionList.style.paddingTop = 6f;
            _sectionList.style.borderRightWidth = 1f;
            _sectionList.style.borderRightColor = new Color(0.14f, 0.14f, 0.14f);
            _content = new ScrollView();
            _content.style.flexGrow = 1f;
            _content.style.paddingLeft = 10f;
            _content.style.paddingRight = 10f;
            _content.style.paddingTop = 6f;
            body.Add(_sectionList);
            body.Add(_content);
            rootVisualElement.Add(body);
            ShowSection(_section);
        }

        private void OnDisable() => DisposeSerializedObjects();

        private void DisposeSerializedObjects()
        {
            _settingsObject?.Dispose();
            _settingsObject = null;
            _castObject?.Dispose();
            _castObject = null;
        }

        private void OnFocus()
        {
            if (_content != null && _section == CharactersSection && _castObject?.targetObject != ScenarioCharacterCatalog.LoadCast())
                ShowSection(_section);
        }

        private void ShowSection(string section)
        {
            _section = Array.IndexOf(Sections, section) >= 0 ? section : CharactersSection;
            _sectionList.Clear();
            foreach (string name in Sections)
            {
                Button button = new Button(() => ShowSection(name)) { text = name };
                button.style.unityTextAlign = TextAnchor.MiddleLeft;
                if (name == _section) button.style.backgroundColor = SelectedSectionColor;
                _sectionList.Add(button);
            }

            _content.Clear();
            _content.Unbind();
            DisposeSerializedObjects();
            _shownCharacter = -2;
            if (_section == GeneralSection) BuildGeneralSection();
            else BuildCharactersSection();
        }

        private void BuildGeneralSection()
        {
            _settingsObject = new SerializedObject(ScenarioEngineSettings.instance);
            AddHeading(_content, "Paths");
            AddNote(_content, "Project-relative paths, starting with Assets/. Saved in ProjectSettings/ScenarioEngineSettings.asset.");
            AddPathField(nameof(ScenarioEngineSettings.SoScenariosRootPath), "SoScenario Folder", DescribeFolderProblem);
            AddPathField(nameof(ScenarioEngineSettings.TextScenariosRootPath), "Text Scenario Folder", DescribeFolderProblem);
            AddPathField(nameof(ScenarioEngineSettings.ScenarioDatabasePath), "Scenario Database", DescribeAssetProblem);
            AddPathField(nameof(ScenarioEngineSettings.BlackboardPresetPath), "Blackboard Preset", DescribeAssetProblem);
            AddPathField(nameof(ScenarioEngineSettings.CharactersAssetPath), "Characters Asset", DescribeAssetProblem);
            if (ScenarioCharacterCatalog.LoadCast() == null)
                _content.Add(new Button(CreateCharactersAsset) { text = "Create Characters Asset" });
            AddHeading(_content, "Logic Preview");
            AddNote(_content, "Logic Preview instantiates this prefab and plays on its ScenarioRunner. " +
                              "Leave it empty to preview on a plain runner; commands that need a game service then fail.");
            AddPathField(nameof(ScenarioEngineSettings.RunnerPrefabPath), "Runner Prefab", DescribeRunnerPrefabProblem);
            AddNote(_content, "Logic Preview draws its dialogue box with these PanelSettings. " +
                              "Leave it empty to use the asset that comes with Scenario Engine.");
            AddPathField(nameof(ScenarioEngineSettings.PreviewPanelSettingsPath), "Panel Settings", DescribePanelSettingsProblem);
            AddHeading(_content, "Play Mode");
            AddPlayModeValidationField();
            BuildVoiceLibrarySummary();
        }

        private void AddPlayModeValidationField()
        {
            SerializedProperty property = _settingsObject.FindProperty(nameof(ScenarioEngineSettings.PlayModeValidation));
            EnumField field = new EnumField("Play Mode Validation", ScenarioEngineSettings.instance.PlayModeValidation);
            field.BindProperty(property);
            field.TrackPropertyValue(property, _ => ScenarioEngineSettings.instance.Save());
            _content.Add(field);
        }

        private void BuildVoiceLibrarySummary()
        {
            AddHeading(_content, "Voice");
            VoiceLibrary library = ScenarioVoiceFacts.LoadProjectLibrary();
            if (library == null)
            {
                AddNote(_content, "The scenario database has no voice library. Create one with Assets > Create > Scenario Engine > Voice Library and assign it to the database's Voices field.");
                return;
            }

            ObjectField libraryField = new ObjectField("Voice Library") { objectType = typeof(VoiceLibrary), value = library };
            libraryField.SetEnabled(false);
            _content.Add(libraryField);
            AddReadOnlyText("Voice Folder", library.VoiceFolder);
            AddReadOnlyText("Autovoicing", library.AutoVoicing ? "On" : "Off");
            AddReadOnlyText("Clips Come From A Game Loader", library.ClipsLoadedByGame ? "Yes" : "No");
            _content.Add(new Button(() =>
            {
                Selection.activeObject = library;
                EditorGUIUtility.PingObject(library);
            }) { text = "Select Voice Library" });
        }

        private void AddReadOnlyText(string label, string value)
        {
            TextField field = new TextField(label) { value = value ?? string.Empty, isReadOnly = true };
            field.SetEnabled(false);
            _content.Add(field);
        }

        private void AddPathField(string propertyName, string label, Func<string, string> describeProblem)
        {
            SerializedProperty property = _settingsObject.FindProperty(propertyName);
            TextField field = new TextField(label) { isDelayed = true };
            field.BindProperty(property);
            Label problem = new Label();
            problem.style.color = ProblemColor;
            problem.style.marginLeft = 4f;
            problem.style.marginBottom = 6f;
            ShowPathProblem(problem, describeProblem(property.stringValue));
            field.TrackPropertyValue(property, changed =>
            {
                ScenarioEngineSettings.instance.Save();
                ShowPathProblem(problem, describeProblem(changed.stringValue));
            });
            _content.Add(field);
            _content.Add(problem);
        }

        private static void ShowPathProblem(Label label, string problem)
        {
            label.text = problem ?? string.Empty;
            label.style.display = problem == null ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private static string DescribeFolderProblem(string path) => DescribePathProblem(path, true);

        private static string DescribeAssetProblem(string path) => DescribePathProblem(path, false);

        private static string DescribeRunnerPrefabProblem(string path)
        {
            ScenarioPreviewSceneGenerator.TryLoadRunnerPrefab(path, out _, out string problem);
            return problem;
        }

        private static string DescribePanelSettingsProblem(string path)
        {
            ScenarioPreviewSceneGenerator.TryLoadPanelSettings(path, out _, out string problem);
            return problem;
        }

        private static string DescribePathProblem(string path, bool isFolder)
        {
            if (string.IsNullOrWhiteSpace(path)) return "The path is empty.";
            if (!path.StartsWith("Assets/", StringComparison.Ordinal)) return "The path must start with Assets/.";
            if (isFolder) return AssetDatabase.IsValidFolder(path) ? null : "No folder at this path.";
            return AssetDatabase.LoadMainAssetAtPath(path) == null ? "No asset at this path." : null;
        }

        private void CreateCharactersAsset()
        {
            string path = ScenarioEngineSettings.instance.CharactersAssetPath;
            if (DescribePathProblem(path, false) != "No asset at this path.")
            {
                Debug.LogError($"[ScenarioEngineConfigWindow] Can't create the characters asset at '{path}'. Set a path under Assets/ first.");
                return;
            }

            string folder = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(folder) && !AssetDatabase.IsValidFolder(folder)) Directory.CreateDirectory(folder);
            AssetDatabase.Refresh();
            AssetDatabase.CreateAsset(CreateInstance<CharacterCast>(), path);
            AssetDatabase.SaveAssets();
            ShowSection(CharactersSection);
        }

        private void BuildCharactersSection()
        {
            CharacterCast cast = ScenarioCharacterCatalog.LoadCast();
            if (cast == null)
            {
                AddNote(_content, $"No characters asset at '{ScenarioEngineSettings.instance.CharactersAssetPath}'. " +
                                  "Create one, or set its path in General.");
                _content.Add(new Button(CreateCharactersAsset) { text = "Create Characters Asset" });
                return;
            }

            _castObject = new SerializedObject(cast);
            _problemList = new VisualElement();
            _content.Add(_problemList);
            AddHeading(_content, "Characters");
            _content.Add(BuildCharacterEditor());
            AddHeading(_content, "Defaults");
            AddNote(_content, "Every character uses these unless its own settings override them.");
            _content.Add(BoundField("_defaults", "Defaults"));
            AddHeading(_content, "Stage Slots");
            AddNote(_content, "Positions @char can name with at:. The scene's Character Stage needs a Transform for each.");
            _content.Add(BoundField("_stageSlots", "Stage Slots"));
            _content.TrackSerializedObjectValue(_castObject, _ => RefreshCharacters());
            RefreshCharacters();
        }

        private VisualElement BuildCharacterEditor()
        {
            VisualElement row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.minHeight = 280f;

            VisualElement listColumn = new VisualElement();
            listColumn.style.width = 260f;
            listColumn.style.marginRight = 10f;
            ToolbarSearchField search = new ToolbarSearchField { value = _characterSearch };
            search.style.width = StyleKeyword.Auto;
            search.RegisterValueChangedCallback(evt =>
            {
                _characterSearch = evt.newValue;
                RefreshCharacters();
            });
            listColumn.Add(search);
            _characterList = new ListView(_visibleCharacters, 20f, () => new Label(), BindCharacterRow)
            {
                selectionType = SelectionType.Single
            };
            _characterList.style.flexGrow = 1f;
            _characterList.style.minHeight = 200f;
            _characterList.selectionChanged += _ => SelectCharacter(_characterList.selectedIndex);
            listColumn.Add(_characterList);
            VisualElement buttons = new VisualElement();
            buttons.style.flexDirection = FlexDirection.Row;
            buttons.Add(new Button(AddCharacter) { text = "Add" });
            buttons.Add(new Button(DuplicateCharacter) { text = "Duplicate" });
            buttons.Add(new Button(RemoveCharacter) { text = "Remove" });
            listColumn.Add(buttons);

            _characterDetails = new VisualElement();
            _characterDetails.style.flexGrow = 1f;
            row.Add(listColumn);
            row.Add(_characterDetails);
            return row;
        }

        private void BindCharacterRow(VisualElement element, int row)
        {
            int index = _visibleCharacters[row];
            SerializedProperty character = CharacterProperty(index);
            string id = character.FindPropertyRelative("_id").stringValue;
            string displayName = character.FindPropertyRelative("_displayName").stringValue;
            GameObject lookPrefab = character.FindPropertyRelative("_lookPrefab").objectReferenceValue as GameObject;
            string kind = DescribeLookKind(lookPrefab);
            bool hasProblem = _castProblems.Exists(problem => problem.CommandIndex == index);
            Label label = (Label)element;
            label.text = $"{(hasProblem ? "! " : string.Empty)}{(string.IsNullOrEmpty(id) ? "(no ID)" : id)}  {displayName}{kind}";
            label.style.color = hasProblem ? ProblemColor : StyleKeyword.Null;
        }

        private static string DescribeLookKind(GameObject lookPrefab)
        {
            if (lookPrefab == null) return string.Empty;
            return lookPrefab.TryGetComponent(out CharacterLook look) ? $"  [{look.KindLabel}]" : "  [no look]";
        }

        private void RefreshCharacters()
        {
            if (_castObject == null || _castObject.targetObject == null) return;
            _castObject.Update();
            _castProblems.Clear();
            ScenarioCastFacts.Collect((CharacterCast)_castObject.targetObject, ScenarioEngineSettings.instance.CharactersAssetPath,
                _castProblems);
            ShowProblems();

            _visibleCharacters.Clear();
            SerializedProperty characters = _castObject.FindProperty("_characters");
            for (int index = 0; index < characters.arraySize; index++)
            {
                if (MatchesSearch(characters.GetArrayElementAtIndex(index))) _visibleCharacters.Add(index);
            }

            _characterList.RefreshItems();
            int row = _visibleCharacters.IndexOf(_selectedCharacter);
            if (row >= 0) _characterList.SetSelectionWithoutNotify(new[] { row });
            else _characterList.ClearSelection();
            ShowCharacterDetails(row >= 0 ? _selectedCharacter : -1);
        }

        private bool MatchesSearch(SerializedProperty character)
        {
            if (string.IsNullOrWhiteSpace(_characterSearch)) return true;
            string needle = _characterSearch.Trim();
            return character.FindPropertyRelative("_id").stringValue.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   character.FindPropertyRelative("_displayName").stringValue.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void ShowProblems()
        {
            _problemList.Clear();
            foreach (ScenarioDiagnostic problem in _castProblems)
            {
                Label label = new Label($"{problem.Code}: {problem.Message}");
                label.style.color = ProblemColor;
                label.style.whiteSpace = WhiteSpace.Normal;
                _problemList.Add(label);
            }
        }

        private void SelectCharacter(int row)
        {
            _selectedCharacter = row >= 0 && row < _visibleCharacters.Count ? _visibleCharacters[row] : -1;
            ShowCharacterDetails(_selectedCharacter);
        }

        private void ShowCharacterDetails(int index)
        {
            if (index == _shownCharacter && _characterDetails.childCount > 0)
            {
                UpdateDetailsVisibility();
                return;
            }

            _shownCharacter = index;
            _characterDetails.Clear();
            _characterDetails.Unbind();
            if (index < 0 || index >= _castObject.FindProperty("_characters").arraySize)
            {
                AddNote(_characterDetails, "Select a character to edit it.");
                return;
            }

            string path = $"_characters.Array.data[{index}]";
            _characterDetails.Add(BoundField(path + "._id", "ID"));
            _characterDetails.Add(BoundField(path + "._displayName", "Display Name"));
            _characterDetails.Add(BoundField(path + "._overridesSpeakerStyle", "Own Speaker Style"));
            _characterDetails.Add(BoundField(path + "._speakerStyle", "Speaker Style", "speaker-style"));
            _characterDetails.Add(BoundField(path + "._overridesSpeakerColor", "Own Speaker Color"));
            _characterDetails.Add(BoundField(path + "._speakerColor", "Speaker Color", "speaker-color"));
            _characterDetails.Add(BoundField(path + "._avatar", "Avatar"));
            Image avatarPreview = new Image { name = "avatar-preview", scaleMode = ScaleMode.ScaleToFit };
            avatarPreview.style.width = 64f;
            avatarPreview.style.height = 64f;
            avatarPreview.style.alignSelf = Align.FlexEnd;
            _characterDetails.Add(avatarPreview);
            _characterDetails.Add(BoundField(path + "._lookPrefab", "Look Prefab"));
            _characterDetails.Add(BoundField(path + "._poseIds", "Pose IDs"));
            Label lookSummary = new Label { name = "look-summary" };
            lookSummary.style.whiteSpace = WhiteSpace.Normal;
            lookSummary.style.marginLeft = 4f;
            _characterDetails.Add(lookSummary);
            UpdateDetailsVisibility();
        }

        private void UpdateDetailsVisibility()
        {
            if (_shownCharacter < 0) return;
            SerializedProperty character = CharacterProperty(_shownCharacter);
            SetShown("speaker-style", character.FindPropertyRelative("_overridesSpeakerStyle").boolValue);
            SetShown("speaker-color", character.FindPropertyRelative("_overridesSpeakerColor").boolValue);
            Image avatarPreview = _characterDetails.Q<Image>("avatar-preview");
            Sprite avatar = character.FindPropertyRelative("_avatar").objectReferenceValue as Sprite;
            avatarPreview.sprite = avatar;
            avatarPreview.style.display = avatar == null ? DisplayStyle.None : DisplayStyle.Flex;
            _characterDetails.Q<Label>("look-summary").text = DescribeLook(_shownCharacter);
        }

        private string DescribeLook(int index)
        {
            CharacterCast cast = (CharacterCast)_castObject.targetObject;
            if (index >= cast.Characters.Count || cast.Characters[index] == null) return string.Empty;
            CharacterRecord record = cast.Characters[index];
            if (record.LookPrefab == null) return "No look prefab: this character only speaks.";
            List<string> problems = ScenarioCastFacts.DescribeLookProblems(record, out CharacterLook look);
            if (look == null) return problems.Count > 0 ? problems[0] : string.Empty;
            string poses = look.PoseNames == null || look.PoseNames.Count == 0 ? "none" : string.Join(", ", look.PoseNames);
            string summary = $"Kind: {look.KindLabel}. Poses: {poses}.";
            return problems.Count == 0 ? summary : summary + "\n" + string.Join("\n", problems);
        }

        private void SetShown(string fieldName, bool shown)
        {
            VisualElement field = _characterDetails.Q(fieldName);
            if (field != null) field.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void AddCharacter()
        {
            SerializedProperty characters = _castObject.FindProperty("_characters");
            int index = characters.arraySize;
            characters.InsertArrayElementAtIndex(index);
            SerializedProperty character = characters.GetArrayElementAtIndex(index);
            character.FindPropertyRelative("_id").stringValue = UnusedId("NEW");
            character.FindPropertyRelative("_displayName").stringValue = string.Empty;
            character.FindPropertyRelative("_overridesSpeakerStyle").boolValue = false;
            character.FindPropertyRelative("_overridesSpeakerColor").boolValue = false;
            character.FindPropertyRelative("_avatar").objectReferenceValue = null;
            character.FindPropertyRelative("_lookPrefab").objectReferenceValue = null;
            character.FindPropertyRelative("_poseIds").arraySize = 0;
            ApplyAndSelect(index);
        }

        private void DuplicateCharacter()
        {
            if (_selectedCharacter < 0) return;
            SerializedProperty characters = _castObject.FindProperty("_characters");
            characters.InsertArrayElementAtIndex(_selectedCharacter);
            int index = _selectedCharacter + 1;
            SerializedProperty id = characters.GetArrayElementAtIndex(index).FindPropertyRelative("_id");
            id.stringValue = UnusedId(id.stringValue);
            ApplyAndSelect(index);
        }

        private void RemoveCharacter()
        {
            if (_selectedCharacter < 0) return;
            SerializedProperty characters = _castObject.FindProperty("_characters");
            characters.DeleteArrayElementAtIndex(_selectedCharacter);
            ApplyAndSelect(Mathf.Min(_selectedCharacter, characters.arraySize - 1));
        }

        private void ApplyAndSelect(int index)
        {
            _castObject.ApplyModifiedProperties();
            _selectedCharacter = index;
            _shownCharacter = -2;
            _characterSearch = string.Empty;
            RefreshCharacters();
        }

        private string UnusedId(string baseId)
        {
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            SerializedProperty characters = _castObject.FindProperty("_characters");
            for (int index = 0; index < characters.arraySize; index++)
                used.Add(characters.GetArrayElementAtIndex(index).FindPropertyRelative("_id").stringValue);
            string stem = string.IsNullOrWhiteSpace(baseId) ? "NEW" : baseId;
            string candidate = stem;
            int number = 2;
            while (used.Contains(candidate))
            {
                candidate = stem + number;
                number++;
            }

            return candidate;
        }

        private SerializedProperty CharacterProperty(int index) =>
            _castObject.FindProperty("_characters").GetArrayElementAtIndex(index);

        private PropertyField BoundField(string propertyPath, string label, string name = null)
        {
            PropertyField field = new PropertyField(_castObject.FindProperty(propertyPath), label);
            if (name != null) field.name = name;
            field.Bind(_castObject);
            return field;
        }

        private static void AddHeading(VisualElement parent, string text)
        {
            Label heading = new Label(text);
            heading.style.unityFontStyleAndWeight = FontStyle.Bold;
            heading.style.fontSize = 14f;
            heading.style.marginTop = 10f;
            heading.style.marginBottom = 4f;
            parent.Add(heading);
        }

        private static void AddNote(VisualElement parent, string text)
        {
            Label note = new Label(text);
            note.style.whiteSpace = WhiteSpace.Normal;
            note.style.opacity = 0.75f;
            note.style.marginBottom = 4f;
            parent.Add(note);
        }
    }
}