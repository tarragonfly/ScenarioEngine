using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;

namespace ScenarioEngine.Testing
{
    [Serializable]
    public sealed class CallbackCommand : CommandBase
    {
        private readonly Func<ScenarioRunner, CancellationToken, UniTask> _execute;
        private readonly Func<UniTask> _onCancel;
        private readonly ScenarioRestorePolicy _restorePolicy;

        public CallbackCommand(Func<ScenarioRunner, CancellationToken, UniTask> execute, Func<UniTask> onCancel = null,
            ScenarioRestorePolicy restorePolicy = ScenarioRestorePolicy.Skip)
        {
            _execute = execute;
            _onCancel = onCancel;
            _restorePolicy = restorePolicy;
        }

        public CallbackCommand(Action onExecute, ScenarioRestorePolicy restorePolicy = ScenarioRestorePolicy.Skip)
            : this(RunAndComplete(onExecute), null, restorePolicy)
        {
        }

        public override ScenarioRestorePolicy RestorePolicy => _restorePolicy;

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            return _execute(scenarioRunner, ct);
        }

        public override UniTask ExecuteFastForwardAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            return _execute(scenarioRunner, ct);
        }

        public override UniTask OnCancelAsync()
        {
            return _onCancel != null ? _onCancel() : UniTask.CompletedTask;
        }

        private static Func<ScenarioRunner, CancellationToken, UniTask> RunAndComplete(Action onExecute)
        {
            return (_, _) =>
            {
                onExecute();
                return UniTask.CompletedTask;
            };
        }
    }

    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    public sealed class PreviewSetupStopCommand : CommandBase
    {
        private readonly bool _fail;

        public PreviewSetupStopCommand(bool fail)
        {
            _fail = fail;
        }

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            if (_fail)
            {
                HasError = true;
                ErrorMessage = "Fix setup failure";
            }
            else
            {
                scenarioRunner.StopScenario();
            }

            return UniTask.CompletedTask;
        }

        public override UniTask ExecuteFastForwardAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            return ExecuteAsync(scenarioRunner, ct);
        }
    }

    public sealed class InlineScenario : IScenario
    {
        public InlineScenario(string scenarioId, params CommandBase[] commands)
        {
            ScenarioId = scenarioId;
            Commands = new List<CommandBase>(commands);
        }

        public string ScenarioId { get; }
        public List<CommandBase> Commands { get; }
    }

    public static class TestCharacterCasts
    {
        public static CharacterCast With(params CharacterRecord[] records)
        {
            CharacterCast cast = ScriptableObject.CreateInstance<CharacterCast>();
            foreach (CharacterRecord record in records) cast.Add(record);
            return cast;
        }
    }

    public sealed class EmptyCommandPreparer : ICommandPreparer
    {
        public void PrepareCommand(CommandBase command)
        {
        }
    }
}