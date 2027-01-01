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
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Skip)]
    public class CommandTextDialogue : CommandBase
    {
        [FormerlySerializedAs("SpeakerName")]
        [Label("Speaker")]
#if UNITY_EDITOR
        [Dropdown(nameof(GetSpeakerIds), AllowTyping = true)]
#endif
        [Tooltip("Character who says this line. Pick from the list or type a character ID such as NAR.")]
        public string SpeakerId;
        [TextArea(3, 10)] public string DialogueLine;
        [ReadOnly]
#if UNITY_EDITOR
        [ShowIf(nameof(AreStableIdFieldsVisible))]
#endif
        [Tooltip("Optional permanent ID written by Add Stable IDs. Empty uses an automatic content ID.")]
        [FormerlySerializedAs("LineId")]
        public string StableLineId;
        [NonSerialized] internal string ContentLineId;
        public string LineId => string.IsNullOrWhiteSpace(StableLineId) ? ContentLineId : StableLineId;

#if UNITY_EDITOR
        private IEnumerable<DropdownChoice> GetSpeakerIds() => CharacterIdChoices();
#endif

        private bool TryResolveSpeaker(ScenarioRunner scenarioRunner, out CharacterProfile speaker)
        {
            speaker = null;
            CharacterCast characters = scenarioRunner != null ? scenarioRunner.Characters : null;
            if (characters == null)
            {
                Fail("The scenario database has no characters asset. Run Tools > Scenario Engine > Validate All Scenarios.");
                return false;
            }

            if (string.IsNullOrWhiteSpace(SpeakerId))
            {
                Fail("Speaker ID is required.");
                return false;
            }

            if (!characters.TryFind(SpeakerId, out speaker))
            {
                Fail($"Speaker '{SpeakerId}' is not a character in the characters asset.");
                return false;
            }

            return true;
        }

        private bool TryFillLine(ScenarioRunner scenarioRunner, out string shownLine)
        {
            if (scenarioRunner.TryFillPlaceholders(DialogueLine, out shownLine, out string error)) return true;
            Fail($"Dialogue text \"{DialogueLine}\": {error}");
            return false;
        }

        private bool TryFillSpeakerName(ScenarioRunner scenarioRunner, CharacterProfile speaker, out string shownName)
        {
            if (!scenarioRunner.TryFillPlaceholders(speaker.DisplayName, out shownName, out string error))
            {
                Fail($"Display name \"{speaker.DisplayName}\" of speaker '{speaker.Id}': {error}");
                return false;
            }

            if (string.IsNullOrWhiteSpace(shownName)) shownName = speaker.Id;
            return true;
        }

        public override async UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            if (!TryResolveSpeaker(scenarioRunner, out CharacterProfile speaker)) return;
            if (!TryFillSpeakerName(scenarioRunner, speaker, out string shownName)) return;
            if (!TryFillLine(scenarioRunner, out string shownLine)) return;

            ScenarioVoicePlayer voicePlayer = scenarioRunner.VoicePlayer;
            if (voicePlayer != null) await voicePlayer.StartLineAsync(this, speaker.Id, ct);
            if (voicePlayer != null && scenarioRunner.IsFastForwarding) voicePlayer.SkipLine(this);
            try
            {
                await ShowLineAsync(scenarioRunner, speaker, shownName, shownLine, ct);
            }
            finally
            {
                if (voicePlayer != null) voicePlayer.FinishLine(this);
            }
        }

        private async UniTask ShowLineAsync(ScenarioRunner scenarioRunner, CharacterProfile speaker, string shownName,
            string shownLine, CancellationToken ct)
        {
            if (scenarioRunner.OnDialogueRequested != null)
            {
                scenarioRunner.SetCheckpoint(this, ScenarioCommandPhase.Active);
                try
                {
                    await RequestLineAsync(scenarioRunner, speaker, shownName, shownLine, ct);
                }
                finally
                {
                    scenarioRunner.ClearCheckpoint(this);
                }
            }
            else if (!scenarioRunner.AllowHeadlessFallback)
            {
                Fail("Dialogue UI is unavailable. Assign an OnDialogueRequested callback before running dialogue.");
            }
            else
            {
                Debug.Log($"[CommandTextDialogue] Headless run with no dialogue UI: step {CommandIndex + 1} of '{OwnerScenarioId}' was not shown.");
            }
        }

        private static async UniTask RequestLineAsync(ScenarioRunner scenarioRunner, CharacterProfile speaker, string shownName,
            string shownLine, CancellationToken ct)
        {
            UniTask lineRead = scenarioRunner.OnDialogueRequested.Invoke(speaker, shownName, shownLine, ct);
            bool waitsForPlayer = !lineRead.Status.IsCompleted();
            await lineRead;
            if (waitsForPlayer && !scenarioRunner.IsFastForwarding) scenarioRunner.RestartGoToCountAfterPlayerWait();
        }

        public override async UniTask ExecuteFastForwardAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            if (!TryResolveSpeaker(scenarioRunner, out CharacterProfile speaker)) return;
            if (!TryFillSpeakerName(scenarioRunner, speaker, out string shownName)) return;
            if (!TryFillLine(scenarioRunner, out string shownLine)) return;

            ScenarioVoicePlayer voicePlayer = scenarioRunner.VoicePlayer;
            if (voicePlayer != null) voicePlayer.SkipLine(this);
            if (scenarioRunner.OnDialogueRequested != null)
            {
                await RequestLineAsync(scenarioRunner, speaker, shownName, shownLine, ct);
            }
            else if (!scenarioRunner.AllowHeadlessFallback) Fail("Dialogue UI is unavailable during fast-forward.");
        }

        public override string ToString()
        {
            return "Dialogue Text";
        }
    }
}