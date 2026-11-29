using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEditor;

using UnityEngine;

using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;
using Random = System.Random;
using Range = NUnit.Framework.RangeAttribute;

namespace ScenarioEngine.Tests
{
    public sealed class ScenarioRunnerRequestSequenceTests
    {
        private const int StepsPerSequence = 40;
        private const int MaxStepsToFinishOpenWaits = 100;

        private static readonly string[] s_rootScenarioIds =
        {
            "SequenceTalk", "SequenceNested", "SequenceChoice", "SequenceSlow",
        };

        private readonly List<Object> _created = new List<Object>();
        private readonly List<string> _stepsTaken = new List<string>();
        private readonly List<string> _rulesBrokenInsideCommands = new List<string>();
        private readonly List<RunRequest> _runRequests = new List<RunRequest>();
        private readonly List<Task<ScenarioRunResult>> _stopRequests = new List<Task<ScenarioRunResult>>();
        private readonly List<ScenarioRunResult> _runCompletedResults = new List<ScenarioRunResult>();
        private readonly List<SequencerState> _savedStates = new List<SequencerState>();
        private ScenarioRunner _runner;
        private ScenarioDatabase _database;
        private Random _random;
        private RunRequest _lastUninterruptedRunRequest;
        private string _scenarioIdToPlayOnRunEnd;
        private UniTaskCompletionSource _openDialogueLine;
        private UniTaskCompletionSource<int> _openChoiceMenu;
        private UniTaskCompletionSource _slowCommandWait;
        private UniTaskCompletionSource _unfinishedCancelCleanup;
        private int _scenarioStarts;
        private int _scenarioEnds;

        private sealed class RunRequest
        {
            public string Description;
            public Task<ScenarioRunResult> Completion;
            public CancellationTokenSource CallerCancellation;
            public bool InterruptedBeforeFinishing;
        }

        [SetUp]
        public void SetUp()
        {
            GameObject runnerObject = new GameObject("Scenario Runner");
            _created.Add(runnerObject);
            _runner = runnerObject.AddComponent<ScenarioRunner>();
            _database = ScriptableObject.CreateInstance<ScenarioDatabase>();
            _created.Add(_database);
            _database.InferredVariables.Add(new InferredVariable { Key = "SequenceRoll", Type = VariableType.Int });
            _database.InferredVariables.Add(new InferredVariable { Key = "SequenceTalked", Type = VariableType.Bool });
            _database.InferredVariables.Add(new InferredVariable { Key = "SequencePicked", Type = VariableType.Bool });
            _runner.Database = _database;
            AddNarrator();
            AddScenarios();
            _runner.OnDialogueRequested = (_, _, _, ct) => ShowDialogueLineAsync(ct);
            _runner.OnChoiceRequested = (_, ct) => ShowChoiceMenuAsync(ct);
            _runner.OnRunCompleted += _runCompletedResults.Add;
            _runner.OnScenarioStart += _ => _scenarioStarts++;
            _runner.OnScenarioEnd += _ => _scenarioEnds++;
            _runner.OnScenarioRunEnd += PlayScenarioOnRunEnd;
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            foreach (RunRequest request in _runRequests)
            {
                request.CallerCancellation?.Dispose();
            }

            _created.Clear();
            _stepsTaken.Clear();
            _rulesBrokenInsideCommands.Clear();
            _runRequests.Clear();
            _stopRequests.Clear();
            _runCompletedResults.Clear();
            _savedStates.Clear();
            _lastUninterruptedRunRequest = null;
            _scenarioIdToPlayOnRunEnd = null;
            _openDialogueLine = null;
            _openChoiceMenu = null;
            _slowCommandWait = null;
            _unfinishedCancelCleanup = null;
            _scenarioStarts = 0;
            _scenarioEnds = 0;
        }

        [Test]
        public void RandomRequestSequence_BreaksNoRule([Range(1, 200)] int seed)
        {
            _random = new Random(seed);
            Action[] steps =
            {
                Play, Play, Play, PlayWithCallerCancellation,
                AdvanceOpenWait, AdvanceOpenWait, AdvanceOpenWait,
                FinishCancelCleanup, FinishCancelCleanup,
                Stop, StopAndKeepResult,
                Restore, Restore,
                FastForward, StopFastForward,
                CancelCallerToken, PlayWhenRunEnds,
            };

            for (int stepIndex = 0; stepIndex < StepsPerSequence; stepIndex++)
            {
                Action step = steps[_random.Next(steps.Length)];
                _stepsTaken.Add(step.Method.Name);
                step();
                AssertRulesThatHoldBetweenSteps();
            }

            FinishEveryOpenWait();
            AssertRulesThatHoldBetweenSteps();
            AssertRule(!_runner.IsRunning, "The runner goes idle once every wait has finished.");
            AssertRule(_lastUninterruptedRunRequest == null ||
                       _lastUninterruptedRunRequest.Completion.Result.Status == ScenarioRunStatus.Completed,
                "The last request that nothing interrupted reports Completed.");
        }

        [Test]
        public void PlayFromRunEndWhileStopping_NewRunCanBeSavedAtItsFirstLine()
        {
            StartPlay("SequenceTalk", CancellationToken.None);
            _scenarioIdToPlayOnRunEnd = "SequenceChoice";

            _runner.StopScenario();

            Assert.That(_lastUninterruptedRunRequest.Description, Is.EqualTo("Play SequenceChoice"));
            Assert.That(_openDialogueLine, Is.Not.Null);
            Assert.That(CaptureState().Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
        }

        private void Play()
        {
            MarkUnfinishedRequestsInterrupted();
            StartPlay(RandomRootScenarioId(), CancellationToken.None);
        }

        private void PlayWithCallerCancellation()
        {
            MarkUnfinishedRequestsInterrupted();
            CancellationTokenSource callerCancellation = new CancellationTokenSource();
            RunRequest request = StartPlay(RandomRootScenarioId(), callerCancellation.Token);
            request.CallerCancellation = callerCancellation;
        }

        private void PlayWhenRunEnds()
        {
            _scenarioIdToPlayOnRunEnd = RandomRootScenarioId();
            _stepsTaken.Add($"at run end: {_scenarioIdToPlayOnRunEnd}");
        }

        private void PlayScenarioOnRunEnd()
        {
            if (_scenarioIdToPlayOnRunEnd == null) return;
            string scenarioId = _scenarioIdToPlayOnRunEnd;
            _scenarioIdToPlayOnRunEnd = null;
            StartPlay(scenarioId, CancellationToken.None);
        }

        private RunRequest StartPlay(string scenarioId, CancellationToken callerToken)
        {
            _stepsTaken.Add($"plays {scenarioId}");
            RunRequest request = new RunRequest { Description = $"Play {scenarioId}" };
            _runRequests.Add(request);
            _lastUninterruptedRunRequest = request;
            request.Completion = _runner.PlayScenarioAsync(_database.SoScenarios[scenarioId], null, callerToken).AsTask();
            return request;
        }

        private void Restore()
        {
            if (_savedStates.Count == 0) return;
            int savedStateIndex = _random.Next(_savedStates.Count);
            SequencerState saved = _savedStates[savedStateIndex];
            _stepsTaken.Add($"restores {DescribeCallStack(saved)}");
            MarkUnfinishedRequestsInterrupted();
            RunRequest request = new RunRequest { Description = $"Restore {DescribeCallStack(saved)}" };
            _runRequests.Add(request);
            _lastUninterruptedRunRequest = request;
            request.Completion = _runner.RestoreStateAsync(saved).AsTask();
            if (request.Completion.IsCompleted)
            {
                AssertRule(request.Completion.Result.Status != ScenarioRunStatus.Completed,
                    "A restored run waits at its saved line or choice.");
                return;
            }

            if (_unfinishedCancelCleanup != null) return;
            AssertRunnerWaitsWhereItWasSaved(saved);
        }

        private void Stop()
        {
            MarkUnfinishedRequestsInterrupted();
            _lastUninterruptedRunRequest = null;
            _runner.StopScenario();
        }

        private void StopAndKeepResult()
        {
            MarkUnfinishedRequestsInterrupted();
            _lastUninterruptedRunRequest = null;
            _stopRequests.Add(_runner.StopScenarioAsync().AsTask());
        }

        private void CancelCallerToken()
        {
            List<RunRequest> cancellable = _runRequests
                .Where(request => request.CallerCancellation != null && !request.CallerCancellation.IsCancellationRequested)
                .ToList();
            if (cancellable.Count == 0) return;
            RunRequest cancelled = cancellable[_random.Next(cancellable.Count)];
            _stepsTaken.Add($"cancels '{cancelled.Description}'");
            if (!cancelled.Completion.IsCompleted)
            {
                cancelled.InterruptedBeforeFinishing = true;
                if (_lastUninterruptedRunRequest == cancelled) _lastUninterruptedRunRequest = null;
            }

            cancelled.CallerCancellation.Cancel();
        }

        private void FastForward()
        {
            _runner.TriggerFastForward();
            AdvanceOpenWait();
        }

        private void StopFastForward()
        {
            _runner.StopFastForward();
        }

        private void AdvanceOpenWait()
        {
            if (_openDialogueLine != null)
            {
                UniTaskCompletionSource line = _openDialogueLine;
                _openDialogueLine = null;
                line.TrySetResult();
            }
            else if (_openChoiceMenu != null)
            {
                UniTaskCompletionSource<int> menu = _openChoiceMenu;
                _openChoiceMenu = null;
                menu.TrySetResult(0);
            }
            else if (_slowCommandWait != null)
            {
                UniTaskCompletionSource slowCommand = _slowCommandWait;
                _slowCommandWait = null;
                slowCommand.TrySetResult();
            }
        }

        private void FinishCancelCleanup()
        {
            if (_unfinishedCancelCleanup == null) return;
            UniTaskCompletionSource cleanup = _unfinishedCancelCleanup;
            _unfinishedCancelCleanup = null;
            cleanup.TrySetResult();
        }

        private void FinishEveryOpenWait()
        {
            _stepsTaken.Add("finishes every open wait");
            _scenarioIdToPlayOnRunEnd = null;
            for (int step = 0; step < MaxStepsToFinishOpenWaits && _runner.IsRunning; step++)
            {
                FinishCancelCleanup();
                AdvanceOpenWait();
            }
        }

        private void MarkUnfinishedRequestsInterrupted()
        {
            foreach (RunRequest request in _runRequests)
            {
                if (!request.Completion.IsCompleted) request.InterruptedBeforeFinishing = true;
            }
        }

        private string RandomRootScenarioId()
        {
            return s_rootScenarioIds[_random.Next(s_rootScenarioIds.Length)];
        }

        private async UniTask ShowDialogueLineAsync(CancellationToken ct)
        {
            if (_runner.IsFastForwarding) return;
            UniTaskCompletionSource line = new UniTaskCompletionSource();
            _openDialogueLine = line;
            try
            {
                await line.Task.AttachExternalCancellation(ct);
            }
            finally
            {
                if (_openDialogueLine == line) _openDialogueLine = null;
            }
        }

        private async UniTask<int> ShowChoiceMenuAsync(CancellationToken ct)
        {
            UniTaskCompletionSource<int> menu = new UniTaskCompletionSource<int>();
            _openChoiceMenu = menu;
            try
            {
                return await menu.Task.AttachExternalCancellation(ct);
            }
            finally
            {
                if (_openChoiceMenu == menu) _openChoiceMenu = null;
            }
        }

        private UniTask WaitForSlowCommandAsync(ScenarioRunner runner, CancellationToken ct)
        {
            _slowCommandWait = new UniTaskCompletionSource();
            return _slowCommandWait.Task.AttachExternalCancellation(ct);
        }

        private UniTask StartCancelCleanupAsync()
        {
            _slowCommandWait = null;
            _unfinishedCancelCleanup = new UniTaskCompletionSource();
            return _unfinishedCancelCleanup.Task;
        }

        private UniTask RecordRulesBrokenAtCommandStartAsync(ScenarioRunner runner, CancellationToken ct)
        {
            if (ct.IsCancellationRequested)
                _rulesBrokenInsideCommands.Add("A command started after its run was cancelled.");
            if (CaptureState().Status == ScenarioCaptureStatus.Captured)
                _rulesBrokenInsideCommands.Add("State was captured while a command other than dialogue or choice was running.");
            return UniTask.CompletedTask;
        }

        private ScenarioStateCaptureResult CaptureState()
        {
            return _runner.CaptureStateAsync().GetAwaiter().GetResult();
        }

        private bool HasOpenWait()
        {
            return _openDialogueLine != null || _openChoiceMenu != null || _slowCommandWait != null ||
                   _unfinishedCancelCleanup != null;
        }

        private void AssertRulesThatHoldBetweenSteps()
        {
            AssertRule(_rulesBrokenInsideCommands.Count == 0, string.Join(" ", _rulesBrokenInsideCommands));
            bool isRunning = _runner.IsRunning;
            bool hasOpenWait = HasOpenWait();
            AssertRule(!isRunning || hasOpenWait,
                "A running scenario waits for dialogue, a choice, the slow command or cancellation cleanup.");
            AssertRule(isRunning || !hasOpenWait, "An idle runner has cancelled every wait.");
            AssertRule(isRunning || _scenarioStarts == _scenarioEnds,
                "Every OnScenarioStart has its OnScenarioEnd once the runner is idle.");
            AssertRule(isRunning || _stopRequests.All(stop => stop.IsCompleted),
                "Every StopScenarioAsync task has finished once the runner is idle.");
            AssertRunRequestRules(isRunning);
            CaptureStateAtOpenLineOrChoice();
        }

        private void AssertRunRequestRules(bool isRunning)
        {
            int finishedRequests = 0;
            foreach (RunRequest request in _runRequests)
            {
                if (!request.Completion.IsCompleted)
                {
                    AssertRule(isRunning, $"'{request.Description}' has finished once the runner is idle.");
                    continue;
                }

                finishedRequests++;
                AssertRule(request.Completion.Status == TaskStatus.RanToCompletion,
                    $"'{request.Description}' returns a result instead of throwing.");
                ScenarioRunResult result = request.Completion.Result;
                AssertRule(_runCompletedResults.Contains(result), $"OnRunCompleted reported '{request.Description}'.");
                AssertRule(result.Status is ScenarioRunStatus.Completed or ScenarioRunStatus.Replaced or ScenarioRunStatus.Cancelled,
                    $"'{request.Description}' finished as {result.Status}: {result.Message}");
                AssertRule(!request.InterruptedBeforeFinishing || result.Status != ScenarioRunStatus.Completed,
                    $"'{request.Description}' was interrupted by a later request and still reported Completed.");
            }

            AssertRule(finishedRequests == _runCompletedResults.Count,
                "OnRunCompleted fired exactly once for each finished Play and Restore request.");
        }

        private void CaptureStateAtOpenLineOrChoice()
        {
            if (_openDialogueLine == null && _openChoiceMenu == null) return;
            ScenarioStateCaptureResult capture = CaptureState();
            AssertRule(capture.Status == ScenarioCaptureStatus.Captured,
                $"State can be captured while a line or choice is open, but capture said: {capture.Message}");
            _savedStates.Add(capture.State);
        }

        private void AssertRunnerWaitsWhereItWasSaved(SequencerState saved)
        {
            ScenarioStateCaptureResult capture = CaptureState();
            AssertRule(capture.Status == ScenarioCaptureStatus.Captured,
                $"A restored run can be saved again at once, but capture said: {capture.Message}");
            SequencerState restored = capture.State;
            AssertRule(DescribeCallStack(restored) == DescribeCallStack(saved),
                $"Restore returns to the saved call stack {DescribeCallStack(saved)}, not {DescribeCallStack(restored)}.");
            AssertRule(restored.BlackboardJson == saved.BlackboardJson,
                $"Restore returns the saved blackboard {saved.BlackboardJson}, not {restored.BlackboardJson}.");
            AssertRule(restored.RandomState == saved.RandomState, "Restore returns the saved random() state.");
            AssertRule(restored.DecisionHistory.Count == saved.DecisionHistory.Count,
                "Restore returns the saved number of decisions.");
            AssertRule(restored.CommandPhase == saved.CommandPhase, "Restore returns to the saved command phase.");
        }

        private void AssertRule(bool holds, string rule)
        {
            if (holds) return;
            Assert.Fail($"{rule}\nSteps taken: {string.Join(", ", _stepsTaken)}");
        }

        private static string DescribeCallStack(SequencerState state)
        {
            return string.Join(" > ", state.CallStack.Select(frame =>
                $"{frame.ScenarioId}[{frame.CommandIndex}]#{frame.InvocationOrdinal}"));
        }

        private void AddScenarios()
        {
            NewScenarioInDatabase("SequenceTalk",
                Set("SequenceRoll = random(1, 1000)"),
                Dialogue("Talk one"),
                CommandThatRecordsBrokenRules(),
                Set("SequenceTalked = true"),
                Dialogue("Talk two"));
            NewScenarioInDatabase("SequenceChild", Dialogue("Child"), CommandThatRecordsBrokenRules());
            NewScenarioInDatabase("SequenceNested",
                new CommandNestScenario { TargetScenarioId = "SequenceChild" },
                new CommandNestScenario { TargetScenarioId = "SequenceChild" },
                Dialogue("After both children"));
            NewScenarioInDatabase("SequenceChosen", Dialogue("Chosen"));
            NewScenarioInDatabase("SequenceChoice", Dialogue("Before the choice"), ChoiceLeadingTo("SequenceChosen"));
            NewScenarioInDatabase("SequenceSlow",
                new CallbackCommand(WaitForSlowCommandAsync, StartCancelCleanupAsync),
                Dialogue("After the slow command"));
        }

        private CallbackCommand CommandThatRecordsBrokenRules()
        {
            return new CallbackCommand(RecordRulesBrokenAtCommandStartAsync);
        }

        private static CommandTextDialogue Dialogue(string line)
        {
            return new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = line };
        }

        private static CommandChoice ChoiceLeadingTo(string targetScenarioId)
        {
            return new CommandChoice
            {
                Choices = new List<ChoiceEntry>
                {
                    new ChoiceEntry
                    {
                        ChoiceId = "SequencePick",
                        Label = "Pick",
                        TargetType = ScenarioTargetType.SoScenario,
                        SoScenarioId = targetScenarioId,
                        Assignments = Set("SequencePicked = true").Assignments,
                    },
                },
            };
        }

        private static CommandSetVariable Set(string assignments)
        {
            Assert.That(ScenarioTextParser.TryParseAssignments(assignments, out List<VariableAssignment> parsed, out string error),
                Is.True, error);
            return new CommandSetVariable { Assignments = parsed };
        }

        private void NewScenarioInDatabase(string id, params CommandBase[] commands)
        {
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            _created.Add(scenario);
            scenario.ScenarioId = id;
            scenario.Commands.AddRange(commands);
            _database.SoScenarios.Add(id, scenario);
        }

        private void AddNarrator()
        {
            _database.Characters = TestCharacterCasts.With(new CharacterRecord("NAR", "NAR"));
            _created.Add(_database.Characters);
            _runner.SetCommandPreparer(new EmptyCommandPreparer());
        }
    }
}