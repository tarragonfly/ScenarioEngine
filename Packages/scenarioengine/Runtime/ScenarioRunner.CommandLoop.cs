using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

namespace ScenarioEngine
{
    // Plays a scenario chain command by command, including nested scenarios and restore replay.
    public partial class ScenarioRunner
    {
        // Core execution.

        private async UniTask RunScenarioChainAsync(IScenario initial, CancellationToken ct,
            Queue<ScenarioFrame> restorePath = null, int initialStartIndex = 0)
        {
            HashSet<string> visitedIds = new HashSet<string>();
            IScenario current = initial;
            while (current != null)
            {
                if (_activeResult != null) _activeResult.LastScenarioId = current.ScenarioId;
                visitedIds.Add(current.ScenarioId);
                _currentStack.Clear();
                _currentScenarioInstances.Clear();
                try
                {
                    await RunScenarioCommandsAsync(current, restorePath, ct, initialStartIndex);
                    ct.ThrowIfCancellationRequested();
                    if (LastFailure != null || _previewSetupBlockReason != null) return;
                    restorePath = null;
                    initialStartIndex = 0;
                }
                catch (OperationCanceledException) when (_pendingGoToScenarioId == null)
                {
                    throw;
                }

                if (_pendingGoToScenarioId == null)
                {
                    // Scenario finished naturally with no redirect
                    break;
                }

                current = TakePendingGoToScenario(current, initial, visitedIds);
                if (current == null) return;
            }
        }

        /// <summary>
        /// Consumes the pending GoTo request and returns the next scenario in the chain.
        /// Returns null when the chain must stop: preview setup redirects away from the
        /// selection, the transition limit is hit, or the target is circular or missing.
        /// </summary>
        private IScenario TakePendingGoToScenario(IScenario current, IScenario initial, HashSet<string> visitedIds)
        {
            if (IsPreviewSetup)
            {
                BlockPreviewSetup(current.ScenarioId, _lastCommandIndex,
                    $"Setup redirects to '{_pendingGoToScenarioId}' and leaves the root selection unreachable. Use Start Clean or select a command on that route.");
                return null;
            }

            string nextId = _pendingGoToScenarioId;
            _pendingGoToScenarioId = null;
            _flowTransitionCount++;
            if (_flowTransitionCount > MaxFlowTransitionsPerRun)
            {
                ReportFailure(current.ScenarioId, _lastCommandIndex, null, ExecutionModeForGoToFailure(),
                    $"Flow transition safety limit of {MaxFlowTransitionsPerRun} was exceeded.");
                return null;
            }
            if (visitedIds.Contains(nextId))
            {
                ReportFailure(current.ScenarioId, _lastCommandIndex, null, "flow-control",
                    $"Circular GoTo detected: scenario '{nextId}' was already visited in this chain.");
                return null;
            }

            IScenario next = Database.GetScenario(nextId);
            if (next == null)
            {
                ReportFailure(initial.ScenarioId, _lastCommandIndex, null, "flow-control",
                    $"GoTo target '{nextId}' was not found in the scenario database.");
            }
            return next;
        }

        /// <summary>Mode label for failures reported between commands: restore or fast-forward replay, otherwise normal play.</summary>
        private string ExecutionModeForGoToFailure()
        {
            if (IsRestoring) return "restore";
            if (IsFastForwarding) return "fast-forward";
            return "normal";
        }

        /// <summary>Runs one scenario's commands, top-level or nested; when restoring, first replays up to the saved frame.</summary>
        internal async UniTask RunScenarioCommandsAsync(IScenario scenario, Queue<ScenarioFrame> restorePath,
            CancellationToken ct, int initialStartIndex = 0)
        {
            if (LastFailure != null || _previewSetupBlockReason != null) return;
            bool isRestoringThisLevel = restorePath != null && restorePath.Count > 0;

            if (!ValidateCommandsBeforeRun(scenario)) return;
            ClearCommandErrors(scenario);

            int startIndex = isRestoringThisLevel
                ? await ReplayCommandsBeforeSavedFrameAsync(scenario, restorePath, ct)
                : initialStartIndex;
            // A failed saved-path replay has already reported its failure.
            if (LastFailure != null) return;

            int invocationOrdinal = isRestoringThisLevel ? GetLastInvocationOrdinal(scenario.ScenarioId) : GetNextInvocationOrdinal(scenario.ScenarioId);
            ScenarioFrame frame = new ScenarioFrame
            {
                ScenarioId = scenario.ScenarioId,
                CommandIndex = startIndex,
                InvocationOrdinal = invocationOrdinal,
            };
            _currentStack.Add(frame);
            _currentScenarioInstances.Add(scenario);
            InvokeSafely(OnScenarioStart, scenario.ScenarioId, "scenario start");
            RecordTrace(ScenarioTraceEventKind.ScenarioStarted, scenario.ScenarioId, startIndex,
                $"Scenario '{scenario.ScenarioId}' started.");
            bool resumesAtStartIndex = isRestoringThisLevel && restorePath.Count == 0;
            try
            {
                for (int i = startIndex; i < scenario.Commands.Count; i++)
                {
                    // Mutate the frame in-place (ScenarioFrame is a class)
                    frame.CommandIndex = i;
                    _lastCommandIndex = i;
                    if (!await ExecuteScenarioStepAsync(scenario, i, resumesAtStartIndex && i == startIndex, ct)) return;
                }
            }
            finally
            {
                if (_currentStack.Count > 0)
                {
                    _currentStack.RemoveAt(_currentStack.Count - 1);
                    _currentScenarioInstances.RemoveAt(_currentScenarioInstances.Count - 1);
                }
                InvokeSafely(OnScenarioEnd, scenario.ScenarioId, "scenario end");
                if (LastFailure == null)
                    RecordTrace(ScenarioTraceEventKind.ScenarioCompleted, scenario.ScenarioId, startIndex,
                        $"Scenario '{scenario.ScenarioId}' completed.");
            }
        }

        /// <summary>Null command lists and broken text IDs stop the scenario before any command runs.</summary>
        private bool ValidateCommandsBeforeRun(IScenario scenario)
        {
            if (scenario.Commands == null)
            {
                ReportFailure(scenario.ScenarioId, -1, null, IsRestoring ? "restore" : "normal",
                    "Scenario command list is null.");
                return false;
            }

            ScenarioTextIds.Apply(scenario.Commands);
            if (!ScenarioTextIds.Validate(scenario.Commands, out string identityError))
            {
                ReportFailure(scenario.ScenarioId, -1, null, IsRestoring ? "restore" : "normal", identityError);
                return false;
            }
            return true;
        }

        /// <summary>Clear any stale error state from a previous run.</summary>
        private static void ClearCommandErrors(IScenario scenario)
        {
            foreach (CommandBase cmd in scenario.Commands)
            {
                if (cmd == null) continue;
                cmd.HasError = false;
                cmd.ErrorMessage = null;
                cmd.ErrorFailedId = null;
            }
        }

        /// <summary>
        /// Dequeues this scenario's saved frame and replays the commands before it in restore
        /// mode. Returns the saved command index to resume from, or -1 after reporting why the
        /// saved path could not be reconstructed.
        /// </summary>
        private async UniTask<int> ReplayCommandsBeforeSavedFrameAsync(IScenario scenario, Queue<ScenarioFrame> restorePath,
            CancellationToken ct)
        {
            ScenarioFrame targetFrame = restorePath.Dequeue();
            int startIndex = targetFrame.CommandIndex;
            int expectedInvocationOrdinal = GetNextInvocationOrdinal(scenario.ScenarioId);
            if (targetFrame.InvocationOrdinal != expectedInvocationOrdinal)
            {
                ReportFailure(scenario.ScenarioId, startIndex, null, "restore",
                    $"Saved invocation {targetFrame.InvocationOrdinal} does not match reconstructed invocation {expectedInvocationOrdinal}.");
                return -1;
            }
            if (startIndex < 0 || startIndex > scenario.Commands.Count)
            {
                ReportFailure(scenario.ScenarioId, startIndex, null, "restore",
                    $"Saved command index {startIndex} is outside this scenario's command range.");
                return -1;
            }

            for (int i = 0; i < startIndex; i++)
            {
                CommandBase restoredCommand = scenario.Commands[i];
                if (restoredCommand == null)
                {
                    ReportFailure(scenario.ScenarioId, i, null, "restore", "Saved path includes a null command.");
                    return -1;
                }

                SetCommandContext(scenario, i, restoredCommand);
                await ExecuteCommandAsync(scenario, i, restoredCommand, "restore", ct);
                ct.ThrowIfCancellationRequested();
                if (LastFailure != null) return -1;
                if (restoredCommand.HasError)
                {
                    ReportFailure(scenario.ScenarioId, i, restoredCommand, "restore", restoredCommand.ErrorMessage);
                    return -1;
                }
            }
            return startIndex;
        }

        /// <summary>
        /// Plays one command of the scenario: picks the execution mode, raises command events
        /// and traces, and reports failures. Returns false when this scenario level must stop
        /// (failure, blocked preview setup or a pending GoTo).
        /// </summary>
        private async UniTask<bool> ExecuteScenarioStepAsync(IScenario scenario, int commandIndex, bool isRestoreBoundary,
            CancellationToken ct)
        {
            CommandBase command = scenario.Commands[commandIndex];
            if (command == null)
            {
                ReportFailure(scenario.ScenarioId, commandIndex, null, IsRestoring ? "restore" : "normal",
                    "Scenario contains a null command.");
                return false;
            }

            SetCommandContext(scenario, commandIndex, command);
            if (!TryEndSetupReplayAtSelection(scenario, commandIndex)) return false;
            if (!IsPreviewSetup) InvokeSafely(OnBeforeCommandExecute, scenario.ScenarioId, commandIndex, command, "before-command");
            RecordTrace(ScenarioTraceEventKind.CommandStarted, scenario.ScenarioId, commandIndex, command.ToString());
            ct.ThrowIfCancellationRequested();
            string executionMode = NextCommandExecutionMode(isRestoreBoundary);
            if (_activeResult != null) _activeResult.ExecutionMode = executionMode;
            await ExecuteCommandAsync(scenario, commandIndex, command, executionMode, ct);
            if (isRestoreBoundary) IsRestoring = false;
            ct.ThrowIfCancellationRequested();
            // A nested command can fail without throwing or setting its caller's error.
            // Stop at this shared boundary before parent callbacks or later effects run.
            if (LastFailure != null || _previewSetupBlockReason != null) return false;

            if (executionMode != "preview-setup") InvokeSafely(OnAfterCommandExecute, scenario.ScenarioId, commandIndex, command, "after-command");
            ct.ThrowIfCancellationRequested();
            if (command.HasError)
            {
                ReportFailure(scenario.ScenarioId, commandIndex, command, executionMode, command.ErrorMessage);
                return false;
            }
            RecordTrace(ScenarioTraceEventKind.CommandCompleted, scenario.ScenarioId, commandIndex, command.ToString());
            ct.ThrowIfCancellationRequested();

            // A GoTo was requested - unwind the entire call stack cooperatively
            return _pendingGoToScenarioId == null;
        }

        /// <summary>Mode the next command executes in; the restore boundary command resumes live play.</summary>
        private string NextCommandExecutionMode(bool isRestoreBoundary)
        {
            if (IsRestoring) return isRestoreBoundary ? "resume" : "restore";
            if (IsPreviewSetup) return "preview-setup";
            if (IsFastForwarding) return "fast-forward";
            return "normal";
        }

        /// <summary>
        /// During Replay Setup To Selection, ends setup replay once the selected command in the
        /// preview root is reached, so it plays normally from there. Returns false after blocking
        /// the preview because stored setup decisions were left unused.
        /// </summary>
        private bool TryEndSetupReplayAtSelection(IScenario scenario, int commandIndex)
        {
            if (!IsPreviewSetup || !ReferenceEquals(scenario, _previewRootScenario) || commandIndex != _runOptions.StartCommandIndex)
                return true;

            if (_usedPreviewDecisions.Count != _runOptions.PreviewDecisions.Count)
            {
                BlockPreviewSetup(scenario.ScenarioId, commandIndex,
                    "A stored setup decision no longer belongs to this route/visit. Remove it or clear setup decisions and retry.");
                return false;
            }

            IsPreviewSetup = false;
            RecordTrace(ScenarioTraceEventKind.PreviewSetupCompleted, scenario.ScenarioId, commandIndex,
                "Setup reached the root selection. Normal execution begins here.");
            return true;
        }

        /// <summary>
        /// Executes a nested scenario from within a command.
        /// The parent scenario is paused until the nested one finishes.
        /// During a restore pass the active restore queue is forwarded so the nested
        /// scenario jumps to its saved command index rather than replaying from 0.
        /// </summary>
        public UniTask ExecuteNestedScenarioAsync(IScenario scenario, CancellationToken ct)
        {
            if (scenario == null)
            {
                ReportFailure(null, -1, null, "nested", "Cannot execute a null nested scenario.");
                StopScenario();
                return UniTask.CompletedTask;
            }

            if (_currentStack.Count >= MaxNestingDepth)
            {
                ReportFailure(scenario.ScenarioId, -1, null, "nested",
                    $"Maximum nested scenario depth of {MaxNestingDepth} was exceeded.");
                StopScenario();
                return UniTask.CompletedTask;
            }

            for (int i = 0; i < _currentStack.Count; i++)
            {
                if (string.Equals(_currentStack[i].ScenarioId, scenario.ScenarioId, StringComparison.Ordinal))
                {
                    ReportFailure(scenario.ScenarioId, -1, null, "nested",
                        "Nested scenario cycle detected in the active call stack.");
                    StopScenario();
                    return UniTask.CompletedTask;
                }
            }

            Queue<ScenarioFrame> nestedRestorePath = null;
            if (IsRestoring && _activeRestorePath != null && _activeRestorePath.Count > 0)
            {
                ScenarioFrame nextFrame = _activeRestorePath.Peek();
                _scenarioInvocationOrdinals.TryGetValue(scenario.ScenarioId, out int invocationOrdinal);
                if (string.Equals(nextFrame.ScenarioId, scenario.ScenarioId, StringComparison.Ordinal) &&
                    nextFrame.InvocationOrdinal == invocationOrdinal)
                    nestedRestorePath = _activeRestorePath;
            }
            return RunScenarioCommandsAsync(scenario, nestedRestorePath, ct);
        }

        private async UniTask ExecuteCommandAsync(IScenario scenario, int commandIndex, CommandBase command,
            string executionMode, CancellationToken ct)
        {
            _commandPreparer?.PrepareCommand(command);
            try
            {
                if (executionMode == "preview-setup")
                    await ExecutePreviewSetupCommandAsync(scenario, commandIndex, command, ct);
                else if (executionMode == "restore")
                    await command.ExecuteStateRestoreAsync(this, ct);
                else if (executionMode == "resume")
                {
                    if (command is CommandChoice && HasRestoredDecision(command))
                        await command.ExecuteStateRestoreAsync(this, ct);
                    else if (command is CommandTextDialogue || command is CommandChoice)
                        await command.ExecuteAsync(this, ct);
                    else
                        await command.ExecuteStateRestoreAsync(this, ct);
                }
                else if (executionMode == "fast-forward")
                    await command.ExecuteFastForwardAsync(this, ct);
                else
                    await command.ExecuteAsync(this, ct);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    await command.OnCancelAsync();
                }
                catch (Exception ex)
                {
                    ReportFailure(scenario.ScenarioId, commandIndex, command, "cancellation",
                        "Command cancellation cleanup threw an exception.", ex);
                }

                throw;
            }
            catch (Exception ex)
            {
                command.MarkFailed($"Unhandled {executionMode} exception: {ex.Message}");
                ReportFailure(scenario.ScenarioId, commandIndex, command, executionMode,
                    command.ErrorMessage, ex);
                StopScenario();
                throw new OperationCanceledException("Scenario execution stopped after a command failure.", ex, ct);
            }
        }

        private int GetNextInvocationOrdinal(string scenarioId)
        {
            _scenarioInvocationOrdinals.TryGetValue(scenarioId, out int ordinal);
            _scenarioInvocationOrdinals[scenarioId] = ordinal + 1;
            return ordinal;
        }

        private int GetLastInvocationOrdinal(string scenarioId)
        {
            return _scenarioInvocationOrdinals.TryGetValue(scenarioId, out int count) ? count - 1 : 0;
        }

        private int GetCurrentInvocationOrdinal(string scenarioId)
        {
            for (int frameIndex = _currentStack.Count - 1; frameIndex >= 0; frameIndex--)
            {
                ScenarioFrame frame = _currentStack[frameIndex];
                if (string.Equals(frame.ScenarioId, scenarioId, StringComparison.Ordinal))
                    return frame.InvocationOrdinal;
            }
            return -1;
        }

        private IScenario GetCatalogScenario(string scenarioId)
        {
            if (Database == null) return null;
            if (Database.SoScenarios.ContainsKey(scenarioId) || Database.TextScenarios.ContainsKey(scenarioId))
                return Database.GetScenario(scenarioId);
            return null;
        }
    }
}