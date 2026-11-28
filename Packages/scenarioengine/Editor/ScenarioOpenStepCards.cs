using System.Collections.Generic;

using UnityEditor;

namespace ScenarioEngine.Editor
{
    /// <summary>Remembers which step cards are open, and moves those marks with their steps when steps are added, deleted or moved, including through Undo and Redo.</summary>
    internal sealed class ScenarioOpenStepCards
    {
        private const int MaxRememberedStepListChanges = 200;
        private readonly HashSet<int> _openStepIndexes = new HashSet<int>();
        private readonly List<StepListChange> _stepListChanges = new List<StepListChange>();
        private UnityEngine.Object _openStepsScenario;

        internal HashSet<int> Indexes => _openStepIndexes;

        /// <summary>Open cards belong to one scenario's steps; another scenario starts with every card closed.</summary>
        internal void ResetForScenario(UnityEngine.Object shownScenario)
        {
            if (shownScenario == _openStepsScenario) return;
            _openStepIndexes.Clear();
            _stepListChanges.Clear();
            _openStepsScenario = shownScenario;
        }

        /// <summary>
        /// A step the editor added, deleted or moved, remembered with its Undo group so Undo and Redo
        /// carry open cards with their steps as well.
        /// </summary>
        private sealed class StepListChange
        {
            public int UndoGroup;
            /// <summary>Where the step left the list, or -1 when it was added.</summary>
            public int RemovedIndex;
            /// <summary>Where the step entered the list, or -1 when it was deleted.</summary>
            public int AddedIndex;
            /// <summary>Whether the step's card was open when it last left the list.</summary>
            public bool StepWasOpen;
        }

        /// <summary>Keeps open cards on their steps when the editor adds, deletes or moves a step.</summary>
        internal void ShiftForStepChange(int removedIndex, int addedIndex)
        {
            StepListChange change = new StepListChange
            {
                UndoGroup = Undo.GetCurrentGroup(), RemovedIndex = removedIndex, AddedIndex = addedIndex,
            };
            Shift(change, undo: false);
            _stepListChanges.Add(change);
            // Unity's Undo history is limited too, so the oldest changes can no longer come back.
            if (_stepListChanges.Count > MaxRememberedStepListChanges) _stepListChanges.RemoveAt(0);
        }

        /// <summary>Moves open cards back (Undo) or forward again (Redo) for the step changes in one Undo group.</summary>
        internal void ShiftForUndo(int undoGroup, bool isRedo)
        {
            if (isRedo)
            {
                for (int changeIndex = 0; changeIndex < _stepListChanges.Count; changeIndex++)
                {
                    if (_stepListChanges[changeIndex].UndoGroup == undoGroup)
                        Shift(_stepListChanges[changeIndex], undo: false);
                }

                return;
            }

            for (int changeIndex = _stepListChanges.Count - 1; changeIndex >= 0; changeIndex--)
            {
                if (_stepListChanges[changeIndex].UndoGroup == undoGroup)
                    Shift(_stepListChanges[changeIndex], undo: true);
            }
        }

        private void Shift(StepListChange change, bool undo)
        {
            int removedIndex = undo ? change.AddedIndex : change.RemovedIndex;
            int addedIndex = undo ? change.RemovedIndex : change.AddedIndex;
            if (removedIndex >= 0) change.StepWasOpen = _openStepIndexes.Contains(removedIndex);
            List<int> shifted = new List<int>();
            foreach (int openIndex in _openStepIndexes)
            {
                if (openIndex == removedIndex) continue;
                int index = removedIndex >= 0 && openIndex > removedIndex ? openIndex - 1 : openIndex;
                if (addedIndex >= 0 && index >= addedIndex) index++;
                shifted.Add(index);
            }

            _openStepIndexes.Clear();
            _openStepIndexes.UnionWith(shifted);
            if (addedIndex >= 0 && change.StepWasOpen) _openStepIndexes.Add(addedIndex);
        }
    }
}