using System;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    [ScenarioCommand("Variables/Text Input")]
    [ScenarioKeyword("input")]
    public class CommandTextInput : CommandBase
    {

        [ScenarioKeywordAlias("variable", Order = 0, Required = true)]
        [Tooltip("String variable that gets the text the player types, for example MCName.")]
        public string VariableKey;

        [ScenarioKeywordAlias("default", Order = 1)]
        [Tooltip("Text the box starts with. It is also stored when the player leaves the box empty, and during Logic Preview setup.")]
        public string DefaultText;

        public override async UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            string typedText = DefaultText;
            if (!scenarioRunner.IsPreviewSetup)
            {
                if (scenarioRunner.OnTextInputRequested != null)
                {
                    UniTask<string> answer = scenarioRunner.OnTextInputRequested.Invoke(DefaultText ?? string.Empty, ct);
                    bool waitsForPlayer = !answer.Status.IsCompleted();
                    typedText = await answer;
                    if (waitsForPlayer) scenarioRunner.RestartGoToCountAfterPlayerWait();
                    if (HasError) return;
                    if (typedText == null)
                    {
                        Fail("The text input box could not be shown.");
                        return;
                    }
                }
                else if (!scenarioRunner.AllowHeadlessFallback)
                {
                    Fail("Text input UI is unavailable. Assign an OnTextInputRequested callback before running @input.");
                    return;
                }
            }

            VariableAssignment[] write =
            {
                new VariableAssignment
                {
                    VariableKey = VariableKey,
                    Operation = VariableAssignmentOperation.Assign,
                    ValueKind = VariableValueKind.String,
                    Value = string.IsNullOrWhiteSpace(typedText) ? DefaultText ?? string.Empty : typedText.Trim(),
                },
            };
            if (!scenarioRunner.TryApplyAssignments(write, out string error)) Fail(error);
        }

        public override string ToString() => $"Text Input: {VariableKey}";
    }
}