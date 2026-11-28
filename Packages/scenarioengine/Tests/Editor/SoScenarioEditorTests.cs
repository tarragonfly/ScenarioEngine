using System.Collections.Generic;

using NUnit.Framework;

using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class SoScenarioEditorTests
    {
        [Test]
        public void Inspector_AddsMovesAndDeletesCommands()
        {
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            scenario.ScenarioId = "InspectorCommands";
            SoScenarioEditor editor = (SoScenarioEditor)UnityEditor.Editor.CreateEditor(scenario);
            try
            {
                VisualElement inspector = editor.CreateInspectorGUI();

                editor.AddCommand(typeof(CommandDelay));
                editor.AddCommand(typeof(CommandLog));
                Assert.That(CommandTitles(inspector), Is.EqualTo(new[] { "1. Delay", "2. Log to Console" }));

                editor.MoveCommand(1, 0);
                Assert.That(scenario.Commands[0], Is.TypeOf<CommandLog>());
                Assert.That(CommandTitles(inspector), Is.EqualTo(new[] { "1. Log to Console", "2. Delay" }));

                editor.DeleteCommand(0);
                Assert.That(scenario.Commands, Has.Count.EqualTo(1));
                Assert.That(CommandTitles(inspector), Is.EqualTo(new[] { "1. Delay" }));
            }
            finally
            {
                Object.DestroyImmediate(editor);
                Object.DestroyImmediate(scenario);
            }
        }

        [Test]
        public void CommandMenuAction_ActsOnItsCommandAfterTheListWasReorderedElsewhere()
        {
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            scenario.ScenarioId = "InspectorStaleRows";
            SoScenarioEditor editor = (SoScenarioEditor)UnityEditor.Editor.CreateEditor(scenario);
            try
            {
                editor.CreateInspectorGUI();
                editor.AddCommand(typeof(CommandDelay));
                editor.AddCommand(typeof(CommandLog));
                long delayId = ManagedReferenceUtility.GetManagedReferenceIdForObject(scenario, scenario.Commands[0]);

                scenario.Commands.Reverse();
                editor.DeleteShownCommand(delayId);

                Assert.That(scenario.Commands, Has.Count.EqualTo(1));
                Assert.That(scenario.Commands[0], Is.TypeOf<CommandLog>());
            }
            finally
            {
                Object.DestroyImmediate(editor);
                Object.DestroyImmediate(scenario);
            }
        }

        private static List<string> CommandTitles(VisualElement inspector)
        {
            List<string> titles = new List<string>();
            foreach (Foldout command in inspector.Query<Foldout>().ToList()) titles.Add(command.text);
            return titles;
        }
    }
}