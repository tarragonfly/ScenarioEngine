using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

namespace ScenarioEngine
{
    public partial class ScenarioRunner
    {
        private enum SavedFrameStep
        {
            None,
            ResumeCommand,
            NestSavedScenario,
        }

        private const int GoTosPerFrameWithoutPlayerWait = 50;

        private async UniTask RunScenarioChainAsync(IScenario initial, CancellationToken ct,
            Queue<ScenarioFrame> restorePath = null, int initialStartIndex = 0)
        {
            IScenario current = initial;
            while (current != null)
            {
                if (_activeResult != null) _activeResult.LastScenarioId = current.ScenarioId;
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
                    break;
                }

                current = TakePendingGoToScenario(current, initial);
                if (current == null) return;
                if (_goTosSincePlayerWait % GoTosPerFrameWithoutPlayerWait == 0) await UniTask.Yield(ct);
            }
        }

        private IScenario TakePendingGoToScenario(IScenario current, IScenario initial)
        {
            if (IsPreviewSetup && !CanSetupReturnToSelection(_pendingGoToScenarioId))
            {
                BlockPreviewSetup(current.ScenarioId, _lastCommandIndex,
                    $"Setup redirects to '{_pendingGoToScenarioId}' and leaves the root selection unreachable. Use Start Clean or select a command on that route.");
                return null;
            }

            string nextId = _pendingGoToScenarioId;
            string sourceId = _pendingGoToSourceId ?? current.ScenarioId;
            _pendingGoToScenarioId = null;
            _goTosSincePlayerWait++;
            if (_goTosSincePlayerWait > MaxGoTosBetweenPlayerWaits)
            {
                ReportFailure(sourceId, _lastCommandIndex, null, ExecutionModeForGoToFailure(),
                    $"Scenario '{sourceId}' goes to '{nextId}' after {MaxGoTosBetweenPlayerWaits} go-tos without waiting for the player, the limit set in Max Go Tos Between Player Waits on the Scenario Runner. A loop needs a dialogue line, a choice or a text input.");
                return null;
            }
            if (IsRootScenarioOutsideDatabase(nextId)) return _rootScenario;

            IScenario next = Database.GetScenario(nextId);
            if (next == null)
            {
                ReportFailure(initial.ScenarioId, _lastCommandIndex, null, "flow-control",
                    $"GoTo target '{nextId}' was not found in the scenario database.");
            }
            return next;
        }

        internal bool IsRootScenarioOutsideDatabase(string scenarioId) =>
            _rootScenario != null && !string.IsNullOrEmpty(scenarioId) &&
            string.Equals(scenarioId, _rootScenario.ScenarioId, StringComparison.Ordinal) &&
            (Database == null || !Database.Contains(_rootScenario));

        private bool CanSetupReturnToSelection(string targetId)
        {
            for (int commandIndex = 0; commandIndex < _runOptions.StartCommandIndex; commandIndex++)
                if (AlwaysLeavesItsScenario(_rootScenario.Commands[commandIndex])) return false;
            return LeadsToRootScenario(targetId);
        }

        private static bool AlwaysLeavesItsScenario(CommandBase command) =>
            command is CommandGoToScenario or CommandGoToTextScenario or CommandGoToBranch or CommandGoToTextBranch
                or CommandChoice { NestsTarget: false };

        private bool LeadsToRootScenario(string scenarioId)
        {
            if (_scenariosLeadingToRoot.Contains(scenarioId)) return true;
            HashSet<string> visitedIds = new HashSet<string>(StringComparer.Ordinal);
            Queue<string> pendingIds = new Queue<string>();
            pendingIds.Enqueue(scenarioId);
            while (pendingIds.Count > 0)
            {
                string id = pendingIds.Dequeue();
                if (string.Equals(id, _rootScenario.ScenarioId, StringComparison.Ordinal))
                {
                    _scenariosLeadingToRoot.Add(scenarioId);
                    return true;
                }

                if (string.IsNullOrEmpty(id) || !visitedIds.Add(id)) continue;
                IScenario scenario = GetCatalogScenario(id);
                if (scenario == null) continue;
                foreach (ScenarioReferenceUsage reference in ScenarioSemanticAnalyzer.AnalyzeCommands(scenario.Commands).References)
                    pendingIds.Enqueue(reference.TargetId);
            }

            return false;
        }

        private string ExecutionModeForGoToFailure()
        {
            if (IsPreviewSetup) return "preview-setup";
            if (IsRestoring) return "restore";
            if (IsFastForwarding) return "fast-forward";
            return "normal";
        }

        internal async UniTask RunScenarioCommandsAsync(IScenario scenario, Queue<ScenarioFrame> restorePath,
            CancellationToken ct, int initialStartIndex = 0)
        {
            if (LastFailure != null || _previewSetupBlockReason != null) return;
            bool isRestoringThisLevel = restorePath != null && restorePath.Count > 0;

            if (!ValidateCommandsBeforeRun(scenario)) return;
            ClearCommandErrors(scenario);

            int startIndex = initialStartIndex;
            int invocationOrdinal;
            SavedFrameStep savedFrameStep = SavedFrameStep.None;
            if (isRestoringThisLevel)
            {
                if (!TryTakeSavedFrame(scenario, restorePath, out startIndex, out invocationOrdinal)) return;
                savedFrameStep = restorePath.Count == 0 ? SavedFrameStep.ResumeCommand : SavedFrameStep.NestSavedScenario;
            }
            else invocationOrdinal = GetNextInvocationOrdinal(scenario.ScenarioId);

            ScenarioFrame frame = new ScenarioFrame
            {
                ScenarioId = scenario.ScenarioId,
                CommandIndex = startIndex,
                InvocationOrdinal = invocationOrdinal,
            };
            _currentStack.Add(frame);
            _currentScenarioInstances.Add(scenario);
            try
            {
                InvokeSafely(OnScenarioStart, scenario.ScenarioId, "scenario start");
                RecordTrace(ScenarioTraceEventKind.ScenarioStarted, scenario.ScenarioId, startIndex,
                    $"Scenario '{scenario.ScenarioId}' started.");
                for (int i = startIndex; i < scenario.Commands.Count; i++)
                {
                    frame.CommandIndex = i;
                    _lastCommandIndex = i;
                    SavedFrameStep step = i == startIndex ? savedFrameStep : SavedFrameStep.None;
                    if (!await ExecuteScenarioStepAsync(scenario, i, step, restorePath, ct)) return;
                }
            }
            finally
            {
                EndScenarioFrame(scenario, startIndex);
            }
        }

        private void EndScenarioFrame(IScenario scenario, int startIndex)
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

        private bool TryTakeSavedFrame(IScenario scenario, Queue<ScenarioFrame> restorePath, out int startIndex,
            out int invocationOrdinal)
        {
            ScenarioFrame savedFrame = restorePath.Dequeue();
            startIndex = savedFrame.CommandIndex;
            invocationOrdinal = savedFrame.InvocationOrdinal;
            bool resumesAfterLastCommand = startIndex == scenario.Commands.Count && restorePath.Count == 0;
            if (resumesAfterLastCommand) IsRestoring = false;
            if (resumesAfterLastCommand || (startIndex >= 0 && startIndex < scenario.Commands.Count)) return true;

            ReportFailure(scenario.ScenarioId, startIndex, null, "restore",
                $"Saved command index {startIndex} is outside this scenario's command range.");
            return false;
        }

        private async UniTask<bool> ExecuteScenarioStepAsync(IScenario scenario, int commandIndex, SavedFrameStep savedFrameStep,
            Queue<ScenarioFrame> restorePath, CancellationToken ct)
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
            string executionMode = NextCommandExecutionMode(savedFrameStep);
            if (_activeResult != null) _activeResult.ExecutionMode = executionMode;
            await ExecuteCommandAsync(scenario, commandIndex, command, executionMode, restorePath, ct);
            if (savedFrameStep == SavedFrameStep.ResumeCommand) IsRestoring = false;
            ct.ThrowIfCancellationRequested();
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
            return _pendingGoToScenarioId == null;
        }

        private string NextCommandExecutionMode(SavedFrameStep savedFrameStep)
        {
            if (savedFrameStep == SavedFrameStep.ResumeCommand) return "resume";
            if (savedFrameStep == SavedFrameStep.NestSavedScenario) return "restore";
            if (IsPreviewSetup) return "preview-setup";
            if (IsFastForwarding) return "fast-forward";
            return "normal";
        }

        private bool TryEndSetupReplayAtSelection(IScenario scenario, int commandIndex)
        {
            if (!IsPreviewSetup || !ReferenceEquals(scenario, _rootScenario) || commandIndex != _runOptions.StartCommandIndex)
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

        private async UniTask ResumeSavedNestAsync(CommandBase command, Queue<ScenarioFrame> restorePath, CancellationToken ct)
        {
            string savedScenarioId = restorePath.Peek().ScenarioId;
            bool resumedSavedScenario;
            _savedChildFrames = restorePath;
            _savedChildStackDepth = _currentStack.Count;
            try
            {
                await command.ResumeSavedNestAsync(this, savedScenarioId, ct);
            }
            finally
            {
                resumedSavedScenario = _savedChildFrames == null;
                _savedChildFrames = null;
            }

            if (!resumedSavedScenario && LastFailure == null && !command.HasError)
                command.MarkFailed($"{command.GetType().Name}: ResumeSavedNestAsync did not nest the saved scenario '{savedScenarioId}'.");
        }

        internal void SkipSavedNestedScenario(CommandBase command, string scenarioId)
        {
            bool isSavedChild = _savedChildFrames != null && _savedChildFrames.Count > 0 &&
                                string.Equals(_savedChildFrames.Peek().ScenarioId, scenarioId, StringComparison.Ordinal);
            if (!isSavedChild)
            {
                command.MarkFailed($"{command.GetType().Name}: the saved scenario '{scenarioId}' is no longer one of its targets.");
                return;
            }

            ScenarioFrame parent = _currentStack[_currentStack.Count - 1];
            List<ScenarioMovedFrame> movedFrames = new List<ScenarioMovedFrame>
            {
                new ScenarioMovedFrame
                {
                    ScenarioId = parent.ScenarioId,
                    SavedCommandIndex = FindSavedCommandIndex(parent),
                    CommandIndex = parent.CommandIndex + 1,
                    Reason = ScenarioFrameMoveReason.ResumedAfterNestCommand,
                },
            };
            while (_savedChildFrames.Count > 0)
            {
                ScenarioFrame child = _savedChildFrames.Dequeue();
                movedFrames.Add(new ScenarioMovedFrame
                {
                    ScenarioId = child.ScenarioId,
                    SavedCommandIndex = FindSavedCommandIndex(child),
                    Reason = movedFrames.Count == 1 ? ScenarioFrameMoveReason.NoLongerANestTarget : ScenarioFrameMoveReason.ParentFrameMoved,
                });
            }

            _savedChildFrames = null;
            _savedPickedChoiceTargetId = null;
            IsRestoring = false;
            ReplaceMovedFrames(movedFrames);
        }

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

            Queue<ScenarioFrame> restorePath = null;
            if (_savedChildFrames != null && _currentStack.Count == _savedChildStackDepth)
            {
                string savedScenarioId = _savedChildFrames.Peek().ScenarioId;
                if (!string.Equals(savedScenarioId, scenario.ScenarioId, StringComparison.Ordinal))
                {
                    ReportFailure(scenario.ScenarioId, -1, null, "restore",
                        $"The saved scenario '{savedScenarioId}' had to be resumed here, but '{scenario.ScenarioId}' was nested instead.");
                    StopScenario();
                    return UniTask.CompletedTask;
                }

                restorePath = _savedChildFrames;
                _savedChildFrames = null;
            }

            return RunScenarioCommandsAsync(scenario, restorePath, ct);
        }

        private async UniTask ExecuteCommandAsync(IScenario scenario, int commandIndex, CommandBase command,
            string executionMode, Queue<ScenarioFrame> restorePath, CancellationToken ct)
        {
            _commandPreparer?.PrepareCommand(command);
            try
            {
                if (executionMode == "preview-setup")
                    await ExecutePreviewSetupCommandAsync(scenario, commandIndex, command, ct);
                else if (executionMode == "restore")
                    await ResumeSavedNestAsync(command, restorePath, ct);
                else if (executionMode == "resume" && command is CommandChoice choice && _savedPickedChoiceTargetId != null)
                {
                    string savedPick = _savedPickedChoiceTargetId;
                    _savedPickedChoiceTargetId = null;
                    choice.GoToSavedPick(this, savedPick);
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
            _scenarioInvocationCounts.TryGetValue(scenarioId, out int ordinal);
            _scenarioInvocationCounts[scenarioId] = ordinal + 1;
            return ordinal;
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