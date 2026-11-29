using NUnit.Framework;

using Is = NUnit.Framework.Is;

namespace ScenarioEngine.Tests
{
    public sealed class ScenarioStageTests
    {
        [Test]
        public void Show_EntersThenMovesAndPosesAndKeepsWhatItIsNotGiven()
        {
            ScenarioStage stage = new ScenarioStage();

            StageTransition enter = stage.Show("MIA", "Idle", "Left");
            Assert.That(enter.Enters, Is.True);
            Assert.That(enter.ChangesPose, Is.True);

            StageTransition move = stage.Show("mia", null, "Right");
            Assert.That(move.Moves, Is.True);
            Assert.That(move.ChangesPose, Is.False);
            Assert.That(move.After.Pose, Is.EqualTo("Idle"));

            StageTransition pose = stage.Show("MIA", "Happy", null);
            Assert.That(pose.Moves, Is.False);
            Assert.That(pose.ChangesPose, Is.True);
            Assert.That(pose.After.Slot, Is.EqualTo("Right"));

            Assert.That(stage.Show("MIA", "Happy", "Right").ChangesNothing, Is.True);
            Assert.That(stage.Characters, Has.Count.EqualTo(1));
        }

        [Test]
        public void Hide_ExitsACharacterOnStageAndDoesNothingForOneThatIsNot()
        {
            ScenarioStage stage = new ScenarioStage();
            stage.Show("MIA", "Idle", "Left");

            StageTransition exit = stage.Hide("MIA");
            Assert.That(exit.Exits, Is.True);
            Assert.That(stage.Characters, Is.Empty);
            Assert.That(stage.Hide("MIA").ChangesNothing, Is.True);
        }

        [Test]
        public void Json_RoundTripsTheStageAndEmptyJsonClearsIt()
        {
            ScenarioStage stage = new ScenarioStage();
            stage.Show("MIA", "Happy", "Left");
            stage.Show("RNG", null, "Right");
            string json = stage.ToJson();

            ScenarioStage loaded = new ScenarioStage();
            loaded.Show("SRC", "Idle", "Center");
            loaded.LoadFromJson(json);

            Assert.That(loaded.Characters, Has.Count.EqualTo(2));
            Assert.That(loaded.Find("MIA").Pose, Is.EqualTo("Happy"));
            Assert.That(loaded.Find("RNG").Slot, Is.EqualTo("Right"));
            Assert.That(loaded.Find("SRC"), Is.Null);

            loaded.LoadFromJson(null);
            Assert.That(loaded.Characters, Is.Empty);
            Assert.That(new ScenarioStage().ToJson(), Is.Null);
        }

        [Test]
        public void LoadFromJson_ReadsStageJsonWrittenByJsonUtility()
        {
            ScenarioStage loaded = new ScenarioStage();
            loaded.LoadFromJson("{\"Characters\":[{\"Id\":\"MIA\",\"Pose\":\"Happy\",\"Slot\":\"Left\"},{\"Id\":\"RNG\",\"Pose\":\"\",\"Slot\":\"Right\"}]}");

            Assert.That(loaded.Characters, Has.Count.EqualTo(2));
            Assert.That(loaded.Find("MIA").Pose, Is.EqualTo("Happy"));
            Assert.That(loaded.Find("RNG").Slot, Is.EqualTo("Right"));
        }

        [Test]
        public void TryLoadFromJson_RejectsMalformedJson()
        {
            ScenarioStage loaded = new ScenarioStage();
            loaded.Show("MIA", "Idle", "Left");

            Assert.That(loaded.TryLoadFromJson("{ not json"), Is.False);
            Assert.That(loaded.Characters, Is.Empty);
        }
    }
}