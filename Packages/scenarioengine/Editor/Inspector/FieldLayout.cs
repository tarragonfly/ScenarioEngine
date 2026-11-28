using System;
using System.Collections.Generic;
using System.Reflection;

using ScenarioEngine.Inspector;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    internal sealed class FieldLayout
    {
        private const BindingFlags DeclaredInstanceFields = BindingFlags.Instance | BindingFlags.Public |
                                                            BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private const float GapBetweenRowFields = 4f;

        private readonly VisualElement _container;
        private readonly string _ownerPath;
        private readonly Dictionary<string, Foldout> _foldouts = new Dictionary<string, Foldout>(StringComparer.Ordinal);
        private readonly Dictionary<string, VisualElement> _rows = new Dictionary<string, VisualElement>(StringComparer.Ordinal);

        private FieldLayout(VisualElement container, string ownerPath)
        {
            _container = container;
            _ownerPath = ownerPath;
        }

        public static void AddFields(VisualElement container, SerializedProperty owner, Type ownerType)
        {
            FieldLayout layout = new FieldLayout(container, owner.propertyPath);
            SerializedProperty field = owner.Copy();
            SerializedProperty end = owner.GetEndProperty();
            bool hasField = field.NextVisible(true);
            while (hasField && !SerializedProperty.EqualContents(field, end))
            {
                layout.Add(field.Copy(), FindField(ownerType, field.name));
                hasField = field.NextVisible(false);
            }
        }

        private static FieldInfo FindField(Type ownerType, string fieldName)
        {
            for (Type type = ownerType; type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(fieldName, DeclaredInstanceFields);
                if (field != null) return field;
            }

            return null;
        }

        private void Add(SerializedProperty field, FieldInfo fieldInfo)
        {
            FoldoutAttribute foldout = fieldInfo?.GetCustomAttribute<FoldoutAttribute>();
            RowAttribute row = fieldInfo?.GetCustomAttribute<RowAttribute>();
            VisualElement parent = foldout == null ? _container : FindOrAddFoldout(foldout.Title);
            PropertyField propertyField = new PropertyField(field);
            if (row == null)
            {
                parent.Add(propertyField);
                return;
            }

            FindOrAddRow(parent, foldout?.Title, row.Name).Add(propertyField);
            FitIntoRow(propertyField, row);
        }

        private Foldout FindOrAddFoldout(string title)
        {
            if (_foldouts.TryGetValue(title, out Foldout foldout)) return foldout;
            foldout = new Foldout { text = title, value = false, viewDataKey = $"{_ownerPath}/{title}" };
            _foldouts.Add(title, foldout);
            _container.Add(foldout);
            return foldout;
        }

        private VisualElement FindOrAddRow(VisualElement parent, string foldoutTitle, string rowName)
        {
            string key = $"{foldoutTitle}/{rowName}";
            if (_rows.TryGetValue(key, out VisualElement row)) return row;
            row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            _rows.Add(key, row);
            parent.Add(row);
            return row;
        }

        private static void FitIntoRow(PropertyField rowField, RowAttribute row)
        {
            rowField.style.flexShrink = 1f;
            rowField.style.minWidth = 0f;
            rowField.style.marginRight = GapBetweenRowFields;
            if (row.Width > 0f)
            {
                rowField.style.flexGrow = 0f;
                rowField.style.width = Length.Percent(row.Width * 100f);
            }
            else
            {
                rowField.style.flexGrow = 1f;
                rowField.style.flexBasis = 0f;
            }

            rowField.RegisterCallback<GeometryChangedEvent, float>(FitLabel, row.LabelWidth);
        }

        private static void FitLabel(GeometryChangedEvent evt, float labelWidth)
        {
            VisualElement rowField = (VisualElement)evt.currentTarget;
            Label label = rowField.Q<Label>(className: BaseField<string>.labelUssClassName);
            if (label == null) return;
            label.parent.RemoveFromClassList(BaseField<string>.alignedFieldUssClassName);
            StyleLength width = labelWidth > 0f ? new StyleLength(labelWidth) : new StyleLength(StyleKeyword.Auto);
            label.style.minWidth = width;
            label.style.width = width;
        }
    }
}