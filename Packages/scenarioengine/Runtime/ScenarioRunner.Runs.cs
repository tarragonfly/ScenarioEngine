using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;

namespace ScenarioEngine
{
    public partial class ScenarioRunner
    {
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
            _rootScenario = scenario;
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

        private async UniTask ReplaceActiveRunAsync()
        {
            if (!_isRunning) return;
            UniTask<ScenarioRunResult> previousCompletion = _runCompletionSource.Task;
            CancelActiveRun(ScenarioRunStatus.Replaced);
            await previousCompletion;
        }

        private ScenarioRunStatus GetFinalRunStatus()
        {
            if (LastFailure != null) return ScenarioRunStatus.Failed;
            if (WasCancelled) return _cancellationStatus;
            if (_previewSetupBlockReason != null) return ScenarioRunStatus.PreviewSetupBlocked;
            return ScenarioRunStatus.Completed;
        }

        public UniTask<ScenarioRunResult> RestoreStateAsync(SequencerState savedState)
        {
            return RestoreStateAsync(savedState, null);
        }

        public UniTask<ScenarioRunResult> RestoreStateAsync(SequencerState savedState, ScenarioRunOptions options)
        {
            ScenarioRunOptions restoreOptions = new ScenarioRunOptions
            {
                AllowMissingCharacterStage = options != null && options.AllowMissingCharacterStage,
                AllowHeadlessFallback = options != null && options.AllowHeadlessFallback,
            };
            SequencerState state = savedState?.Clone();
            ScenarioSaveStateValidator saveStateValidator = new ScenarioSaveStateValidator(Database);
            if (!saveStateValidator.TryValidateSeenRenames(state, out string seenRenamesError))
                return UniTask.FromResult(RejectOperation(null, -1, "restore", seenRenamesError));
            FollowScenarioRenames(state);
            if (!_gameSaveMigrations.TryMigrate(state, GameVersion, Database, out string migrationError))
                return UniTask.FromResult(RejectOperation(null, -1, "restore", migrationError));
            if (!saveStateValidator.TryValidate(state, out string validationError))
            {
                return UniTask.FromResult(RejectOperation(null, -1, "restore", validationError));
            }

            string savedRootScenarioId = state.CallStack[0].ScenarioId;
            SavedFrameMatch match = SavedFrameMatcher.Match(Database, state);
            if (match.Problem != null) return UniTask.FromResult(RejectOperation(savedRootScenarioId, -1, "restore", match.Problem));
            string savedStageProblem = FindSavedStageProblem(state.StageJson);
            if (savedStageProblem != null) return UniTask.FromResult(RejectOperation(savedRootScenarioId, -1, "restore", savedStageProblem));
            if (match.StartsOver) return StartOverAsync(state, match.MovedFrames, restoreOptions, ++_runRequestCount);

            state.CallStack = match.CallStack;
            string rootScenarioId = state.CallStack[0].ScenarioId;
            if (!match.KeepsPickedChoice)
            {
                state.CommandPhase = ScenarioCommandPhase.Active;
                state.PickedChoiceTargetId = null;
            }

            IScenario rootScenario = Database.GetScenario(rootScenarioId);
            return RestoreRequestAsync(state, rootScenario, match.MovedFrames, restoreOptions, ++_runRequestCount);
        }

        private async UniTask<ScenarioRunResult> StartOverAsync(SequencerState state, List<ScenarioMovedFrame> movedFrames,
            ScenarioRunOptions options, long runRequestNumber)
        {
            string rootScenarioId = state.CallStack[0].ScenarioId;
            bool hadStage = AttachedStage != null;
            string lookProblem = FindSavedLookProblem(state.StageJson);
            if (runRequestNumber != _runRequestCount)
                return PublishResult(CreateResult(ScenarioRunStatus.Replaced, rootScenarioId, -1, "restore", "Superseded by a newer request."));
            if (lookProblem != null) return RejectOperation(rootScenarioId, -1, "restore", lookProblem);

            await ReplaceActiveRunAsync();
            if (runRequestNumber != _runRequestCount)
                return PublishResult(CreateResult(ScenarioRunStatus.Replaced, rootScenarioId, -1, "restore", "Superseded by a newer request."));

            ResetState(options, rootScenarioId, CancellationToken.None);
            _activeResult.ExecutionMode = "restore";
            ReportMovedFrames(movedFrames);
            try
            {
                IsRestoring = true;
                bool stageShown = TryShowSavedStage(state.StageJson, hadStage, out string stageProblem);
                LoadSavedBlackboard(state);
                _cts.Token.ThrowIfCancellationRequested();
                string effectProblem = stageShown ? FindSavedSceneEffectProblem(state.SceneEffects) : stageProblem;
                if (effectProblem != null) ReportFailure(rootScenarioId, -1, null, "restore", effectProblem);
                else
                {
                    await RevertSceneEffectsMissingFromAsync(state.SceneEffects, _cts.Token);
                    await ApplySavedSceneEffectsAsync(state.SceneEffects, rootScenarioId, _cts.Token);
                }

                _cts.Token.ThrowIfCancellationRequested();
                if (_activeResult != null)
                    _activeResult.Message = "None of the saved scenarios exists anymore. The saved variables, stage and scene effects are loaded; start a scenario to continue.";
            }
            catch (OperationCanceledException)
            {
                if (LastFailure == null) WasCancelled = true;
            }
            catch (Exception exception)
            {
                ReportFailure(rootScenarioId, -1, null, "restore", "Scenario restore failed.", exception);
            }

            bool startsOver = LastFailure == null && !WasCancelled;
            return CompleteRun(startsOver ? ScenarioRunStatus.StartOver : GetFinalRunStatus());
        }

        private void ReportMovedFrames(List<ScenarioMovedFrame> movedFrames)
        {
            LogMovedFrames(movedFrames);
            _activeResult?.MovedFrames.AddRange(movedFrames);
        }

        private void ReplaceMovedFrames(List<ScenarioMovedFrame> movedFrames)
        {
            LogMovedFrames(movedFrames);
            if (_activeResult == null) return;
            foreach (ScenarioMovedFrame moved in movedFrames)
            {
                int earlierMove = _activeResult.MovedFrames.FindIndex(earlier =>
                    string.Equals(earlier.ScenarioId, moved.ScenarioId, StringComparison.Ordinal));
                if (earlierMove >= 0) _activeResult.MovedFrames[earlierMove] = moved;
                else _activeResult.MovedFrames.Add(moved);
            }
        }

        private int FindSavedCommandIndex(ScenarioFrame frame)
        {
            ScenarioMovedFrame earlier = _activeResult?.MovedFrames.Find(moved =>
                string.Equals(moved.ScenarioId, frame.ScenarioId, StringComparison.Ordinal));
            return earlier?.SavedCommandIndex ?? frame.CommandIndex;
        }

        private void LogMovedFrames(List<ScenarioMovedFrame> movedFrames)
        {
            if (!Debug.isDebugBuild) return;
            foreach (ScenarioMovedFrame moved in movedFrames)
                Debug.Log($"[ScenarioRunner] Restore: {moved}", this);
        }

        private void FollowScenarioRenames(SequencerState state)
        {
            Database.TryMatchSeenRenames(state.SeenRenames, out bool[] seenLogEntries, out _);
            string FollowTarget(string id)
            {
                string renamedId = Database.FindRenamedId(id, seenLogEntries, out bool idTaken);
                return idTaken ? ScenarioCommandFingerprints.RemovedScenarioPart : renamedId;
            }

            foreach (ScenarioFrame frame in state.CallStack ?? new List<ScenarioFrame>())
            {
                if (frame == null) continue;
                frame.ScenarioId = Database.FindRenamedId(frame.ScenarioId, seenLogEntries, out frame.SavedScenarioReplaced);
                frame.CommandFingerprint = ScenarioCommandFingerprints.MapScenarioIds(frame.CommandFingerprint, FollowTarget);
                frame.FingerprintsBefore = frame.FingerprintsBefore?.ConvertAll(fingerprint =>
                    ScenarioCommandFingerprints.MapScenarioIds(fingerprint, FollowTarget));
                frame.FingerprintsAfter = frame.FingerprintsAfter?.ConvertAll(fingerprint =>
                    ScenarioCommandFingerprints.MapScenarioIds(fingerprint, FollowTarget));
            }

            if (state.InvocationCounts != null) state.InvocationCounts = FollowInvocationCountRenames(state.InvocationCounts, seenLogEntries);
            foreach (ScenarioDecision decision in state.DecisionHistory ?? new List<ScenarioDecision>())
            {
                if (decision == null) continue;
                decision.ScenarioId = Database.FindRenamedId(decision.ScenarioId, seenLogEntries, out decision.SavedScenarioReplaced);
                decision.TargetScenarioId = Database.FindRenamedId(decision.TargetScenarioId, seenLogEntries, out _);
            }

            state.PickedChoiceTargetId = Database.FindRenamedId(state.PickedChoiceTargetId, seenLogEntries,
                out state.PickedTargetReplaced);
            foreach (ScenarioFrame frame in state.CallStack ?? new List<ScenarioFrame>())
                if (frame != null) frame.SavedScenarioReplaced |= NamesAnotherAsset(frame.ScenarioId, frame.ScenarioAssetGuid);
            state.PickedTargetReplaced |= NamesAnotherAsset(state.PickedChoiceTargetId, state.PickedChoiceTargetAssetGuid);
        }

        private bool NamesAnotherAsset(string scenarioId, string savedAssetGuid)
        {
            if (string.IsNullOrEmpty(savedAssetGuid)) return false;
            string currentAssetGuid = Database.FindScenarioAssetGuid(scenarioId);
            return !string.IsNullOrEmpty(currentAssetGuid) && currentAssetGuid != savedAssetGuid;
        }

        private List<ScenarioInvocationCount> FollowInvocationCountRenames(List<ScenarioInvocationCount> counts, bool[] seenLogEntries)
        {
            List<ScenarioInvocationCount> result = new List<ScenarioInvocationCount>(counts.Count);
            foreach (ScenarioInvocationCount count in counts)
            {
                if (count == null)
                {
                    result.Add(null);
                    continue;
                }

                string id = Database.FindRenamedId(count.ScenarioId, seenLogEntries, out bool idTaken);
                if (!idTaken) result.Add(new ScenarioInvocationCount { ScenarioId = id, Count = count.Count });
            }

            return result;
        }

        private async UniTask<ScenarioRunResult> RestoreRequestAsync(SequencerState state, IScenario rootScenario,
            List<ScenarioMovedFrame> movedFrames, ScenarioRunOptions options, long runRequestNumber)
        {
            bool hadStage = AttachedStage != null;
            string lookProblem = FindSavedLookProblem(state.StageJson);
            if (runRequestNumber != _runRequestCount)
                return PublishResult(CreateResult(ScenarioRunStatus.Replaced, rootScenario.ScenarioId, -1, "restore", "Superseded by a newer request."));
            if (lookProblem != null) return RejectOperation(rootScenario.ScenarioId, -1, "restore", lookProblem);

            await ReplaceActiveRunAsync();

            if (runRequestNumber != _runRequestCount)
                return PublishResult(CreateResult(ScenarioRunStatus.Replaced, rootScenario.ScenarioId, -1, "restore", "Superseded by a newer request."));

            ResetState(options, rootScenario.ScenarioId, CancellationToken.None);
            if (_activeResult != null) _activeResult.ExecutionMode = "restore";
            ReportMovedFrames(movedFrames);
            ScenarioRunResult result;
            try
            {
                if (TryShowSavedStage(state.StageJson, hadStage, out string stageProblem))
                    await ResumeSavedRunAsync(state, rootScenario);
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
                result = CompleteRun(GetFinalRunStatus());
            }

            return result;
        }

        private async UniTask ResumeSavedRunAsync(SequencerState state, IScenario rootScenario)
        {
            ApplySavedState(state);
            IsRestoring = true;
            _cts.Token.ThrowIfCancellationRequested();
            string effectProblem = FindSavedSceneEffectProblem(state.SceneEffects);
            if (effectProblem != null)
            {
                ReportFailure(rootScenario.ScenarioId, -1, null, "restore", effectProblem);
                return;
            }

            await RevertSceneEffectsMissingFromAsync(state.SceneEffects, _cts.Token);
            if (!await ApplySavedSceneEffectsAsync(state.SceneEffects, rootScenario.ScenarioId, _cts.Token)) return;
            Queue<ScenarioFrame> restoreQueue = new Queue<ScenarioFrame>(CloneFrames(state.CallStack));
            await RunScenarioChainAsync(rootScenario, _cts.Token, restoreQueue);
        }

        private string FindSavedSceneEffectProblem(IReadOnlyList<SavedSceneEffect> effects)
        {
            if (effects == null) return null;
            foreach (SavedSceneEffect effect in effects)
            {
                if (effect == null) continue;
                string problem = FindSceneEffectProblem(effect);
                if (problem != null) return DescribeSceneEffectProblem(effect, problem);
            }

            return null;
        }

        private string FindSceneEffectProblem(SavedSceneEffect effect)
        {
            CommandBase command = CreateSceneEffectCommand(effect, out string problem);
            if (command == null) return problem;
            if (!OverridesCommandMethod(command.GetType(), nameof(CommandBase.ApplySavedSceneEffectAsync)))
                return $"{command.GetType().Name} does not override ApplySavedSceneEffectAsync.";
            try
            {
                return command.FindSavedSceneEffectProblem(this, effect.Key, effect.Data, effect.TracksTarget ? effect.Target : null);
            }
            catch (Exception exception)
            {
                return exception.Message;
            }
        }

        private async UniTask RevertSceneEffectsMissingFromAsync(IReadOnlyList<SavedSceneEffect> savedEffects, CancellationToken ct)
        {
            List<SavedSceneEffect> missingFromSave = _sceneEffects
                .Where(live => savedEffects == null || !savedEffects.Any(saved => saved != null && IsSameSceneEffect(saved, live)))
                .OrderByDescending(live => live.FirstWrite)
                .ToList();
            List<SavedSceneEffect> failedReverts = new List<SavedSceneEffect>();
            foreach (SavedSceneEffect earlier in missingFromSave)
            {
                if (failedReverts.Exists(failed => IsSameSceneObject(failed, earlier)))
                {
                    earlier.AwaitsRevert = true;
                    continue;
                }
                if (earlier.TargetWasDestroyed || earlier.BaselineData == null)
                {
                    _sceneEffects.Remove(earlier);
                    continue;
                }

                ct.ThrowIfCancellationRequested();
                string problem = await RevertSceneEffectToBaselineAsync(earlier, ct);
                if (problem == null || earlier.ChangedScene)
                {
                    _sceneEffects.Remove(earlier);
                    continue;
                }

                failedReverts.Add(earlier);
                earlier.AwaitsRevert = true;
                if (Debug.isDebugBuild)
                    Debug.LogWarning($"[ScenarioEngine] Restore could not put the scene effect '{earlier.Key}' back to its value from before the first change, and keeps it for a later restore: {problem}");
            }
        }

        private async UniTask<string> RevertSceneEffectToBaselineAsync(SavedSceneEffect effect, CancellationToken ct)
        {
            SavedSceneEffect baseline = effect.Clone();
            baseline.Data = effect.BaselineData;
            baseline.Target = effect.Target;
            baseline.TracksTarget = effect.TracksTarget;
            string problem = FindSceneEffectProblem(baseline);
            CommandBase command = problem == null ? CreateSceneEffectCommand(baseline, out problem) : null;
            effect.ChangedScene = false;
            if (command == null) return problem;

            try
            {
                await command.ApplySavedSceneEffectAsync(this, baseline.Key, baseline.Data, ct);
                return command.HasError ? command.ErrorMessage : null;
            }
            catch (OperationCanceledException)
            {
                if (effect.ChangedScene) _sceneEffects.Remove(effect);
                throw;
            }
            catch (Exception exception)
            {
                return exception.Message;
            }
        }

        private static bool IsSameSceneEffect(SavedSceneEffect left, SavedSceneEffect right) =>
            left.CommandTypeName == right.CommandTypeName && left.Key == right.Key;

        private static bool IsSameSceneObject(SavedSceneEffect left, SavedSceneEffect right) =>
            left.Key == right.Key || left.TracksTarget && right.TracksTarget && left.Target == right.Target;

        private async UniTask<bool> ApplySavedSceneEffectsAsync(IReadOnlyList<SavedSceneEffect> effects, string rootScenarioId,
            CancellationToken ct)
        {
            if (effects == null) return true;
            foreach (SavedSceneEffect savedEffect in effects)
            {
                if (savedEffect == null) continue;
                SavedSceneEffect effect = savedEffect.Clone();
                ct.ThrowIfCancellationRequested();
                string problem = await RestoreSceneEffectAsync(effect, ct);
                ct.ThrowIfCancellationRequested();
                if (problem == null) continue;

                ReportFailure(rootScenarioId, -1, null, "restore", DescribeSceneEffectProblem(effect, problem));
                return false;
            }

            return true;
        }

        private async UniTask<string> RestoreSceneEffectAsync(SavedSceneEffect effect, CancellationToken ct)
        {
            SavedSceneEffect replaced = ReplaceLiveSceneEffect(effect, out int replacedIndex);
            CommandBase command = CreateSceneEffectCommand(effect, out string problem);
            if (command == null && problem == null)
            {
                if (Debug.isDebugBuild)
                    Debug.LogWarning($"[ScenarioEngine] Restore skipped the saved scene effect '{effect.Key}': the command type {effect.CommandTypeName} no longer exists.");
                return null;
            }

            if (command != null) problem = await ApplySceneEffectCommandAsync(command, effect, replaced, replacedIndex, ct);
            if (problem != null && !effect.ChangedScene) PutBackReplacedSceneEffect(effect, replaced, replacedIndex);
            return problem;
        }

        private SavedSceneEffect ReplaceLiveSceneEffect(SavedSceneEffect effect, out int replacedIndex)
        {
            replacedIndex = _sceneEffects.FindIndex(live => IsSameSceneEffect(live, effect));
            SavedSceneEffect replaced = replacedIndex < 0 ? null : _sceneEffects[replacedIndex];
            if (replaced != null) _sceneEffects.RemoveAt(replacedIndex);
            _sceneEffects.Add(effect);
            _sceneEffectWriteCount = Math.Max(_sceneEffectWriteCount, effect.FirstWrite);
            return replaced;
        }

        private async UniTask<string> ApplySceneEffectCommandAsync(CommandBase command, SavedSceneEffect effect,
            SavedSceneEffect replaced, int replacedIndex, CancellationToken ct)
        {
            try
            {
                await command.ApplySavedSceneEffectAsync(this, effect.Key, effect.Data, ct);
            }
            catch (OperationCanceledException)
            {
                if (!effect.ChangedScene) PutBackReplacedSceneEffect(effect, replaced, replacedIndex);
                throw;
            }
            catch (Exception exception)
            {
                return exception.Message;
            }

            return command.HasError ? command.ErrorMessage : null;
        }

        private void PutBackReplacedSceneEffect(SavedSceneEffect unapplied, SavedSceneEffect replaced, int replacedIndex)
        {
            _sceneEffects.Remove(unapplied);
            if (replaced != null) _sceneEffects.Insert(Mathf.Min(replacedIndex, _sceneEffects.Count), replaced);
        }

        private CommandBase CreateSceneEffectCommand(SavedSceneEffect effect, out string problem)
        {
            problem = null;
            Type commandType = string.IsNullOrEmpty(effect.CommandTypeName) ? null : Type.GetType(effect.CommandTypeName, false);
            if (commandType == null || commandType.IsAbstract || !typeof(CommandBase).IsAssignableFrom(commandType)) return null;

            CommandBase command;
            try
            {
                command = (CommandBase)Activator.CreateInstance(commandType);
            }
            catch (Exception exception)
            {
                problem = $"the command could not be created: {exception.Message}";
                return null;
            }

            try
            {
                _commandPreparer?.PrepareCommand(command);
            }
            catch (Exception exception)
            {
                problem = $"the command could not be prepared: {exception.Message}";
                return null;
            }

            return command;
        }

        private static string DescribeSceneEffectProblem(SavedSceneEffect effect, string problem) =>
            $"Saved scene effect '{effect.Key}' of {effect.CommandTypeName} can't be applied: {problem}";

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

        private void LoadSavedBlackboard(SequencerState state)
        {
            Blackboard.Clear();
            ApplyPreset(_defaultPreset);
            RememberNewerGameVersion(state);
            bool keepsUndefinedVariables = _newerGameVersionLoaded != null;
            if (!ScenarioBlackboard.TryReadValues(state.BlackboardJson, out Dictionary<string, object> savedValues,
                    out HashSet<string> writtenKeys, out _)) return;

            foreach (KeyValuePair<string, object> saved in savedValues)
            {
                if (!writtenKeys.Contains(saved.Key)) continue;
                VariableType? currentType = GetVariableType(saved.Key);
                if (currentType == null)
                {
                    if (keepsUndefinedVariables) Blackboard.Set(saved.Key, saved.Value);
                    else ReportDiscardedVariable(saved.Key);
                    continue;
                }

                VariableType savedType = VariableTypes.Of(saved.Value).GetValueOrDefault();
                if (savedType == currentType.Value) Blackboard.Set(saved.Key, saved.Value);
                else if (savedType == VariableType.Int && currentType.Value == VariableType.Float) Blackboard.Set(saved.Key, (float)(int)saved.Value);
                else ReportResetVariable(new ScenarioResetVariable { Key = saved.Key, SavedType = savedType, CurrentType = currentType.Value });
            }
        }

        private void RememberNewerGameVersion(SequencerState state)
        {
            ForgetNewerGameVersionLoaded();
            bool isNewer = ReleaseVersion.TryParse(state.GameVersion, out ReleaseVersion saved) &&
                           ReleaseVersion.TryParse(GameVersion, out ReleaseVersion current) && saved > current;
            if (!isNewer) return;

            _newerGameVersionLoaded = state.GameVersion;
            _oldestGameVersionOfNewerSaveLoaded = state.OldestGameVersionThatLoads;
        }

        private void ForgetNewerGameVersionLoaded()
        {
            _newerGameVersionLoaded = null;
            _oldestGameVersionOfNewerSaveLoaded = null;
        }

        private bool TryFindGameVersionsForSave(out string gameVersion, out string oldestGameVersionThatLoads, out string error)
        {
            gameVersion = GameVersion;
            oldestGameVersionThatLoads = null;
            if (!ReleaseVersion.TryParse(gameVersion, out ReleaseVersion current))
                return ScenarioCheck.Fail(out error, ReleaseVersion.NotAReleaseVersionMessage("Game version", gameVersion) + " Set ScenarioRunner.GameVersion or the version in Player Settings.");

            oldestGameVersionThatLoads = _gameSaveMigrations.FindOldestGameVersionThatLoads(current);
            error = null;
            if (!ReleaseVersion.TryParse(_newerGameVersionLoaded, out ReleaseVersion newer) || newer <= current) return true;

            gameVersion = _newerGameVersionLoaded;
            bool newerSaveHasLaterOldest = ReleaseVersion.TryParse(_oldestGameVersionOfNewerSaveLoaded, out ReleaseVersion newerOldest) &&
                                           (!ReleaseVersion.TryParse(oldestGameVersionThatLoads, out ReleaseVersion ownOldest) || newerOldest > ownOldest);
            if (newerSaveHasLaterOldest) oldestGameVersionThatLoads = _oldestGameVersionOfNewerSaveLoaded;
            return true;
        }

        private void ReportResetVariable(ScenarioResetVariable reset)
        {
            if (Debug.isDebugBuild) Debug.Log($"[ScenarioRunner] Restore: {reset}", this);
            _activeResult?.ResetVariables.Add(reset);
        }

        private void ReportDiscardedVariable(string key)
        {
            if (Debug.isDebugBuild)
                Debug.Log($"[ScenarioRunner] Restore: Saved variable '{key}' has no preset entry and no scenario sets it, so it is discarded.", this);
            _activeResult?.DiscardedVariables.Add(key);
        }

        private void ApplySavedState(SequencerState state)
        {
            LoadSavedBlackboard(state);
            _random.State = state.RandomState;
            LoadLatestPicks(state.DecisionHistory);
            foreach (ScenarioInvocationCount count in state.InvocationCounts)
                _scenarioInvocationCounts[count.ScenarioId] = count.Count;
            _savedPickedChoiceTargetId = state.CommandPhase == ScenarioCommandPhase.Completed ? state.PickedChoiceTargetId : null;
        }

        private void LoadLatestPicks(List<ScenarioDecision> savedPicks)
        {
            foreach (ScenarioDecision saved in savedPicks)
            {
                if (saved == null || saved.SavedScenarioReplaced) continue;
                ScenarioDecision pick = saved.Clone();
                ScenarioDecision earlierPick = TakeLatestPick(pick.ScenarioId, pick.CommandIndex);
                if (earlierPick != null) pick.VisitOrdinal = Math.Max(pick.VisitOrdinal, earlierPick.VisitOrdinal);
                _decisionHistory.Add(pick);
            }
        }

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

            if (Database != null && !Database.HasIdentity)
            {
                return UniTask.FromResult(new ScenarioStateCaptureResult(ScenarioCaptureStatus.NotSaveableNow, null,
                    "The scenario database has no identity yet. Run Validate All Scenarios to give it one."));
            }

            if (Database == null || _currentScenarioInstances.Count != _currentStack.Count)
            {
                return UniTask.FromResult(new ScenarioStateCaptureResult(ScenarioCaptureStatus.NotSaveableNow, null,
                    "State can only be captured for a catalog-backed scenario path."));
            }

            string frameProblem = DescribeFrameThatCantBeSaved();
            if (frameProblem != null)
            {
                return UniTask.FromResult(new ScenarioStateCaptureResult(ScenarioCaptureStatus.NotSaveableNow, null,
                    frameProblem));
            }

            if (!TryFindGameVersionsForSave(out string gameVersion, out string oldestGameVersionThatLoads, out string versionProblem))
            {
                return UniTask.FromResult(new ScenarioStateCaptureResult(ScenarioCaptureStatus.NotSaveableNow, null,
                    versionProblem));
            }

            SequencerState state = new SequencerState
            {
                EngineVersion = ScenarioEngineRelease.Version,
                OldestEngineVersionThatLoads = SaveFormatUpgrades.FindOldestEngineVersionThatLoads(ScenarioEngineRelease.Version, SaveFormatUpgrades.All),
                GameVersion = gameVersion,
                OldestGameVersionThatLoads = oldestGameVersionThatLoads,
                CallStack = CaptureFrames(),
                InvocationCounts = CloneInvocationCounts(),
                BlackboardJson = Blackboard.ToJson(),
                DecisionHistory = CloneDecisions(),
                RandomState = _random.State,
                StageJson = Stage.ToJson(),
                SceneEffects = SceneEffectsThatStillApply(),
                CommandPhase = _checkpointPhase,
                PickedChoiceTargetId = _checkpointPhase == ScenarioCommandPhase.Completed ? _checkpointPickedTargetId : null,
                PickedChoiceTargetAssetGuid = _checkpointPhase == ScenarioCommandPhase.Completed
                    ? Database.FindScenarioAssetGuid(_checkpointPickedTargetId)
                    : null,
                SeenRenames = Database.RenamedScenarios.Select(rename => rename?.Clone()).ToList(),
                DatabaseIdentity = Database == null ? null : Database.DatabaseIdentity,
            };
            return UniTask.FromResult(new ScenarioStateCaptureResult(ScenarioCaptureStatus.Captured, state, null));
        }

        private string DescribeFrameThatCantBeSaved()
        {
            for (int frameIndex = 0; frameIndex < _currentStack.Count; frameIndex++)
            {
                ScenarioFrame frame = _currentStack[frameIndex];
                IScenario catalogScenario = GetCatalogScenario(frame.ScenarioId);
                if (catalogScenario == null || !ReferenceEquals(catalogScenario, _currentScenarioInstances[frameIndex]))
                    return $"Scenario '{frame.ScenarioId}' is not the active catalog version and cannot be saved.";

                bool isWaitingForChild = frameIndex < _currentStack.Count - 1;
                if (!isWaitingForChild) continue;
                CommandBase waitingCommand = _currentScenarioInstances[frameIndex].Commands[frame.CommandIndex];
                if (!CanResumeSavedNest(waitingCommand))
                    return $"Scenario '{frame.ScenarioId}' step {frame.CommandIndex + 1} ({waitingCommand?.GetType().Name ?? "null"}) can't resume a saved nested scenario, so it cannot be saved.";
            }

            return null;
        }

        public void ClearSceneEffects() => _sceneEffects.Clear();

        private List<SavedSceneEffect> SceneEffectsThatStillApply()
        {
            _sceneEffects.RemoveAll(effect => effect.TargetWasDestroyed);
            List<SavedSceneEffect> effects = new List<SavedSceneEffect>(_sceneEffects.Count);
            foreach (SavedSceneEffect effect in _sceneEffects)
            {
                if (effect.AwaitsRevert) continue;
                string problem = FindSceneEffectProblem(effect);
                if (problem == null)
                {
                    effects.Add(effect.Clone());
                    continue;
                }

                if (Debug.isDebugBuild)
                    Debug.LogWarning($"[ScenarioEngine] The scene effect '{effect.Key}' of {effect.CommandTypeName} is left out of this save: {problem}");
            }

            return effects;
        }

        private static bool CanResumeSavedNest(CommandBase command) =>
            command != null && OverridesCommandMethod(command.GetType(), nameof(CommandBase.ResumeSavedNestAsync));

        internal static bool OverridesCommandMethod(Type commandType, string methodName) =>
            commandType.GetMethod(methodName).DeclaringType != typeof(CommandBase);

        internal void SetCheckpoint(CommandBase command, ScenarioCommandPhase phase, string pickedTargetId = null)
        {
            _checkpointCommand = command;
            _checkpointPhase = phase;
            _checkpointPickedTargetId = pickedTargetId;
        }

        internal void ClearCheckpoint(CommandBase command)
        {
            if (_checkpointCommand != command) return;
            _checkpointCommand = null;
        }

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
            _textsWithLoggedTranslationError.Clear();
            _scenarioInvocationCounts.Clear();
            _savedPickedChoiceTargetId = null;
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
            _goTosSincePlayerWait = 0;
            _scenariosLeadingToRoot.Clear();
            _lastCommandIndex = -1;
            _isRunning = true;

            if (_runOptions.ResetBlackboard)
            {
                Blackboard.Clear();
                _sceneEffects.Clear();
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
            StopVoicesAtRunEnd();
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
            _rootScenario = null;
            _usedPreviewDecisions.Clear();
            IsFastForwarding = false;
            _pendingGoToScenarioId = null;
            _checkpointCommand = null;
            _savedPickedChoiceTargetId = null;
            _runOptions = null;
            _cts?.Dispose();
            _cts = null;
            InvokeSafely(OnScenarioRunEnd, "run end");
            completion?.TrySetResult(result);
            InvokeSafely(OnRunCompleted, result, "run completed");
            return result;
        }

        private void StopVoicesAtRunEnd()
        {
            if (VoicePlayer == null) return;
            try
            {
                VoicePlayer.StopAll();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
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

        private List<ScenarioFrame> CaptureFrames()
        {
            List<ScenarioFrame> frames = CloneFrames(_currentStack);
            for (int frameIndex = 0; frameIndex < frames.Count; frameIndex++)
            {
                ScenarioFrame frame = frames[frameIndex];
                IReadOnlyList<CommandBase> commands = _currentScenarioInstances[frameIndex].Commands;
                frame.ScenarioAssetGuid = Database.FindScenarioAssetGuid(frame.ScenarioId);
                frame.CommandFingerprint = ScenarioCommandFingerprints.Of(commands[frame.CommandIndex], Database);
                frame.FingerprintsBefore = ScenarioCommandFingerprints.Before(commands, frame.CommandIndex, Database);
                frame.FingerprintsAfter = ScenarioCommandFingerprints.After(commands, frame.CommandIndex, Database);
            }

            return frames;
        }

        private static List<ScenarioFrame> CloneFrames(IReadOnlyList<ScenarioFrame> frames)
        {
            List<ScenarioFrame> result = new List<ScenarioFrame>(frames.Count);
            for (int i = 0; i < frames.Count; i++)
            {
                result.Add(frames[i]?.Clone());
            }

            return result;
        }

        private List<ScenarioInvocationCount> CloneInvocationCounts()
        {
            List<ScenarioInvocationCount> result = new List<ScenarioInvocationCount>(_scenarioInvocationCounts.Count);
            foreach (KeyValuePair<string, int> count in _scenarioInvocationCounts)
                result.Add(new ScenarioInvocationCount { ScenarioId = count.Key, Count = count.Value });
            result.Sort((left, right) => string.CompareOrdinal(left.ScenarioId, right.ScenarioId));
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