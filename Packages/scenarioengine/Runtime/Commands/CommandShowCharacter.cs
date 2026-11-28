using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

using ScenarioEngine.Inspector;

using UnityEngine;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    [ScenarioCommand("Stage/Show Character")]
    [ScenarioKeyword("char")]
    public class CommandShowCharacter : CommandBase
    {
        public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.Skip;

        [ScenarioKeywordAlias("character", Order = 0, Required = true)]
#if UNITY_EDITOR
        [Dropdown(nameof(GetCharacterIds), AllowTyping = true)]
#endif
        [Tooltip("The character to show, move or pose, such as MIA.")]
        public string CharacterId;

        [ScenarioKeywordAlias("pose", Order = 1)]
        [Tooltip("One of the character look's poses. Empty keeps the current pose.")]
        public string Pose;

        [ScenarioKeywordAlias("at", Order = 2)]
        [Tooltip("A stage slot such as Left. Empty keeps the current slot, or uses the default slot for a character not on stage yet.")]
        public string Slot;

        [ScenarioKeywordAlias("time", Order = 3)]
        [Tooltip("Seconds the fade, move or pose blend takes. -1 uses the default from the characters asset.")]
        public float Seconds = StageCommandValidation.UseDefaultSeconds;

        [ScenarioKeywordAlias("wait", Order = 4)]
        [Tooltip("Wait for the transition to finish before the next command.")]
        public bool Wait;

#if UNITY_EDITOR
        private IEnumerable<DropdownChoice> GetCharacterIds() => CharacterIdChoices();
#endif

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct) =>
            ShowAsync(scenarioRunner, scenarioRunner.IsPreviewSetup || scenarioRunner.IsFastForwarding, ct);

        public override UniTask ExecuteFastForwardAsync(ScenarioRunner scenarioRunner, CancellationToken ct) =>
            ShowAsync(scenarioRunner, true, ct);

        private async UniTask ShowAsync(ScenarioRunner scenarioRunner, bool instant, CancellationToken ct)
        {
            string problem = StageCommandValidation.FindCharacter(scenarioRunner, CharacterId, out CharacterProfile profile);
            string slot = problem == null ? StageCommandValidation.ResolveSlot(scenarioRunner, profile.Id, Slot) : null;
            problem ??= StageCommandValidation.FindShowProblem(scenarioRunner, profile, Pose, slot);
            problem ??= StageCommandValidation.FindSecondsProblem(scenarioRunner, Seconds);
            if (problem != null)
            {
                Fail(problem);
                return;
            }

            StageTransition transition = scenarioRunner.Stage.Show(profile.Id, Pose, slot);
            await scenarioRunner.PlayStageTransitionAsync(transition, profile, Seconds, Wait, instant, ct);
        }

        public override string ToString() => $"Show Character: {CharacterId}";
    }
}