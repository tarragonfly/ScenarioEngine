using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;

namespace ScenarioEngine.Tests
{
    public sealed class ScenarioContentHashTests
    {
        private readonly List<Object> _createdObjects = new List<Object>();

        [TearDown]
        public void DestroyCreatedObjects()
        {
            foreach (Object created in _createdObjects) Object.DestroyImmediate(created);
            _createdObjects.Clear();
        }

        [Test]
        public void CalculateForCommands_ReloadedAssetAndSceneObjectWithTheSameNamesGiveTheSameHash()
        {
            string beforeReload = HashReferencing(CreateTextAsset("Intro"), CreateGameObject("Door"));
            string afterReload = HashReferencing(CreateTextAsset("Intro"), CreateGameObject("Door"));

            Assert.That(afterReload, Is.EqualTo(beforeReload));
            Assert.That(HashReferencing(CreateTextAsset("Outro"), CreateGameObject("Door")), Is.Not.EqualTo(beforeReload));
            Assert.That(HashReferencing(CreateTextAsset("Intro"), null), Is.Not.EqualTo(beforeReload));
        }

        [Test]
        public void CalculateForCommands_ChangesWithSerializedDataAndIgnoresRuntimeState()
        {
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry { Label = "Stay" });
            List<CommandBase> commands = new List<CommandBase> { choice };
            string original = ScenarioContentHash.CalculateForCommands("Intro", commands);

            choice.MarkFailed("Runtime failure", "Missing");
            choice.CommandIndex = 4;
            Assert.That(ScenarioContentHash.CalculateForCommands("Intro", commands), Is.EqualTo(original));

            choice.Choices[0].Label = "Leave";
            Assert.That(ScenarioContentHash.CalculateForCommands("Intro", commands), Is.Not.EqualTo(original));
            Assert.That(ScenarioContentHash.CalculateForCommands("Outro", commands), Is.Not.EqualTo(original));
        }

        [Test]
        public void CalculateForCommands_CommandTypeIsPartOfTheHash()
        {
            string log = ScenarioContentHash.CalculateForCommands("Intro", new List<CommandBase> { new CommandLog() });
            string delay = ScenarioContentHash.CalculateForCommands("Intro", new List<CommandBase> { new CommandDelay() });

            Assert.That(delay, Is.Not.EqualTo(log));
        }

        private string HashReferencing(TextAsset scenarioAsset, GameObject target)
        {
            List<CommandBase> commands = new List<CommandBase>
            {
                new CommandPlayTextScenario { ScenarioAsset = scenarioAsset },
                new CommandSetGameObject { Target = target, TargetName = "Door", IsActive = true },
            };
            return ScenarioContentHash.CalculateForCommands("Intro", commands);
        }

        private TextAsset CreateTextAsset(string name)
        {
            TextAsset asset = new TextAsset("NAR: Hello") { name = name };
            _createdObjects.Add(asset);
            return asset;
        }

        private GameObject CreateGameObject(string name)
        {
            GameObject gameObject = new GameObject(name);
            _createdObjects.Add(gameObject);
            return gameObject;
        }
    }
}
