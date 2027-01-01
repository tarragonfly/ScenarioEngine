using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using ScenarioEngine.Inspector;
using UnityEngine;
using UnityEngine.Scripting;

using Object = UnityEngine.Object;

namespace ScenarioEngine
{
    public enum ScenarioPreviewSetupBehavior
    {
        Execute,
        Skip,
        TraceLog,
        RequireDecision,
    }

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
    [RequireDerived]
    public abstract class CommandBase
    {
        [NonSerialized] public string OwnerScenarioId;
        [NonSerialized] public IScenario OwnerScenario;
        [NonSerialized] public int CommandIndex;
        [NonSerialized] public int SourceLine;
        [NonSerialized] public bool HasError;
        [NonSerialized] public string ErrorMessage;
        [NonSerialized] public string ErrorFailedId;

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

        public virtual UniTask ExecuteFastForwardAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            return ExecuteAsync(scenarioRunner, ct);
        }

        public virtual UniTask ResumeSavedNestAsync(ScenarioRunner scenarioRunner, string scenarioId, CancellationToken ct)
        {
            MarkFailed($"{GetType().Name} can't resume the saved nested scenario '{scenarioId}'. Override ResumeSavedNestAsync.");
            return UniTask.CompletedTask;
        }

        protected void SkipSavedNestedScenario(ScenarioRunner scenarioRunner, string scenarioId)
        {
            scenarioRunner.SkipSavedNestedScenario(this, scenarioId);
        }

        public virtual string FindSavedSceneEffectProblem(ScenarioRunner scenarioRunner, string key, string data,
            Object recordedTarget) => null;

        public virtual UniTask ApplySavedSceneEffectAsync(ScenarioRunner scenarioRunner, string key, string data,
            CancellationToken ct)
        {
            MarkFailed($"{GetType().Name} records scene effects but does not override ApplySavedSceneEffectAsync.");
            return UniTask.CompletedTask;
        }

        public virtual UniTask OnCancelAsync() => UniTask.CompletedTask;

        protected void Fail(string message)
        {
            string commandName = GetType().Name;
            HasError = true;
            ErrorMessage = $"{commandName}: {message}";
            Debug.LogError($"[{commandName}] {ErrorMessage}");
        }

        protected bool RequireService<T>(T service, out T alive) where T : class
        {
            bool destroyed = service is Object unityObject && unityObject == null;
            alive = destroyed ? null : service;
            if (alive != null) return true;

            Fail($"{typeof(T).Name} service is not available.");
            return false;
        }
    }
}