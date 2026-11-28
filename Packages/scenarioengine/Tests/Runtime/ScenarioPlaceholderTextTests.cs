using NUnit.Framework;

namespace ScenarioEngine.Tests
{
    public sealed class ScenarioPlaceholderTextTests
    {
        [TestCase("No placeholders", "No placeholders")]
        [TestCase("Hi {Name}.", "Hi Ann.")]
        [TestCase("{ Name }!", "Ann!")]
        [TestCase("{Gold} coins, {Price - Gold} short", "42 coins, 8 short")]
        [TestCase("A quarter is {Gold / 4.0}", "A quarter is 10.5")]
        [TestCase("{HasMap} and {Gold > Price}", "true and false")]
        [TestCase("{{Name}} is {Name}", "{Name} is Ann")]
        [TestCase("{Name + ' }'}", "Ann }")]
        [TestCase("{Name}}}", "Ann}")]
        [TestCase("{HasMap || Gold > Price}", "true")]
        [TestCase("{Gold * 1000000.0}", "42000000")]
        [TestCase("{0.1 + 0.2}", "0.3")]
        [TestCase("{Gold / 8.0}", "5.25")]
        [TestCase("{0.0000004}", "0.0000004")]
        [TestCase("{0.0 - 0.0000004}", "-0.0000004")]
        [TestCase("{0.000000000000000000000000000001}", "0.000000000000000000000000000001")]
        [TestCase("{Gold * 0.0}", "0")]
        [TestCase("{\"He said \\\"Hi\\\".\"}", "He said \"Hi\".")]
        public void TryFill_ReplacesEachPlaceholderWithItsValue(string text, string expected)
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();
            blackboard.SetString("Name", "Ann");
            blackboard.SetInt("Gold", 42);
            blackboard.SetInt("Price", 50);
            blackboard.SetBool("HasMap", true);
            ScenarioExpressionInputs inputs = new ScenarioExpressionInputs { Blackboard = blackboard };

            bool filled = ScenarioPlaceholderText.TryFill(text, inputs, out string shownText, out string error);

            Assert.That(filled, Is.True, error);
            Assert.That(shownText, Is.EqualTo(expected));
        }

        [Test]
        public void TryFill_VariableWithNoValue_ShowsItsTypeDefaultAndNothingForAnUnknownType()
        {
            ScenarioExpressionInputs inputs = new ScenarioExpressionInputs
            {
                Blackboard = new ScenarioBlackboard(),
                GetDeclaredType = key => key switch
                {
                    "Money" => VariableType.Int,
                    "Affinity" => VariableType.Float,
                    "Nick" => VariableType.String,
                    "HasMap" => VariableType.Bool,
                    _ => null,
                },
            };

            bool filled = ScenarioPlaceholderText.TryFill("{Money}|{Affinity}|{Nick}|{HasMap}|{NeverDeclared}", inputs,
                out string shownText, out string error);

            Assert.That(filled, Is.True, error);
            Assert.That(shownText, Is.EqualTo("0|0||false|"));
        }

        [Test]
        public void TryFill_ValueThatCannotBeWorkedOut_ReportsThePlaceholder()
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();
            blackboard.SetString("Name", "Ann");
            ScenarioExpressionInputs inputs = new ScenarioExpressionInputs { Blackboard = blackboard };

            bool filled = ScenarioPlaceholderText.TryFill("Hi {Name - 1}", inputs, out string shownText, out string error);

            Assert.That(filled, Is.False);
            Assert.That(shownText, Is.Null);
            Assert.That(error, Does.StartWith("'{Name - 1}' could not be worked out"));
        }

        [TestCase("Hi {Name", 3, 1, "'{' has no closing '}'")]
        [TestCase("Hi Name}", 7, 1, "'}' has no opening '{'")]
        [TestCase("Hi {} there", 3, 2, "The placeholder is empty")]
        [TestCase("Hi {  }", 3, 4, "The placeholder is empty")]
        [TestCase("{Gold; Price}", 5, 1, "';' cannot appear in a text placeholder")]
        [TestCase("Roll {random(1, 6)}", 5, 14, "random() cannot be used in text")]
        public void TryParse_InvalidPlaceholder_PointsAtIt(string text, int start, int length, string message)
        {
            bool parsed = ScenarioPlaceholderText.TryParse(text, out ScenarioPlaceholderText placeholderText,
                out ScenarioExpressionError error);

            Assert.That(parsed, Is.False);
            Assert.That(placeholderText, Is.Null);
            Assert.That(error.Message, Does.StartWith(message));
            Assert.That(error.Start, Is.EqualTo(start));
            Assert.That(error.Length, Is.EqualTo(length));
        }

        [Test]
        public void TryParse_InvalidExpression_PointsInsideTheBraces()
        {
            bool parsed = ScenarioPlaceholderText.TryParse("Total: {Gold + }", out _, out ScenarioExpressionError error);

            Assert.That(parsed, Is.False);
            Assert.That(error.Start, Is.InRange(8, 15));
        }

        [Test]
        public void TryParse_ListsEveryPlaceholderExpressionInOrder()
        {
            bool parsed = ScenarioPlaceholderText.TryParse("{Name} owes {Price - Gold} and {{nothing}}",
                out ScenarioPlaceholderText placeholderText, out _);

            Assert.That(parsed, Is.True);
            Assert.That(placeholderText.Expressions, Has.Count.EqualTo(2));
            Assert.That(placeholderText.Expressions[0].Source, Is.EqualTo("Name"));
            Assert.That(placeholderText.Expressions[1].VariableKeys, Is.EqualTo(new[] { "Price", "Gold" }));
        }
    }
}