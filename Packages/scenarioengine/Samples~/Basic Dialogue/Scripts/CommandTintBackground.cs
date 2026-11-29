using System;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Samples.BasicDialogue
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Skip)]
    [ScenarioCommand("Sample/Tint Background")]
    [ScenarioKeyword("tint")]
    public sealed class CommandTintBackground : CommandBase
    {
        [ScenarioKeywordAlias("color", Order = 0, Required = true)]
        public string Color;

        [NonSerialized] private BackgroundTint _background;

        public void UseBackground(BackgroundTint background) => _background = background;

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            if (_background == null)
            {
                Fail("no Background Tint was handed over. Add a Sample Command Preparer to the runner.");
                return UniTask.CompletedTask;
            }

            if (!scenarioRunner.TryFillPlaceholders(Color, out string colorName, out string error))
            {
                Fail(error);
                return UniTask.CompletedTask;
            }

            string colorBefore = _background.ColorHtml;
            if (!_background.TrySetColor(colorName)) Fail($"'{colorName}' is not a color name or #RRGGBB value.");
            else scenarioRunner.RecordSceneEffect(this, "background", colorName, colorBefore);
            return UniTask.CompletedTask;
        }

        public override string FindSavedSceneEffectProblem(ScenarioRunner scenarioRunner, string key, string data,
            Object recordedTarget)
        {
            if (_background == null) return "no Background Tint was handed over.";
            if (!_background.HasCamera) return "the Background Tint has no camera.";
            return ColorUtility.TryParseHtmlString(data, out _) ? null : $"'{data}' is not a color name or #RRGGBB value.";
        }

        public override UniTask ApplySavedSceneEffectAsync(ScenarioRunner scenarioRunner, string key, string data,
            CancellationToken ct)
        {
            string problem = FindSavedSceneEffectProblem(scenarioRunner, key, data, null);
            if (problem != null)
            {
                MarkFailed(problem);
                return UniTask.CompletedTask;
            }

            _background.TrySetColor(data);
            scenarioRunner.ReportSceneEffectApplied(this, key, null);
            return UniTask.CompletedTask;
        }

        public override string ToString() => $"Tint Background: {Color}";
    }
}