using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ScenarioEngine
{
/// <summary>
/// A string-keyed variable store that holds primitive values (bool, int, float, string).
/// Always constructed empty. Call <see cref="LoadFromJson"/> to restore persisted state.
/// Use <see cref="ToJson"/> to capture state for save data.
///
/// Variable keys start with a letter, then use letters, digits or '_' so .scn text can
/// name them in conditions and assignments. Variables that scenarios introduce by assigning
/// them have no value until a scenario sets them; game code should read those with TryGet.
///
/// This class is NOT thread-safe. All access must occur on the main thread.
/// </summary>
public class ScenarioBlackboard
{
    private readonly Dictionary<string, object> _variables = new Dictionary<string, object>();

    /// <summary>Read-only view of all current variables, keyed by name.</summary>
    public IReadOnlyDictionary<string, object> Variables => _variables;

    /// <summary>
    /// Fired whenever a variable is set or removed. Args: key, oldValue, newValue.
    /// oldValue is null when the key did not previously exist.
    /// newValue is null when the variable was removed via <see cref="Remove"/>.
    /// Not fired during <see cref="Clear"/> -- use <see cref="OnCleared"/> for that.
    /// </summary>
    public event Action<string, object, object> OnVariableChanged;

    /// <summary>Fired when <see cref="Clear"/> is called and all variables are removed.</summary>
    public event Action OnCleared;

    public void SetBool(string key, bool value)   => Write(key, value);
    public void SetInt(string key, int value)     => Write(key, value);
    public void SetFloat(string key, float value) => Write(key, value);
    public void SetString(string key, string value) => Write(key, value);

    /// <summary>Writes a boxed bool, int, float or string. Anything else is refused with a warning, since a save could not hold it.</summary>
    public void Set(string key, object value)
    {
        if (VariableTypes.Of(value) == null)
        {
            Debug.LogWarning($"[ScenarioBlackboard] Variable '{key}' cannot hold {value?.GetType().Name ?? "null"}; only bool, int, float and string are stored.");
            return;
        }

        Write(key, value);
    }

    private void Write(string key, object value)
    {
        if (string.IsNullOrEmpty(key)) return;

        if (!VariableAssignment.IsValidKey(key))
            Debug.LogWarning($"[ScenarioBlackboard] Variable key '{key}' must start with a letter and use only letters, digits or '_'; .scn text cannot name it.");

        _variables.TryGetValue(key, out object oldValue);

        if (Equals(oldValue, value))
            return;

        _variables[key] = value;
        InvokeVariableChanged(key, oldValue, value);
    }

    public bool   GetBool(string key,   bool   defaultValue = false)  => TryGet(key, out bool   v) ? v : defaultValue;
    public int    GetInt(string key,    int    defaultValue = 0)      => TryGet(key, out int    v) ? v : defaultValue;
    public float  GetFloat(string key,  float  defaultValue = 0f)     => TryGet(key, out float  v) ? v : defaultValue;
    public string GetString(string key, string defaultValue = "")     => TryGet(key, out string v) ? v : defaultValue;

    /// <summary>
    /// Reads a variable only when it exists and holds a <typeparamref name="T"/> (bool, int, float or string).
    /// Use this from game code for variables a scenario may not have set yet.
    /// </summary>
    public bool TryGet<T>(string key, out T result)
    {
        if (_variables.TryGetValue(key, out object raw) && raw is T typed)
        {
            result = typed;
            return true;
        }

        result = default;
        return false;
    }

    public bool Has(string key) => _variables.ContainsKey(key);

    public void Remove(string key)
    {
        if (_variables.TryGetValue(key, out object oldValue) && _variables.Remove(key))
            InvokeVariableChanged(key, oldValue, null);
    }

    public void Clear()
    {
        _variables.Clear();
        ScenarioSubscribers.InvokeEach(OnCleared, subscriber => subscriber(), "ScenarioBlackboard", "Clear");
    }

    private void InvokeVariableChanged(string key, object oldValue, object newValue)
    {
        ScenarioSubscribers.InvokeEach(OnVariableChanged, subscriber => subscriber(key, oldValue, newValue), "ScenarioBlackboard", "Variable-change");
    }

    /// <summary>
    /// Serializes all variables to a JSON string suitable for save data.
    /// Each entry is stored as { "Key": "...", "Type": "bool|int|float|string", "Value": ... }.
    /// </summary>
    public string ToJson()
    {
        List<BlackboardEntry> entries = new List<BlackboardEntry>();
        foreach (KeyValuePair<string, object> kvp in _variables)
        {
            VariableType? type = VariableTypes.Of(kvp.Value);
            if (type == null)
            {
                Debug.LogWarning($"[ScenarioBlackboard] Variable '{kvp.Key}' has unsupported type {kvp.Value?.GetType().Name} and will be skipped during serialization.");
                continue;
            }

            entries.Add(new BlackboardEntry { Key = kvp.Key, Type = VariableTypes.Name(type.Value), Value = JToken.FromObject(kvp.Value) });
        }

        return JsonConvert.SerializeObject(entries, Formatting.Indented);
    }

    /// <summary>
    /// Deserializes variables from a JSON string produced by <see cref="ToJson"/>.
    /// Existing variables are NOT cleared first -- loaded values are merged in (overwriting conflicts).
    /// Call <see cref="Clear"/> before loading if you want a clean slate.
    /// </summary>
    public void LoadFromJson(string json)
    {
        if (string.IsNullOrEmpty(json)) return;

        if (!TryDeserialize(json, out Dictionary<string, object> values, out string error))
        {
            Debug.LogError($"[ScenarioBlackboard] Failed to load blackboard JSON: {error}");
            return;
        }

        foreach (KeyValuePair<string, object> pair in values) Write(pair.Key, pair.Value);
    }

    public bool TryLoadFromJson(string json, bool replace, out string error)
    {
        if (!TryDeserialize(json, out Dictionary<string, object> values, out error)) return false;
        if (replace) Clear();
        foreach (KeyValuePair<string, object> pair in values) Write(pair.Key, pair.Value);
        return true;
    }

    public static bool IsValidJson(string json)
    {
        return TryDeserialize(json, out _, out _);
    }

    private static bool TryDeserialize(string json, out Dictionary<string, object> values, out string error)
    {
        values = new Dictionary<string, object>(StringComparer.Ordinal);
        error = null;
        if (string.IsNullOrEmpty(json)) return true;

        List<BlackboardEntry> entries;
        try
        {
            entries = JsonConvert.DeserializeObject<List<BlackboardEntry>>(json);
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }

        if (entries == null)
        {
            error = "Blackboard JSON must contain an array.";
            return false;
        }

        for (int entryIndex = 0; entryIndex < entries.Count; entryIndex++)
        {
            BlackboardEntry entry = entries[entryIndex];
            if (entry == null || string.IsNullOrWhiteSpace(entry.Key) || entry.Value == null)
            {
                error = $"Blackboard entry {entryIndex} is null or missing a key/value.";
                return false;
            }

            if (values.ContainsKey(entry.Key))
            {
                error = $"Blackboard key '{entry.Key}' appears more than once.";
                return false;
            }

            try
            {
                object value;
                switch (entry.Type)
                {
                    case "bool" when entry.Value.Type == JTokenType.Boolean:
                        value = entry.Value.ToObject<bool>();
                        break;
                    case "int" when entry.Value.Type == JTokenType.Integer:
                        value = entry.Value.ToObject<int>();
                        break;
                    case "float" when entry.Value.Type == JTokenType.Float || entry.Value.Type == JTokenType.Integer:
                        value = entry.Value.ToObject<float>();
                        break;
                    case "string" when entry.Value.Type == JTokenType.String:
                        value = entry.Value.ToObject<string>();
                        break;
                    default:
                        error = $"Blackboard entry '{entry.Key}' has invalid type or value.";
                        return false;
                }

                values.Add(entry.Key, value);
            }
            catch (Exception exception)
            {
                error = $"Blackboard entry '{entry.Key}' could not be read: {exception.Message}";
                return false;
            }
        }

        return true;
    }

    private class BlackboardEntry
    {
        public string Key   { get; set; }
        public string Type  { get; set; }
        public JToken Value { get; set; }
    }
}
}