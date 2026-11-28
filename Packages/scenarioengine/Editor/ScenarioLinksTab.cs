using System;
using System.Collections.Generic;

using UnityEditor;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    /// <summary>The Links tab: lists the scenarios the open one leads to and comes from, including unsaved changes, and jumps to them.</summary>
    internal sealed class ScenarioLinksTab
    {
        private readonly ScenarioEditorWindow _owner;
        private ScrollView _referenceList;

        internal ScenarioLinksTab(ScenarioEditorWindow owner)
        {
            _owner = owner;
        }

        internal ScrollView Build()
        {
            _referenceList = ScenarioEditorElements.CreateTabScrollList();
            return _referenceList;
        }

        /// <summary>
        /// Rebuilds the rows so saved edges from the open scenario are replaced by working-buffer edges in
        /// both directions, including self-references. Outgoing rows first, then incoming. Rows from unsaved
        /// changes say so in their tooltip.
        /// </summary>
        internal void Rebuild()
        {
            if (_referenceList == null) return;
            _referenceList.Clear();
            if (_owner.SelectedEntry == null || _owner.Index == null) return;

            ScenarioTextEditBuffer buffer = _owner.TextBuffer;
            string bufferId = buffer != null ? buffer.ScenarioId : null;
            bool unsaved = buffer != null && buffer.IsDirty;
            IReadOnlyList<ScenarioReferenceUsage> bufferUsages = null;
            if (buffer != null && buffer.Commands != null)
                bufferUsages = ScenarioSemanticAnalyzer.AnalyzeCommands(buffer.Commands).References;

            if (bufferUsages != null)
                AddBufferReferenceRows(bufferUsages, unsaved);
            else
                AddReferenceRows(_owner.Index.GetOutgoing(_owner.SelectedEntry.ScenarioId), incoming: false);
            AddIncomingReferenceRows(_owner.SelectedEntry.ScenarioId, bufferId, bufferUsages, unsaved);

            if (_referenceList.childCount == 0) _referenceList.Add(ScenarioEditorElements.CreateHintLabel("No links."));
        }

        /// <summary>Reads a link as a sentence for its row's tooltip, e.g. "Jumps to GoInside, from choice "Leave"".</summary>
        internal static string DescribeLink(string edgeKind, string linkLabel, string otherScenarioId, bool incoming)
        {
            string other = string.IsNullOrWhiteSpace(otherScenarioId) ? "a missing scenario" : otherScenarioId;
            string sentence;
            switch (edgeKind)
            {
                case "goto":
                    sentence = incoming ? $"{other} jumps here" : $"Jumps to {other}";
                    break;
                case "nest":
                    sentence = incoming ? $"{other} plays this inside itself" : $"Plays {other} inside this one";
                    break;
                default:
                    sentence = $"{edgeKind}: {other}";
                    break;
            }

            if (string.IsNullOrWhiteSpace(linkLabel)) return sentence;
            if (string.Equals(linkLabel, "true", StringComparison.OrdinalIgnoreCase))
                return sentence + ", when the condition is true";
            if (string.Equals(linkLabel, "false", StringComparison.OrdinalIgnoreCase))
                return sentence + ", when the condition is false";
            return $"{sentence}, from choice \"{linkLabel}\"";
        }

        internal void AddIncomingReferenceRows(string selectedId, string bufferId,
            IReadOnlyList<ScenarioReferenceUsage> bufferUsages, bool unsaved)
        {
            IReadOnlyList<ScenarioReference> savedIncoming = _owner.Index.GetIncoming(selectedId);
            if (bufferUsages != null && !string.IsNullOrEmpty(bufferId))
            {
                savedIncoming = ExcludeLinksFromOpenScenario(savedIncoming, bufferId);

                List<ScenarioReferenceUsage> incomingFromBuffer = new List<ScenarioReferenceUsage>();
                for (int usageIndex = 0; usageIndex < bufferUsages.Count; usageIndex++)
                {
                    ScenarioReferenceUsage usage = bufferUsages[usageIndex];
                    if (string.Equals(usage.TargetId, selectedId, StringComparison.OrdinalIgnoreCase))
                        incomingFromBuffer.Add(usage);
                }

                AddBufferReferenceRows(incomingFromBuffer, unsaved, bufferId);
            }

            AddReferenceRows(savedIncoming, incoming: true);
        }

        private static List<ScenarioReference> ExcludeLinksFromOpenScenario(IReadOnlyList<ScenarioReference> savedIncoming,
            string bufferId)
        {
            List<ScenarioReference> filtered = new List<ScenarioReference>();
            for (int referenceIndex = 0; referenceIndex < savedIncoming.Count; referenceIndex++)
            {
                ScenarioReference reference = savedIncoming[referenceIndex];
                // Saved edges that originate from the open scenario are stale once edited.
                if (string.Equals(reference.SourceId, bufferId, StringComparison.OrdinalIgnoreCase)) continue;
                filtered.Add(reference);
            }

            return filtered;
        }

        internal void AddReferenceRows(IReadOnlyList<ScenarioReference> references, bool incoming)
        {
            for (int referenceIndex = 0; referenceIndex < references.Count; referenceIndex++)
            {
                ScenarioReference reference = references[referenceIndex];
                string otherId = incoming ? reference.SourceId : reference.TargetId;
                if (string.IsNullOrWhiteSpace(reference.TargetId)) otherId = null;
                ScenarioReference captured = reference;
                _referenceList.Add(CreateLinkRow(reference.EdgeKind, reference.Label, otherId, incoming, false,
                    () => _owner.NavigateReference(captured, incoming)));
            }
        }

        /// <summary>
        /// Adds rows for links read from the open text scenario. Outgoing rows name their target; rows
        /// that point back at this scenario pass <paramref name="incomingSourceId"/> instead.
        /// </summary>
        internal void AddBufferReferenceRows(IReadOnlyList<ScenarioReferenceUsage> references, bool unsaved,
            string incomingSourceId = null)
        {
            bool incoming = incomingSourceId != null;
            for (int referenceIndex = 0; referenceIndex < references.Count; referenceIndex++)
            {
                ScenarioReferenceUsage usage = references[referenceIndex];
                string linkedId = incoming ? incomingSourceId : usage.TargetId;
                string otherId = string.IsNullOrWhiteSpace(usage.TargetId) ? null : linkedId;
                ScenarioReferenceUsage captured = usage;
                _referenceList.Add(CreateLinkRow(usage.EdgeKind, usage.Label, otherId, incoming, unsaved,
                    () => _owner.NavigateBufferReference(captured)));
            }
        }

        /// <summary>
        /// Direction arrow, nest icon (an empty slot for jumps), scenario name, then a choice, true or false
        /// icon when the link has a label. The full sentence goes in the tooltip. A missing target shows the
        /// error icon instead of a name.
        /// </summary>
        private static Button CreateLinkRow(string edgeKind, string linkLabel, string otherId, bool incoming, bool unsaved,
            Action navigate)
        {
            Button row = ScenarioEditorElements.CreateListRowButton(string.Empty, navigate);
            row.AddToClassList("scenario-editor__link-row");
            string description = DescribeLink(edgeKind, linkLabel, otherId, incoming);
            row.tooltip = unsaved ? description + " (unsaved change)" : description;

            row.Add(new ScenarioLinkIcon(incoming ? ScenarioLinkIconShape.Incoming : ScenarioLinkIconShape.Outgoing));
            row.Add(string.Equals(edgeKind, "nest", StringComparison.Ordinal)
                ? new ScenarioLinkIcon(ScenarioLinkIconShape.Nested)
                : CreateEmptyIconSlot());

            VisualElement name = new VisualElement();
            name.AddToClassList("scenario-editor__link-name");
            name.pickingMode = PickingMode.Ignore;
            if (otherId != null)
            {
                Label label = new Label(otherId) { pickingMode = PickingMode.Ignore };
                name.Add(label);
            }
            else
            {
                Image missing = new Image
                {
                    image = EditorGUIUtility.IconContent("console.erroricon.sml").image,
                    pickingMode = PickingMode.Ignore,
                };
                missing.AddToClassList("scenario-editor__link-icon");
                name.Add(missing);
            }

            row.Add(name);

            if (!string.IsNullOrWhiteSpace(linkLabel)) row.Add(new ScenarioLinkIcon(ShapeForLinkLabel(linkLabel)));
            return row;
        }

        // Keeps the scenario names lined up when a row has no nest icon.
        private static VisualElement CreateEmptyIconSlot()
        {
            VisualElement slot = new VisualElement { pickingMode = PickingMode.Ignore };
            slot.AddToClassList("scenario-editor__link-icon");
            return slot;
        }

        private static ScenarioLinkIconShape ShapeForLinkLabel(string linkLabel)
        {
            if (string.Equals(linkLabel, "true", StringComparison.OrdinalIgnoreCase)) return ScenarioLinkIconShape.IfTrue;
            if (string.Equals(linkLabel, "false", StringComparison.OrdinalIgnoreCase)) return ScenarioLinkIconShape.IfFalse;
            return ScenarioLinkIconShape.Choice;
        }
    }
}