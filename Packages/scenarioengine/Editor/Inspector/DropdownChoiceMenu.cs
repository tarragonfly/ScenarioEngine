using System;
using System.Collections.Generic;

using ScenarioEngine.Inspector;

using UnityEditor;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    internal static class DropdownChoiceMenu
    {
        public static void Show(Rect anchor, IEnumerable<DropdownChoice> choices, string currentValue, Action<string> pick)
        {
            GenericMenu menu = new GenericMenu();
            if (choices != null)
            {
                foreach (DropdownChoice choice in choices)
                {
                    string value = choice.Value;
                    bool isCurrent = string.Equals(value, currentValue, StringComparison.Ordinal);
                    menu.AddItem(new GUIContent(choice.MenuPath), isCurrent, () => pick(value));
                }
            }

            if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("Nothing to pick from"));
            menu.DropDown(anchor);
        }
    }
}