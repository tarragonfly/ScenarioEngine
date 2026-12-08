using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;

namespace ScenarioEngine
{
    public sealed class CharacterStage : MonoBehaviour
    {
        private sealed class ShownCharacter
        {
            public GameObject Instance;
            public CharacterLook Look;
            public readonly List<StageTween> Tweens = new List<StageTween>();
        }

        [SerializeField]
        [Tooltip("The runner whose @char and @hidechar commands this stage shows.")]
        private ScenarioRunner _runner;

        [SerializeField]
        [Tooltip("A Transform for every stage slot in Scenario Engine's configuration.")]
        private List<StageSlot> _slots = new List<StageSlot>();

        private readonly Dictionary<string, ShownCharacter> _shown =
            new Dictionary<string, ShownCharacter>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ShownCharacter> _leaving = new List<ShownCharacter>();

        public ScenarioRunner Runner => _runner;

        public IReadOnlyList<StageSlot> Slots => _slots;

        private void OnEnable()
        {
            if (_runner != null) _runner.AttachStage(this);
        }

        private void OnDisable()
        {
            FinishTransitions();
            if (_runner != null) _runner.DetachStage(this);
        }

        private void Update()
        {
            ScenarioVoicePlayer voicePlayer = _runner != null ? _runner.VoicePlayer : null;
            string speakerId = voicePlayer != null ? voicePlayer.CurrentLineSpeakerId : null;
            if (string.IsNullOrEmpty(speakerId) || !IsShowing(speakerId)) return;
            SetVoiceLoudness(speakerId, voicePlayer.MeasureLineVoiceLoudness());
        }

        internal void AdvanceTransitions(float deltaSeconds)
        {
            foreach (ShownCharacter character in ShownAndLeavingCharacters()) Advance(character.Tweens, deltaSeconds);
        }

        internal string FindTrialShowProblem(CharacterProfile profile, StagedCharacter staged)
        {
            if (profile.LookPrefab == null || !TryGetAnchor(staged.Slot, out Transform anchor)) return null;

            GameObject trialInstance = null;
            try
            {
                trialInstance = Instantiate(profile.LookPrefab, anchor.position, anchor.rotation, transform);
                if (!trialInstance.TryGetComponent(out CharacterLook look)) return null;
                if (!string.IsNullOrEmpty(staged.Pose)) look.ApplyPose(staged.Pose, true);
                look.SetOpacity(1f);
                return null;
            }
            catch (Exception exception)
            {
                return $"Its look threw while being shown: {exception.Message}";
            }
            finally
            {
                if (trialInstance != null)
                {
                    trialInstance.SetActive(false);
                    DestroyCharacterObject(trialInstance);
                }
            }
        }

        public bool IsShowing(string characterId) => _shown.ContainsKey(characterId);

        public void SetSpeaking(string characterId, bool speaking)
        {
            if (string.IsNullOrEmpty(characterId) || !_shown.TryGetValue(characterId, out ShownCharacter shown)) return;
            if (shown.Look != null) shown.Look.SetSpeaking(speaking);
        }

        internal void SetVoiceLoudness(string characterId, float loudness)
        {
            if (string.IsNullOrEmpty(characterId) || !_shown.TryGetValue(characterId, out ShownCharacter shown)) return;
            if (shown.Look != null) shown.Look.SetVoiceLoudness(loudness);
        }

        public bool TryGetAnchor(string slot, out Transform anchor)
        {
            foreach (StageSlot stageSlot in _slots)
            {
                if (stageSlot == null || stageSlot.Anchor == null ||
                    !string.Equals(stageSlot.Name, slot, StringComparison.OrdinalIgnoreCase)) continue;
                anchor = stageSlot.Anchor;
                return true;
            }

            anchor = null;
            return false;
        }

        public void ShowInstantly(ScenarioStage stage)
        {
            FinishTransitions();
            foreach (ShownCharacter shown in _shown.Values) DestroyInstance(shown);
            _shown.Clear();
            CharacterCast cast = _runner != null ? _runner.Characters : null;
            if (cast == null) return;
            foreach (StagedCharacter staged in stage.Characters)
            {
                if (!cast.TryFind(staged.Id, out CharacterProfile profile)) continue;
                ShownCharacter shown = Spawn(profile, staged.Slot);
                if (shown == null) continue;
                if (!string.IsNullOrEmpty(staged.Pose)) shown.Look.ApplyPose(staged.Pose, true);
                shown.Look.SetOpacity(1f);
            }
        }

        public async UniTask PlayAsync(StageTransition transition, CharacterProfile profile, float seconds, bool instant,
            CancellationToken ct)
        {
            if (transition.ChangesNothing) return;
            ShownCharacter shown = PrepareCharacter(transition, profile);
            if (shown == null) return;
            bool animate = !instant && seconds > 0f && !float.IsInfinity(seconds);
            if (transition.ChangesPose) shown.Look.ApplyPose(transition.After.Pose, !animate);
            if (transition.Enters) Fade(shown, 0f, 1f, seconds, animate, null);
            if (transition.Moves) Move(shown, transition.After.Slot, seconds, animate);
            if (transition.Exits) Leave(shown, seconds, animate);
            if (!animate) return;

            List<StageTween> transitionTweens = new List<StageTween>(shown.Tweens);
            await AdvanceUntilDoneAsync(transitionTweens, ct);
            Complete(transitionTweens);
        }

        public void FinishTransitions()
        {
            foreach (ShownCharacter character in ShownAndLeavingCharacters()) Finish(character);
        }

        private async UniTask AdvanceUntilDoneAsync(List<StageTween> tweens, CancellationToken ct)
        {
            float lastRealtime = Time.realtimeSinceStartup;
            while (this != null && HasAlive(tweens) && (_runner == null || !_runner.IsFastForwarding))
            {
                bool isCancelled = await UniTask.Yield(PlayerLoopTiming.Update, ct).SuppressCancellationThrow();
                if (isCancelled || this == null) return;

                float realtime = Time.realtimeSinceStartup;
                Advance(tweens, Application.isPlaying ? Time.deltaTime : realtime - lastRealtime);
                lastRealtime = realtime;
            }
        }

        private List<ShownCharacter> ShownAndLeavingCharacters()
        {
            List<ShownCharacter> characters = new List<ShownCharacter>(_shown.Values);
            characters.AddRange(_leaving);
            return characters;
        }

        private ShownCharacter PrepareCharacter(StageTransition transition, CharacterProfile profile)
        {
            if (_shown.TryGetValue(transition.CharacterId, out ShownCharacter shown))
            {
                Finish(shown);
                if (transition.Exits) _shown.Remove(transition.CharacterId);
                return shown;
            }

            if (!transition.Enters) return null;
            shown = Spawn(profile, transition.After.Slot);
            if (shown != null) shown.Look.SetOpacity(0f);
            return shown;
        }

        private ShownCharacter Spawn(CharacterProfile profile, string slot)
        {
            if (profile.LookPrefab == null || !TryGetAnchor(slot, out Transform anchor))
            {
                Debug.LogError($"[CharacterStage] Can't show '{profile.Id}': it has no look prefab or slot '{slot}' has no Transform.", this);
                return null;
            }

            GameObject instance = Instantiate(profile.LookPrefab, anchor.position, anchor.rotation, transform);
            instance.name = profile.Id;
            if (!instance.TryGetComponent(out CharacterLook look))
            {
                Debug.LogError($"[CharacterStage] Look prefab of '{profile.Id}' has no Character Look component.", this);
                DestroyCharacterObject(instance);
                return null;
            }

            ShownCharacter shown = new ShownCharacter { Instance = instance, Look = look };
            _shown[profile.Id] = shown;
            return shown;
        }

        private static void Fade(ShownCharacter shown, float from, float to, float seconds, bool animate, Action onEnded)
        {
            if (!animate)
            {
                shown.Look.SetOpacity(to);
                return;
            }

            CharacterLook look = shown.Look;
            shown.Tweens.Add(new StageTween(seconds, StageTween.EaseOutQuad, progress =>
            {
                if (look == null) return false;
                look.SetOpacity(Mathf.LerpUnclamped(from, to, progress));
                return true;
            }, onEnded));
        }

        private void Move(ShownCharacter shown, string slot, float seconds, bool animate)
        {
            if (!TryGetAnchor(slot, out Transform anchor)) return;
            if (!animate)
            {
                shown.Instance.transform.position = anchor.position;
                return;
            }

            Transform character = shown.Instance.transform;
            Vector3 start = character.position;
            Vector3 target = anchor.position;
            shown.Tweens.Add(new StageTween(seconds, StageTween.EaseInOutSine, progress =>
            {
                if (character == null) return false;
                character.position = Vector3.LerpUnclamped(start, target, progress);
                return true;
            }));
        }

        private void Leave(ShownCharacter shown, float seconds, bool animate)
        {
            if (!animate)
            {
                DestroyInstance(shown);
                return;
            }

            _leaving.Add(shown);
            Fade(shown, 1f, 0f, seconds, true, () =>
            {
                _leaving.Remove(shown);
                DestroyInstance(shown);
            });
        }

        private static bool HasAlive(List<StageTween> tweens)
        {
            for (int index = 0; index < tweens.Count; index++)
            {
                if (tweens[index].IsAlive) return true;
            }

            return false;
        }

        private static void Advance(List<StageTween> tweens, float deltaSeconds)
        {
            for (int index = 0; index < tweens.Count; index++) tweens[index].Advance(deltaSeconds);
        }

        private static void Complete(List<StageTween> tweens)
        {
            for (int index = 0; index < tweens.Count; index++) tweens[index].Complete();
        }

        private static void Finish(ShownCharacter shown)
        {
            Complete(shown.Tweens);
            shown.Tweens.Clear();
        }

        private static void DestroyInstance(ShownCharacter shown)
        {
            if (shown.Instance != null) DestroyCharacterObject(shown.Instance);
        }

        private static void DestroyCharacterObject(GameObject instance)
        {
            if (!Application.isPlaying)
            {
                DestroyImmediate(instance);
                return;
            }

            instance.SetActive(false);
            instance.transform.SetParent(null, false);
            instance.name += " (removed)";
            Destroy(instance);
        }
    }
}