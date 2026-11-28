using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using ScenarioEngine.Inspector;
using UnityEngine;

namespace ScenarioEngine
{
    public enum ScenarioPreviewSetupBehavior
    {
        Execute,
        Skip,
        TraceLog,
        RequireDecision,
    }

    /// <summary>Opt-in setup behavior for this exact command type, independent of save restoration.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class ScenarioPreviewSetupAttribute : Attribute
    {
        public ScenarioPreviewSetupBehavior Behavior { get; }

        public ScenarioPreviewSetupAttribute(ScenarioPreviewSetupBehavior behavior)
        {
            Behavior = behavior;
        }
    }

    [Serializable]
    public abstract class CommandBase
    {
        [NonSerialized] public string OwnerScenarioId;
        [NonSerialized] public IScenario OwnerScenario;
        [NonSerialized] public int CommandIndex;
        [NonSerialized] public int SourceLine;
        [NonSerialized] public bool HasError;
        [NonSerialized] public string ErrorMessage;
        [NonSerialized] public string ErrorFailedId;

        /// <summary>Flags the command as failed without logging; the runner and the database report the failure themselves.</summary>
        public void MarkFailed(string message, string failedId = null)
        {
            HasError = true;
            ErrorMessage = message;
            if (failedId != null) ErrorFailedId = failedId;
        }
#if UNITY_EDITOR
        private static Func<IEnumerable<DropdownChoice>> s_scenarioIdChoices;
        private static Func<IEnumerable<DropdownChoice>> s_textScenarioIdChoices;
        private static Func<IEnumerable<DropdownChoice>> s_characterIdChoices;
        private static Func<bool> s_stableIdFieldsVisible;

        public static void RegisterEditorProviders(Func<IEnumerable<DropdownChoice>> scenarioIds,
            Func<IEnumerable<DropdownChoice>> textScenarioIds, Func<IEnumerable<DropdownChoice>> characterIds,
            Func<bool> stableIdFieldsVisible)
        {
            s_scenarioIdChoices = scenarioIds;
            s_textScenarioIdChoices = textScenarioIds;
            s_characterIdChoices = characterIds;
            s_stableIdFieldsVisible = stableIdFieldsVisible;
        }

        public static IEnumerable<DropdownChoice> ScenarioIdChoices() => s_scenarioIdChoices?.Invoke();
        public static IEnumerable<DropdownChoice> TextScenarioIdChoices() => s_textScenarioIdChoices?.Invoke();
        public static IEnumerable<DropdownChoice> CharacterIdChoices() => s_characterIdChoices?.Invoke();
        protected IEnumerable<DropdownChoice> GetAvailableScenarioIds() => ScenarioIdChoices();
        protected IEnumerable<DropdownChoice> GetAvailableTextScenarioIds() => TextScenarioIdChoices();
        public static bool AreStableIdFieldsVisible() => s_stableIdFieldsVisible?.Invoke() ?? true;
#endif
        public abstract UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct);
        /// <summary>Runs while the runner skips ahead through completed commands. Flow and state commands run as normal; waits and visuals override this to shorten or skip.</summary>
        public virtual UniTask ExecuteFastForwardAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            return ExecuteAsync(scenarioRunner, ct);
        }

        /// <summary>Declares how a completed command participates in save restoration.</summary>
        public virtual ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.Undefined;

        /// <summary>
        /// Called during save-state restoration in place of <see cref="ExecuteFastForwardAsync"/>.
        /// The blackboard is pre-loaded from saved JSON before this runs, so commands that
        /// write to the blackboard (e.g. SetVariable) must override this to no-op.
        /// Commands that only READ the blackboard (e.g. branch conditions) should NOT override
        /// this -- they need to read the correct restored values to follow the right path.
        /// Default implementation delegates to <see cref="ExecuteFastForwardAsync"/> so all
        /// visual/world side-effect commands replay correctly without any changes.
        /// </summary>
        public virtual UniTask ExecuteStateRestoreAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            return RestorePolicy == ScenarioRestorePolicy.ReplayState ||
                   RestorePolicy == ScenarioRestorePolicy.FlowControl
                ? ExecuteFastForwardAsync(scenarioRunner, ct)
                : UniTask.CompletedTask;
        }

        public virtual UniTask OnCancelAsync() => UniTask.CompletedTask;

        /// <summary>One Fail for every command: flags the error, prefixes the message with the command type and logs it under the same tag.</summary>
        protected void Fail(string message)
        {
            string commandName = GetType().Name;
            HasError = true;
            ErrorMessage = $"{commandName}: {message}";
            Debug.LogError($"[{commandName}] {ErrorMessage}");
        }

        /// <summary>
        /// Hands the service back when it is still alive. Null or a destroyed UnityEngine.Object
        /// counts as missing; that fails the command, so the caller can just return.
        /// </summary>
        protected bool RequireService<T>(T service, out T alive) where T : class
        {
            bool destroyed = service is UnityEngine.Object unityObject && unityObject == null;
            alive = destroyed ? null : service;
            if (alive != null) return true;

            Fail($"{typeof(T).Name} service is not available.");
            return false;
        }
    }
}