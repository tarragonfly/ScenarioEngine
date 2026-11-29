using System;
using System.Collections.Generic;
using ScenarioEngine.Inspector;
using UnityEngine;
using Object = UnityEngine.Object;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace ScenarioEngine
{
[CreateAssetMenu(fileName = "ScenarioDatabase", menuName = "Scenario Engine/ScenarioDatabase")]
public class ScenarioDatabase : ScriptableObject
{
    private const string OldDefaultDatabaseIdentity = "ScenarioDatabase";

    [SerializeField, ReadOnly, Tooltip("Random ID written once when the database is created. Restore rejects saves made with another database.")]
    private string _databaseIdentity;

    public string DatabaseIdentity => _databaseIdentity;

    [SerializeField, ReadOnly, Tooltip("Scenario IDs changed by the rename tool, oldest first. Restore follows them to find a saved scenario under its new ID.")]
    private List<RenamedScenario> _renamedScenarios = new();

    public IReadOnlyList<RenamedScenario> RenamedScenarios => _renamedScenarios;

    [NonSerialized] private string _identityBeforeReset;
    [NonSerialized] private List<RenamedScenario> _renamesBeforeReset = new();

    [Header("SoScenario Assets")]
    [InfoBox("Automatically populated by the ScenarioDatabaseUpdater.")]
    [SerializeField, ReadOnly]
    private Dictionary<string, SoScenario> _soScenarios = new();

    [Header("Text Scenario Assets")]
    [SerializeField, ReadOnly]
    private Dictionary<string, TextAsset> _textScenarios = new();

    public Dictionary<string, SoScenario> SoScenarios => _soScenarios;
    public Dictionary<string, TextAsset> TextScenarios => _textScenarios;

    [ReadOnly]
    [Header("Inferred Variables")]
    [Tooltip("Variables that scenarios introduce by assigning them, with the type inferred from those assignments. Preset variables are not listed.")]
    public List<InferredVariable> InferredVariables = new();

    [ReadOnly]
    [Header("Characters")]
    [Tooltip("The characters asset from Scenario Engine's configuration. Dialogue speakers and @char look characters up here.")]
    public CharacterCast Characters;

    private readonly Dictionary<string, TextScenario> _parsedTextScenarios = new();

    public VariableType? GetInferredVariableType(string key) => InferredVariable.FindType(InferredVariables, key);
    private readonly Dictionary<string, string> _parsedTextSourceHashes = new();

    public IScenario GetScenario(string id)
    {
        if (SoScenarios.ContainsKey(id)) return GetSoScenario(id);
        if (TextScenarios.TryGetValue(id, out TextAsset ta)) return GetCachedTextScenario(id, ta, null);
        Debug.LogError($"[Sequencer] Scenario ID '{id}' not found in the database!", this);
        return null;
    }

    public IScenario GetScenario(string id, CommandBase callingCommand)
    {
        if (SoScenarios.ContainsKey(id)) return GetSoScenario(id, callingCommand);
        if (TextScenarios.TryGetValue(id, out TextAsset ta)) return GetCachedTextScenario(id, ta, callingCommand);
        ReportMissingId(id, callingCommand);
        return null;
    }

    public SoScenario GetSoScenario(string id, CommandBase callingCommand = null)
    {
        if (SoScenarios.TryGetValue(id, out SoScenario scenario))
        {
            ScenarioTextIds.Apply(scenario.Commands);
            if (ScenarioTextIds.Validate(scenario.Commands, out string error)) return scenario;
            ReportScenarioLoadFailure(id, null, callingCommand, error);
            return null;
        }
        if (callingCommand != null) ReportMissingId(id, callingCommand);
        else Debug.LogError($"[Sequencer] SoScenario ID '{id}' not found in the database!", this);
        return null;
    }

    public TextScenario GetTextScenario(string id, CommandBase callingCommand = null)
    {
        if (TextScenarios.TryGetValue(id, out TextAsset ta)) return GetCachedTextScenario(id, ta, callingCommand);
        if (callingCommand != null) ReportMissingId(id, callingCommand);
        else Debug.LogError($"[Sequencer] TextScenario ID '{id}' not found in the database!", this);
        return null;
    }

    public TextScenario GetTextScenario(TextAsset asset, CommandBase callingCommand = null)
    {
        foreach (KeyValuePair<string, TextAsset> entry in TextScenarios)
            if (entry.Value == asset && asset != null) return GetCachedTextScenario(entry.Key, asset, callingCommand);
        return ReportScenarioLoadFailure(asset == null ? "(null)" : asset.name, asset, callingCommand,
            "Referenced TextAsset is not registered in the scenario catalog.");
    }

    private void ReportMissingId(string id, CommandBase callingCommand)
    {
        string commandType  = callingCommand.GetType().Name;
        int    commandIndex = callingCommand.CommandIndex;
        string scenarioId   = callingCommand.OwnerScenario?.ScenarioId ?? callingCommand.OwnerScenarioId;
        string scenarioName = callingCommand.OwnerScenario is SoScenario so2
            ? so2.name
            : callingCommand.OwnerScenario?.ScenarioId ?? "(unknown asset)";

        string message = $"[Sequencer] Scenario ID '{id}' not found in the database!\n" +
                         $"  Source scenario : '{scenarioName}' (ID: '{scenarioId}')\n" +
                         $"  Command         : [{commandIndex}] {commandType}";

        Object context = callingCommand.OwnerScenario is SoScenario soCtx ? soCtx : (Object)this;
        Debug.LogError(message, context);
        callingCommand.MarkFailed($"Scenario ID '{id}' not found! (Command [{commandIndex}] {commandType} in '{scenarioName}')", id);

#if UNITY_EDITOR
        if (callingCommand.OwnerScenario is SoScenario soSel)
        {
            Selection.activeObject = soSel;
            EditorUtility.SetDirty(soSel);
            EditorApplication.delayCall += () => { UnityEditorInternal.InternalEditorUtility.RepaintAllViews(); };
        }
#endif
    }

    public bool ContainsScenario(string id) => SoScenarios.ContainsKey(id) || TextScenarios.ContainsKey(id);

    public string FindRenamedId(string scenarioId)
    {
        string id = scenarioId;
        HashSet<string> followed = new HashSet<string>(StringComparer.Ordinal);
        while (!string.IsNullOrEmpty(id) && !ContainsScenario(id) && followed.Add(id))
        {
            RenamedScenario rename = _renamedScenarios.FindLast(entry => entry != null && entry.OldId == id);
            if (rename == null) break;
            id = rename.NewId;
        }

        return id;
    }

    internal void RecordRename(string oldId, string newId)
    {
        _renamedScenarios.RemoveAll(entry => entry == null || entry.OldId == newId);
        _renamedScenarios.Add(new RenamedScenario { OldId = oldId, NewId = newId });
        KeepValuesForReset();
    }

    internal List<RenamedScenario> RemoveRenamesOfReusedIds()
    {
        List<RenamedScenario> reused = _renamedScenarios.FindAll(entry => entry != null && ContainsScenario(entry.OldId));
        if (reused.Count == 0) return reused;
        _renamedScenarios.RemoveAll(reused.Contains);
        KeepValuesForReset();
        return reused;
    }

    internal bool AssignRandomIdentityIfMissing()
    {
        if (!string.IsNullOrEmpty(_databaseIdentity) &&
            !string.Equals(_databaseIdentity, OldDefaultDatabaseIdentity, StringComparison.Ordinal)) return false;
        _databaseIdentity = NewDatabaseIdentity();
        KeepValuesForReset();
        return true;
    }

    private void OnEnable() => KeepValuesForReset();

    private void Reset()
    {
        _databaseIdentity = string.IsNullOrEmpty(_identityBeforeReset) ? NewDatabaseIdentity() : _identityBeforeReset;
        _renamedScenarios = new List<RenamedScenario>(_renamesBeforeReset);
        KeepValuesForReset();
    }

    private void KeepValuesForReset()
    {
        _identityBeforeReset = _databaseIdentity;
        _renamesBeforeReset = new List<RenamedScenario>(_renamedScenarios ?? new List<RenamedScenario>());
    }

    private static string NewDatabaseIdentity() => Guid.NewGuid().ToString("N");

    public void ClearParsedTextCache()
    {
        _parsedTextScenarios.Clear();
        _parsedTextSourceHashes.Clear();
    }

    public string GetContentHash(string id)
    {
        if (SoScenarios.TryGetValue(id, out SoScenario scenario))
        {
            ScenarioTextIds.Apply(scenario.Commands);
            if (!ScenarioTextIds.Validate(scenario.Commands, out _)) return null;
            return ScenarioContentHash.CalculateForCommands(id, scenario.Commands);
        }

        if (TextScenarios.TryGetValue(id, out TextAsset textAsset))
        {
            TextScenario parsed = GetCachedTextScenario(id, textAsset, null);
            if (parsed == null || parsed.Commands == null || parsed.Commands.Contains(null)) return null;
            return ScenarioContentHash.CalculateForCommands(id, parsed.Commands);
        }

        return null;
    }

    private TextScenario GetCachedTextScenario(string id, TextAsset textAsset, CommandBase callingCommand)
    {
        string sourceHash = ScenarioContentHash.Calculate(textAsset.text);
        if (_parsedTextScenarios.TryGetValue(id, out TextScenario parsed))
        {
            if (_parsedTextSourceHashes.TryGetValue(id, out string cachedSourceHash) &&
                string.Equals(sourceHash, cachedSourceHash, StringComparison.Ordinal))
                return parsed;

            _parsedTextScenarios.Remove(id);
            _parsedTextSourceHashes.Remove(id);
        }

        parsed = ScenarioTextParser.Parse(textAsset.text, id, textAsset);
        if (parsed == null)
        {
            string message = $"Text scenario '{id}' contains parse errors and cannot be loaded.";
            Debug.LogError($"[ScenarioDatabase] {message}", textAsset);
            if (callingCommand != null) callingCommand.MarkFailed(message, id);
            return null;
        }

        if (!ScenarioTextIds.Validate(parsed.Commands, out string identityError))
            return ReportScenarioLoadFailure(id, textAsset, callingCommand, identityError);

        _parsedTextScenarios.Add(id, parsed);
        _parsedTextSourceHashes.Add(id, sourceHash);
        return parsed;
    }

    private TextScenario ReportScenarioLoadFailure(string id, TextAsset asset, CommandBase command, string error)
    {
        _parsedTextScenarios.Remove(id);
        _parsedTextSourceHashes.Remove(id);
        Debug.LogError($"[ScenarioDatabase] {id}: {error}", asset);
        if (command != null) command.MarkFailed(error, id);
        return null;
    }
}

[Serializable]
public class RenamedScenario
{
    public string OldId;
    public string NewId;
}

[Serializable]
public class InferredVariable
{
    public string Key;
    public VariableType Type;

    public static VariableType? FindType(IReadOnlyList<InferredVariable> variables, string key)
    {
        if (variables == null || string.IsNullOrEmpty(key)) return null;
        for (int index = 0; index < variables.Count; index++)
        {
            InferredVariable variable = variables[index];
            if (variable != null && string.Equals(variable.Key, key, StringComparison.Ordinal)) return variable.Type;
        }
        return null;
    }
}
}