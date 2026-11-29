using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Testing
{
    public sealed class RecordingVoiceClipLoader : IVoiceClipLoader
    {
        private readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>(ScenarioVoiceKeys.KeyComparer);

        public readonly List<string> LoadedKeys = new List<string>();
        public readonly List<string> ReleasedKeys = new List<string>();
        public readonly List<AudioClip> CreatedClips = new List<AudioClip>();
        public UniTaskCompletionSource LoadGate;
        public bool ThrowsOnRelease;
        public bool CompletesOnWorkerThread;

        public AudioClip Add(string key, float seconds = 0.05f)
        {
            const int Frequency = 8000;
            AudioClip clip = AudioClip.Create(key, Mathf.Max(1, Mathf.RoundToInt(seconds * Frequency)), 1, Frequency, false);
            _clips[key] = clip;
            CreatedClips.Add(clip);
            return clip;
        }

        public async UniTask<AudioClip> LoadAsync(string key, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            LoadedKeys.Add(key);
            if (LoadGate != null) await LoadGate.Task;
            AudioClip clip = _clips.TryGetValue(key, out AudioClip found) ? found : null;
            if (CompletesOnWorkerThread) await UniTask.SwitchToThreadPool();
            return clip;
        }

        public void Release(string key)
        {
            ReleasedKeys.Add(key);
            if (ThrowsOnRelease) throw new InvalidOperationException($"The recording loader was told to throw while releasing '{key}'.");
        }

        public void DestroyClips()
        {
            foreach (AudioClip clip in CreatedClips)
                if (clip != null) Object.DestroyImmediate(clip);
            CreatedClips.Clear();
        }
    }
}
