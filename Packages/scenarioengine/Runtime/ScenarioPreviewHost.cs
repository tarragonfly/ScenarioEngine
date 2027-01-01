using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine
{
    /// <summary>
    /// Self-contained Play Mode preview host. It supplies simple UI Toolkit dialogue
    /// and choice callbacks so designer previews do not require gameplay-scene wiring.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class ScenarioPreviewHost : MonoBehaviour
    {
        [SerializeField] private ScenarioRunner _runner;
        [SerializeField] private string _scenarioId;
        [SerializeField] private int _startCommandIndex;
        [SerializeField] private string _sourceRevisionHash;
        [SerializeField] private string _previewMode = "Logic Preview";
        [SerializeField] private bool _hasWorkingScenario;
        [SerializeReference] private List<CommandBase> _workingCommands = new List<CommandBase>();
        [SerializeField] private List<InferredVariable> _workingInferredVariables = new List<InferredVariable>();
        [NonSerialized] private IScenario _initialScenario;
        [SerializeReference] private List<ScenarioVariableOverride> _overrides = new List<ScenarioVariableOverride>();
        [SerializeField] private ScenarioPreviewStartMode _startMode;
        [SerializeField] private List<ScenarioPreviewDecision> _decisions = new List<ScenarioPreviewDecision>();
        [SerializeField] private uint _randomSeed = ScenarioRunOptions.DefaultPreviewRandomSeed;
        [SerializeField] private List<string> _dependencyIds = new List<string>();
        [SerializeField] private List<string> _dependencyHashes = new List<string>();
        [SerializeField] private string _presetHash;

        private UIDocument _document;
        private Label _speaker;
        private Label _line;
        private VisualElement _choices;
        private Button _advance;
        private Label _status;
        private UniTaskCompletionSource _advanceRequest;
        private UniTaskCompletionSource<int> _choiceRequest;
        private UniTaskCompletionSource<string> _textInputRequest;

        public ScenarioRunner Runner => _runner;

        public void Configure(ScenarioRunner runner, string scenarioId, int startCommandIndex,
            List<ScenarioVariableOverride> overrides)
        {
            _runner = runner;
            _scenarioId = scenarioId;
            _startCommandIndex = startCommandIndex;
            _overrides = overrides ?? new List<ScenarioVariableOverride>();
        }

        public void ConfigureRevision(string revisionHash, string previewMode)
        {
            _sourceRevisionHash = revisionHash;
            _previewMode = string.IsNullOrWhiteSpace(previewMode) ? "Logic Preview" : previewMode;
        }

        /// <param name="inferredVariables">Variable types inferred with the unsaved edits, used instead of the database's.</param>
        public void ConfigureScenario(IScenario scenario, List<InferredVariable> inferredVariables)
        {
            _hasWorkingScenario = scenario != null;
            _workingCommands = scenario?.Commands == null
                ? new List<CommandBase>()
                : new List<CommandBase>(scenario.Commands);
            _workingInferredVariables = inferredVariables ?? new List<InferredVariable>();
        }

        /// <param name="randomSeed">random() seed, so replaying the same setup rolls the same numbers.</param>
        public void ConfigureSetup(ScenarioPreviewStartMode startMode, List<ScenarioPreviewDecision> decisions, uint randomSeed)
        {
            _startMode = startMode;
            _decisions = decisions ?? new List<ScenarioPreviewDecision>();
            _randomSeed = randomSeed;
        }

        public void ConfigureDependencies(List<string> ids, List<string> hashes, string presetHash)
        {
            _dependencyIds = ids;
            _dependencyHashes = hashes;
            _presetHash = presetHash;
        }

        private void Awake()
        {
            _document = GetComponent<UIDocument>();
            if (_hasWorkingScenario) _initialScenario = new TextScenario(_scenarioId, _workingCommands);
            BuildUi();
        }

        private void Start()
        {
            RunPreviewAsync().Forget();
        }

        private async UniTaskVoid RunPreviewAsync()
        {
            string error = "ScenarioRunner is unavailable.";
            IScenario scenario = _initialScenario;
            if (scenario == null && _runner != null && _runner.Database != null)
                scenario = _runner.Database.GetScenario(_scenarioId);
            if (_hasWorkingScenario && _runner != null) _runner.UsePreviewInferredVariables(_workingInferredVariables);
            bool isValid = _runner != null && ScenarioPreviewValidator.TryValidateScenario(_runner.DefaultPreset,
                scenario, _startCommandIndex, _overrides, out error, _runner.GetVariableType);
            if (!isValid)
            {
                SetStatus($"Preview setup failed: {error}");
                Debug.LogError($"[ScenarioPreview] {error}", this);
                return;
            }

            if (!CheckPreviewIsCurrent()) return;

            _runner.FindTranslatedText = null;
            _runner.OnDialogueRequested = ShowDialogueAsync;
            _runner.OnChoiceRequested = ShowChoicesAsync;
            _runner.OnTextInputRequested = ShowTextInputAsync;
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(_startCommandIndex);
            options.PreviewStartMode = _startMode;
            options.SourceRevisionHash = _sourceRevisionHash;
            options.PreviewDecisions.AddRange(_decisions);
            options.VariableOverrides.AddRange(_overrides);
            options.RandomSeed = _randomSeed;
            options.AllowMissingCharacterStage = true;
            SetStatus(DescribePreviewStart());
            CancellationToken hostDestroyed = destroyCancellationToken;
            ScenarioRunResult result = await _runner.PlayScenarioAsync(scenario, options, hostDestroyed);
            if (hostDestroyed.IsCancellationRequested) return;
            SetStatus(DescribePreviewResult(result));
        }

        /// <summary>
        /// Rejects a preview whose source, preset or linked scenarios changed after the editor
        /// validated it. Shows the reason in the status line and returns false when stale.
        /// </summary>
        private bool CheckPreviewIsCurrent()
        {
            string currentRevision = _initialScenario == null ? _runner.Database.GetContentHash(_scenarioId) : _sourceRevisionHash;
            if (string.IsNullOrEmpty(_sourceRevisionHash) ||
                !string.Equals(_sourceRevisionHash, currentRevision, StringComparison.Ordinal))
            {
                Debug.LogError("[ScenarioPreview] Preview request is stale; source content changed after validation.", this);
                return RejectPreview("source revision changed.");
            }
            if (_dependencyIds.Count != _dependencyHashes.Count ||
                _presetHash != ScenarioContentHash.CalculateForPreset(_runner.DefaultPreset))
                return RejectPreview("preset changed.");
            for (int index = 0; index < _dependencyIds.Count; index++)
            {
                if (_runner.Database.GetContentHash(_dependencyIds[index]) != _dependencyHashes[index])
                    return RejectPreview($"linked scenario '{_dependencyIds[index]}' changed.");
            }
            return true;
        }

        private bool RejectPreview(string reason)
        {
            SetStatus($"Preview rejected: {reason} Start a new preview.");
            return false;
        }

        private string DescribePreviewStart()
        {
            return $"{_previewMode} | {_scenarioId} | revision {ShortHash(_sourceRevisionHash)} | " +
                   $"{(_hasWorkingScenario ? "Unsaved Buffer" : "Saved Scenario")} | command {_startCommandIndex + 1}. " +
                   (_startMode == ScenarioPreviewStartMode.ReplaySetupToSelection
                       ? "Replay Setup To Selection: state and flow only; declared effects skipped."
                       : "Start Clean At Selection: earlier commands did not run.");
        }

        private static string DescribePreviewResult(ScenarioRunResult result)
        {
            if (result?.Status == ScenarioRunStatus.PreviewSetupBlocked)
                return $"Setup Blocked: {result.Message} Stop Play Mode, resolve Preview Setup Decisions, then retry or Start Clean.";
            if (result == null || result.Status == ScenarioRunStatus.Failed)
                return $"Preview Failed: {result?.Message ?? "No run result was returned."}";
            if (result.Status == ScenarioRunStatus.Cancelled || result.Status == ScenarioRunStatus.Replaced)
                return $"Preview {result.Status}.";
            return "Preview Complete.";
        }

        private async UniTask ShowDialogueAsync(ScenarioDialogueRequest request, CancellationToken ct)
        {
            _speaker.text = request.SpeakerName ?? string.Empty;
            _line.text = request.Line ?? string.Empty;
            _choices.Clear();
            _advance.style.display = DisplayStyle.Flex;
            _advanceRequest = new UniTaskCompletionSource();
            using (ct.Register(() => _advanceRequest.TrySetCanceled(ct)))
            {
                await _advanceRequest.Task;
            }
        }

        private async UniTask<int> ShowChoicesAsync(List<ResolvedChoice> choices, CancellationToken ct)
        {
            _advance.style.display = DisplayStyle.None;
            _choices.Clear();
            _choiceRequest = new UniTaskCompletionSource<int>();
            for (int choiceIndex = 0; choiceIndex < choices.Count; choiceIndex++)
            {
                ResolvedChoice choice = choices[choiceIndex];
                int capturedIndex = choiceIndex;
                Button button = new Button(() => _choiceRequest.TrySetResult(capturedIndex))
                {
                    text = choice.Label,
                    tooltip = choice.UnavailableReason,
                };
                button.SetEnabled(choice.IsEnabled);
                _choices.Add(button);
            }

            using (ct.Register(() => _choiceRequest.TrySetCanceled(ct)))
            {
                return await _choiceRequest.Task;
            }
        }

        private async UniTask<string> ShowTextInputAsync(string defaultText, CancellationToken ct)
        {
            _advance.style.display = DisplayStyle.None;
            _choices.Clear();
            _textInputRequest = new UniTaskCompletionSource<string>();
            TextField field = new TextField { value = defaultText };
            _choices.Add(field);
            _choices.Add(new Button(() => _textInputRequest.TrySetResult(field.value)) { text = "OK" });
            using (ct.Register(() => _textInputRequest.TrySetCanceled(ct)))
            {
                string typedText = await _textInputRequest.Task;
                _choices.Clear();
                return typedText;
            }
        }

        private void OnDestroy()
        {
            _advanceRequest?.TrySetCanceled();
            _choiceRequest?.TrySetCanceled();
            _textInputRequest?.TrySetCanceled();
            if (_runner == null) return;
            _runner.OnDialogueRequested = null;
            _runner.OnChoiceRequested = null;
            _runner.OnTextInputRequested = null;
            _runner.StopScenario();
        }

        private static string ShortHash(string value)
        {
            return string.IsNullOrEmpty(value) ? "unknown" : value.Substring(0, Math.Min(12, value.Length));
        }

        private void BuildUi()
        {
            VisualElement root = _document.rootVisualElement;
            root.style.flexGrow = 1f;
            root.style.justifyContent = Justify.FlexEnd;
            root.style.paddingLeft = 24f;
            root.style.paddingRight = 24f;
            root.style.paddingBottom = 24f;
            VisualElement panel = new VisualElement();
            panel.style.backgroundColor = new Color(0.04f, 0.06f, 0.08f, 0.95f);
            panel.style.paddingLeft = 18f;
            panel.style.paddingRight = 18f;
            panel.style.paddingTop = 14f;
            panel.style.paddingBottom = 14f;
            panel.style.borderTopLeftRadius = 8f;
            panel.style.borderTopRightRadius = 8f;
            root.Add(panel);
            _speaker = new Label();
            _speaker.style.unityFontStyleAndWeight = FontStyle.Bold;
            panel.Add(_speaker);
            _line = new Label();
            _line.style.whiteSpace = WhiteSpace.Normal;
            _line.style.marginTop = 6f;
            panel.Add(_line);
            _choices = new VisualElement();
            _choices.style.marginTop = 12f;
            _choices.style.flexDirection = FlexDirection.Column;
            panel.Add(_choices);
            _advance = new Button(() => _advanceRequest?.TrySetResult()) {text = "Continue"};
            _advance.style.marginTop = 12f;
            panel.Add(_advance);
            _status = new Label();
            _status.style.marginTop = 8f;
            _status.style.whiteSpace = WhiteSpace.Normal;
            panel.Add(_status);
        }

        private void SetStatus(string value)
        {
            if (_status != null) _status.text = value;
        }
    }
}