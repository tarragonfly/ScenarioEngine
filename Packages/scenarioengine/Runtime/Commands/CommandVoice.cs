using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

using ScenarioEngine.Inspector;

using UnityEngine;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioCommand("Audio/Voice")]
    [ScenarioKeyword("voice")]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    public class CommandVoice : CommandBase
    {
        [ScenarioKeywordAlias("key", Order = 0, Required = true)]
#if UNITY_EDITOR
        [Dropdown(nameof(GetVoiceKeys), AllowTyping = true)]
#endif
        [Tooltip("Voice clip key, the clip's file name. 'none' keeps the next line silent, 'stop' stops the kept voice.")]
        public string Key;

        [ScenarioKeywordAlias("keep", Order = 1)]
        [Tooltip("Play the clip at once on the kept channel, under the following lines, until @voice stop, another kept voice or the end of the run.")]
        public bool Keep;

        [ScenarioKeywordAlias("loop", Order = 2)]
        [Tooltip("Loop the kept voice. Needs Keep.")]
        public bool Loop;

        [ScenarioKeywordAlias("volume", Order = 3)]
        [Tooltip("Clip volume from 0 to 1.")]
        public float Volume = 1f;

        public bool IsSilent => ScenarioVoiceKeys.KeyComparer.Equals(Key, ScenarioVoiceKeys.SilentKey);
        public bool IsStop => ScenarioVoiceKeys.KeyComparer.Equals(Key, ScenarioVoiceKeys.StopKey);
        public bool BindsLine => !IsStop && (IsSilent || !Keep);
        public bool PlaysKeptVoice => Keep && !IsStop && !IsSilent;

#if UNITY_EDITOR
        private static Func<IEnumerable<DropdownChoice>> s_voiceKeyChoices;

        public static void RegisterVoiceKeyChoices(Func<IEnumerable<DropdownChoice>> voiceKeys) => s_voiceKeyChoices = voiceKeys;

        private IEnumerable<DropdownChoice> GetVoiceKeys() => s_voiceKeyChoices?.Invoke();
#endif

        internal static int FindTargetLineIndex(IReadOnlyList<CommandBase> commands, int voiceCommandIndex)
        {
            if (commands == null) return -1;
            for (int index = voiceCommandIndex + 1; index < commands.Count; index++)
            {
                CommandBase command = commands[index];
                if (command is CommandTextDialogue) return index;
                if (EndsLineSearch(command)) return -1;
            }

            return -1;
        }

        internal static CommandVoice FindBindingForLine(IReadOnlyList<CommandBase> commands, int lineIndex)
        {
            if (commands == null || lineIndex <= 0 || lineIndex >= commands.Count) return null;
            for (int index = lineIndex - 1; index >= 0; index--)
            {
                CommandBase command = commands[index];
                if (command is CommandVoice voice && voice.BindsLine) return voice;
                if (command is CommandTextDialogue || EndsLineSearch(command)) return null;
            }

            return null;
        }

        internal static bool EndsLineSearch(CommandBase command) =>
            command is CommandChoice or CommandBranchBase or CommandGoToScenario or CommandGoToTextScenario ||
            command != null && ScenarioRunner.OverridesCommandMethod(command.GetType(), nameof(ResumeSavedNestAsync));

        public override async UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            if (scenarioRunner.IsPreviewSetup)
            {
                await ExecuteFastForwardAsync(scenarioRunner, ct);
                return;
            }

            ScenarioVoicePlayer player = scenarioRunner.VoicePlayer;
            if (player == null) return;
            if (IsStop) player.StopKept();
            else if (PlaysKeptVoice) await player.PlayKeptAsync(Key, Loop, Volume, ct);
        }

        public override UniTask ExecuteFastForwardAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            ScenarioVoicePlayer player = scenarioRunner.VoicePlayer;
            if (player == null) return UniTask.CompletedTask;
            if (IsStop) player.StopKept();
            else if (PlaysKeptVoice) player.WantKeptVoice(Key, Loop, Volume);
            return UniTask.CompletedTask;
        }

        public override UniTask ApplySavedSceneEffectAsync(ScenarioRunner scenarioRunner, string key, string data,
            CancellationToken ct)
        {
            ScenarioVoicePlayer player = scenarioRunner.VoicePlayer;
            if (player != null) player.ApplySavedKeptVoice(data);
            return UniTask.CompletedTask;
        }

        public override string ToString() => $"Voice: {Key}";
    }
}
