using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ScenarioEngine.Editor
{
    public sealed class ScenarioCastFacts
    {
        public readonly HashSet<string> CharacterIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly SortedDictionary<string, string> DisplayNames = new SortedDictionary<string, string>(StringComparer.Ordinal);
        public readonly HashSet<string> CharactersWithLook = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> StageSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, HashSet<string>> PoseNames =
            new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        public readonly List<ScenarioTextPlaceholderUsage> DisplayNamePlaceholders = new List<ScenarioTextPlaceholderUsage>();

        public bool HasPose(string characterId, string pose) =>
            PoseNames.TryGetValue(characterId, out HashSet<string> poses) && poses.Contains(pose);

        public void CopyFrom(ScenarioCastFacts other)
        {
            CharacterIds.Clear();
            DisplayNames.Clear();
            CharactersWithLook.Clear();
            StageSlots.Clear();
            PoseNames.Clear();
            DisplayNamePlaceholders.Clear();
            if (other == null) return;
            DisplayNamePlaceholders.AddRange(other.DisplayNamePlaceholders);
            CharacterIds.UnionWith(other.CharacterIds);
            foreach (KeyValuePair<string, string> character in other.DisplayNames) DisplayNames.Add(character.Key, character.Value);
            CharactersWithLook.UnionWith(other.CharactersWithLook);
            StageSlots.UnionWith(other.StageSlots);
            foreach (KeyValuePair<string, HashSet<string>> entry in other.PoseNames)
                PoseNames[entry.Key] = new HashSet<string>(entry.Value, StringComparer.Ordinal);
        }

        public void AppendRulesText(StringBuilder rules)
        {
            foreach (string id in CharacterIds.OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            {
                rules.Append("character:").Append(id.ToUpperInvariant());
                if (CharactersWithLook.Contains(id)) rules.Append(":look");
                if (PoseNames.TryGetValue(id, out HashSet<string> poses))
                    foreach (string pose in poses.OrderBy(item => item, StringComparer.Ordinal)) rules.Append(':').Append(pose);
                rules.Append('\n');
            }

            foreach (string slot in StageSlots.OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
                rules.Append("slot:").Append(slot.ToUpperInvariant()).Append('\n');
        }

        public static ScenarioCastFacts Collect(CharacterCast cast, string castPath, List<ScenarioDiagnostic> diagnostics)
        {
            ScenarioCastFacts facts = new ScenarioCastFacts();
            if (cast == null)
            {
                Report(diagnostics, "SCN-CHARACTERS-ASSET",
                    "The characters asset was not found. Set it in Tools > Scenario Engine > Configuration.", castPath, -1);
                return facts;
            }

            CollectStageSlots(cast, castPath, diagnostics, facts);
            for (int index = 0; index < cast.Characters.Count; index++)
                CollectCharacter(cast.Characters[index], index, castPath, diagnostics, facts);
            return facts;
        }

        private static void CollectStageSlots(CharacterCast cast, string castPath, List<ScenarioDiagnostic> diagnostics,
            ScenarioCastFacts facts)
        {
            foreach (string slot in cast.StageSlots)
            {
                if (string.IsNullOrWhiteSpace(slot))
                    Report(diagnostics, "SCN-STAGE-SLOT-NAME", "A stage slot has no name.", castPath, -1);
                else if (!facts.StageSlots.Add(slot))
                    Report(diagnostics, "SCN-STAGE-SLOT-NAME", $"Stage slot '{slot}' is listed more than once.", castPath, -1);
            }

            string defaultSlot = cast.Defaults?.StageSlot;
            if (!string.IsNullOrWhiteSpace(defaultSlot) && !facts.StageSlots.Contains(defaultSlot))
                Report(diagnostics, "SCN-STAGE-SLOT-NAME", $"Default stage slot '{defaultSlot}' is not one of the stage slots.", castPath, -1);

            if (cast.Defaults != null && !StageCommandValidation.IsZeroOrMoreSeconds(cast.Defaults.TransitionSeconds))
                Report(diagnostics, "SCN-STAGE-DEFAULT-TIME",
                    $"The default transition time is '{cast.Defaults.TransitionSeconds}'. It must be zero or more.", castPath, -1);
        }

        private static void CollectCharacter(CharacterRecord record, int index, string castPath,
            List<ScenarioDiagnostic> diagnostics, ScenarioCastFacts facts)
        {
            if (record == null || !CharacterRecord.IsValidId(record.Id))
            {
                Report(diagnostics, "SCN-CHARACTER-ID",
                    $"Character {index + 1} needs an ID that starts with a letter and uses only letters, digits or '_' (got '{record?.Id}').",
                    castPath, index);
                return;
            }

            if (!facts.CharacterIds.Add(record.Id))
            {
                Report(diagnostics, "SCN-CHARACTER-DUPLICATE", $"Character ID '{record.Id}' is used more than once.", castPath, index);
                return;
            }

            facts.DisplayNames.Add(record.Id, CharacterProfile.Resolve(null, record).DisplayName);
            CollectDisplayNamePlaceholders(record, index, castPath, diagnostics, facts);
            CollectPoseIds(record, index, castPath, diagnostics, facts);
            if (record.LookPrefab == null) return;
            facts.CharactersWithLook.Add(record.Id);
            List<string> problems = DescribeLookProblems(record, out CharacterLook look);
            foreach (string problem in problems) Report(diagnostics, "SCN-CHARACTER-LOOK", problem, castPath, index);
            if (look == null) return;
            if (record.PoseIds.Count == 0) facts.PoseNames[record.Id] = new HashSet<string>(ScriptPoseNames(record), StringComparer.Ordinal);
            else ReportPoseIdsWithoutLookEntry(record, look, index, castPath, diagnostics);
        }

        public static IEnumerable<string> ScriptPoseNames(CharacterRecord record)
        {
            if (record.PoseIds.Count > 0) return record.PoseIds.Where(pose => !string.IsNullOrWhiteSpace(pose));
            CharacterLook look = record.LookPrefab == null ? null : record.LookPrefab.GetComponent<CharacterLook>();
            if (look == null || look.PoseNames == null) return Array.Empty<string>();
            return look.PoseNames.Where(pose => !string.IsNullOrWhiteSpace(pose));
        }

        private static void CollectPoseIds(CharacterRecord record, int index, string castPath, List<ScenarioDiagnostic> diagnostics,
            ScenarioCastFacts facts)
        {
            if (record.PoseIds.Count == 0) return;
            HashSet<string> poseIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string poseId in record.PoseIds)
            {
                if (!CharacterRecord.IsValidId(poseId))
                    Report(diagnostics, "SCN-CHARACTER-POSE-ID",
                        $"Character '{record.Id}': pose ID '{poseId}' needs to start with a letter and use only letters, digits or '_'.",
                        castPath, index);
                else if (!poseIds.Add(poseId))
                    Report(diagnostics, "SCN-CHARACTER-POSE-ID", $"Character '{record.Id}': pose ID '{poseId}' is listed more than once.",
                        castPath, index);
            }

            facts.PoseNames[record.Id] = poseIds;
        }

        private static void ReportPoseIdsWithoutLookEntry(CharacterRecord record, CharacterLook look, int index, string castPath,
            List<ScenarioDiagnostic> diagnostics)
        {
            HashSet<string> lookPoses = new HashSet<string>(look.PoseNames ?? Array.Empty<string>(), StringComparer.Ordinal);
            HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);
            foreach (string poseId in record.PoseIds)
            {
                if (!CharacterRecord.IsValidId(poseId) || lookPoses.Contains(poseId) || !reported.Add(poseId)) continue;
                Report(diagnostics, "SCN-CHARACTER-POSE-UNMAPPED",
                    $"Character '{record.Id}': pose ID '{poseId}' has no entry in look prefab '{record.LookPrefab.name}'.", castPath, index);
            }
        }

        private static void CollectDisplayNamePlaceholders(CharacterRecord record, int index, string castPath,
            List<ScenarioDiagnostic> diagnostics, ScenarioCastFacts facts)
        {
            if (!ScenarioPlaceholderText.ContainsBraces(record.DisplayName)) return;
            if (!ScenarioPlaceholderText.TryParse(record.DisplayName, out ScenarioPlaceholderText displayName,
                    out ScenarioExpressionError error))
            {
                Report(diagnostics, "SCN-CHARACTER-NAME", $"Character '{record.Id}' display name: {error.Message}", castPath, index);
                return;
            }

            ScenarioSourceRange range = new ScenarioSourceRange { CommandIndex = index };
            foreach (ScenarioExpression expression in displayName.Expressions)
                facts.DisplayNamePlaceholders.Add(new ScenarioTextPlaceholderUsage { Expression = expression.Source, Range = range });
        }

        public static List<string> DescribeLookProblems(CharacterRecord record, out CharacterLook look)
        {
            List<string> problems = new List<string>();
            look = record.LookPrefab == null ? null : record.LookPrefab.GetComponent<CharacterLook>();
            if (record.LookPrefab == null) return problems;
            if (look == null)
            {
                problems.Add($"Character '{record.Id}': look prefab '{record.LookPrefab.name}' has no Character Look component, " +
                             "such as Animator Character Look.");
                return problems;
            }

            List<string> lookProblems = new List<string>();
            look.CollectProblems(lookProblems);
            foreach (BlendShapeFace face in record.LookPrefab.GetComponents<BlendShapeFace>()) face.CollectProblems(lookProblems);
            foreach (string problem in lookProblems) problems.Add($"Character '{record.Id}': {problem}");
            return problems;
        }

        private static void Report(List<ScenarioDiagnostic> diagnostics, string code, string message, string castPath, int index)
        {
            diagnostics?.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error, code, message, castPath, 0, index));
        }
    }
}