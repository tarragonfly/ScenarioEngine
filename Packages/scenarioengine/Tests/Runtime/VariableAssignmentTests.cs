using System.Collections.Generic;

using NUnit.Framework;

namespace ScenarioEngine.Tests
{
    public sealed class VariableAssignmentTests
    {
        [Test]
        public void TryApplyAll_LaterAssignmentsSeeEarlierOnes()
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();

            Assert.That(Apply(blackboard, "Gold=5; Gold+=2; Saved=Gold; Gold--", null, out string error), Is.True, error);

            Assert.That(blackboard.GetInt("Gold"), Is.EqualTo(6));
            Assert.That(blackboard.GetInt("Saved"), Is.EqualTo(7));
        }

        [Test]
        public void TryApplyAll_AssignIfUnset_KeepsExistingValueIncludingPresetDefault()
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();
            blackboard.SetString("Route", "harbor");

            Assert.That(Apply(blackboard, "Route?='market'; Mood?='calm'", null, out string error), Is.True, error);

            Assert.That(blackboard.GetString("Route"), Is.EqualTo("harbor"));
            Assert.That(blackboard.GetString("Mood"), Is.EqualTo("calm"));
        }

        [Test]
        public void TryApplyAll_FailureWritesNothing()
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();

            bool applied = Apply(blackboard, "HasMap=true; Gold='rich'", Declared("Gold", VariableType.Int), out string error);

            Assert.That(applied, Is.False);
            Assert.That(error, Does.Contain("'Gold' is Int"));
            Assert.That(blackboard.Has("HasMap"), Is.False);
        }

        [Test]
        public void TryApplyAll_IntOverflowIsAnErrorNotAWrap()
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();
            blackboard.SetInt("Gold", int.MaxValue);

            Assert.That(Apply(blackboard, "Gold++", null, out string error), Is.False);

            Assert.That(error, Does.Contain("outside the Int range"));
            Assert.That(blackboard.GetInt("Gold"), Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void TryApplyAll_UsesDeclaredTypeForWholeNumbersAndUnsetCopies()
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();
            System.Func<string, VariableType?> declared = key => key switch
            {
                "Affinity" => VariableType.Float,
                "Coins" => VariableType.Int,
                _ => (VariableType?)null,
            };

            Assert.That(Apply(blackboard, "Affinity=2; Affinity+=1; Saved=Coins", declared, out string error), Is.True, error);

            Assert.That(blackboard.Variables["Affinity"], Is.EqualTo(3f));
            Assert.That(blackboard.Variables["Saved"], Is.EqualTo(0));
            Assert.That(Apply(blackboard, "Copy=Unknown", declared, out error), Is.False);
            Assert.That(error, Does.Contain("its type is unknown"));
        }

        [Test]
        public void TryApplyAll_ExpressionsAndAddedVariablesUseCurrentValues()
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();
            blackboard.SetInt("Gold", 10);
            blackboard.SetInt("Price", 3);

            Assert.That(Apply(blackboard, "Gold = Gold - Price * 2; Bonus += Price; Total = Gold + Bonus; Score = Total / 2.0", null,
                out string error), Is.True, error);

            Assert.That(blackboard.GetInt("Gold"), Is.EqualTo(4));
            Assert.That(blackboard.GetInt("Bonus"), Is.EqualTo(3), "An unset variable starts from 0 when added to.");
            Assert.That(blackboard.GetInt("Total"), Is.EqualTo(7));
            Assert.That(blackboard.Variables["Score"], Is.EqualTo(3.5f));
        }

        [Test]
        public void TryApplyAll_DeclaredIntRejectsADecimalResult()
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();

            Assert.That(Apply(blackboard, "Gold = 7 / 2.0", Declared("Gold", VariableType.Int), out string error), Is.False);
            Assert.That(error, Does.Contain("'Gold' is Int"));
        }

        [Test]
        public void TryApplyAll_FailedListPutsTheRandomGeneratorBack()
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();
            var random = new ScenarioRandom(42u);
            Assert.That(ScenarioTextParser.TryParseAssignments("Roll = random(1, 100); Broken = 'x' - 1",
                out List<VariableAssignment> failing, out string parseError), Is.True, parseError);

            Assert.That(VariableAssignment.TryApplyAll(blackboard, failing, null, out string error, random), Is.False);
            Assert.That(error, Does.Contain("needs numbers"));
            Assert.That(random.State, Is.EqualTo(42u));
            Assert.That(blackboard.Has("Roll"), Is.False);

            Assert.That(ScenarioTextParser.TryParseAssignments("Roll = random(1, 100)", out List<VariableAssignment> roll, out _), Is.True);
            Assert.That(VariableAssignment.TryApplyAll(blackboard, roll, null, out error, random), Is.True, error);
            Assert.That(blackboard.GetInt("Roll"), Is.EqualTo(new ScenarioRandom(42u).NextInt(1, 100)));
        }

        [TestCase("Roll = random(1, 6); Huge = Big * Big")]
        [TestCase("Roll = random(1, 6); Big += Big")]
        public void TryApplyAll_NumberTooLargeWritesNothing_AndTheBlackboardStillSaves(string text)
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();
            blackboard.SetFloat("Big", float.MaxValue);
            var random = new ScenarioRandom(7u);
            Assert.That(ScenarioTextParser.TryParseAssignments(text, out List<VariableAssignment> assignments, out string parseError),
                Is.True, parseError);

            Assert.That(VariableAssignment.TryApplyAll(blackboard, assignments, null, out string error, random), Is.False);

            Assert.That(error, Does.Contain("too large for a number"));
            Assert.That(blackboard.Has("Roll"), Is.False);
            Assert.That(blackboard.Has("Huge"), Is.False);
            Assert.That(blackboard.GetFloat("Big"), Is.EqualTo(float.MaxValue));
            Assert.That(random.State, Is.EqualTo(7u));
            ScenarioBlackboard loaded = new ScenarioBlackboard();
            Assert.That(loaded.TryLoadFromJson(blackboard.ToJson(), true, out string loadError), Is.True, loadError);
        }

        private static bool Apply(ScenarioBlackboard blackboard, string text, System.Func<string, VariableType?> declared,
            out string error)
        {
            Assert.That(ScenarioTextParser.TryParseAssignments(text, out List<VariableAssignment> assignments, out error), Is.True, error);
            return VariableAssignment.TryApplyAll(blackboard, assignments, declared, out error);
        }

        private static System.Func<string, VariableType?> Declared(string key, VariableType type)
            => candidate => candidate == key ? type : null;
    }
}