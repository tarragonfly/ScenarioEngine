using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    /// <summary>
    /// Machine-local recovery copy of one dirty text buffer. Stored under UserSettings,
    /// which is gitignored, so unsaved narrative never becomes project content.
    /// The baseline is kept as a hash only: a hash cannot reconstruct the old text, so
    /// recovery comparison must label the original baseline as unavailable.
    /// </summary>
    [Serializable]
    internal sealed class ScenarioRecoverySnapshot
    {
        public string AssetGuid;
        public string LastPath;
        public string BaselineHash;
        public string CurrentText;
        public string TimestampUtc;
        public string ScenarioId;

        public DateTime Timestamp
        {
            get
            {
                return DateTime.TryParse(TimestampUtc, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out DateTime value)
                    ? value
                    : DateTime.MinValue;
            }
        }
    }

    /// <summary>
    /// Reads and writes recovery snapshots by asset GUID, never by scenario ID, so an
    /// orphan snapshot cannot attach itself to a replacement asset that reused a name.
    /// Writes are transactional so an interrupted save never truncates the previous copy.
    /// </summary>
    internal class ScenarioRecoveryStore
    {
        public static string DefaultRootPath => Path.Combine("UserSettings", "ScenarioEngine", "Recovery");

        internal const string TempSuffix = ".tmp~";

        private readonly string _rootPath;

        public ScenarioRecoveryStore() : this(DefaultRootPath)
        {
        }

        public ScenarioRecoveryStore(string rootPath)
        {
            _rootPath = rootPath;
        }

        public string RootPath => _rootPath;

        public virtual void Save(ScenarioRecoverySnapshot snapshot)
        {
            if (snapshot == null || string.IsNullOrEmpty(snapshot.AssetGuid)) return;
            if (string.IsNullOrEmpty(snapshot.TimestampUtc))
                snapshot.TimestampUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            Directory.CreateDirectory(_rootPath);
            WriteTransactional(GetSnapshotPath(snapshot.AssetGuid), JsonUtility.ToJson(snapshot));
        }

        public virtual ScenarioRecoverySnapshot Load(string assetGuid)
        {
            if (string.IsNullOrEmpty(assetGuid)) return null;
            string path = GetSnapshotPath(assetGuid);
            if (!File.Exists(path) || IsTemporarySnapshot(path)) return null;
            try
            {
                return ReadSnapshot(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                Debug.LogError($"[ScenarioRecoveryStore] Could not open the recovery copy '{path}'. Keep the file and ask the project maintainer for help. Details: {exception.Message}");
                return null;
            }
        }

        public virtual List<ScenarioRecoverySnapshot> LoadAll()
        {
            List<ScenarioRecoverySnapshot> snapshots = new List<ScenarioRecoverySnapshot>();
            if (!Directory.Exists(_rootPath)) return snapshots;
            string[] files = Directory.GetFiles(_rootPath, "*", SearchOption.TopDirectoryOnly);
            for (int fileIndex = 0; fileIndex < files.Length; fileIndex++)
            {
                string path = files[fileIndex];
                if (IsTemporarySnapshot(path)) continue;
                if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    ScenarioRecoverySnapshot snapshot =
                        ReadSnapshot(File.ReadAllText(path));
                    if (snapshot != null && !string.IsNullOrEmpty(snapshot.AssetGuid)) snapshots.Add(snapshot);
                }
                catch (Exception exception)
                {
                    Debug.LogError(
                        $"[ScenarioRecoveryStore] Could not open the recovery copy '{path}'. Keep the file and ask the project maintainer for help. Details: {exception.Message}");
                }
            }

            snapshots.Sort(static (left, right) => DateTime.Compare(right.Timestamp, left.Timestamp));
            return snapshots;
        }

        public virtual void Remove(string assetGuid)
        {
            if (string.IsNullOrEmpty(assetGuid)) return;
            string path = GetSnapshotPath(assetGuid);
            if (File.Exists(path)) File.Delete(path);
        }

        private static ScenarioRecoverySnapshot ReadSnapshot(string json)
        {
            ScenarioRecoverySnapshot snapshot = JsonUtility.FromJson<ScenarioRecoverySnapshot>(json);
            JObject record = JObject.Parse(json);
            if (snapshot == null || (int?)record["IdentityVersion"] != 1 ||
                string.IsNullOrEmpty((string)record["StagedIdsJson"])) return snapshot;

            // Old recovery files can carry a complete ID map for their exact unsaved source.
            // Only that exact revision is convertible; stale proposals must not reassign IDs.
            JObject history = JObject.Parse((string)record["StagedIdsJson"]);
            if ((int?)history["Version"] != 1 || (string)history["SourceGuid"] != snapshot.AssetGuid ||
                (string)history["BaselineSource"] != snapshot.CurrentText ||
                (string)history["SourceHash"] != ScenarioContentHash.Calculate(snapshot.CurrentText) ||
                history["Active"] is not JArray active) return snapshot;
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(snapshot.CurrentText, snapshot.ScenarioId);
            if (HasParseErrors(document)) return snapshot;
            List<ScenarioTextId> locations = ScenarioTextIds.GetLocations(document.Commands);
            if (active.Count != locations.Count) return snapshot;
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!ApplyStagedIds(active, locations, document, used)) return snapshot;
            if (ReusesRetiredId(history, used)) return snapshot;
            snapshot.CurrentText = ScenarioStableIds.WriteIds(snapshot.CurrentText, snapshot.ScenarioId, document.Commands);
            return snapshot;
        }

        private static bool HasParseErrors(ScenarioTextDocument document)
        {
            foreach (ScenarioDiagnostic diagnostic in document.Diagnostics)
                if (diagnostic.Severity == ScenarioDiagnosticSeverity.Error) return true;
            return false;
        }

        /// <summary>
        /// Copies each staged ID from the old recovery file onto its matching command or choice.
        /// False when any location, kind, or ID no longer lines up; the caller must then keep
        /// the snapshot text unchanged.
        /// </summary>
        private static bool ApplyStagedIds(JArray active, List<ScenarioTextId> locations,
            ScenarioTextDocument document, HashSet<string> used)
        {
            for (int index = 0; index < locations.Count; index++)
            {
                ScenarioTextId location = locations[index];
                JToken item = active[index];
                string id = (string)item["Id"];
                string existing = ScenarioTextIds.GetStableId(document.Commands, location);
                bool sameLocation = (string)item["Kind"] == location.Kind &&
                                    (int?)item["CommandIndex"] == location.CommandIndex &&
                                    (int?)item["ChoiceIndex"] == location.ChoiceIndex;
                bool conflictsWithExisting = !string.IsNullOrWhiteSpace(existing) && existing != id;
                if (!sameLocation || string.IsNullOrWhiteSpace(id) || !used.Add(location.Kind + ":" + id) ||
                    conflictsWithExisting) return false;
                ScenarioTextIds.SetStableId(document.Commands, location, id);
            }

            return true;
        }

        private static bool ReusesRetiredId(JObject history, HashSet<string> used)
        {
            if (history["Retired"] is not JArray retired) return false;
            foreach (JToken item in retired)
                if (used.Contains((string)item["Kind"] + ":" + (string)item["Id"])) return true;
            return false;
        }

        internal static bool IsTemporarySnapshot(string path)
        {
            return !string.IsNullOrEmpty(path) && path.EndsWith(TempSuffix, StringComparison.Ordinal);
        }

        private static void WriteTransactional(string path, string contents)
        {
            string tempPath = path + TempSuffix;
            string backupPath = tempPath + ".bak~";
            try
            {
                using (FileStream stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(contents);
                    writer.Flush();
                    stream.Flush(true);
                }

                // Mono on Windows needs a backup path for reliable repeated replacements.
                if (File.Exists(path)) File.Replace(tempPath, path, backupPath);
                else File.Move(tempPath, path);
                TryDeleteQuietly(backupPath);
            }
            finally
            {
                // A leftover temporary copy is ignored by discovery, so cleanup must never
                // mask the original write failure.
                TryDeleteQuietly(tempPath);
            }
        }

        private static void TryDeleteQuietly(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception)
            {
                // Intentionally ignored; temporary snapshots are skipped on discovery.
            }
        }

        private string GetSnapshotPath(string assetGuid)
        {
            StringBuilder builder = new StringBuilder(assetGuid.Length);
            for (int charIndex = 0; charIndex < assetGuid.Length; charIndex++)
            {
                char value = assetGuid[charIndex];
                builder.Append(char.IsLetterOrDigit(value) || value == '-' || value == '_' ? value : '_');
            }

            builder.Append(".json");
            return Path.Combine(_rootPath, builder.ToString());
        }
    }
}