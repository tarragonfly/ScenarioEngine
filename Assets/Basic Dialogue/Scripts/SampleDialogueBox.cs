using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Samples.BasicDialogue
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class SampleDialogueBox : MonoBehaviour
    {
        [SerializeField] private ScenarioRunner _runner;

        private Label _speaker;
        private Label _line;
        private Button _continue;
        private VisualElement _choices;
        private VisualElement _nameEntry;
        private TextField _nameField;
        private Button _confirmName;
        private UniTaskCompletionSource _lineShown;
        private UniTaskCompletionSource<int> _choiceMade;
        private UniTaskCompletionSource<string> _nameConfirmed;

        private void OnEnable()
        {
            if (_runner == null)
            {
                Debug.LogError("[SampleDialogueBox] Assign the scene's Scenario Runner.", this);
                return;
            }

            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            _speaker = root.Q<Label>("speaker");
            _line = root.Q<Label>("line");
            _continue = root.Q<Button>("continue");
            _choices = root.Q<VisualElement>("choices");
            _nameEntry = root.Q<VisualElement>("name-entry");
            _nameField = root.Q<TextField>("name-field");
            _confirmName = root.Q<Button>("confirm-name");
            _continue.clicked += FinishLine;
            _confirmName.clicked += ConfirmName;
            ShowOnly(null);

            _runner.OnDialogueRequested = ShowLineAsync;
            _runner.OnChoiceRequested = ShowChoicesAsync;
            _runner.OnTextInputRequested = AskForNameAsync;
            _runner.OnScenarioRunEnd += HideControls;
        }

        private void OnDisable()
        {
            if (_runner == null) return;
            if (_continue != null) _continue.clicked -= FinishLine;
            if (_confirmName != null) _confirmName.clicked -= ConfirmName;
            _runner.OnScenarioRunEnd -= HideControls;
            _runner.OnDialogueRequested = null;
            _runner.OnChoiceRequested = null;
            _runner.OnTextInputRequested = null;
            _lineShown?.TrySetCanceled();
            _choiceMade?.TrySetCanceled();
            _nameConfirmed?.TrySetCanceled();
        }

        private async UniTask ShowLineAsync(ScenarioDialogueRequest request, CancellationToken ct)
        {
            CharacterProfile speaker = request.Speaker;
            SetSpeakerName(request.SpeakerName);
            _speaker.style.color = speaker != null && speaker.SpeakerStyle == SpeakerStyle.Colored ? speaker.SpeakerColor : Color.white;
            _line.text = request.Line ?? string.Empty;
            ShowOnly(_continue);
            _continue.Focus();
            _lineShown = new UniTaskCompletionSource();
            using (ct.Register(() => _lineShown.TrySetCanceled(ct)))
            {
                await _lineShown.Task;
            }
        }

        private async UniTask<int> ShowChoicesAsync(List<ResolvedChoice> choices, CancellationToken ct)
        {
            _choices.Clear();
            _choiceMade = new UniTaskCompletionSource<int>();
            for (int index = 0; index < choices.Count; index++)
            {
                int choiceIndex = index;
                Button button = new Button(() => _choiceMade.TrySetResult(choiceIndex)) { text = choices[index].Label };
                button.AddToClassList("dialogue-box__choice");
                button.SetEnabled(choices[index].IsEnabled);
                if (!choices[index].IsEnabled) button.tooltip = choices[index].UnavailableReason;
                _choices.Add(button);
            }

            ShowOnly(_choices);
            _choices.Q<Button>()?.Focus();
            using (ct.Register(() => _choiceMade.TrySetCanceled(ct)))
            {
                int selected = await _choiceMade.Task;
                _choices.Clear();
                return selected;
            }
        }

        private async UniTask<string> AskForNameAsync(string defaultText, CancellationToken ct)
        {
            SetSpeakerName(string.Empty);
            _line.text = "What's your name?";
            _nameField.value = defaultText;
            ShowOnly(_nameEntry);
            _nameField.Focus();
            _nameConfirmed = new UniTaskCompletionSource<string>();
            using (ct.Register(() => _nameConfirmed.TrySetCanceled(ct)))
            {
                return await _nameConfirmed.Task;
            }
        }

        private void FinishLine() => _lineShown?.TrySetResult();

        private void ConfirmName()
        {
            string typedName = _nameField.value.Trim();
            if (typedName.Length > 0) _nameConfirmed?.TrySetResult(typedName);
        }

        private void SetSpeakerName(string speakerName)
        {
            _speaker.text = speakerName ?? string.Empty;
            _speaker.style.display = _speaker.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void HideControls() => ShowOnly(null);

        private void ShowOnly(VisualElement shown)
        {
            _continue.style.display = shown == _continue ? DisplayStyle.Flex : DisplayStyle.None;
            _choices.style.display = shown == _choices ? DisplayStyle.Flex : DisplayStyle.None;
            _nameEntry.style.display = shown == _nameEntry ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}