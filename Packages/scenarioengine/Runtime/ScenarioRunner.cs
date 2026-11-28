using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;

namespace ScenarioEngine
{
    public partial class ScenarioRunner : MonoBehaviour
    {
        public const int MaxNestingDepth = 32;
        public const int DefaultMaxFlowTransitionsPerRun = 10000;
        [SerializeField, Min(1)] private int _maxFlowTransitionsPerRun = DefaultMaxFlowTransitionsPerRun;
        private ICommandPreparer _commandPreparer;

        public CharacterCast Characters => Database != null ? Database.Characters : null;

        public ScenarioStage Stage { get; } = new ScenarioStage();

        public CharacterStage AttachedStage { get; private set; }

        public bool AllowsMissingCharacterStage => _runOptions != null && _runOptions.AllowMissingCharacterStage;

        public void AttachStage(CharacterStage stage)
        {
            AttachedStage = stage;
            if (stage != null) stage.ShowInstantly(Stage);
        }

        public void DetachStage(CharacterStage stage)
        {
            if (AttachedStage == stage) AttachedStage = null;
        }

        internal async UniTask PlayStageTransitionAsync(StageTransition transition, CharacterProfile profile, float seconds,
            bool wait, bool instant, CancellationToken ct)
        {
            CharacterStage stage = AttachedStage;
            if (stage == null) return;
            float duration = seconds >= 0f ? seconds : Characters.Defaults.TransitionSeconds;
            UniTask playing = stage.PlayAsync(transition, profile, duration, instant, ct);
            if (!wait || instant)
            {
                playing.Forget();
                return;
            }

            await playing;
            ct.ThrowIfCancellationRequested();
        }

        private void ShowStageInstantly()
        {
            if (AttachedStage != null) AttachedStage.ShowInstantly(Stage);
        }

        public ScenarioDatabase Database;
        [SerializeField, Min(1)] private int _saveCompatibilityVersion = 1;

        [SerializeField,
         Tooltip(
             "Optional. Default variable values written to the blackboard at session start, before any scenario runs. Saved game data applied afterward will overwrite individual keys.")]
        private ScenarioBlackboardPreset _defaultPreset;

        /// <summary>The preset currently wired to this engine, if any.</summary>
        public ScenarioBlackboardPreset DefaultPreset => _defaultPreset;

        private CancellationTokenSource _cts;
        private UniTaskCompletionSource<ScenarioRunResult> _runCompletionSource;
        private ScenarioRunResult _activeResult;
        private ScenarioRunStatus _cancellationStatus = ScenarioRunStatus.Cancelled;
        // Counts accepted Play, Restore and Stop requests, including requests that replace queued starts.
        private long _runRequestCount;
        private int _lastCommandIndex = -1;
        private int _flowTransitionCount;
        private bool _isDestroyed;
        private CommandBase _checkpointCommand;
        private ScenarioCommandPhase _checkpointPhase;

        // NOTE: This behaves as a LIFO stack where the end of the list is treated as the top.
        // We intentionally use List<ScenarioFrame> instead of Stack<ScenarioFrame> because other
        // parts of the system rely on indexed access / inspection of the stack contents.
        private readonly List<ScenarioFrame> _currentStack = new List<ScenarioFrame>();
        private readonly List<IScenario> _currentScenarioInstances = new List<IScenario>();
        private string _pendingGoToScenarioId;
        private bool _isRunning;
        private ScenarioRunOptions _runOptions;
        private IScenario _previewRootScenario;
        private string _previewSetupBlockReason;
        private readonly HashSet<ScenarioPreviewDecision> _usedPreviewDecisions = new HashSet<ScenarioPreviewDecision>();
        public bool IsPreviewSetup { get; private set; }
        public ScenarioPreviewChoice PendingPreviewChoice { get; private set; }
        private readonly List<ScenarioTraceEvent> _traceHistory = new List<ScenarioTraceEvent>();
        private readonly List<ScenarioDecision> _decisionHistory = new List<ScenarioDecision>();
        private readonly Dictionary<string, int> _restoreDecisionVisits = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _scenarioInvocationOrdinals = new Dictionary<string, int>(StringComparer.Ordinal);
        private string _runId;
        private int _traceSequence;

        /// <summary>
        /// Generator behind random() in @set and set:. Seeded per run from <see cref="ScenarioRunOptions.RandomSeed"/>
        /// (or a fresh seed), saved in <see cref="SequencerState.RandomState"/> and put back on restore, so a loaded
        /// game and a replayed preview roll the same numbers.
        /// </summary>
        private readonly ScenarioRandom _random = new ScenarioRandom(0u);

        /// <summary>Current random() generator state; it changes every time a scenario rolls.</summary>
        public uint RandomState => _random.State;

        // Blackboard.

        /// <summary>
        /// Persistent variable store for this session. Always starts empty.
        /// Call <see cref="ScenarioBlackboard.LoadFromJson"/> to restore saved state.
        /// Variables survive across scenario chains; call <see cref="ResetBlackboard"/> to clear explicitly.
        /// </summary>
        public ScenarioBlackboard Blackboard { get; } = new ScenarioBlackboard();

        public bool IsRunning => _isRunning;
        public int MaxFlowTransitionsPerRun => Mathf.Max(1, _maxFlowTransitionsPerRun);
        public bool AllowHeadlessFallback => _runOptions != null && _runOptions.AllowHeadlessFallback;
        public IReadOnlyList<ScenarioTraceEvent> TraceHistory => _traceHistory;
        public IReadOnlyList<ScenarioDecision> DecisionHistory => _decisionHistory;
        public string RunId => _runId;
        public bool WasCancelled { get; private set; }

        /// <summary>Clears all blackboard variables. Does not affect in-progress scenario execution.</summary>
        public void ResetBlackboard() => Blackboard.Clear();

        /// <summary>Lets the active command's UI report an expected failure without throwing.</summary>
        public bool FailCurrentCommand(string message)
        {
            if (!_isRunning || _currentStack.Count == 0 || _currentScenarioInstances.Count != _currentStack.Count)
                return false;
            if (LastFailure != null) return true;
            ScenarioFrame frame = _currentStack[_currentStack.Count - 1];
            IScenario scenario = _currentScenarioInstances[_currentScenarioInstances.Count - 1];
            if (frame.CommandIndex < 0 || frame.CommandIndex >= scenario.Commands.Count) return false;
            CommandBase command = scenario.Commands[frame.CommandIndex];
            if (command == null) return false;
            command.MarkFailed(message ?? "The active command could not complete.");
            ReportFailure(scenario.ScenarioId, frame.CommandIndex, command,
                _activeResult?.ExecutionMode ?? "normal", command.ErrorMessage);
            return true;
        }

        /// <summary>
        /// Applies <paramref name="preset"/> on top of the current blackboard state.
        /// Existing keys not present in the preset are left untouched.
        /// Pass null to no-op.
        /// </summary>
        public void ApplyPreset(ScenarioBlackboardPreset preset)
        {
            if (preset != null) preset.ApplyTo(Blackboard);
        }

        public void SetCommandPreparer(ICommandPreparer commandPreparer)
        {
            _commandPreparer = commandPreparer;
        }

        private void Awake()
        {
            _dialogueReadyTcs = new UniTaskCompletionSource();
            _choiceReadyTcs = new UniTaskCompletionSource();
            ApplyPreset(_defaultPreset);
            Blackboard.OnVariableChanged += HandleBlackboardVariableChanged;
        }

        public bool IsFastForwarding { get; private set; }

        /// <summary>
        /// True while a <see cref="RestoreStateAsync"/> replay is in progress.
        /// During this window commands use <see cref="CommandBase.ExecuteStateRestoreAsync"/>
        /// instead of <see cref="CommandBase.ExecuteFastForwardAsync"/>, which lets stateful
        /// commands (e.g. SetVariable) no-op while visual/world commands still replay.
        /// Distinct from <see cref="IsFastForwarding"/> which is player-initiated skip.
        /// </summary>
        public bool IsRestoring { get; private set; }

        // Held during a restore pass so ExecuteNestedScenarioAsync can forward remaining
        // frames into nested scenarios rather than replaying them from index 0.
        private Queue<ScenarioFrame> _activeRestorePath;

        // Per-command events.

        /// <summary>Fired just before a command executes. Args: scenarioId, commandIndex, command.</summary>
        public event Action<string, int, CommandBase> OnBeforeCommandExecute;

        /// <summary>Fired just after a command executes. Args: scenarioId, commandIndex, command.</summary>
        public event Action<string, int, CommandBase> OnAfterCommandExecute;

        /// <summary>Fired when a command has set HasError after execution. Args: scenarioId, commandIndex, command.</summary>
        public event Action<string, int, CommandBase> OnCommandError;

        /// <summary>Fired when a command or restore request fails with execution context.</summary>
        public event Action<ScenarioExecutionFailure> OnExecutionFailed;
        public event Action<ScenarioRunResult> OnRunCompleted;
        public event Action<ScenarioTraceEvent> OnTrace;
        public event Action<ScenarioDecision> OnDecisionRecorded;

        public ScenarioExecutionFailure LastFailure { get; private set; }
        public ScenarioRunResult LastResult { get; private set; }

        // Scenario-level lifecycle events.

        /// <summary>Fired when a scenario begins executing. Arg: scenarioId.</summary>
        public event Action<string> OnScenarioStart;

        /// <summary>Fired when a scenario finishes or is cancelled. Arg: scenarioId.</summary>
        public event Action<string> OnScenarioEnd;

        /// <summary>
        /// Fired when the complete top-level scenario run finishes or is cancelled.
        /// Unlike <see cref="OnScenarioEnd"/>, this does not fire for nested scenarios
        /// or intermediate scenarios in a GoTo chain.
        /// </summary>
        public event Action OnScenarioRunEnd;

        // Dialogue UI callback.

        private Func<CharacterProfile, string, string, CancellationToken, UniTask> _onDialogueRequested;
        private UniTaskCompletionSource _dialogueReadyTcs = new UniTaskCompletionSource();

        public Func<CharacterProfile, string, string, CancellationToken, UniTask> OnDialogueRequested
        {
            get => _onDialogueRequested;
            set
            {
                _onDialogueRequested = value;
                if (value != null)
                {
                    _dialogueReadyTcs.TrySetResult();
                }
            }
        }

        /// <summary>
        /// Returns immediately if a dialogue subscriber is already assigned.
        /// Otherwise waits until <see cref="OnDialogueRequested"/> is set to a
        /// non-null value, or <paramref name="ct"/> is cancelled.
        /// </summary>
        public UniTask WaitForDialogueReadyAsync(CancellationToken ct = default)
        {
            if (_onDialogueRequested != null) return UniTask.CompletedTask;
            return _dialogueReadyTcs.Task.AttachExternalCancellation(ct);
        }

        // Choice UI callback.

        private Func<List<ResolvedChoice>, CancellationToken, UniTask<int>> _onChoiceRequested;
        private UniTaskCompletionSource _choiceReadyTcs = new UniTaskCompletionSource();

        /// <summary>
        /// Subscribe to this delegate to show choices to the player.
        /// The delegate receives the list of options and must return the index of the chosen option.
        /// A missing subscriber fails normal choices. Explicit headless fallback selects the first enabled choice.
        /// Setting a non-null value signals any pending WaitForChoiceReadyAsync callers.
        /// </summary>
        public Func<List<ResolvedChoice>, CancellationToken, UniTask<int>> OnChoiceRequested
        {
            get => _onChoiceRequested;
            set
            {
                _onChoiceRequested = value;
                if (value != null)
                {
                    _choiceReadyTcs.TrySetResult();
                }
            }
        }

        /// <summary>
        /// Returns immediately if a choice subscriber is already assigned.
        /// Otherwise waits until <see cref="OnChoiceRequested"/> is set to a
        /// non-null value, or <paramref name="ct"/> is cancelled.
        /// </summary>
        public UniTask WaitForChoiceReadyAsync(CancellationToken ct = default)
        {
            if (_onChoiceRequested != null) return UniTask.CompletedTask;
            return _choiceReadyTcs.Task.AttachExternalCancellation(ct);
        }

        public Func<string, CancellationToken, UniTask<string>> OnTextInputRequested { get; set; }

        /// <summary>
        /// Fired after the player confirms a choice.
        /// Args: choiceId (the authored ChoiceEntry.ChoiceId; null or empty for an unnamed option), selectedIndex.
        /// Subscribe here to record player decisions for save data, analytics, etc.
        /// </summary>
        public event Action<string, int> OnChoiceMade;

        /// <summary>Raises <see cref="OnChoiceMade"/>. Called by CommandChoice after a selection is confirmed.</summary>
        public void NotifyChoiceMade(string choiceId, int selectedIndex) =>
            InvokeSafely(OnChoiceMade, choiceId, selectedIndex, "choice made");

        public void NotifyChoiceMade(CommandBase command, ChoiceEntry choice, int selectedIndex)
        {
            int visitOrdinal = 0;
            for (int decisionIndex = 0; decisionIndex < _decisionHistory.Count; decisionIndex++)
            {
                ScenarioDecision existing = _decisionHistory[decisionIndex];
                if (string.Equals(existing.ScenarioId, command.OwnerScenarioId, StringComparison.Ordinal) &&
                    existing.CommandIndex == command.CommandIndex) visitOrdinal++;
            }

            ScenarioDecision decision = new ScenarioDecision
            {
                ScenarioId = command.OwnerScenarioId,
                ScenarioContentHash = Database != null ? Database.GetContentHash(command.OwnerScenarioId) : null,
                InvocationOrdinal = _currentStack.Count == 0 ? 0 : _currentStack[_currentStack.Count - 1].InvocationOrdinal,
                CommandIndex = command.CommandIndex,
                VisitOrdinal = visitOrdinal,
                ChoiceId = choice.ChoiceId,
                SelectedIndex = selectedIndex,
                TargetScenarioId = choice.ResolvedTargetId,
            };
            _decisionHistory.Add(decision);
            InvokeSafely(OnChoiceMade, choice.ChoiceId, selectedIndex, "choice made");
            InvokeSafely(OnDecisionRecorded, decision, "decision recorded");
            RecordTrace(ScenarioTraceEventKind.ChoiceSelected, command.OwnerScenarioId, command.CommandIndex,
                $"Choice {DescribeChoice(choice.ChoiceId, selectedIndex)} selected -> '{choice.ResolvedTargetId}'.", null, decision);
        }

        /// <summary>Choice IDs are optional; an unnamed option matches only another unnamed option.</summary>
        internal static bool IsSameChoiceId(string left, string right)
            => string.Equals(string.IsNullOrEmpty(left) ? null : left, string.IsNullOrEmpty(right) ? null : right, StringComparison.Ordinal);

        internal static string DescribeChoice(string choiceId, int optionIndex)
            => string.IsNullOrEmpty(choiceId) ? $"option {optionIndex + 1}" : $"'{choiceId}'";

        // Controls.
        public void TriggerFastForward() => IsFastForwarding = true;
        public void StopFastForward() => IsFastForwarding = false;

        public void StopScenario()
        {
            // Stop is a replacement request too: queued Play/Restore calls must not restart it.
            _runRequestCount++;
            CancelActiveRun(ScenarioRunStatus.Cancelled);
        }

        private void CancelActiveRun(ScenarioRunStatus status)
        {
            if (!_isRunning) return;
            _cancellationStatus = status;
            _pendingGoToScenarioId = null;
            _checkpointCommand = null;
            IsFastForwarding = false;
            if (_cts != null && !_cts.IsCancellationRequested) _cts.Cancel();
        }

        /// <summary>
        /// Cancels the running scenario and waits for the full async cascade
        /// (command cancellation, cleanup, etc.) to settle before returning.
        /// Safe to call when no scenario is running -- returns immediately.
        /// </summary>
        public async UniTask<ScenarioRunResult> StopScenarioAsync()
        {
            if (!_isRunning) return LastResult;

            // Capture before StopScenario so we have a valid reference to await.
            UniTask<ScenarioRunResult> completion = _runCompletionSource.Task;
            StopScenario();
            return await completion;
        }

        public bool RequestGoToScenario(string scenarioId, CommandBase callingCommand = null)
        {
            if (Database == null || string.IsNullOrWhiteSpace(scenarioId)) return false;
            IScenario exists = callingCommand != null
                ? Database.GetScenario(scenarioId, callingCommand)
                : Database.GetScenario(scenarioId);
            if (exists == null) return false;
            _pendingGoToScenarioId = scenarioId;
            return true;
        }

        /// <summary>
        /// Evaluates a branch or choice condition and records it for the Playback Log. When an if: expression cannot
        /// be evaluated (wrong types, division by zero), <paramref name="command"/> gets the error and callers stop.
        /// </summary>
        public ScenarioConditionGroupEvaluation EvaluateCondition(ConditionGroup group, CommandBase command = null)
        {
            ScenarioConditionGroupEvaluation evaluation = group?.EvaluateDetailed(Blackboard, GetVariableType) ??
                new ScenarioConditionGroupEvaluation { Result = false };
            string scenarioId = command?.OwnerScenarioId;
            int commandIndex = command?.CommandIndex ?? -1;
            if (evaluation.Error != null)
            {
                RecordTrace(ScenarioTraceEventKind.ConditionEvaluated, scenarioId, commandIndex,
                    "Condition could not be evaluated: " + evaluation.Error, evaluation);
                if (command != null) command.MarkFailed($"Condition '{evaluation.Expression}' could not be evaluated: {evaluation.Error}");
                Debug.LogError($"[ScenarioExpression] '{evaluation.Expression}' in {scenarioId} step {commandIndex + 1}: {evaluation.Error}");
                return evaluation;
            }

            RecordTrace(ScenarioTraceEventKind.ConditionEvaluated, scenarioId, commandIndex,
                evaluation.Result ? "Condition passed." : "Condition failed.", evaluation);
            return evaluation;
        }

        /// <summary>
        /// Applies @set or choice set: writes to the blackboard. Nothing is written when one fails.
        /// Callers own the error state and log prefix of their command.
        /// </summary>
        public bool TryApplyAssignments(IReadOnlyList<VariableAssignment> assignments, out string error)
        {
            return VariableAssignment.TryApplyAll(Blackboard, assignments, GetVariableType, out error, _random);
        }

        public bool TryFillPlaceholders(string text, out string shownText, out string error)
        {
            if (!ScenarioPlaceholderText.ContainsBraces(text))
            {
                shownText = text;
                error = null;
                return true;
            }

            ScenarioExpressionInputs inputs = new ScenarioExpressionInputs { Blackboard = Blackboard, GetDeclaredType = GetVariableType };
            return ScenarioPlaceholderText.TryFill(text, inputs, out shownText, out error);
        }

        private List<InferredVariable> _previewInferredVariables;

        /// <summary>Inferred variable types in use: the ones set by <see cref="UsePreviewInferredVariables"/>, otherwise the database's.</summary>
        private List<InferredVariable> InferredVariables => _previewInferredVariables ?? (Database == null ? null : Database.InferredVariables);

        /// <summary>
        /// Previews of unsaved edits pass the types inferred with those edits, because the database only
        /// holds types inferred from saved scenarios. Null goes back to the database's types.
        /// </summary>
        public void UsePreviewInferredVariables(List<InferredVariable> variables) => _previewInferredVariables = variables;

        /// <summary>Type from the blackboard preset, then from the inferred variables; null when neither lists the key.</summary>
        public VariableType? GetVariableType(string key)
        {
            if (_defaultPreset != null && _defaultPreset.Entries != null)
            {
                for (int index = 0; index < _defaultPreset.Entries.Count; index++)
                {
                    BlackboardPresetEntry entry = _defaultPreset.Entries[index];
                    if (entry != null && string.Equals(entry.Key, key, StringComparison.Ordinal)) return entry.Type;
                }
            }

            return InferredVariable.FindType(InferredVariables, key);
        }

        public void NotifyBranchEvaluated(CommandBase command, bool result, string targetId)
        {
            RecordTrace(ScenarioTraceEventKind.BranchSelected, command?.OwnerScenarioId, command?.CommandIndex ?? -1,
                $"Branch {(result ? "true" : "false")} selected -> '{targetId}'.");
        }

        public bool TryGetRestoredDecision(CommandBase command, out ScenarioDecision decision)
        {
            decision = null;
            if (!IsRestoring || command == null) return false;
            string visitKey = command.OwnerScenarioId + "\n" + command.CommandIndex;
            _restoreDecisionVisits.TryGetValue(visitKey, out int visitOrdinal);
            _restoreDecisionVisits[visitKey] = visitOrdinal + 1;
            for (int decisionIndex = 0; decisionIndex < _decisionHistory.Count; decisionIndex++)
            {
                ScenarioDecision candidate = _decisionHistory[decisionIndex];
                if (string.Equals(candidate.ScenarioId, command.OwnerScenarioId, StringComparison.Ordinal) &&
                    candidate.CommandIndex == command.CommandIndex && candidate.VisitOrdinal == visitOrdinal &&
                    candidate.InvocationOrdinal == GetCurrentInvocationOrdinal(command.OwnerScenarioId))
                {
                    decision = candidate;
                    if (command is not CommandChoice choice || choice.Choices == null ||
                        candidate.SelectedIndex < 0 || candidate.SelectedIndex >= choice.Choices.Count)
                        return false;

                    ChoiceEntry source = choice.Choices[candidate.SelectedIndex];
                    return source != null && IsSameChoiceId(source.ChoiceId, candidate.ChoiceId) &&
                           string.Equals(source.ResolvedTargetId, candidate.TargetScenarioId, StringComparison.Ordinal);
                }
            }

            return false;
        }

        private bool HasRestoredDecision(CommandBase command)
        {
            string visitKey = command.OwnerScenarioId + "\n" + command.CommandIndex;
            _restoreDecisionVisits.TryGetValue(visitKey, out int visitOrdinal);
            for (int decisionIndex = 0; decisionIndex < _decisionHistory.Count; decisionIndex++)
            {
                ScenarioDecision candidate = _decisionHistory[decisionIndex];
                if (string.Equals(candidate.ScenarioId, command.OwnerScenarioId, StringComparison.Ordinal) &&
                    candidate.CommandIndex == command.CommandIndex && candidate.VisitOrdinal == visitOrdinal &&
                    candidate.InvocationOrdinal == GetCurrentInvocationOrdinal(command.OwnerScenarioId))
                    return true;
            }
            return false;
        }

        private void OnDestroy()
        {
            _isDestroyed = true;
            StopScenario();
            Blackboard.OnVariableChanged -= HandleBlackboardVariableChanged;
            // Signal completion so anything awaiting the run (e.g. StopScenarioAsync
            // callers) is unblocked immediately. The async cascade's finalizer
            // handles CTS disposal -- doing it here would double-dispose while the
            // cascade still references the CancellationToken.
            if (_runCompletionSource != null)
            {
                ScenarioRunResult destroyedResult = _activeResult ?? CreateResult(ScenarioRunStatus.Cancelled, null, -1, "destroy", "Runner destroyed.");
                destroyedResult.Status = ScenarioRunStatus.Cancelled;
                destroyedResult.Message = "Runner destroyed.";
                _runCompletionSource.TrySetResult(destroyedResult);
                LastResult = destroyedResult;
                _runCompletionSource = null;
                InvokeSafely(OnRunCompleted, destroyedResult, "run completed");
            }
        }

        private void HandleBlackboardVariableChanged(string key, object oldValue, object newValue)
        {
            if (!_isRunning) return;
            ScenarioFrame frame = _currentStack.Count > 0 ? _currentStack[_currentStack.Count - 1] : null;
            RecordTrace(ScenarioTraceEventKind.VariableChanged, frame?.ScenarioId, frame?.CommandIndex ?? -1,
                $"Variable '{key}' changed from '{oldValue ?? "(none)"}' to '{newValue ?? "(removed)"}'.");
        }

        private void RecordTrace(ScenarioTraceEventKind kind, string scenarioId, int commandIndex, string message,
            ScenarioConditionGroupEvaluation conditionEvaluation = null, ScenarioDecision decision = null)
        {
            if (_runOptions != null && !_runOptions.RecordTrace) return;
            ScenarioTraceEvent traceEvent = new ScenarioTraceEvent
            {
                RunId = _runId,
                Sequence = _traceSequence++,
                Kind = kind,
                ScenarioId = scenarioId,
                CommandIndex = commandIndex,
                Message = message,
                ConditionEvaluation = conditionEvaluation,
                Decision = decision?.Clone(),
            };
            _traceHistory.Add(traceEvent);
            if (_traceHistory.Count > 1000) _traceHistory.RemoveAt(0);
            InvokeSafely(OnTrace, traceEvent, "trace");
        }

        private void SetCommandContext(IScenario scenario, int commandIndex, CommandBase command)
        {
            command.OwnerScenario = scenario;
            command.OwnerScenarioId = scenario.ScenarioId;
            command.CommandIndex = commandIndex;
        }

        /// <summary>Preset entries plus inferred variable types, so a changed type rejects old engineering saves.</summary>
        private string GetBlackboardSchemaHash()
        {
            StringBuilder builder = new System.Text.StringBuilder();
            if (_defaultPreset != null && _defaultPreset.Entries != null)
            {
                List<BlackboardPresetEntry> entries = new List<BlackboardPresetEntry>(_defaultPreset.Entries);
                entries.Sort(static (left, right) => string.Compare(left?.Key, right?.Key, StringComparison.Ordinal));
                for (int i = 0; i < entries.Count; i++)
                {
                    BlackboardPresetEntry entry = entries[i];
                    if (entry == null) continue;
                    builder.Append(entry.Key).Append(':').Append((int)entry.Type).Append(':').Append(entry.Value).Append(';');
                }
            }

            if (InferredVariables != null && InferredVariables.Count > 0)
            {
                List<InferredVariable> inferred = new List<InferredVariable>(InferredVariables);
                inferred.Sort(static (left, right) => string.Compare(left?.Key, right?.Key, StringComparison.Ordinal));
                builder.Append("\ninferred:");
                for (int i = 0; i < inferred.Count; i++)
                {
                    if (inferred[i] == null) continue;
                    builder.Append(inferred[i].Key).Append(':').Append((int)inferred[i].Type).Append(';');
                }
            }

            return ScenarioContentHash.Calculate(builder.ToString());
        }

        private static void InvokeSafely<T>(Action<T> callbacks, T value, string eventName)
        {
            ScenarioSubscribers.InvokeEach(callbacks, subscriber => subscriber(value), "ScenarioRunner", eventName);
        }

        private static void InvokeSafely(Action callbacks, string eventName)
        {
            ScenarioSubscribers.InvokeEach(callbacks, subscriber => subscriber(), "ScenarioRunner", eventName);
        }

        private static void InvokeSafely<T1, T2>(Action<T1, T2> callbacks, T1 first, T2 second, string eventName)
        {
            ScenarioSubscribers.InvokeEach(callbacks, subscriber => subscriber(first, second), "ScenarioRunner", eventName);
        }

        private static void InvokeSafely<T1, T2, T3>(Action<T1, T2, T3> callbacks, T1 first, T2 second, T3 third,
            string eventName)
        {
            ScenarioSubscribers.InvokeEach(callbacks, subscriber => subscriber(first, second, third), "ScenarioRunner", eventName);
        }
    }
}