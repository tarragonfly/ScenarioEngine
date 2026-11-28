using System;
using System.Collections.Generic;

using UnityEditor;

using UnityEngine;
using UnityEngine.SceneManagement;

namespace ScenarioEngine.Editor
{
    /// <summary>Editor-only bridge that retains the live runner trace for editor previews.</summary>
    [InitializeOnLoad]
    public static class ScenarioRuntimeTraceBridge
    {
        private const int MaxEvents = 1000;

        private static readonly List<ScenarioTraceEvent> s_events = new List<ScenarioTraceEvent>();
        private static ScenarioRunner s_runner;
        private static string s_runId;
        private static int s_traceSequence;

        public static IReadOnlyList<ScenarioTraceEvent> Events => s_events;
        public static ScenarioRunner Runner => s_runner;
        public static ScenarioPreviewChoice PendingChoice { get; private set; }
        public static event Action Changed;

        static ScenarioRuntimeTraceBridge()
        {
            EditorApplication.update += Update;
            EditorApplication.playModeStateChanged += HandlePlayModeStateChanged;
        }

        private static void Update()
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }

            ScenarioRunner runner = s_runner;
            if (runner == null) return;
            for (int eventIndex = s_events.Count; eventIndex < runner.TraceHistory.Count; eventIndex++)
                RecordTrace(runner.TraceHistory[eventIndex]);
        }

        public static void RegisterPreviewRunner(ScenarioRunner runner)
        {
            s_events.Clear();
            PendingChoice = null;
            s_runId = Guid.NewGuid().ToString("N");
            s_traceSequence = 0;
            Unsubscribe();
            if (runner != null) Subscribe(runner);
            Changed?.Invoke();
        }

        public static void ClearPreviewRunner(ScenarioRunner runner = null)
        {
            if (runner != null && runner != s_runner) return;
            Unsubscribe();
            Changed?.Invoke();
        }

        private static void Subscribe(ScenarioRunner runner)
        {
            if (runner == s_runner) return;
            Unsubscribe();
            if (runner == null) return;
            s_runner = runner;
            s_runner.OnTrace += RecordTrace;
            s_runner.OnRunCompleted += HandleRunCompleted;
            // Setup can block in Start before the EnteredPlayMode callback attaches us.
            PendingChoice = runner.PendingPreviewChoice;
            for (int eventIndex = 0; eventIndex < runner.TraceHistory.Count; eventIndex++)
                RecordTrace(runner.TraceHistory[eventIndex]);
            Changed?.Invoke();
        }

        private static void HandlePlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                ScenarioPreviewHost host = ScenarioPreviewLifecycle.FindPreviewHost(SceneManager.GetSceneByName(ScenarioPreviewLifecycle.PreviewSceneName));
                if (host != null) RegisterPreviewRunner(host.Runner);
            }
            else if (state == PlayModeStateChange.ExitingEditMode)
            {
                s_events.Clear();
                s_runId = null;
                s_traceSequence = 0;
                Changed?.Invoke();
            }
            else if (state == PlayModeStateChange.ExitingPlayMode)
            {
                Unsubscribe();
                Changed?.Invoke();
            }
        }

        internal static void RecordTrace(ScenarioTraceEvent traceEvent)
        {
            if (traceEvent == null) return;
            if (s_runId == null) s_runId = Guid.NewGuid().ToString("N");
            traceEvent.RunId = s_runId;
            traceEvent.Sequence = s_traceSequence++;
            s_events.Add(traceEvent);
            if (s_events.Count > MaxEvents) s_events.RemoveAt(0);
            Changed?.Invoke();
        }

        private static void HandleRunCompleted(ScenarioRunResult result)
        {
            PendingChoice = s_runner == null ? null : s_runner.PendingPreviewChoice;
            Changed?.Invoke();
        }

        private static void Unsubscribe()
        {
            if (s_runner != null)
            {
                s_runner.OnTrace -= RecordTrace;
                s_runner.OnRunCompleted -= HandleRunCompleted;
            }
            s_runner = null;
            s_runId = null;
        }
    }
}