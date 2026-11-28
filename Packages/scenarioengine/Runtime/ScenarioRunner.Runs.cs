using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;

namespace ScenarioEngine
{
    // Starting, restoring, stopping and finishing runs, and capturing their save state.
    public partial class ScenarioRunner
    {
        // Public entry points.

        public UniTask<ScenarioRunResult> PlayScenarioAsync(IScenario scenario)
        {
            return PlayScenarioAsync(scenario, null, CancellationToken.None);
        }

        public UniTask<ScenarioRunResult> PlayScenarioAsync(IScenario scenario, ScenarioRunOptions options)
        {
            return PlayScenarioAsync(scenario, options, CancellationToken.None);
        }

        public UniTask<ScenarioRunResult> PlayScenarioAsync(IScenario scenario, ScenarioRunOptions options,
            CancellationToken cancellationToken)
        {
            if (scenario == null)
            {
                return UniTask.FromResult(RejectOperation(null, -1, "start", "Cannot play a null scenario."));
            }

            if (scenario.Commands == null)
                return UniTask.FromResult(RejectOperation(scenario.ScenarioId, -1, "start", "Scenario command list is null."));

            if (options != null && !TryValidateOverrides(options.VariableOverrides, out string overrideError))
                return UniTask.FromResult(RejectOperation(scenario.ScenarioId, -1, "preview", overrideError));
            if (options != null && options.PreviewStartMode != ScenarioPreviewStartMode.StartCleanAtSelection &&
                options.PreviewStartMode != ScenarioPreviewStartMode.ReplaySetupToSelection)
                return UniTask.FromResult(RejectOperation(scenario.ScenarioId, -1, "preview", "Unsupported preview start mode."));

            if (options != null && (options.StartCommandIndex < 0 || options.StartCommandIndex > scenario.Commands.Count))
            {
                return UniTask.FromResult(RejectOperation(scenario.ScenarioId, options.StartCommandIndex, "preview",
                    "Start command index is outside this scenario's command range."));
            }

            return PlayRequestAsync(scenario, options, ++_runRequestCount, cancellationToken);
        }

        public UniTask<ScenarioRunResult> PlayScenarioFromCommandAsync(IScenario scenario, int commandIndex, ScenarioRunOptions options = null)
        {
            options ??= ScenarioRunOptions.CreatePreview(commandIndex);
            options.StartCommandIndex = commandIndex;
            return PlayScenarioAsync(scenario, options, CancellationToken.None);
        }

        private async UniTask<ScenarioRunResult> PlayRequestAsync(IScenario scenario, ScenarioRunOptions options,
            long runRequestNumber, CancellationToken callerToken)
        {
            await ReplaceActiveRunAsync();

            if (runRequestNumber != _runRequestCount)
                return PublishResult(CreateResult(ScenarioRunStatus.Replaced, scenario.ScenarioId, -1, "queued", "Superseded by a newer request."));
            if (callerToken.IsCancellationRequested)
                return PublishResult(CreateResult(ScenarioRunStatus.Cancelled, scenario.ScenarioId, -1, "queued", "Request was cancelled before it started."));

            ResetState(options, scenario.ScenarioId, callerToken);
            _previewRootScenario = scenario;
            IsPreviewSetup = options?.PreviewStartMode == ScenarioPreviewStartMode.ReplaySetupToSelection;
            ScenarioRunResult result;
            try
            {
                Stage.Clear();
                ShowStageInstantly();
                _cts.Token.ThrowIfCancellationRequested();
                await RunScenarioChainAsync(scenario, _cts.Token, null, IsPreviewSetup ? 0 : options?.StartCommandIndex ?? 0);
                if (IsPreviewSetup && LastFailure == null && _previewSetupBlockReason == null)
                    BlockPreviewSetup(scenario.ScenarioId, options.StartCommandIndex,
                        "Authored flow ended before reaching the selected command in the root scenario.");
            }
            catch (OperationCanceledException)
            {
                if (LastFailure == null) WasCancelled = true;
            }
            catch (Exception exception)
            {
                ReportFailure(scenario.ScenarioId, _lastCommandIndex, null, "normal", "Scenario execution failed.", exception);
            }
            finally
            {
                result = CompleteRun(GetFinalRunStatus());
            }

            return result;
        }

        /// <summary>A newer Play, Restore or Stop request cancels the active run and waits for it to finish.</summary>
        private async UniTask ReplaceActiveRunAsync()
        {
            if (!_isRunning) return;
            UniTask<ScenarioRunResult> previousCompletion = _runCompletionSource.Task;
            CancelActiveRun(ScenarioRunStatus.Replaced);
            await previousCompletion;
        }

        /// <summary>Status for the finished run: failure wins, then cancellation, then a blocked preview setup.</summary>
        private ScenarioRunStatus GetFinalRunStatus()
        {
            if (LastFailure != null) return ScenarioRunStatus.Failed;
            if (WasCancelled) return _cancellationStatus;
            if (_previewSetupBlockReason != null) return ScenarioRunStatus.PreviewSetupBlocked;
            return ScenarioRunStatus.Completed;
        }

        public UniTask<ScenarioRunResult> RestoreStateAsync(SequencerState state)
        {
            ScenarioSaveStateValidator saveStateValidator =
                new ScenarioSaveStateValidator(Database, _saveCompatibilityVersion, GetBlackboardSchemaHash());
            if (!saveStateValidator.TryValidate(state, out string validationError))
            {
                return UniTask.FromResult(RejectOperation(null, -1, "restore", validationError));
            }

            string rootScenarioId = state.CallStack[0].ScenarioId;
            IScenario rootScenario = Database.GetScenario(rootScenarioId);
            if (rootScenario == null)
            {
                return UniTask.FromResult(RejectOperation(rootScenarioId, -1, "restore", "Root scenario was not found in the database."));
            }

            string stageProblem = FindSavedStageProblem(state.StageJson);
            if (stageProblem != null) return UniTask.FromResult(RejectOperation(rootScenarioId, -1, "restore", stageProblem));

            return RestoreRequestAsync(state, rootScenario, ++_runRequestCount);
        }

        private async UniTask<ScenarioRunResult> RestoreRequestAsync(SequencerState state, IScenario rootScenario, long runRequestNumber)
        {
            bool hadStage = AttachedStage != null;
            string lookProblem = FindSavedLookProblem(state.StageJson);
            if (runRequestNumber != _runRequestCount)
                return PublishResult(CreateResult(ScenarioRunStatus.Replaced, rootScenario.ScenarioId, -1, "restore", "Superseded by a newer request."));
            if (lookProblem != null) return RejectOperation(rootScenario.ScenarioId, -1, "restore", lookProblem);

            await ReplaceActiveRunAsync();

            if (runRequestNumber != _runRequestCount)
                return PublishResult(CreateResult(ScenarioRunStatus.Replaced, rootScenario.ScenarioId, -1, "restore", "Superseded by a newer request."));

            ResetState(null, rootScenario.ScenarioId, CancellationToken.None);
            if (_activeResult != null) _activeResult.ExecutionMode = "restore";
            ScenarioRunResult result;
            try
            {
                if (TryShowSavedStage(state.StageJson, hadStage, out string stageProblem))
                    await ReplaySavedRunAsync(state, rootScenario);
                else
                    ReportFailure(rootScenario.ScenarioId, -1, null, "restore", stageProblem);
            }
            catch (OperationCanceledException)
            {
                if (LastFailure == null) WasCancelled = true;
            }
            catch (Exception exception)
            {
                ReportFailure(rootScenario.ScenarioId, _lastCommandIndex, null, "restore", "Scenario restore failed.", exception);
            }
            finally
            {
                IsRestoring = false;
                _activeRestorePath = null;
                result = CompleteRun(GetFinalRunStatus());
            }

            return result;
        }

        private async UniTask ReplaySavedRunAsync(SequencerState state, IScenario rootScenario)
        {
            ApplySavedStateBeforeReplay(state);
            IsRestoring = true;
            _cts.Token.ThrowIfCancellationRequested();
            Queue<ScenarioFrame> restoreQueue = new Queue<ScenarioFrame>(CloneFrames(state.CallStack));
            _activeRestorePath = restoreQueue;
            await RunScenarioChainAsync(rootScenario, _cts.Token, restoreQueue);
            if (LastFailure != null || restoreQueue.Count == 0) return;

            ScenarioFrame expectedFrame = restoreQueue.Peek();
            ReportFailure(expectedFrame.ScenarioId, expectedFrame.CommandIndex, null, "restore",
                $"Saved scenario path did not reach '{expectedFrame.ScenarioId}' invocation {expectedFrame.InvocationOrdinal}.");
        }

        private string FindSavedStageProblem(string stageJson)
        {
            if (AttachedStage == null) return null;

            ScenarioStage savedStage = new ScenarioStage();
            savedStage.LoadFromJson(stageJson);
            foreach (StagedCharacter staged in savedStage.Characters)
            {
                string problem = StageCommandValidation.FindCharacter(this, staged.Id, out CharacterProfile profile);
                problem ??= StageCommandValidation.FindShowProblem(this, profile, staged.Pose, staged.Slot);
                if (problem != null) return $"Saved stage character '{staged.Id}' can't be shown. {problem}";
            }

            return null;
        }

        private string FindSavedLookProblem(string stageJson)
        {
            CharacterStage stage = AttachedStage;
            if (stage == null) return null;

            ScenarioStage savedStage = new ScenarioStage();
            savedStage.LoadFromJson(stageJson);
            foreach (StagedCharacter staged in savedStage.Characters)
            {
                if (!Characters.TryFind(staged.Id, out CharacterProfile profile)) continue;
                string problem = stage.FindTrialShowProblem(profile, staged);
                if (problem != null) return $"Saved stage character '{staged.Id}' can't be shown. {problem}";
            }

            return null;
        }

        private bool TryShowSavedStage(string stageJson, bool hadStage, out string problem)
        {
            problem = null;
            bool isShown = false;
            try
            {
                Stage.LoadFromJson(stageJson);
                ShowStageInstantly();
                problem = FindSavedCharacterMissingFromStage(hadStage);
                isShown = problem == null;
            }
            finally
            {
                if (!isShown)
                {
                    Stage.Clear();
                    ShowStageInstantly();
                }
            }

            return isShown;
        }

        private string FindSavedCharacterMissingFromStage(bool hadStage)
        {
            if (AttachedStage == null)
            {
                return hadStage && Stage.Characters.Count > 0
                    ? "The Character Stage was detached while the save was being restored."
                    : null;
            }

            foreach (StagedCharacter staged in Stage.Characters)
            {
                if (!AttachedStage.IsShowing(staged.Id))
                    return $"Saved stage character '{staged.Id}' could not be shown on the Character Stage.";
            }

            return null;
        }

        private void ApplySavedStateBeforeReplay(SequencerState state)
        {
            Blackboard.Clear();
            ApplyPreset(_defaultPreset);
            if (!string.IsNullOrEmpty(state.BlackboardJson))
                Blackboard.LoadFromJson(state.BlackboardJson);
            _random.State = state.RandomState;
            if (state.DecisionHistory == null) return;
            for (int decisionIndex = 0; decisionIndex < state.DecisionHistory.Count; decisionIndex++)
            {
                ScenarioDecision decision = state.DecisionHistory[decisionIndex];
                if (decision != null) _decisionHistory.Add(decision.Clone());
            }
        }

        // State snapshot.

        public UniTask<ScenarioStateCaptureResult> CaptureStateAsync(CancellationToken ct = default)
        {
            if (ct.IsCancellationRequested)
            {
                return UniTask.FromResult(new ScenarioStateCaptureResult(ScenarioCaptureStatus.Cancelled, null,
                    "State capture was cancelled."));
            }

            if (!_isRunning || _checkpointCommand == null || _currentStack.Count == 0)
            {
                return UniTask.FromResult(new ScenarioStateCaptureResult(ScenarioCaptureStatus.NotSaveableNow, null,
                    "State can only be captured while dialogue or choice is at a checkpoint."));
            }

            if (Database == null || _currentScenarioInstances.Count != _currentStack.Count)
            {
                return UniTask.FromResult(new ScenarioStateCaptureResult(ScenarioCaptureStatus.NotSaveableNow, null,
                    "State can only be captured for a catalog-backed scenario path."));
            }

            for (int frameIndex = 0; frameIndex < _currentStack.Count; frameIndex++)
            {
                ScenarioFrame frame = _currentStack[frameIndex];
                IScenario catalogScenario = GetCatalogScenario(frame.ScenarioId);
                if (catalogScenario == null || !ReferenceEquals(catalogScenario, _currentScenarioInstances[frameIndex]) ||
                    string.IsNullOrEmpty(Database.GetContentHash(frame.ScenarioId)))
                {
                    return UniTask.FromResult(new ScenarioStateCaptureResult(ScenarioCaptureStatus.NotSaveableNow, null,
                        $"Scenario '{frame.ScenarioId}' is not the active catalog version and cannot be saved."));
                }
            }

            // Runner mutations and this copy both run on the main thread without yielding.
            SequencerState state = new SequencerState
            {
                CallStack = CloneFrames(_currentStack),
                BlackboardJson = Blackboard.ToJson(),
                BlackboardSchemaHash = GetBlackboardSchemaHash(),
                DecisionHistory = CloneDecisions(),
                RandomState = _random.State,
                StageJson = Stage.ToJson(),
                CommandPhase = _checkpointPhase,
                DatabaseIdentity = Database == null ? null : Database.DatabaseIdentity,
                SaveCompatibilityVersion = _saveCompatibilityVersion,
            };
            return UniTask.FromResult(new ScenarioStateCaptureResult(ScenarioCaptureStatus.Captured, state, null));
        }

        internal void SetCheckpoint(CommandBase command, ScenarioCommandPhase phase)
        {
            _checkpointCommand = command;
            _checkpointPhase = phase;
        }

        internal void ClearCheckpoint(CommandBase command)
        {
            if (_checkpointCommand != command) return;
            _checkpointCommand = null;
        }

        // Helpers.

        private void ResetState(ScenarioRunOptions options, string rootScenarioId, CancellationToken callerToken)
        {
            _cts?.Dispose();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
            _runCompletionSource = new UniTaskCompletionSource<ScenarioRunResult>();
            _currentStack.Clear();
            _currentScenarioInstances.Clear();
            _pendingGoToScenarioId = null;
            IsFastForwarding = false;
            LastFailure = null;
            LastResult = null;
            _runOptions = options ?? new ScenarioRunOptions();
            _random.State = _runOptions.RandomSeed ?? (uint)Guid.NewGuid().GetHashCode();
            IsPreviewSetup = false;
            PendingPreviewChoice = null;
            _previewSetupBlockReason = null;
            _usedPreviewDecisions.Clear();
            _traceHistory.Clear();
            _decisionHistory.Clear();
            _restoreDecisionVisits.Clear();
            _scenarioInvocationOrdinals.Clear();
            WasCancelled = false;
            _cancellationStatus = ScenarioRunStatus.Cancelled;
            _runId = Guid.NewGuid().ToString("N");
            _activeResult = new ScenarioRunResult
            {
                RunId = _runId,
                RootScenarioId = rootScenarioId,
                LastScenarioId = rootScenarioId,
                ExecutionMode = IsRestoring ? "restore" : "normal",
                Status = ScenarioRunStatus.Completed,
            };
            _traceSequence = 0;
            _flowTransitionCount = 0;
            _lastCommandIndex = -1;
            _isRunning = true;

            if (_runOptions.ResetBlackboard)
            {
                Blackboard.Clear();
                if (_runOptions.ApplyDefaultPreset) ApplyPreset(_defaultPreset);
            }

            for (int overrideIndex = 0; overrideIndex < _runOptions.VariableOverrides.Count; overrideIndex++)
            {
                ScenarioVariableOverride variableOverride = _runOptions.VariableOverrides[overrideIndex];
                if (variableOverride == null) continue;
                if (_defaultPreset != null && !_defaultPreset.TryValidateOverride(variableOverride, out string validationError, GetVariableType))
                {
                    Debug.LogWarning($"[ScenarioEngine] Preview override rejected: {validationError}");
                    continue;
                }
                if (!variableOverride.ApplyTo(Blackboard))
                    Debug.LogWarning($"[ScenarioEngine] Preview override '{variableOverride.Key}' could not be applied.");
            }
        }

        private ScenarioRunResult CompleteRun(ScenarioRunStatus status)
        {
            ScenarioRunResult result = _activeResult ?? CreateResult(status, null, -1, "unknown", "Run completed.");
            result.Status = status;
            if (status == ScenarioRunStatus.PreviewSetupBlocked) result.Message = _previewSetupBlockReason;
            if (_isDestroyed) return result;
            if (LastFailure != null)
            {
                result.LastScenarioId = LastFailure.ScenarioId;
                result.CommandIndex = LastFailure.CommandIndex;
                result.ExecutionMode = LastFailure.ExecutionMode;
                result.Message = LastFailure.Message;
                result.ExceptionDetails = LastFailure.Exception?.ToString();
            }
            else if (string.IsNullOrEmpty(result.Message))
            {
                result.Message = status.ToString();
                result.CommandIndex = _lastCommandIndex;
            }

            LastResult = result;
            UniTaskCompletionSource<ScenarioRunResult> completion = _runCompletionSource;
            _runCompletionSource = null;
            _activeResult = null;
            _isRunning = false;
            IsRestoring = false;
            IsPreviewSetup = false;
            _previewRootScenario = null;
            _usedPreviewDecisions.Clear();
            IsFastForwarding = false;
            _pendingGoToScenarioId = null;
            _checkpointCommand = null;
            _activeRestorePath = null;
            _runOptions = null;
            _cts?.Dispose();
            _cts = null;
            InvokeSafely(OnScenarioRunEnd, "run end");
            completion?.TrySetResult(result);
            InvokeSafely(OnRunCompleted, result, "run completed");
            return result;
        }

        private bool TryValidateOverrides(IReadOnlyList<ScenarioVariableOverride> overrides, out string error)
        {
            error = null;
            if (overrides == null) return true;
            if (_defaultPreset != null) return _defaultPreset.TryValidateOverrides(overrides, out error, GetVariableType);

            HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
            for (int overrideIndex = 0; overrideIndex < overrides.Count; overrideIndex++)
            {
                ScenarioVariableOverride variableOverride = overrides[overrideIndex];
                if (variableOverride == null || !keys.Add(variableOverride.Key))
                {
                    error = "Preview overrides contain a null value or duplicate key.";
                    return false;
                }

                if (!variableOverride.ApplyTo(new ScenarioBlackboard()))
                {
                    error = $"Preview override '{variableOverride.Key}' has an invalid value.";
                    return false;
                }
            }

            return true;
        }

        private List<ScenarioFrame> CloneFrames(IReadOnlyList<ScenarioFrame> frames)
        {
            List<ScenarioFrame> result = new List<ScenarioFrame>(frames.Count);
            for (int i = 0; i < frames.Count; i++)
            {
                ScenarioFrame frame = frames[i]?.Clone();
                if (frame != null && Database != null)
                {
                    frame.ScenarioContentHash = Database.GetContentHash(frame.ScenarioId);
                }
                result.Add(frame);
            }

            return result;
        }

        private List<ScenarioDecision> CloneDecisions()
        {
            List<ScenarioDecision> result = new List<ScenarioDecision>(_decisionHistory.Count);
            for (int decisionIndex = 0; decisionIndex < _decisionHistory.Count; decisionIndex++)
            {
                ScenarioDecision decision = _decisionHistory[decisionIndex];
                if (decision != null) result.Add(decision.Clone());
            }

            return result;
        }

        private void ReportFailure(string scenarioId, int commandIndex, CommandBase command, string executionMode,
            string message, Exception exception = null, bool writeLog = true)
        {
            if (LastFailure != null) return;
            ScenarioExecutionFailure failure = new ScenarioExecutionFailure(scenarioId, commandIndex, command, executionMode, message, exception);
            LastFailure = failure;
            if (_activeResult != null)
            {
                _activeResult.LastScenarioId = scenarioId;
                _activeResult.CommandIndex = commandIndex;
                _activeResult.ExecutionMode = executionMode;
                _activeResult.Message = message;
                _activeResult.ExceptionDetails = exception?.ToString();
            }
            if (writeLog)
                Debug.LogError($"[ScenarioRunner] {failure}{(exception == null ? string.Empty : $"\n{exception}")}", this);
            RecordTrace(ScenarioTraceEventKind.CommandFailed, scenarioId, commandIndex, message);
            InvokeSafely(OnExecutionFailed, failure, "execution failed");
            if (command != null)
            {
                InvokeSafely(OnCommandError, scenarioId, commandIndex, command, "command error");
            }
        }

        private ScenarioRunResult RejectOperation(string scenarioId, int commandIndex, string executionMode, string message)
        {
            ScenarioRunResult result = CreateResult(ScenarioRunStatus.Failed, scenarioId, commandIndex, executionMode, message);
            result.Message = message;
            if (!_isRunning)
            {
                ScenarioExecutionFailure failure = new ScenarioExecutionFailure(scenarioId, commandIndex, null, executionMode, message, null);
                LastFailure = failure;
                LastResult = result;
                Debug.LogError($"[ScenarioRunner] {failure}", this);
                InvokeSafely(OnExecutionFailed, failure, "execution failed");
            }
            return PublishResult(result);
        }

        private ScenarioRunResult PublishResult(ScenarioRunResult result)
        {
            InvokeSafely(OnRunCompleted, result, "run completed");
            return result;
        }

        private ScenarioRunResult CreateResult(ScenarioRunStatus status, string scenarioId, int commandIndex,
            string executionMode, string message)
        {
            return new ScenarioRunResult
            {
                RunId = Guid.NewGuid().ToString("N"),
                RootScenarioId = scenarioId,
                LastScenarioId = scenarioId,
                CommandIndex = commandIndex,
                ExecutionMode = executionMode,
                Status = status,
                Message = message,
            };
        }
    }
}