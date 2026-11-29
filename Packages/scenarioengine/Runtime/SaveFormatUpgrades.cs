using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

using static ScenarioEngine.ScenarioCheck;

namespace ScenarioEngine
{
    public static class ScenarioEngineRelease
    {
        public const string Version = "0.2.0";
    }

    internal sealed class SaveFormatUpgrade
    {
        public SaveFormatUpgrade(string engineVersion, bool isCompatible, Action<JObject> upgrade)
        {
            if (!ReleaseVersion.TryParse(engineVersion, out ReleaseVersion parsed))
                throw new ArgumentException(ReleaseVersion.NotAReleaseVersionMessage("Engine version", engineVersion), nameof(engineVersion));
            EngineVersion = engineVersion;
            ParsedEngineVersion = parsed;
            IsCompatible = isCompatible;
            Upgrade = upgrade ?? throw new ArgumentNullException(nameof(upgrade));
        }

        public string EngineVersion { get; }
        public ReleaseVersion ParsedEngineVersion { get; }
        public bool IsCompatible { get; }
        public Action<JObject> Upgrade { get; }
    }

    internal static class SaveFormatUpgrades
    {
        public static readonly IReadOnlyList<SaveFormatUpgrade> All = Array.Empty<SaveFormatUpgrade>();

        private static readonly JsonSerializer SaveSerializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            ContractResolver = new DefaultContractResolver(),
            MissingMemberHandling = MissingMemberHandling.Ignore,
            DateParseHandling = DateParseHandling.None,
            Formatting = Formatting.Indented,
        });

        public static string Write(SequencerState state)
        {
            using StringWriter writer = new StringWriter();
            SaveSerializer.Serialize(writer, state);
            return writer.ToString();
        }

        public static string FindOldestEngineVersionThatLoads(string currentEngineVersion, IReadOnlyList<SaveFormatUpgrade> upgrades)
        {
            if (!ReleaseVersion.TryParse(currentEngineVersion, out ReleaseVersion current)) return null;
            return upgrades
                .Where(upgrade => !upgrade.IsCompatible && upgrade.ParsedEngineVersion <= current)
                .OrderBy(upgrade => upgrade.ParsedEngineVersion)
                .LastOrDefault()?.EngineVersion;
        }

        public static bool TryRead(string json, string currentEngineVersion, IReadOnlyList<SaveFormatUpgrade> upgrades,
            out SequencerState state, out string error)
        {
            state = null;
            if (string.IsNullOrWhiteSpace(json)) return Fail(out error, "The save is empty.");
            if (!ReleaseVersion.TryParse(currentEngineVersion, out ReleaseVersion current))
                return Fail(out error, ReleaseVersion.NotAReleaseVersionMessage("Engine version", currentEngineVersion));

            JObject save;
            try
            {
                using JsonTextReader reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
                save = JObject.Load(reader);
            }
            catch (JsonException exception)
            {
                return Fail(out error, $"The save can't be read: {exception.Message}");
            }

            string savedVersionText = ReadString(save, nameof(SequencerState.EngineVersion));
            if (savedVersionText == null)
                return Fail(out error, "This save was made before Scenario Engine wrote its release version into saves, and it can't be loaded.");
            if (!ReleaseVersion.TryParse(savedVersionText, out ReleaseVersion saved))
                return Fail(out error, ReleaseVersion.NotAReleaseVersionMessage("The save's engine version", savedVersionText));

            if (saved > current)
            {
                if (!TryAcceptNewerSave(save, currentEngineVersion, current, out error)) return false;
            }
            else if (!TryUpgrade(save, saved, current, upgrades, out error)) return false;

            save[nameof(SequencerState.EngineVersion)] = currentEngineVersion;
            try
            {
                state = save.ToObject<SequencerState>(SaveSerializer);
            }
            catch (JsonException exception)
            {
                return Fail(out error, $"The save can't be read: {exception.Message}");
            }

            return state != null || Fail(out error, "The save can't be read.");
        }

        private static bool TryAcceptNewerSave(JObject save, string currentEngineVersion, ReleaseVersion current, out string error)
        {
            string oldestText = ReadString(save, nameof(SequencerState.OldestEngineVersionThatLoads));
            if (string.IsNullOrEmpty(oldestText)) return Succeed(out error);
            if (!ReleaseVersion.TryParse(oldestText, out ReleaseVersion oldest))
                return Fail(out error, ReleaseVersion.NotAReleaseVersionMessage("The save's oldest engine version", oldestText));
            if (oldest > current)
                return Fail(out error, $"This save needs Scenario Engine {oldestText} or later. This game uses {currentEngineVersion}.");
            return Succeed(out error);
        }

        private static bool TryUpgrade(JObject save, ReleaseVersion saved, ReleaseVersion current,
            IReadOnlyList<SaveFormatUpgrade> upgrades, out string error)
        {
            IEnumerable<SaveFormatUpgrade> needed = upgrades
                .Where(upgrade => upgrade.ParsedEngineVersion > saved && upgrade.ParsedEngineVersion <= current)
                .OrderBy(upgrade => upgrade.ParsedEngineVersion);
            foreach (SaveFormatUpgrade upgrade in needed)
            {
                try
                {
                    upgrade.Upgrade(save);
                }
                catch (Exception exception)
                {
                    return Fail(out error, $"The save couldn't be upgraded to the Scenario Engine {upgrade.EngineVersion} format: {exception.Message}");
                }
            }

            return Succeed(out error);
        }

        private static string ReadString(JObject save, string key)
        {
            JToken token = save[key];
            return token != null && token.Type == JTokenType.String ? (string)token : null;
        }

        private static bool Succeed(out string error)
        {
            error = null;
            return true;
        }
    }
}
