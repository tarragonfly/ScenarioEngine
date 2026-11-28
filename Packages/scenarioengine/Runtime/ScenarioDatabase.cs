using System.Collections.Generic;
using ScenarioEngine.Inspector;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace ScenarioEngine
{
[CreateAssetMenu(fileName = "ScenarioDatabase", menuName = "Scenario Engine/ScenarioDatabase")]
public class ScenarioDatabase : ScriptableObject
{
    [SerializeField, Tooltip("Stable identity used to reject saves created against another scenario catalog.")]
    private string _databaseIdentity = "ScenarioDatabase";

    public string DatabaseIdentity => string.Equals(_databaseIdentity, "ScenarioDatabase", System.StringComparison.Ordinal)
        ? name
        : _databaseIdentity;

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

    /// <summary>Type of a variable that scenarios introduce without a preset entry, or null when it is not listed.</summary>
    public VariableType? GetInferredVariableType(string key) => InferredVariable.FindType(InferredVariables, key);
    private readonly Dictionary<string, string> _parsedTextSourceHashes = new();

    // Unified lookup (checks both dictionaries).

    /// <summary>Returns the scenario matching <paramref name="id"/> from either dictionary, or null.</summary>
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

    // Typed getters.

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

    // Error reporting.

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
            return ScenarioContentHash.Calculate(JsonUtility.ToJson(scenario));
        }

        if (TextScenarios.TryGetValue(id, out TextAsset textAsset))
        {
            TextScenario parsed = GetCachedTextScenario(id, textAsset, null);
            if (parsed == null || parsed.Commands == null) return null;

            System.Text.StringBuilder canonicalContent = new System.Text.StringBuilder(id);
            for (int commandIndex = 0; commandIndex < parsed.Commands.Count; commandIndex++)
            {
                CommandBase command = parsed.Commands[commandIndex];
                if (command == null) return null;
                canonicalContent.Append('\n').Append(command.GetType().FullName).Append(':')
                    .Append(JsonUtility.ToJson(command));
            }
            return ScenarioContentHash.Calculate(canonicalContent.ToString());
        }

        return null;
    }

    private TextScenario GetCachedTextScenario(string id, TextAsset textAsset, CommandBase callingCommand)
    {
        string sourceHash = ScenarioContentHash.Calculate(textAsset.text);
        if (_parsedTextScenarios.TryGetValue(id, out TextScenario parsed))
        {
            if (_parsedTextSourceHashes.TryGetValue(id, out string cachedSourceHash) &&
                string.Equals(sourceHash, cachedSourceHash, System.StringComparison.Ordinal))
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

/// <summary>A variable introduced by scenario assignments rather than the blackboard preset.</summary>
[System.Serializable]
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
            if (variable != null && string.Equals(variable.Key, key, System.StringComparison.Ordinal)) return variable.Type;
        }
        return null;
    }
}
}