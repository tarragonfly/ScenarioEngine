using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using ScenarioEngine.Inspector;
using UnityEngine;
using UnityEngine.Serialization;

namespace ScenarioEngine
{
[Serializable]
public class ChoiceEntry
{
    /// <summary>
    /// Optional authored name that game code and saves use to know which option was picked, e.g. BuyMap.
    /// Never derived from or changed by the label text, and never localized.
    /// </summary>
    [Row("Top", LabelWidth = 60)]
    [Tooltip("Optional. Name this option (e.g. BuyMap) when game code or saves need to know it was picked. Editing the text never changes it.")]
    [FormerlySerializedAs("StableChoiceId")]
    public string ChoiceId;

    [Row("Top", LabelWidth = 45)]
    public string Label;

    /// <summary>Optional permanent localization ID for <see cref="Label"/>; the content ID is used when empty.</summary>
    [ReadOnly]
#if UNITY_EDITOR
    [ShowIf(nameof(AreStableIdFieldsVisible))]
#endif
    public string StableLabelLineId;
    [NonSerialized] internal string ContentLabelLineId;
    public string LabelLineId => string.IsNullOrWhiteSpace(StableLabelLineId) ? ContentLabelLineId : StableLabelLineId;

    [Row("Bottom", LabelWidth = 75)]
    public ScenarioTargetType TargetType;

    [Row("Bottom", LabelWidth = 100)]
    [ShowIf(nameof(TargetType), ScenarioTargetType.SoScenario)]
#if UNITY_EDITOR
    [Dropdown(nameof(GetAvailableScenarioIds))]
#endif
    public string SoScenarioId;

    [Row("Bottom", LabelWidth = 110)]
    [ShowIf(nameof(TargetType), ScenarioTargetType.TextScenario)]
#if UNITY_EDITOR
    [Dropdown(nameof(GetAvailableTextScenarioIds))]
#endif
    public string TextScenarioId;

    [Foldout("Availability")]
    [Tooltip("Optional condition that controls whether this choice is available.")]
    public ConditionGroup AvailabilityCondition;

    [Foldout("Availability")]
    [Tooltip("Hidden choices are omitted. Disabled choices remain visible but cannot be selected.")]
    [FormerlySerializedAs("UnavailablePresentation")]
    public UnavailableChoiceBehavior UnavailableBehavior = UnavailableChoiceBehavior.Disabled;

    [Foldout("Availability")]
    [TextArea(1, 2)]
    public string UnavailableReason;

    /// <summary>Optional permanent localization ID for <see cref="UnavailableReason"/>; the content ID is used when empty.</summary>
    [Foldout("Availability")]
    [ReadOnly]
#if UNITY_EDITOR
    [ShowIf(nameof(AreStableIdFieldsVisible))]
#endif
    public string StableUnavailableReasonLineId;
    [NonSerialized] internal string ContentUnavailableReasonLineId;
    public string UnavailableReasonLineId => string.IsNullOrWhiteSpace(StableUnavailableReasonLineId)
        ? ContentUnavailableReasonLineId : StableUnavailableReasonLineId;

    /// <summary>Variable writes applied when the player picks this option, before its target starts (text: set:"...").</summary>
    [Foldout("When picked")]
    [Tooltip("Variables to set when this option is picked, for example HasMap=true; Gold-=10.")]
    public List<VariableAssignment> Assignments = new();

    public string ResolvedTargetId => TargetType == ScenarioTargetType.SoScenario ? SoScenarioId : TextScenarioId;

    /// <summary>Choice IDs start with a letter, then use letters, digits or '_' (for example BuyMap or Ask_Again2).</summary>
    public static bool IsValidChoiceId(string id)
    {
        if (string.IsNullOrEmpty(id) || !IsAsciiLetter(id[0])) return false;
        foreach (char character in id)
            if (!IsAsciiLetter(character) && !(character >= '0' && character <= '9') && character != '_') return false;
        return true;
    }

    private static bool IsAsciiLetter(char character)
        => (character >= 'a' && character <= 'z') || (character >= 'A' && character <= 'Z');

#if UNITY_EDITOR
    private IEnumerable<DropdownChoice> GetAvailableScenarioIds()
        => CommandBase.ScenarioIdChoices();

    private IEnumerable<DropdownChoice> GetAvailableTextScenarioIds()
        => CommandBase.TextScenarioIdChoices();

    private static bool AreStableIdFieldsVisible() => CommandBase.AreStableIdFieldsVisible();
#endif
}

public enum UnavailableChoiceBehavior
{
    Hidden,
    Disabled,
}

public sealed class ResolvedChoice
{
    public ChoiceEntry Source;
    public string ScenarioId;
    public int SourceIndex;
    public bool IsEnabled;
    public string Label;
    public string UnavailableReason;
    public ScenarioConditionGroupEvaluation AvailabilityEvaluation;
    internal string FilledSourceLabel;

    public string LabelLineId => Source?.LabelLineId;
    public string SourceLabel => Source?.Label;
    public string UnavailableReasonLineId => Source?.UnavailableReasonLineId;
    public string SourceUnavailableReason => Source?.UnavailableReason;
    public string ChoiceId => Source?.ChoiceId;
    public string TargetId => Source?.ResolvedTargetId;
}

[Serializable]
public enum ScenarioTargetType { SoScenario, TextScenario }

[Serializable]
[ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.RequireDecision)]
public class CommandChoice : CommandBase
{
#if UNITY_EDITOR
    [ErrorIf(nameof(HasDuplicateChoiceIds), "One or more Choice IDs are duplicated.")]
#endif
    public List<ChoiceEntry> Choices = new();

    [Tooltip("On: the picked option's scenario plays, then this scenario continues after the choice, like @nest. Off: it jumps to that scenario, like @goto.")]
    public bool NestsTarget;

#if UNITY_EDITOR
    private bool HasDuplicateChoiceIds()
    {
        if (Choices == null) return false;
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ChoiceEntry entry in Choices)
        {
            if (string.IsNullOrWhiteSpace(entry?.ChoiceId)) continue;
            if (!seen.Add(entry.ChoiceId)) return true;
        }
        return false;
    }
#endif

    public override async UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
    {
        if (Choices == null || Choices.Count == 0)
        {
            Debug.LogWarning("[CommandChoice] No choices defined -- skipping.");
            return;
        }

        List<ResolvedChoice> visibleChoices = ResolveChoices(scenarioRunner);
        if (HasError) return;
        if (visibleChoices.Count == 0)
        {
            Fail("all choices are hidden by their availability conditions.");
            return;
        }

        int firstEnabledIndex = FindFirstEnabledChoice(visibleChoices);
        if (firstEnabledIndex < 0)
        {
            Fail("all visible choices are disabled.");
            return;
        }

        int selectedIndex = await SelectChoiceAsync(scenarioRunner, visibleChoices, firstEnabledIndex, ct);
        if (selectedIndex < 0) return;

        ResolvedChoice resolved = visibleChoices[selectedIndex];
        if (!resolved.IsEnabled)
        {
            Fail($"choice '{resolved.FilledSourceLabel}' is disabled and cannot be selected.");
            return;
        }

        ChoiceEntry chosen = resolved.Source;
        string targetId = chosen.ResolvedTargetId;

        if (string.IsNullOrEmpty(targetId))
        {
            Fail($"choice '{chosen.Label}' has no target scenario ID assigned.");
            return;
        }

        if (!scenarioRunner.TryApplyAssignments(chosen.Assignments, out string assignmentError))
        {
            Fail($"choice '{chosen.Label}' could not set its variables: {assignmentError}");
            return;
        }

        if (NestsTarget)
        {
            scenarioRunner.NotifyChoiceMade(this, chosen, resolved.SourceIndex);
            await PlayTargetNestedAsync(scenarioRunner, targetId, ct);
            return;
        }

        scenarioRunner.SetCheckpoint(this, ScenarioCommandPhase.Completed, targetId);
        try
        {
            scenarioRunner.NotifyChoiceMade(this, chosen, resolved.SourceIndex);
            if (!scenarioRunner.RequestGoToScenario(targetId, this)) Fail($"target scenario '{targetId}' was not found.");
        }
        finally
        {
            scenarioRunner.ClearCheckpoint(this);
        }
    }

    internal UniTask PlayTargetNestedAsync(ScenarioRunner scenarioRunner, string targetId, CancellationToken ct)
    {
        IScenario target = scenarioRunner.Database != null ? scenarioRunner.Database.GetScenario(targetId, this) : null;
        if (target == null)
        {
            if (!HasError) Fail($"target scenario '{targetId}' was not found.");
            return UniTask.CompletedTask;
        }

        return scenarioRunner.ExecuteNestedScenarioAsync(target, ct);
    }

    private async UniTask<int> SelectChoiceAsync(ScenarioRunner scenarioRunner, List<ResolvedChoice> visibleChoices,
        int firstEnabledIndex, CancellationToken ct)
    {
        if (scenarioRunner.OnChoiceRequested == null)
        {
            if (scenarioRunner.AllowHeadlessFallback) return firstEnabledIndex;
            Fail("Choice UI is unavailable. Assign an OnChoiceRequested callback before running choices.");
            return -1;
        }

        int selectedIndex;
        scenarioRunner.SetCheckpoint(this, ScenarioCommandPhase.Active);
        try
        {
            foreach (ResolvedChoice choice in visibleChoices) TranslateChoiceTexts(scenarioRunner, choice);
            ct.ThrowIfCancellationRequested();
            UniTask<int> pick = scenarioRunner.OnChoiceRequested.Invoke(visibleChoices, ct);
            bool waitsForPlayer = !pick.Status.IsCompleted();
            selectedIndex = await pick;
            if (waitsForPlayer) scenarioRunner.RestartGoToCountAfterPlayerWait();
        }
        finally
        {
            scenarioRunner.ClearCheckpoint(this);
        }
        if (HasError) return -1;
        return Mathf.Clamp(selectedIndex, 0, visibleChoices.Count - 1);
    }

    public override UniTask ResumeSavedNestAsync(ScenarioRunner scenarioRunner, string scenarioId, CancellationToken ct)
    {
        ChoiceEntry option = NestsTarget ? FindOptionLeadingTo(scenarioId) : null;
        if (option == null)
        {
            SkipSavedNestedScenario(scenarioRunner, scenarioId);
            return UniTask.CompletedTask;
        }

        ScenarioDatabase database = scenarioRunner.Database;
        IScenario target = null;
        if (database != null)
            target = option.TargetType == ScenarioTargetType.SoScenario
                ? database.GetSoScenario(scenarioId, this)
                : database.GetTextScenario(scenarioId, this);
        if (target != null) return scenarioRunner.ExecuteNestedScenarioAsync(target, ct);
        if (!HasError) Fail($"target scenario '{scenarioId}' was not found.");
        return UniTask.CompletedTask;
    }

    internal void GoToSavedPick(ScenarioRunner scenarioRunner, string targetId)
    {
        if (NestsTarget)
            Fail($"the saved pick '{targetId}' can't be followed because this choice now nests its target.");
        else if (!scenarioRunner.RequestGoToScenario(targetId, this))
            Fail($"saved target scenario '{targetId}' was not found.");
    }

    internal ChoiceEntry FindOptionLeadingTo(string scenarioId)
    {
        if (Choices == null || string.IsNullOrEmpty(scenarioId)) return null;
        foreach (ChoiceEntry entry in Choices)
            if (entry != null && string.Equals(entry.ResolvedTargetId, scenarioId, StringComparison.Ordinal)) return entry;
        return null;
    }

    public override string ToString() => $"Choice ({Choices?.Count ?? 0} options)";

    internal List<ResolvedChoice> ResolveChoices(ScenarioRunner scenarioRunner)
    {
        List<ResolvedChoice> resolved = new List<ResolvedChoice>();
        for (int choiceIndex = 0; choiceIndex < Choices.Count; choiceIndex++)
        {
            ChoiceEntry entry = Choices[choiceIndex];
            if (entry == null) continue;
            ScenarioConditionGroupEvaluation evaluation = null;
            bool enabled = true;
            if (entry.AvailabilityCondition != null && entry.AvailabilityCondition.HasCondition)
            {
                evaluation = scenarioRunner.EvaluateCondition(entry.AvailabilityCondition, this);
                if (HasError) return resolved;
                enabled = evaluation.Result;
            }

            if (!enabled && entry.UnavailableBehavior == UnavailableChoiceBehavior.Hidden) continue;
            ResolvedChoice choice = new ResolvedChoice
            {
                Source = entry,
                ScenarioId = OwnerScenarioId,
                SourceIndex = choiceIndex,
                IsEnabled = enabled,
                AvailabilityEvaluation = evaluation,
            };
            if (!TryFillChoiceTexts(scenarioRunner, choice)) return resolved;
            resolved.Add(choice);
        }

        return resolved;
    }

    private bool TryFillChoiceTexts(ScenarioRunner scenarioRunner, ResolvedChoice choice)
    {
        ChoiceEntry entry = choice.Source;
        if (!scenarioRunner.TryFillPlaceholders(entry.Label, out choice.Label, out string error))
        {
            Fail($"choice label \"{entry.Label}\": {error}");
            return false;
        }

        if (string.IsNullOrWhiteSpace(choice.Label) && !string.IsNullOrWhiteSpace(entry.Label))
        {
            Fail($"choice label \"{entry.Label}\" shows no text, because the values in it are empty.");
            return false;
        }

        choice.FilledSourceLabel = choice.Label;
        if (choice.IsEnabled) return true;
        if (!scenarioRunner.TryFillPlaceholders(entry.UnavailableReason, out choice.UnavailableReason, out error))
        {
            Fail($"choice reason \"{entry.UnavailableReason}\": {error}");
            return false;
        }

        return true;
    }

    private void TranslateChoiceTexts(ScenarioRunner scenarioRunner, ResolvedChoice choice)
    {
        string shownLabel = scenarioRunner.FillTranslatedText(OwnerScenarioId, choice.LabelLineId, choice.SourceLabel, choice.Label);
        if (string.IsNullOrWhiteSpace(shownLabel) && !string.IsNullOrWhiteSpace(choice.Label))
            scenarioRunner.LogTranslationError(OwnerScenarioId, choice.LabelLineId, "It shows no text, because the values in it are empty.");
        else choice.Label = shownLabel;

        if (choice.IsEnabled || !ScenarioTextIds.HasReasonText(choice.Source)) return;
        choice.UnavailableReason = scenarioRunner.FillTranslatedText(OwnerScenarioId, choice.UnavailableReasonLineId,
            choice.SourceUnavailableReason, choice.UnavailableReason);
    }

    private static int FindFirstEnabledChoice(IReadOnlyList<ResolvedChoice> choices)
    {
        for (int choiceIndex = 0; choiceIndex < choices.Count; choiceIndex++)
        {
            if (choices[choiceIndex].IsEnabled) return choiceIndex;
        }

        return -1;
    }
}
}