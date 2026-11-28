using System;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;

namespace ScenarioEngine
{
    public sealed class ScenarioStarter : MonoBehaviour
    {
        private const int DialogueHandlerWaitTimedOut = 1;

        [SerializeField]
        [Tooltip("The scenario that plays first.")]
        private SoScenario _entryScenario;

        [SerializeField]
        [Tooltip("The runner that plays the entry scenario.")]
        private ScenarioRunner _runner;

        [SerializeField]
        [Tooltip("Off when the game calls PlayEntryScenarioAsync itself, for example after a scene transition.")]
        private bool _playOnStart = true;

        [SerializeField, Min(0f)]
        [Tooltip("Seconds to wait for the runner's dialogue handler. After that the entry scenario plays without one.")]
        private float _dialogueHandlerWaitSeconds = 3f;

        public SoScenario EntryScenario => _entryScenario;

        public ScenarioRunner Runner => _runner;

        public bool PlaysOnStart => _playOnStart;

#if UNITY_EDITOR
        private static Func<bool> s_isLogicPreviewLoaded;
        private static Func<string> s_debugEntryScenarioId;

        public static void RegisterEditorOverrides(Func<bool> isLogicPreviewLoaded, Func<string> debugEntryScenarioId)
        {
            s_isLogicPreviewLoaded = isLogicPreviewLoaded;
            s_debugEntryScenarioId = debugEntryScenarioId;
        }
#endif

        private void Start()
        {
            if (_playOnStart) PlayEntryScenarioAsync().Forget();
        }

        public async UniTask<ScenarioRunResult> PlayEntryScenarioAsync()
        {
            if (IsLogicPreviewLoaded()) return null;
            if (_runner == null)
            {
                Debug.LogError("[ScenarioStarter] No Runner is assigned, so no scenario plays.", this);
                return null;
            }

            if (!await WaitForDialogueHandlerAsync(destroyCancellationToken)) return null;
            return await _runner.PlayScenarioAsync(FindDebugOverrideScenario() ?? _entryScenario);
        }

        private static bool IsLogicPreviewLoaded()
        {
#if UNITY_EDITOR
            return s_isLogicPreviewLoaded != null && s_isLogicPreviewLoaded();
#else
            return false;
#endif
        }

        private IScenario FindDebugOverrideScenario()
        {
#if UNITY_EDITOR
            string overrideId = s_debugEntryScenarioId?.Invoke();
            if (string.IsNullOrEmpty(overrideId) || _runner.Database == null) return null;

            IScenario overrideScenario = _runner.Database.GetScenario(overrideId);
            if (overrideScenario != null)
            {
                Debug.Log($"[ScenarioStarter] Debug override is on: playing '{overrideId}' instead of the entry scenario.", this);
                return overrideScenario;
            }

            Debug.LogWarning($"[ScenarioStarter] Debug override scenario '{overrideId}' is not in the database. Playing the entry scenario.", this);
#endif
            return null;
        }

        private async UniTask<bool> WaitForDialogueHandlerAsync(CancellationToken ct)
        {
            if (_runner.OnDialogueRequested != null) return true;

            (bool isCanceled, int finishedFirst) = await UniTask.WhenAny(
                _runner.WaitForDialogueReadyAsync(ct),
                UniTask.Delay(TimeSpan.FromSeconds(_dialogueHandlerWaitSeconds), DelayType.Realtime, PlayerLoopTiming.Update, ct)
            ).SuppressCancellationThrow();
            if (isCanceled) return false;

            if (finishedFirst == DialogueHandlerWaitTimedOut)
            {
                Debug.LogWarning(
                    $"[ScenarioStarter] Nothing set ScenarioRunner.OnDialogueRequested within {_dialogueHandlerWaitSeconds} seconds. " +
                    "The entry scenario plays anyway, and its dialogue lines have nothing to show them.", this);
            }

            return true;
        }
    }
}