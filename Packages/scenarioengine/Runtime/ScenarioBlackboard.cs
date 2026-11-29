using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ScenarioEngine
{
public class ScenarioBlackboard
{
    private readonly Dictionary<string, object> _variables = new Dictionary<string, object>();
    private readonly HashSet<string> _writtenKeys = new HashSet<string>(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, object> Variables => _variables;

    public IReadOnlyCollection<string> WrittenKeys => _writtenKeys;

    public event Action<string, object, object> OnVariableChanged;

    public event Action OnCleared;

    public void SetBool(string key, bool value)   => Write(key, value, true);
    public void SetInt(string key, int value)     => Write(key, value, true);
    public void SetFloat(string key, float value) => Write(key, value, true);
    public void SetString(string key, string value) => Write(key, value, true);

    public void Set(string key, object value)
    {
        if (IsStorable(key, value)) Write(key, value, true);
    }

    public void SetDefault(string key, object value)
    {
        if (IsStorable(key, value)) Write(key, value, false);
    }

    private static bool IsStorable(string key, object value)
    {
        if (VariableTypes.Of(value) != null) return true;
        Debug.LogWarning($"[ScenarioBlackboard] Variable '{key}' cannot hold {value?.GetType().Name ?? "null"}; only bool, int, float and string are stored.");
        return false;
    }

    private void Write(string key, object value, bool countsAsWritten)
    {
        if (string.IsNullOrEmpty(key)) return;

        if (!VariableAssignment.IsValidKey(key))
            Debug.LogWarning($"[ScenarioBlackboard] Variable key '{key}' must start with a letter and use only letters, digits or '_'; .scn text cannot name it.");

        if (countsAsWritten) _writtenKeys.Add(key);
        else _writtenKeys.Remove(key);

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
        _writtenKeys.Remove(key);
        if (_variables.TryGetValue(key, out object oldValue) && _variables.Remove(key))
            InvokeVariableChanged(key, oldValue, null);
    }

    public void Clear()
    {
        _variables.Clear();
        _writtenKeys.Clear();
        ScenarioSubscribers.InvokeEach(OnCleared, subscriber => subscriber(), "ScenarioBlackboard", "Clear");
    }

    private void InvokeVariableChanged(string key, object oldValue, object newValue)
    {
        ScenarioSubscribers.InvokeEach(OnVariableChanged, subscriber => subscriber(key, oldValue, newValue), "ScenarioBlackboard", "Variable-change");
    }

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

            entries.Add(new BlackboardEntry
            {
                Key = kvp.Key,
                Type = VariableTypes.Name(type.Value),
                Value = JToken.FromObject(kvp.Value),
                Written = _writtenKeys.Contains(kvp.Key),
            });
        }

        return JsonConvert.SerializeObject(entries, Formatting.Indented);
    }

    public void LoadFromJson(string json)
    {
        if (string.IsNullOrEmpty(json)) return;

        if (!TryReadValues(json, out Dictionary<string, object> values, out HashSet<string> writtenKeys, out string error))
        {
            Debug.LogError($"[ScenarioBlackboard] Failed to load blackboard JSON: {error}");
            return;
        }

        LoadValues(values, writtenKeys);
    }

    public bool TryLoadFromJson(string json, bool replace, out string error)
    {
        if (!TryReadValues(json, out Dictionary<string, object> values, out HashSet<string> writtenKeys, out error)) return false;
        if (replace) Clear();
        LoadValues(values, writtenKeys);
        return true;
    }

    private void LoadValues(Dictionary<string, object> values, HashSet<string> writtenKeys)
    {
        foreach (KeyValuePair<string, object> pair in values)
        {
            bool written = writtenKeys.Contains(pair.Key);
            if (!written && _variables.ContainsKey(pair.Key)) continue;
            Write(pair.Key, pair.Value, written);
        }
    }

    public static bool IsValidJson(string json)
    {
        return TryReadValues(json, out _, out _, out _);
    }

    internal static bool TryReadValues(string json, out Dictionary<string, object> values, out HashSet<string> writtenKeys,
        out string error)
    {
        values = new Dictionary<string, object>(StringComparer.Ordinal);
        writtenKeys = new HashSet<string>(StringComparer.Ordinal);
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
                if (entry.Written) writtenKeys.Add(entry.Key);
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
        public bool Written { get; set; } = true;
    }
}
}
