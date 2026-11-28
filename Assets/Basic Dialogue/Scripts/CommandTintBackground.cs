using System;
using System.Threading;

using Cysharp.Threading.Tasks;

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

        public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.ReplayState;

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

            if (!_background.TrySetColor(colorName)) Fail($"'{colorName}' is not a color name or #RRGGBB value.");
            return UniTask.CompletedTask;
        }

        public override string ToString() => $"Tint Background: {Color}";
    }
}