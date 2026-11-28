using System;
using System.Collections.Generic;

using UnityEditor;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    /// <summary>Moves steps by dragging their grip, with the drop gap and edge scrolling, and adds the + handles that insert a step between cards.</summary>
    internal sealed class ScenarioStepDragAndInsert
    {
        private readonly ScenarioEditorWindow _owner;
        private int _draggedStepIndex = -1;
        private int _stepDropSlot = -1;

        internal ScenarioStepDragAndInsert(ScenarioEditorWindow owner)
        {
            _owner = owner;
        }

        internal VisualElement CreateInsertHandle(int insertIndex, string positionClass)
        {
            VisualElement handle = new VisualElement();
            handle.AddToClassList("scenario-editor__step-insert");
            handle.AddToClassList(positionClass);
            Button button = new Button { text = "+", tooltip = "Insert a step here." };
            button.AddToClassList("scenario-editor__step-insert-button");
            button.clicked += () => ShowInsertMenu(insertIndex, button.worldBound);
            handle.Add(button);
            return handle;
        }

        private void ShowInsertMenu(int insertIndex, Rect anchor)
        {
            if (_owner.SelectedEntry == null) return;
            GenericMenu menu = new GenericMenu();
            IReadOnlyList<ScenarioCommandDescriptor> descriptors = ScenarioCommandCatalog.Descriptors;
            for (int descriptorIndex = 0; descriptorIndex < descriptors.Count; descriptorIndex++)
            {
                ScenarioCommandDescriptor descriptor = descriptors[descriptorIndex];
                if (_owner.SelectedEntry.SourceKind == ScenarioSourceKind.TextScenario && !descriptor.SupportsText) continue;
                Type type = descriptor.Type;
                menu.AddItem(new GUIContent(descriptor.MenuPath), false, () => _owner.InsertCommand(type, insertIndex));
            }

            menu.DropDown(anchor);
        }

        internal VisualElement CreateGrip(int commandIndex)
        {
            Label grip = new Label("::") { tooltip = "Drag to move this step. Right-click the step for Move Up and Move Down." };
            grip.AddToClassList("scenario-editor__step-grip");
            grip.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0) return;
                _owner.SelectCommandCard(commandIndex);
                _draggedStepIndex = commandIndex;
                _stepDropSlot = -1;
                if (commandIndex < _owner.CommandCards.Count)
                    _owner.CommandCards[commandIndex].AddToClassList("scenario-editor__step--dragging");
                grip.CapturePointer(evt.pointerId);
                evt.StopPropagation();
            });
            grip.RegisterCallback<PointerMoveEvent>(evt =>
            {
                if (!grip.HasPointerCapture(evt.pointerId)) return;
                ScrollWhileDragging(evt.position.y);
                ShowDropSlot(FindDropSlot(evt.position.y));
            });
            grip.RegisterCallback<PointerUpEvent>(evt =>
            {
                if (!grip.HasPointerCapture(evt.pointerId)) return;
                int draggedIndex = _draggedStepIndex;
                int dropSlot = _stepDropSlot;
                EndDrag();
                grip.ReleasePointer(evt.pointerId);
                MoveStepToSlot(draggedIndex, dropSlot);
            });
            grip.RegisterCallback<PointerCaptureOutEvent>(_ => EndDrag());
            return grip;
        }

        /// <summary>Gap a dragged step would drop into: 0 is above the first step, the step count is below the last.</summary>
        internal int FindDropSlot(float pointerY)
        {
            for (int cardIndex = 0; cardIndex < _owner.CommandCards.Count; cardIndex++)
            {
                if (pointerY < _owner.CommandCards[cardIndex].worldBound.center.y) return cardIndex;
            }

            return _owner.CommandCards.Count;
        }

        private void ShowDropSlot(int dropSlot)
        {
            _stepDropSlot = dropSlot;
            for (int cardIndex = 0; cardIndex < _owner.CommandCards.Count; cardIndex++)
            {
                _owner.CommandCards[cardIndex].EnableInClassList("scenario-editor__step--drop-above", cardIndex == dropSlot);
                _owner.CommandCards[cardIndex].EnableInClassList("scenario-editor__step--drop-below",
                    cardIndex == _owner.CommandCards.Count - 1 && dropSlot == _owner.CommandCards.Count);
            }
        }

        private void ScrollWhileDragging(float pointerY)
        {
            if (_owner.CommandList == null) return;
            Rect viewport = _owner.CommandList.contentViewport.worldBound;
            const float edge = 24f;
            float step = 0f;
            if (pointerY < viewport.yMin + edge) step = -12f;
            else if (pointerY > viewport.yMax - edge) step = 12f;
            if (step != 0f) _owner.CommandList.scrollOffset += new Vector2(0f, step);
        }

        private void EndDrag()
        {
            _draggedStepIndex = -1;
            ShowDropSlot(-1);
            for (int cardIndex = 0; cardIndex < _owner.CommandCards.Count; cardIndex++)
                _owner.CommandCards[cardIndex].RemoveFromClassList("scenario-editor__step--dragging");
        }

        internal void MoveStepToSlot(int commandIndex, int dropSlot)
        {
            if (commandIndex < 0 || dropSlot < 0) return;
            int destination = dropSlot > commandIndex ? dropSlot - 1 : dropSlot;
            if (destination == commandIndex) return;
            _owner.MoveCommandTo(commandIndex, destination);
        }
    }
}