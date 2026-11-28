using System;
using System.Collections.Generic;
using ScenarioEngine.Inspector;
using UnityEngine;

using static ScenarioEngine.ScenarioCheck;

namespace ScenarioEngine
{
/// <summary>A declared scenario variable and its default value stored in a <see cref="ScenarioBlackboardPreset"/>.</summary>
[Serializable]
public class BlackboardPresetEntry
{
    [Row("Row", Width = 0.38f, LabelWidth = 30)]
    [Tooltip("The blackboard variable key.")]
    public string Key;

    [Row("Row", Width = 0.22f), HideLabel]
    [Tooltip("The type of value to store.")]
    public VariableType Type = VariableType.Bool;

    [Row("Row"), HideLabel]
    [ShowIf(nameof(Type), VariableType.Bool)]
    public bool BoolValue;

    [Row("Row"), HideLabel]
    [ShowIf(nameof(Type), VariableType.Int)]
    public int IntValue;

    [Row("Row"), HideLabel]
    [ShowIf(nameof(Type), VariableType.Float)]
    public float FloatValue;

    [Row("Row"), HideLabel]
    [ShowIf(nameof(Type), VariableType.String)]
    public string StringValue;

    [Tooltip("Optional grouping category shown in key dropdowns and the debug window registry. E.g. \"Quest\", \"Inventory\", \"Flags\".")]
    public string Category;

    [TextArea(1, 2)]
    [Tooltip("Optional description of what this variable controls. Shown as a tooltip in key dropdowns.")]
    public string Description;

    /// <summary>
    /// Returns the active field serialized as a string, matching what
    /// <see cref="ScenarioBlackboardPreset.ApplyTo"/> expects to parse.
    /// </summary>
    public string Value => Type switch
    {
        VariableType.Bool   => BoolValue ? "true" : "false",
        VariableType.Int    => IntValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
        VariableType.Float  => FloatValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
        VariableType.String => StringValue ?? string.Empty,
        _                   => string.Empty,
    };

    /// <summary>The default as a boxed bool, int, float or string, ready for the blackboard.</summary>
    public object TypedValue => Type switch
    {
        VariableType.Bool => BoolValue,
        VariableType.Int => IntValue,
        VariableType.Float => FloatValue,
        _ => StringValue ?? string.Empty,
    };
}

/// <summary>
/// ScriptableObject that defines the project-wide blackboard variable schema and defaults.
/// Wire one up on <see cref="ScenarioRunner"/> to pre-populate the blackboard
/// at the start of every play session, before any scenario runs.
/// A subsequent <see cref="ScenarioBlackboard.LoadFromJson"/> call will overwrite
/// individual keys with saved data, leaving unmodified keys at their preset defaults.
/// </summary>
[CreateAssetMenu(fileName = "NewBlackboardPreset", menuName = "Scenario Engine/Blackboard Preset")]
public class ScenarioBlackboardPreset : ScriptableObject
{
    [Header("Variable Schema And Defaults")]
    [InfoBox("This asset is the authoritative variable schema for scenario validation and completion. Values are written to the blackboard at session start; saved game data then overwrites individual keys.")]
#if UNITY_EDITOR
    [ErrorIf(nameof(HasEmptyOrDuplicateKeys), "One or more keys are empty or duplicated.")]
#endif
    public List<BlackboardPresetEntry> Entries = new List<BlackboardPresetEntry>();

    /// <summary>Writes all entries to <paramref name="blackboard"/>. Entries with null or whitespace keys are silently skipped.</summary>
    public void ApplyTo(ScenarioBlackboard blackboard)
    {
        if (blackboard == null || Entries == null) return;
        foreach (BlackboardPresetEntry entry in Entries)
        {
            if (!string.IsNullOrWhiteSpace(entry?.Key)) blackboard.Set(entry.Key, entry.TypedValue);
        }
    }

    public bool TryGetEntry(string key, out BlackboardPresetEntry entry)
{
    entry = null;
    if (Entries == null || string.IsNullOrWhiteSpace(key)) return false;
    for (int entryIndex = 0; entryIndex < Entries.Count; entryIndex++)
    {
        BlackboardPresetEntry candidate = Entries[entryIndex];
        if (candidate != null && string.Equals(candidate.Key, key, StringComparison.Ordinal))
        {
            entry = candidate;
            return true;
        }
    }

        return false;
    }

    /// <summary>Validates a preview override against this authoritative schema.</summary>
    /// <param name="getInferredType">Type of a variable that scenarios introduce without a preset entry; null when unknown.</param>
    public bool TryValidateOverride(ScenarioVariableOverride value, out string error,
        Func<string, VariableType?> getInferredType = null)
    {
        error = null;
        if (value == null) return Fail(out error, "Override is null.");
        if (string.IsNullOrWhiteSpace(value.Key)) return Fail(out error, "Override key is empty.");

        VariableType? expectedType = TryGetEntry(value.Key, out BlackboardPresetEntry entry)
            ? entry.Type
            : getInferredType?.Invoke(value.Key);
        if (expectedType == null) return Fail(out error, $"'{value.Key}' is not in the blackboard preset and no scenario sets it.");
        if (expectedType.Value != value.Type) return Fail(out error, $"'{value.Key}' expects {expectedType.Value}, not {value.Type}.");

        if (value.ApplyTo(new ScenarioBlackboard())) return true;
        error = $"'{value.Value}' is not a valid {value.Type} value for '{value.Key}'.";
        return false;
    }

    public bool TryValidateOverrides(IReadOnlyList<ScenarioVariableOverride> values, out string error,
        Func<string, VariableType?> getInferredType = null)
    {
        error = null;
        if (values == null) return true;
        HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
        for (int valueIndex = 0; valueIndex < values.Count; valueIndex++)
        {
            ScenarioVariableOverride value = values[valueIndex];
            if (!TryValidateOverride(value, out error, getInferredType)) return false;
            if (keys.Add(value.Key)) continue;
            error = $"Preview override '{value.Key}' is specified more than once.";
            return false;
        }

        return true;
    }

#if UNITY_EDITOR
    private bool HasEmptyOrDuplicateKeys()
    {
        if (Entries == null) return false;
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (BlackboardPresetEntry entry in Entries)
        {
            if (string.IsNullOrWhiteSpace(entry?.Key)) return true;
            if (!seen.Add(entry.Key)) return true;
        }
        return false;
    }
#endif
}
}