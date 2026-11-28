using System;
using System.Collections.Generic;

using ScenarioEngine.Inspector;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    internal sealed class DropdownChoiceField : BaseField<string>
    {
        private const string NoValueText = "None";

        private readonly Func<IEnumerable<DropdownChoice>> _readChoices;
        private readonly VisualElement _input;
        private readonly TextElement _valueText;

        public DropdownChoiceField(string label, Func<IEnumerable<DropdownChoice>> readChoices)
            : this(label, readChoices, new VisualElement())
        {
        }

        private DropdownChoiceField(string label, Func<IEnumerable<DropdownChoice>> readChoices, VisualElement input)
            : base(label, input)
        {
            _readChoices = readChoices;
            _input = input;
            AddToClassList(BasePopupField<string, string>.ussClassName);
            _input.AddToClassList(BasePopupField<string, string>.inputUssClassName);

            _valueText = new TextElement { pickingMode = PickingMode.Ignore, text = NoValueText };
            _valueText.AddToClassList(BasePopupField<string, string>.textUssClassName);
            _input.Add(_valueText);

            VisualElement arrow = new VisualElement { pickingMode = PickingMode.Ignore };
            arrow.AddToClassList(BasePopupField<string, string>.arrowUssClassName);
            _input.Add(arrow);

            _input.RegisterCallback<PointerDownEvent>(HandlePointerDown);
            RegisterCallback<NavigationSubmitEvent>(HandleSubmit);
        }

        public override void SetValueWithoutNotify(string newValue)
        {
            base.SetValueWithoutNotify(newValue);
            _valueText.text = string.IsNullOrEmpty(newValue) ? NoValueText : newValue;
        }

        private void HandlePointerDown(PointerDownEvent evt)
        {
            if (evt.button != 0) return;
            ShowMenu();
            evt.StopPropagation();
        }

        private void HandleSubmit(NavigationSubmitEvent evt)
        {
            ShowMenu();
            evt.StopPropagation();
        }

        private void ShowMenu()
        {
            DropdownChoiceMenu.Show(_input.worldBound, _readChoices(), value, picked => value = picked);
        }
    }
}