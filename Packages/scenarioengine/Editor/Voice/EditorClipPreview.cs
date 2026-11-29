using System;
using System.Reflection;

using UnityEditor;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    internal static class EditorClipPreview
    {
        public const string UnavailableMessage = "Clip preview isn't available in this Unity version";

        private static readonly MethodInfo PlayMethod;
        private static readonly MethodInfo StopAllMethod;

        static EditorClipPreview()
        {
            Type audioUtil = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
            if (audioUtil == null) return;
            PlayMethod = audioUtil.GetMethod("PlayPreviewClip", BindingFlags.Static | BindingFlags.Public, null,
                new[] { typeof(AudioClip), typeof(int), typeof(bool) }, null);
            StopAllMethod = audioUtil.GetMethod("StopAllPreviewClips", BindingFlags.Static | BindingFlags.Public);
        }

        public static bool IsAvailable => PlayMethod != null && StopAllMethod != null;

        public static bool Play(AudioClip clip)
        {
            if (!IsAvailable || clip == null) return false;
            try
            {
                StopAllMethod.Invoke(null, null);
                PlayMethod.Invoke(null, new object[] { clip, 0, false });
                return true;
            }
            catch (Exception exception) when (exception is TargetInvocationException or ArgumentException or MemberAccessException)
            {
                Debug.LogWarning($"[VoiceOver] {UnavailableMessage}: {exception.Message}");
                return false;
            }
        }

        public static void Stop()
        {
            if (!IsAvailable) return;
            try
            {
                StopAllMethod.Invoke(null, null);
            }
            catch (Exception exception) when (exception is TargetInvocationException or ArgumentException or MemberAccessException)
            {
                Debug.LogWarning($"[VoiceOver] {UnavailableMessage}: {exception.Message}");
            }
        }
    }
}
