using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;

namespace ScenarioEngine
{
    public partial class ScenarioRunner
    {
        private async UniTask ExecutePreviewSetupCommandAsync(IScenario scenario, int commandIndex,
            CommandBase command, CancellationToken ct)
        {
            ScenarioPreviewSetupAttribute rule = (ScenarioPreviewSetupAttribute)Attribute.GetCustomAttribute(
                command.GetType(), typeof(ScenarioPreviewSetupAttribute), false);
            if (rule == null)
            {
                BlockPreviewSetup(scenario.ScenarioId, commandIndex,
                    $"{command.GetType().Name} has no explicit safe setup rule. Use Start Clean or ask the developer to declare its setup behavior.");
                return;
            }

            switch (rule.Behavior)
            {
                case ScenarioPreviewSetupBehavior.Execute:
                    await command.ExecuteAsync(this, ct);
                    break;
                case ScenarioPreviewSetupBehavior.Skip:
                    RecordTrace(ScenarioTraceEventKind.PreviewSetupSkipped, scenario.ScenarioId, commandIndex,
                        $"Skipped during setup: {command}.");
                    break;
                case ScenarioPreviewSetupBehavior.TraceLog when command is CommandLog log:
                    RecordTrace(ScenarioTraceEventKind.PreviewSetupSkipped, scenario.ScenarioId, commandIndex,
                        "Setup log: " + log.Message);
                    break;
                case ScenarioPreviewSetupBehavior.RequireDecision when command is CommandChoice choice:
                    await ExecutePreviewSetupChoiceAsync(scenario, commandIndex, choice, ct);
                    break;
                default:
                    BlockPreviewSetup(scenario.ScenarioId, commandIndex, "The declared setup rule is not supported for this command type.");
                    break;
            }
        }

        private async UniTask ExecutePreviewSetupChoiceAsync(IScenario scenario, int commandIndex, CommandChoice choice,
            CancellationToken ct)
        {
            string rootRevision = _runOptions.SourceRevisionHash ?? GetPreviewRevision(_previewRootScenario);
            ScenarioPreviewDecision location = CaptureSetupChoiceLocation(scenario, commandIndex, rootRevision);
            List<ResolvedChoice> choices = choice.ResolveChoices(this);
            if (choice.HasError) return;
            ScenarioPreviewChoice question = new ScenarioPreviewChoice { Location = location };
            foreach (ResolvedChoice option in choices)
                question.Options.Add(new ScenarioPreviewChoiceOption
                {
                    ChoiceId = option.ChoiceId,
                    OptionIndex = option.SourceIndex,
                    Label = option.Label,
                    TargetScenarioId = option.TargetId,
                    TargetType = option.Source.TargetType,
                    IsEnabled = option.IsEnabled,
                    UnavailableReason = option.UnavailableReason,
                });

            ScenarioPreviewDecision decision = FindStoredSetupDecision(question, location);
            if (question.Message == null && decision != null && IsStoredDecisionStale(decision, location, rootRevision))
                question.Message = "Stored decision is stale: content, schema, state or call path changed. Choose again.";

            ResolvedChoice selected = null;
            if (question.Message == null && decision != null)
                selected = MatchStoredDecisionToOptions(question, decision, choices);
            if (decision == null && question.Message == null)
                question.Message = "Setup requires an explicit decision for this visit. Choose below, then replay again.";
            if (question.Message != null)
            {
                PendingPreviewChoice = question;
                BlockPreviewSetup(scenario.ScenarioId, commandIndex, question.Message);
                return;
            }

            if (!TryApplyAssignments(selected.Source.Assignments, out string assignmentError))
            {
                BlockPreviewSetup(scenario.ScenarioId, commandIndex, "The setup choice could not set its variables: " + assignmentError);
                return;
            }

            _usedPreviewDecisions.Add(decision);
            RecordTrace(ScenarioTraceEventKind.ChoiceSelected, scenario.ScenarioId, commandIndex,
                $"Setup decision {DescribeChoice(selected.ChoiceId, selected.SourceIndex)} -> '{selected.TargetId}', visit {location.InvocationOrdinal}.");
            if (choice.NestsTarget)
            {
                if (Database == null || Database.GetScenario(selected.TargetId, choice) is not { } target)
                {
                    BlockPreviewSetup(scenario.ScenarioId, commandIndex, "The setup choice target is unavailable.");
                    return;
                }

                await ExecuteNestedScenarioAsync(target, ct);
                return;
            }

            if (!RequestGoToScenario(selected.TargetId, choice))
                BlockPreviewSetup(scenario.ScenarioId, commandIndex, "The setup choice target is unavailable.");
        }

        private ScenarioPreviewDecision CaptureSetupChoiceLocation(IScenario scenario, int commandIndex, string rootRevision)
        {
            StringBuilder state = new StringBuilder(HashVariableDefinitions());
            state.Append('\n').Append(Blackboard.ToJson());
            state.Append("\nrandom:").Append(_random.State.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < _currentStack.Count; index++)
            {
                ScenarioFrame frame = _currentStack[index];
                state.Append('\n').Append(frame.ScenarioId).Append(':').Append(frame.InvocationOrdinal)
                    .Append(':').Append(frame.CommandIndex).Append(':').Append(GetPreviewRevision(_currentScenarioInstances[index]));
            }
            return new ScenarioPreviewDecision
            {
                RootScenarioId = _previewRootScenario.ScenarioId,
                RootRevisionHash = rootRevision,
                ScenarioId = scenario.ScenarioId,
                SourceRevisionHash = GetPreviewRevision(scenario),
                InvocationOrdinal = GetCurrentInvocationOrdinal(scenario.ScenarioId),
                CommandIndex = commandIndex,
                SetupStateHash = ScenarioContentHash.Calculate(state.ToString()),
            };
        }

        private string HashVariableDefinitions()
        {
            StringBuilder builder = new StringBuilder();
            if (_defaultPreset != null && _defaultPreset.Entries != null)
            {
                List<BlackboardPresetEntry> entries = new List<BlackboardPresetEntry>(_defaultPreset.Entries);
                entries.Sort(static (left, right) => string.Compare(left?.Key, right?.Key, StringComparison.Ordinal));
                foreach (BlackboardPresetEntry entry in entries)
                {
                    if (entry == null) continue;
                    builder.Append(entry.Key).Append(':').Append((int)entry.Type).Append(':').Append(entry.Value).Append(';');
                }
            }

            if (InferredVariables != null && InferredVariables.Count > 0)
            {
                List<InferredVariable> inferred = new List<InferredVariable>(InferredVariables);
                inferred.Sort(static (left, right) => string.Compare(left?.Key, right?.Key, StringComparison.Ordinal));
                builder.Append("\ninferred:");
                foreach (InferredVariable variable in inferred)
                {
                    if (variable == null) continue;
                    builder.Append(variable.Key).Append(':').Append((int)variable.Type).Append(';');
                }
            }

            return ScenarioContentHash.Calculate(builder.ToString());
        }

        private ScenarioPreviewDecision FindStoredSetupDecision(ScenarioPreviewChoice question, ScenarioPreviewDecision location)
        {
            ScenarioPreviewDecision decision = null;
            foreach (ScenarioPreviewDecision candidate in _runOptions.PreviewDecisions)
            {
                if (candidate == null || candidate.ScenarioId != location.ScenarioId ||
                    candidate.CommandIndex != location.CommandIndex || candidate.InvocationOrdinal != location.InvocationOrdinal) continue;
                if (decision != null)
                {
                    question.Message = "Duplicate decisions for this visit. Remove them and choose again.";
                    break;
                }
                decision = candidate;
            }
            return decision;
        }

        private static bool IsStoredDecisionStale(ScenarioPreviewDecision decision, ScenarioPreviewDecision location, string rootRevision)
        {
            return decision.RootScenarioId != location.RootScenarioId || decision.RootRevisionHash != rootRevision ||
                   decision.SourceRevisionHash != location.SourceRevisionHash || decision.SetupStateHash != location.SetupStateHash;
        }

        private static ResolvedChoice MatchStoredDecisionToOptions(ScenarioPreviewChoice question,
            ScenarioPreviewDecision decision, List<ResolvedChoice> choices)
        {
            bool matchById = !string.IsNullOrEmpty(decision.ChoiceId);
            ResolvedChoice selected = null;
            foreach (ResolvedChoice option in choices)
            {
                if (matchById ? option.ChoiceId != decision.ChoiceId : option.SourceIndex != decision.OptionIndex) continue;
                if (selected != null)
                {
                    question.Message = "Choice IDs are duplicated. Rename one of the options before replay.";
                    break;
                }
                selected = option;
            }
            if (selected == null || !selected.IsEnabled || selected.TargetId != decision.TargetScenarioId ||
                selected.Source.TargetType != decision.TargetType)
                question.Message = "Stored choice was removed, changed target/kind or is unavailable. Choose a valid option.";
            return selected;
        }

        private string GetPreviewRevision(IScenario scenario)
        {
            if (ReferenceEquals(scenario, _previewRootScenario) && !string.IsNullOrEmpty(_runOptions.SourceRevisionHash))
                return _runOptions.SourceRevisionHash;
            return ScenarioContentHash.CalculateForCommands(scenario.ScenarioId, scenario.Commands);
        }

        private void BlockPreviewSetup(string scenarioId, int commandIndex, string reason)
        {
            if (_previewSetupBlockReason != null) return;
            _previewSetupBlockReason = reason;
            _pendingGoToScenarioId = null;
            if (_activeResult != null)
            {
                _activeResult.LastScenarioId = scenarioId;
                _activeResult.CommandIndex = commandIndex;
                _activeResult.ExecutionMode = "preview-setup";
            }
            RecordTrace(ScenarioTraceEventKind.PreviewSetupBlocked, scenarioId, commandIndex, reason);
        }
    }
}