using System;
using System.Collections.Generic;

using UnityEngine;

namespace ScenarioEngine
{
    internal static class StageCommandValidation
    {
        public const float UseDefaultSeconds = -1f;

        public static string FindCharacter(ScenarioRunner runner, string characterId, out CharacterProfile profile)
        {
            profile = null;
            CharacterCast characters = runner != null ? runner.Characters : null;
            if (characters == null)
                return "The scenario database has no characters asset. Run Tools > Scenario Engine > Validate All Scenarios.";
            if (string.IsNullOrWhiteSpace(characterId)) return "Character ID is required.";
            return characters.TryFind(characterId, out profile)
                ? null
                : $"Character '{characterId}' is not in the characters asset.";
        }

        public static string FindShowProblem(ScenarioRunner runner, CharacterProfile profile, string pose, string slot)
        {
            if (profile.LookPrefab == null) return $"Character '{profile.Id}' has no look prefab, so it can't go on stage.";
            if (!profile.LookPrefab.TryGetComponent(out CharacterLook look)) return $"Look prefab '{profile.LookPrefab.name}' of '{profile.Id}' has no Character Look component.";
            if (!string.IsNullOrWhiteSpace(pose))
            {
                string poseProblem = FindPoseProblem(profile, look, pose);
                if (poseProblem != null) return poseProblem;
            }

            if (!runner.Characters.HasStageSlot(slot)) return $"Stage slot '{slot}' is not one of the stage slots in the characters asset.";
            return FindStageProblem(runner, slot);
        }

        public static string FindStageProblem(ScenarioRunner runner, string slot)
        {
            CharacterStage stage = runner.AttachedStage;
            if (stage == null)
            {
                return runner.AllowsMissingCharacterStage
                    ? null
                    : "No Character Stage is attached to the runner. Add a Character Stage to the scene and assign this runner as its Runner.";
            }

            return slot == null || stage.TryGetAnchor(slot, out _) ? null : $"The Character Stage has no Transform for slot '{slot}'.";
        }

        public static string ResolveSlot(ScenarioRunner runner, string characterId, string slot)
        {
            if (!string.IsNullOrWhiteSpace(slot)) return slot;
            StagedCharacter staged = runner.Stage.Find(characterId);
            return staged != null ? staged.Slot : runner.Characters.Defaults.StageSlot;
        }

        public static string FindSecondsProblem(ScenarioRunner runner, float seconds)
        {
            if (!IsValidSeconds(seconds)) return $"Stage transition time '{seconds}' must be zero or more, or -1 for the default.";
            if (seconds >= 0f) return null;

            float defaultSeconds = runner.Characters.Defaults.TransitionSeconds;
            return IsZeroOrMoreSeconds(defaultSeconds)
                ? null
                : $"The default transition time in the characters asset is '{defaultSeconds}'. It must be zero or more.";
        }

        public static bool IsZeroOrMoreSeconds(float seconds) =>
            !float.IsNaN(seconds) && !float.IsInfinity(seconds) && seconds >= 0f;

        public static bool IsValidSeconds(float seconds) =>
            !float.IsNaN(seconds) && !float.IsInfinity(seconds) && (seconds >= 0f || Mathf.Approximately(seconds, UseDefaultSeconds));

        private static string FindPoseProblem(CharacterProfile profile, CharacterLook look, string pose)
        {
            IReadOnlyList<string> lookPoses = look.PoseNames ?? Array.Empty<string>();
            if (profile.PoseIds.Count == 0)
                return Contains(lookPoses, pose) ? null : $"Character '{profile.Id}' has no pose '{pose}'. Its poses: {string.Join(", ", lookPoses)}.";
            if (!Contains(profile.PoseIds, pose))
                return $"Character '{profile.Id}' has no pose '{pose}'. Its pose IDs: {string.Join(", ", profile.PoseIds)}.";
            return Contains(lookPoses, pose)
                ? null
                : $"Character '{profile.Id}' has pose ID '{pose}', but look prefab '{profile.LookPrefab.name}' has no entry for it.";
        }

        private static bool Contains(IReadOnlyList<string> poses, string pose)
        {
            for (int index = 0; index < poses.Count; index++)
            {
                if (string.Equals(poses[index], pose, StringComparison.Ordinal)) return true;
            }

            return false;
        }
    }
}