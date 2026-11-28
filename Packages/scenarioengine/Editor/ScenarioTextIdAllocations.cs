using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;

namespace ScenarioEngine.Editor
{
    /// <summary>Reserves numeric text IDs durably before source or asset commands receive them.</summary>
    internal sealed class ScenarioTextIdAllocations
    {
        internal const string DefaultPath = "ProjectSettings/ScenarioTextIdAllocations.json";
        private static ScenarioTextIdAllocations s_current = new ScenarioTextIdAllocations(DefaultPath);

        internal static ScenarioTextIdAllocations Current => s_current;
        private readonly string _path;
        private readonly ScenarioTextFileStore _files;

        /// <summary>Puts another store in place of Current, for tests, and returns the one it replaced.</summary>
        internal static ScenarioTextIdAllocations Replace(ScenarioTextIdAllocations replacement)
        {
            ScenarioTextIdAllocations previous = s_current;
            s_current = replacement;
            return previous;
        }

        internal ScenarioTextIdAllocations(string path, ScenarioTextFileStore files = null)
        {
            _path = path;
            _files = files ?? new ScenarioTextFileStore();
        }

        internal long Reserve(string assetGuid, IReadOnlyList<CommandBase> commands, int count)
        {
            long highest = 0;
            foreach (ScenarioTextId item in ScenarioTextIds.GetLocations(commands))
            {
                string id = ScenarioTextIds.GetStableId(commands, item);
                if (long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out long number))
                    highest = Math.Max(highest, number);
            }
            if (highest == 0 && count == 0) return 0;
            if (string.IsNullOrWhiteSpace(assetGuid))
                throw new IOException("Save the scenario asset before allocating permanent text IDs.");

            AllocationFile file;
            try
            {
                file = _files.FileExists(_path)
                    ? JsonConvert.DeserializeObject<AllocationFile>(_files.ReadText(_path)) : new AllocationFile();
                if (file == null || file.Version != 1 || file.HighestIds == null)
                    throw new IOException("Invalid text ID allocation record.");
                foreach (KeyValuePair<string, long> entry in file.HighestIds)
                    if (string.IsNullOrWhiteSpace(entry.Key) || entry.Value < 0)
                        throw new IOException("Invalid scenario or number in the text ID allocation record.");
            }
            catch (Exception exception)
            {
                throw new IOException("Cannot read " + _path + ". Restore its version-controlled record before assigning IDs. " + exception.Message, exception);
            }

            file.HighestIds.TryGetValue(assetGuid, out long previous);
            highest = Math.Max(highest, previous);
            long reserved = checked(highest + count);
            if (reserved != previous)
            {
                file.HighestIds[assetGuid] = reserved;
                // Never undo this write: unused reservations are safe; reusing an issued number is not.
                _files.WriteTextAtomic(_path, JsonConvert.SerializeObject(file, Formatting.Indented));
            }
            return highest;
        }

        private sealed class AllocationFile
        {
            [JsonProperty(Required = Required.Always)]
            public int Version = 1;
            [JsonProperty(Required = Required.Always)]
            public SortedDictionary<string, long> HighestIds = new SortedDictionary<string, long>(StringComparer.Ordinal);
        }
    }
}