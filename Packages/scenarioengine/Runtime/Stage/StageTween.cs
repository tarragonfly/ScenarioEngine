using System;

using UnityEngine;

namespace ScenarioEngine
{
    internal sealed class StageTween
    {
        private readonly float _seconds;
        private readonly Func<float, float> _ease;
        private readonly Func<float, bool> _tryApplyProgress;
        private readonly Action _onEnded;
        private float _elapsedSeconds;

        public StageTween(float seconds, Func<float, float> ease, Func<float, bool> tryApplyProgress, Action onEnded = null)
        {
            _seconds = seconds;
            _ease = ease;
            _tryApplyProgress = tryApplyProgress;
            _onEnded = onEnded;
        }

        public bool IsAlive { get; private set; } = true;

        public void Advance(float deltaSeconds)
        {
            if (!IsAlive) return;

            _elapsedSeconds += deltaSeconds;
            if (_elapsedSeconds >= _seconds)
            {
                Complete();
                return;
            }

            if (TryApply(_ease(_elapsedSeconds / _seconds))) return;

            IsAlive = false;
            InvokeOnEnded();
        }

        public void Complete()
        {
            if (!IsAlive) return;

            IsAlive = false;
            TryApply(1f);
            InvokeOnEnded();
        }

        public static float EaseOutQuad(float progress) => 1f - (1f - progress) * (1f - progress);

        public static float EaseInOutSine(float progress) => (1f - Mathf.Cos(Mathf.PI * progress)) / 2f;

        private bool TryApply(float progress)
        {
            try
            {
                return _tryApplyProgress(progress);
            }
            catch (Exception exception)
            {
                Debug.LogError($"[StageTween] A stage transition ended early because applying it threw: {exception}");
                return false;
            }
        }

        private void InvokeOnEnded()
        {
            try
            {
                _onEnded?.Invoke();
            }
            catch (Exception exception)
            {
                Debug.LogError($"[StageTween] The step after a stage transition threw: {exception}");
            }
        }
    }
}