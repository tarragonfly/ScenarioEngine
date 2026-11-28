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
    [ScenarioCommand("Stage/Hide Character")]
    [ScenarioKeyword("hidechar")]
    public class CommandHideCharacter : CommandBase
    {
        public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.Skip;

        [ScenarioKeywordAlias("character", Order = 0, Required = true)]
#if UNITY_EDITOR
        [Dropdown(nameof(GetCharacterIds), AllowTyping = true)]
#endif
        [Tooltip("The character to take off the stage. Hiding a character that isn't on stage does nothing.")]
        public string CharacterId;

        [ScenarioKeywordAlias("time", Order = 1)]
        [Tooltip("Seconds the fade out takes. -1 uses the default from the characters asset.")]
        public float Seconds = StageCommandValidation.UseDefaultSeconds;

        [ScenarioKeywordAlias("wait", Order = 2)]
        [Tooltip("Wait for the fade out to finish before the next command.")]
        public bool Wait;

#if UNITY_EDITOR
        private IEnumerable<DropdownChoice> GetCharacterIds() => CharacterIdChoices();
#endif

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct) =>
            HideAsync(scenarioRunner, scenarioRunner.IsPreviewSetup || scenarioRunner.IsFastForwarding, ct);

        public override UniTask ExecuteFastForwardAsync(ScenarioRunner scenarioRunner, CancellationToken ct) =>
            HideAsync(scenarioRunner, true, ct);

        private async UniTask HideAsync(ScenarioRunner scenarioRunner, bool instant, CancellationToken ct)
        {
            string problem = StageCommandValidation.FindCharacter(scenarioRunner, CharacterId, out CharacterProfile profile);
            problem ??= StageCommandValidation.FindStageProblem(scenarioRunner, null);
            problem ??= StageCommandValidation.FindSecondsProblem(scenarioRunner, Seconds);
            if (problem != null)
            {
                Fail(problem);
                return;
            }

            StageTransition transition = scenarioRunner.Stage.Hide(profile.Id);
            await scenarioRunner.PlayStageTransitionAsync(transition, profile, Seconds, Wait, instant, ct);
        }

        public override string ToString() => $"Hide Character: {CharacterId}";
    }
}