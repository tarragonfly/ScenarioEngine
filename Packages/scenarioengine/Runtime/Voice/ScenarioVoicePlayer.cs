using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;
using UnityEngine.Audio;

namespace ScenarioEngine
{
    [AddComponentMenu("Scenario Engine/Scenario Voice Player")]
    public sealed class ScenarioVoicePlayer : MonoBehaviour
    {
        internal const string KeptVoiceEffectKey = "kept-voice";
        private const int LoudnessSampleCount = 1024;

        private sealed class PlayingVoice
        {
            public string Key;
            public string SpeakerId;
            public float Length;
            public float PlayedSeconds;
            public bool Loop;
            public AudioClip Clip;
            public IVoiceClipLoader Loader;
            public readonly UniTaskCompletionSource Finished = new UniTaskCompletionSource();
        }

        private sealed class ClipRequest
        {
        }

        private sealed class ClipLoad
        {
            public const int Loading = 0;
            public const int Finished = 1;
            public const int Abandoned = 2;

            public readonly UniTaskCompletionSource<AudioClip> Result = new UniTaskCompletionSource<AudioClip>();
            public AudioClip Clip;
            public int State;
            public bool WasSkipped;
        }

        [Serializable]
        private sealed class KeptVoice
        {
            public string Key;
            public bool Loop;
            public float Volume = 1f;
        }

        [SerializeField]
        [Tooltip("The runner whose dialogue lines this player voices.")]
        private ScenarioRunner _runner;

        [SerializeField]
        [Tooltip("Mixer group the voice plays through. Empty plays straight to the listener.")]
        private AudioMixerGroup _output;

        [SerializeField]
        [Tooltip("Stop a line's voice when the player continues to the next step. Off lets it play until the next line starts.")]
        private bool _stopOnAdvance = true;

        [SerializeField, Min(0f)]
        [Tooltip("Seconds a line waits for its clip to load before it shows without voice. 0 waits as long as the load takes.")]
        private float _loadTimeoutSeconds = 10f;

        private readonly Dictionary<string, float> _speakerVolumes = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ClipLoad> _waitingLoads = new List<ClipLoad>();
        private readonly float[] _loudnessSamples = new float[LoudnessSampleCount];
        private AudioSource _lineSource;
        private AudioSource _keptSource;
        private PlayingVoice _line;
        private PlayingVoice _kept;
        private ClipRequest _lineClipLoading;
        private ClipRequest _keptClipLoading;
        private KeptVoice _wantedKept;
        private bool _keptNeedsStart;
        private IVoiceClipLoader _gameLoader;
        private bool _isPaused;

        public bool IsLineVoicePlaying => _line != null;
        public string CurrentLineVoiceKey => _line?.Key;
        public string CurrentLineSpeakerId => _line?.SpeakerId;
        public float CurrentLineVoiceLength => _line?.Length ?? 0f;
        public bool IsKeptVoicePlaying => _kept != null;
        public string CurrentKeptVoiceKey => _kept?.Key;
        public ScenarioRunner Runner => _runner;
        internal AudioSource LineSource => _lineSource;
        internal AudioSource KeptSource => _keptSource;

        public event Action<string, string> LineVoiceStarted;
        public event Action<string, string> LineVoiceFinished;
        public event Action<string> KeptVoiceStarted;
        public event Action<string> KeptVoiceFinished;
        public event Action<string> ClipMissing;
        public event Action<string, bool> SpeakingChanged;

        private VoiceLibrary Library => _runner != null && _runner.Database != null ? _runner.Database.Voices : null;

        private IVoiceClipLoader Loader
        {
            get
            {
                if (_gameLoader != null) return _gameLoader;
                VoiceLibrary library = Library;
                return library != null ? library : null;
            }
        }

        private void Awake() => CreateSources();

        private void OnEnable()
        {
            if (_runner != null) _runner.SetVoicePlayer(this);
        }

        private void OnDisable()
        {
            StopAll();
            if (_runner != null && _runner.VoicePlayer == this) _runner.SetVoicePlayer(null);
        }

        private void Update() => AdvanceVoiceTime(Time.unscaledDeltaTime);

        public void SetClipLoader(IVoiceClipLoader loader) => _gameLoader = loader;

        public void SetSpeakerVolume(string speakerId, float volume)
        {
            if (string.IsNullOrEmpty(speakerId)) return;
            _speakerVolumes[speakerId] = Mathf.Clamp01(volume);
        }

        public UniTask PlayAsync(string key, string speakerId, CancellationToken ct) => PlayLineKeyAsync(key, speakerId, 1f, false, ct);

        public float MeasureLineVoiceLoudness()
        {
            if (_line == null || _lineSource == null || !_lineSource.isPlaying) return 0f;
            _lineSource.GetOutputData(_loudnessSamples, 0);
            return MeasureLoudness(_loudnessSamples, _lineSource.volume);
        }

        internal static float MeasureLoudness(float[] samples, float volume)
        {
            if (samples.Length == 0 || volume <= 0f) return 0f;
            float sumOfSquares = 0f;
            foreach (float sample in samples) sumOfSquares += sample * sample;
            return Mathf.Clamp01(Mathf.Sqrt(sumOfSquares / samples.Length) / volume);
        }

        public UniTask WaitForLineVoiceAsync(CancellationToken ct)
        {
            if (_line == null) return UniTask.CompletedTask;
            return _line.Finished.Task.AttachExternalCancellation(ct);
        }

        public void StopLineVoice()
        {
            _lineClipLoading = null;
            StopLineChannel();
        }

        public void StopKept()
        {
            _keptClipLoading = null;
            StopKeptChannel();
            ForgetWantedKeptVoice();
        }

        public void StopAll()
        {
            StopLineVoice();
            StopKept();
        }

        public void PauseVoice()
        {
            _isPaused = true;
            if (_lineSource != null) _lineSource.Pause();
            if (_keptSource != null) _keptSource.Pause();
        }

        public void ResumeVoice()
        {
            _isPaused = false;
            if (_lineSource != null && _line != null) _lineSource.UnPause();
            if (_keptSource != null && _kept != null) _keptSource.UnPause();
        }

        internal async UniTask StartLineAsync(CommandTextDialogue line, string speakerId, CancellationToken ct)
        {
            if (_keptNeedsStart) await StartWantedKeptVoiceAsync(ct);
            if (_runner != null && _runner.IsFastForwarding)
            {
                StopLineVoice();
                return;
            }

            CommandVoice binding = line.OwnerScenario == null ? null : CommandVoice.FindBindingForLine(line.OwnerScenario.Commands, line.CommandIndex);
            if (binding != null)
            {
                if (binding.IsSilent) StopLineVoice();
                else await PlayLineKeyAsync(binding.Key, speakerId, binding.Volume, true, ct);
                return;
            }

            VoiceLibrary library = Library;
            if (library == null || !library.AutoVoicing)
            {
                StopLineVoice();
                return;
            }

            await PlayLineKeyAsync(ScenarioVoiceKeys.ForLine(line.OwnerScenarioId, line), speakerId, 1f, true, ct);
        }

        internal void SkipWaitingLoads()
        {
            foreach (ClipLoad load in _waitingLoads.ToArray())
            {
                load.WasSkipped = true;
                load.Result.TrySetResult(null);
            }
        }

        internal void FinishLine(CommandTextDialogue line)
        {
            if (_stopOnAdvance) StopLineVoice();
        }

        internal void SkipLine(CommandTextDialogue line) => StopLineVoice();

        internal async UniTask PlayKeptAsync(string key, bool loop, float volume, CancellationToken ct)
        {
            WantKeptVoice(key, loop, volume);
            await StartWantedKeptVoiceAsync(ct);
        }

        internal void WantKeptVoice(string key, bool loop, float volume)
        {
            _keptClipLoading = null;
            StopKeptChannel();
            _wantedKept = new KeptVoice { Key = key, Loop = loop, Volume = Mathf.Clamp01(volume) };
            _keptNeedsStart = true;
            RecordKeptVoiceEffect(JsonUtility.ToJson(_wantedKept));
        }

        internal void ApplySavedKeptVoice(string data)
        {
            _keptClipLoading = null;
            StopKeptChannel();
            KeptVoice saved = string.IsNullOrEmpty(data) ? null : JsonUtility.FromJson<KeptVoice>(data);
            _wantedKept = saved == null || string.IsNullOrEmpty(saved.Key) ? null : saved;
            _keptNeedsStart = _wantedKept != null;
        }

        internal void AdvanceVoiceTime(float seconds)
        {
            if (_isPaused || AudioListener.pause) return;
            if (_line != null)
            {
                _line.PlayedSeconds += seconds;
                if (_line.PlayedSeconds >= _line.Length) StopLineChannel();
            }

            if (_kept != null && !_kept.Loop)
            {
                _kept.PlayedSeconds += seconds;
                if (_kept.PlayedSeconds < _kept.Length) return;
                StopKeptChannel();
                ForgetWantedKeptVoice();
            }
        }

        private async UniTask StartWantedKeptVoiceAsync(CancellationToken ct)
        {
            _keptNeedsStart = false;
            KeptVoice wanted = _wantedKept;
            if (wanted == null) return;

            IVoiceClipLoader loader = Loader;
            ClipRequest request = new ClipRequest();
            _keptClipLoading = request;
            ClipLoad load = new ClipLoad();
            AudioClip clip;
            try
            {
                clip = await LoadClipAsync(loader, wanted.Key, load, true, ct);
            }
            catch (OperationCanceledException)
            {
                if (_keptClipLoading == request) _keptClipLoading = null;
                throw;
            }

            if (load.WasSkipped)
            {
                if (_keptClipLoading != request) return;
                _keptClipLoading = null;
                _keptNeedsStart = _wantedKept == wanted;
                return;
            }

            if (_keptClipLoading != request || _wantedKept != wanted)
            {
                ReleaseClip(loader, wanted.Key, clip);
                return;
            }

            _keptClipLoading = null;

            if (clip == null)
            {
                RaiseClipMissing(wanted.Key);
                return;
            }

            PlayingVoice previous = _kept;
            CreateSources();
            PlayingVoice started = new PlayingVoice { Key = wanted.Key, Length = clip.length, Loop = wanted.Loop, Loader = loader, Clip = clip };
            _kept = started;
            Play(_keptSource, clip, wanted.Volume, wanted.Loop);
            if (previous != null) FinishKeptVoice(previous);
            if (_kept != started) return;
            ScenarioSubscribers.InvokeEach(KeptVoiceStarted, subscriber => subscriber(wanted.Key),
                nameof(ScenarioVoicePlayer), "kept voice started");
        }

        private async UniTask PlayLineKeyAsync(string key, string speakerId, float volume, bool fastForwardSkipsLoad, CancellationToken ct)
        {
            IVoiceClipLoader loader = Loader;
            ClipRequest request = new ClipRequest();
            _lineClipLoading = request;
            ClipLoad load = new ClipLoad();
            AudioClip clip;
            try
            {
                clip = await LoadClipAsync(loader, key, load, fastForwardSkipsLoad, ct);
            }
            catch (OperationCanceledException)
            {
                if (_lineClipLoading == request) StopLineVoice();
                throw;
            }

            if (load.WasSkipped)
            {
                if (_lineClipLoading == request) StopLineVoice();
                return;
            }

            if (_lineClipLoading != request)
            {
                ReleaseClip(loader, key, clip);
                return;
            }

            _lineClipLoading = null;
            if (clip == null)
            {
                StopLineChannel();
                RaiseClipMissing(key);
                return;
            }

            PlayingVoice previous = _line;
            CreateSources();
            PlayingVoice started = new PlayingVoice { Key = key, SpeakerId = speakerId, Length = clip.length, Loader = loader, Clip = clip };
            _line = started;
            Play(_lineSource, clip, volume * SpeakerVolume(speakerId), false);
            if (previous != null) FinishLineVoice(previous);
            if (_line != started) return;
            ScenarioSubscribers.InvokeEach(LineVoiceStarted, subscriber => subscriber(key, speakerId),
                nameof(ScenarioVoicePlayer), "line voice started");
            if (_line == started) SetSpeaking(speakerId, true);
        }

        private async UniTask<AudioClip> LoadClipAsync(IVoiceClipLoader loader, string key, ClipLoad load, bool fastForwardSkipsLoad,
            CancellationToken ct)
        {
            if (loader == null || string.IsNullOrEmpty(key)) return null;
            RunLoaderAsync(loader, key, load, ct).Forget();
            UniTask<AudioClip> waiting = _loadTimeoutSeconds > 0f ? WaitForClipOrTimeoutAsync(load, ct) : load.Result.Task;
            AudioClip clip;
            if (fastForwardSkipsLoad) _waitingLoads.Add(load);
            try
            {
                clip = await waiting.AttachExternalCancellation(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
#pragma warning disable TF5005 // ct is already cancelled here, and the abandoned load still has to be released on the main thread
                await UniTask.SwitchToMainThread();
#pragma warning restore TF5005
                AbandonLoad(load, loader, key);
                throw;
            }
            catch (TimeoutException)
            {
                AbandonLoad(load, loader, key);
                Debug.LogWarning($"[ScenarioVoicePlayer] Voice clip '{key}' didn't load within {_loadTimeoutSeconds} seconds, so the line shows without voice.", this);
                return null;
            }
            finally
            {
                _waitingLoads.Remove(load);
            }

            if (load.WasSkipped)
            {
                AbandonLoad(load, loader, key);
                return null;
            }

            if (!ct.IsCancellationRequested) return clip;
            ReleaseClip(loader, key, clip);
            throw new OperationCanceledException(ct);
        }

        private async UniTask<AudioClip> WaitForClipOrTimeoutAsync(ClipLoad load, CancellationToken ct)
        {
            float unpausedSeconds = 0f;
            float lastTime = Time.realtimeSinceStartup;
            while (load.Result.Task.Status == UniTaskStatus.Pending)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, ct);
                float now = Time.realtimeSinceStartup;
                if (!_isPaused && !AudioListener.pause) unpausedSeconds += now - lastTime;
                lastTime = now;
                if (unpausedSeconds >= _loadTimeoutSeconds && load.Result.Task.Status == UniTaskStatus.Pending) throw new TimeoutException();
            }

            return await load.Result.Task;
        }

        private void AbandonLoad(ClipLoad load, IVoiceClipLoader loader, string key)
        {
            if (Interlocked.Exchange(ref load.State, ClipLoad.Abandoned) == ClipLoad.Finished) ReleaseClip(loader, key, load.Clip);
        }

        private async UniTaskVoid RunLoaderAsync(IVoiceClipLoader loader, string key, ClipLoad load, CancellationToken ct)
        {
            try
            {
                load.Clip = await loader.LoadAsync(key, ct);
            }
            catch (OperationCanceledException)
            {
                load.Clip = null;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
                load.Clip = null;
            }

#pragma warning disable TF5005 // a clip that finished loading after cancellation still has to be released on the main thread
            await UniTask.SwitchToMainThread();
#pragma warning restore TF5005
            if (Interlocked.CompareExchange(ref load.State, ClipLoad.Finished, ClipLoad.Loading) == ClipLoad.Abandoned)
                ReleaseClip(loader, key, load.Clip);
            else load.Result.TrySetResult(load.Clip);
        }

        private void StopLineChannel()
        {
            PlayingVoice stopped = _line;
            if (stopped == null) return;
            _line = null;
            if (_lineSource != null) _lineSource.Stop();
            FinishLineVoice(stopped);
        }

        private void FinishLineVoice(PlayingVoice finished)
        {
            ReleaseClip(finished.Loader, finished.Key, finished.Clip);
            SetSpeaking(finished.SpeakerId, false);
            finished.Finished.TrySetResult();
            ScenarioSubscribers.InvokeEach(LineVoiceFinished, subscriber => subscriber(finished.Key, finished.SpeakerId),
                nameof(ScenarioVoicePlayer), "line voice finished");
        }

        private void StopKeptChannel()
        {
            PlayingVoice stopped = _kept;
            if (stopped == null) return;
            _kept = null;
            if (_keptSource != null) _keptSource.Stop();
            FinishKeptVoice(stopped);
        }

        private void FinishKeptVoice(PlayingVoice finished)
        {
            ReleaseClip(finished.Loader, finished.Key, finished.Clip);
            finished.Finished.TrySetResult();
            ScenarioSubscribers.InvokeEach(KeptVoiceFinished, subscriber => subscriber(finished.Key),
                nameof(ScenarioVoicePlayer), "kept voice finished");
        }

        private void ReleaseClip(IVoiceClipLoader loader, string key, AudioClip clip)
        {
            if (loader == null || clip == null) return;
            try
            {
                loader.Release(key);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
        }

        private void ForgetWantedKeptVoice()
        {
            _keptNeedsStart = false;
            if (_wantedKept == null) return;
            _wantedKept = null;
            RecordKeptVoiceEffect(string.Empty);
        }

        private void RecordKeptVoiceEffect(string data)
        {
            if (_runner != null) _runner.RecordSceneEffect(new CommandVoice(), KeptVoiceEffectKey, data, string.Empty);
        }

        private void Play(AudioSource source, AudioClip clip, float volume, bool loop)
        {
            source.clip = clip;
            source.loop = loop;
            source.volume = Mathf.Clamp01(volume);
            source.Play();
            if (_isPaused) source.Pause();
        }

        private void SetSpeaking(string speakerId, bool speaking)
        {
            ScenarioSubscribers.InvokeEach(SpeakingChanged, subscriber => subscriber(speakerId, speaking),
                nameof(ScenarioVoicePlayer), "speaking changed");
            CharacterStage stage = _runner != null ? _runner.AttachedStage : null;
            if (stage != null) stage.SetSpeaking(speakerId, speaking);
        }

        private void RaiseClipMissing(string key) =>
            ScenarioSubscribers.InvokeEach(ClipMissing, subscriber => subscriber(key), nameof(ScenarioVoicePlayer), "clip missing");

        private float SpeakerVolume(string speakerId) =>
            !string.IsNullOrEmpty(speakerId) && _speakerVolumes.TryGetValue(speakerId, out float volume) ? volume : 1f;

        private void CreateSources()
        {
            if (_lineSource == null) _lineSource = CreateSource();
            if (_keptSource == null) _keptSource = CreateSource();
        }

        private AudioSource CreateSource()
        {
            AudioSource source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.outputAudioMixerGroup = _output;
            return source;
        }
    }
}
