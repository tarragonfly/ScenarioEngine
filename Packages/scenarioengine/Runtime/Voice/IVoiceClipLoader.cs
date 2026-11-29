using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;

namespace ScenarioEngine
{
    public interface IVoiceClipLoader
    {
        UniTask<AudioClip> LoadAsync(string key, CancellationToken ct);

        void Release(string key);
    }
}
