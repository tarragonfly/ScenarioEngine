using System;
using System.Collections.Generic;

using NUnit.Framework;

namespace ScenarioEngine.Tests
{
    public sealed class ScenarioExpressionTests
    {
        [TestCase("1 + 2 * 3", 7)]
        [TestCase("(1 + 2) * 3", 9)]
        [TestCase("10 - 4 - 3", 3)]
        [TestCase("20 / 2 / 5", 2)]
        [TestCase("7 / 2", 3)]
        [TestCase("-7 / 2", -3)]
        [TestCase("7 % 3", 1)]
        [TestCase("-2147483648", int.MinValue)]
        [TestCase("- -3", 3)]
        [TestCase("abs(-4) + ABS(2)", 6)]
        [TestCase("min(3, 8) + max(3, 8)", 11)]
        [TestCase("clamp(15, 0, 10) + clamp(-5, 0, 10)", 10)]
        [TestCase("Gold - Price * 2", 4)]
        public void Evaluate_IntArithmetic_FollowsPrecedenceAndStaysInt(string text, int expected)
        {
            Assert.That(Evaluate(text, Blackboard(("Gold", 10), ("Price", 3))), Is.EqualTo(expected));
        }

        [TestCase("1 + 0.5", 1.5f)]
        [TestCase("7 / 2.0", 3.5f)]
        [TestCase("max(1, 2.5)", 2.5f)]
        [TestCase("-Affinity", -0.25f)]
        public void Evaluate_IntWithFloat_GivesFloat(string text, float expected)
        {
            Assert.That(Evaluate(text, Blackboard(("Affinity", 0.25f))), Is.EqualTo(expected));
        }

        [TestCase("Gold >= 10 && !HasMap", true)]
        [TestCase("Gold > 10 || HasMap", false)]
        [TestCase("Name == 'ALEX' && Name != \"Sam\"", true)]
        [TestCase("1 == 1.0", true)]
        [TestCase("TRUE == true", true)]
        [TestCase("1 < 2 == true", true)]
        [TestCase("!(Gold < 5)", true)]
        public void Evaluate_ComparisonsAndLogic(string text, bool expected)
        {
            ScenarioBlackboard blackboard = Blackboard(("Gold", 10), ("HasMap", false), ("Name", "Alex"));
            Assert.That(Evaluate(text, blackboard), Is.EqualTo(expected));
        }

        [Test]
        public void Evaluate_AndOr_StopEarly()
        {
            // The right side would divide by zero; it must not run.
            Assert.That(Evaluate("false && 1 / 0 == 1", new ScenarioBlackboard()), Is.EqualTo(false));
            Assert.That(Evaluate("true || 1 / 0 == 1", new ScenarioBlackboard()), Is.EqualTo(true));
        }

        [Test]
        public void Evaluate_TextJoinsWithPlus()
        {
            Assert.That(Evaluate("'Sir ' + Name", Blackboard(("Name", "Alex"))), Is.EqualTo("Sir Alex"));
        }

        [TestCase("Gold / 0", "divides by zero")]
        [TestCase("Gold % 0", "divides by zero")]
        [TestCase("Affinity / 0.0", "divides by zero")]
        [TestCase("Big + 1", "outside the Int range")]
        [TestCase("Big * 2", "outside the Int range")]
        [TestCase("-Small", "outside the Int range")]
        [TestCase("abs(Small)", "outside the Int range")]
        [TestCase("Name - 1", "needs numbers")]
        [TestCase("Name + 1", "adds two numbers or joins two texts")]
        [TestCase("Gold == 'ten'", "cannot compare")]
        [TestCase("Gold && true", "needs true or false")]
        [TestCase("!Gold", "needs true or false")]
        [TestCase("clamp(1, 5, 0)", "needs low <= high")]
        [TestCase("Name < 3", "compares numbers")]
        [TestCase("Huge * Huge", "too large for a number")]
        [TestCase("Huge + Huge", "too large for a number")]
        [TestCase("Huge / 0.000001", "too large for a number")]
        public void Evaluate_InvalidValues_ReportAnErrorInsteadOfThrowing(string text, string expected)
        {
            ScenarioBlackboard blackboard = Blackboard(("Gold", 10), ("Affinity", 0.5f), ("Name", "Alex"),
                ("Big", int.MaxValue), ("Small", int.MinValue), ("Huge", float.MaxValue));
            Assert.That(ScenarioExpression.TryParse(text, out ScenarioExpression expression, out ScenarioExpressionError parseError),
                Is.True, parseError?.Message);

            bool evaluated = expression.TryEvaluate(new ScenarioExpressionInputs { Blackboard = blackboard }, out _, out string error);

            Assert.That(evaluated, Is.False);
            Assert.That(error, Does.Contain(expected));
        }

        [Test]
        public void Evaluate_UnsetVariables_UseTheirDeclaredDefaultOrTheOtherSidesType()
        {
            var inputs = new ScenarioExpressionInputs
            {
                Blackboard = new ScenarioBlackboard(),
                GetDeclaredType = key => key == "Route" ? VariableType.String : null,
                Reads = new List<ScenarioVariableRead>(),
            };

            Assert.That(Evaluate("Unknown + 5", inputs), Is.EqualTo(5));
            Assert.That(Evaluate("Route + 'x'", inputs), Is.EqualTo("x"));
            Assert.That(Evaluate("!Flag", inputs), Is.EqualTo(true));
            Assert.That(Evaluate("Unknown == 'a'", inputs), Is.EqualTo(false));
            Assert.That(Evaluate("Unknown", inputs), Is.Null, "Nothing to take a type from.");
            Assert.That(inputs.Reads.Exists(read => read.Key == "Route" && read.IsMissing && read.Value == "''"), Is.True);
        }

        [Test]
        public void Evaluate_PendingValuesWinOverTheBlackboard()
        {
            var inputs = new ScenarioExpressionInputs
            {
                Blackboard = Blackboard(("Gold", 1)),
                PendingValues = new Dictionary<string, object> { ["Gold"] = 40 },
            };

            Assert.That(Evaluate("Gold + 2", inputs), Is.EqualTo(42));
        }

        [Test]
        public void Random_SameSeedRollsTheSameValues_AndIsUnavailableWithoutAGenerator()
        {
            Assert.That(ScenarioExpression.TryParse("random(1, 6) * 10 + random(1, 6)", out ScenarioExpression roll, out _), Is.True);
            Assert.That(roll.UsesRandom, Is.True);
            List<object> first = Roll(roll, 1234u, 20);
            List<object> second = Roll(roll, 1234u, 20);
            Assert.That(second, Is.EqualTo(first));
            Assert.That(Roll(roll, 99u, 20), Is.Not.EqualTo(first));
            foreach (object value in first)
            {
                int tens = (int)value / 10;
                int ones = (int)value % 10;
                Assert.That(tens, Is.InRange(1, 6));
                Assert.That(ones, Is.InRange(1, 6));
            }

            bool evaluated = roll.TryEvaluate(new ScenarioExpressionInputs { Blackboard = new ScenarioBlackboard() }, out _, out string error);
            Assert.That(evaluated, Is.False);
            Assert.That(error, Does.Contain("only be used in @set"));
        }

        [Test]
        public void Random_CoversTheWholeIntRangeIncludingBothEnds()
        {
            var random = new ScenarioRandom(7u);
            var seen = new HashSet<int>();
            for (int index = 0; index < 400; index++) seen.Add(random.NextInt(1, 3));
            Assert.That(seen, Is.EquivalentTo(new[] { 1, 2, 3 }));
            Assert.That(new ScenarioRandom(3u).NextInt(int.MinValue, int.MaxValue), Is.InRange(int.MinValue, int.MaxValue));
            float value = new ScenarioRandom(5u).NextFloat(2f, 4f);
            Assert.That(value, Is.InRange(2f, 4f));
        }

        [TestCase("Gold + 1", VariableType.Int)]
        [TestCase("Gold + Affinity", VariableType.Float)]
        [TestCase("Gold > 1 && HasMap", VariableType.Bool)]
        [TestCase("Name + 'x'", VariableType.String)]
        [TestCase("Unknown + 1", VariableType.Int)]
        [TestCase("random(1, 6)", VariableType.Int)]
        [TestCase("random(Unknown, Unknown)", VariableType.Int)]
        [TestCase("clamp(Gold, 0, 2.5)", VariableType.Float)]
        public void ResultType_FollowsTheSameRulesAsEvaluation(string text, VariableType expected)
        {
            Assert.That(ScenarioExpression.TryParse(text, out ScenarioExpression expression, out _), Is.True);

            Assert.That(expression.TryGetResultType(Types, out VariableType? type, out string error), Is.True, error);
            Assert.That(type, Is.EqualTo(expected));
        }

        [TestCase("Name - 1", "needs numbers")]
        [TestCase("Gold == Name", "cannot compare")]
        [TestCase("HasMap + 1", "adds two numbers or joins two texts")]
        [TestCase("abs(Name)", "abs() needs numbers")]
        [TestCase("Gold || HasMap", "needs true or false")]
        public void ResultType_ReportsMismatchedTypes(string text, string expected)
        {
            Assert.That(ScenarioExpression.TryParse(text, out ScenarioExpression expression, out _), Is.True);

            Assert.That(expression.TryGetResultType(Types, out _, out string error), Is.False);
            Assert.That(error, Does.Contain(expected));
        }

        [TestCase("Gold = 1", 5, "Use '==' to compare")]
        [TestCase("Gold & HasMap", 5, "Use '&&'")]
        [TestCase("Gold > ", 7, "Expected a value")]
        [TestCase("sqrt(Gold)", 0, "Unknown function 'sqrt'")]
        [TestCase("max(1)", 0, "max() takes 2 values")]
        [TestCase("'open", 0, "no closing '")]
        [TestCase("Gold; HasMap", 4, "';' separates assignments")]
        [TestCase("Gold # 2", 5, "'#' is not allowed")]
        [TestCase("Gold + 999999999999999999999999999999999999999999.0", 7, "too large for a number")]
        public void Parse_Errors_PointAtTheProblem(string text, int start, string expected)
        {
            Assert.That(ScenarioExpression.TryParse(text, out _, out ScenarioExpressionError error), Is.False);

            Assert.That(error.Message, Does.Contain(expected));
            Assert.That(error.Start, Is.EqualTo(start));
        }

        [Test]
        public void Parse_ListsVariablesOnceInOrder_AndKeepsSourceText()
        {
            Assert.That(ScenarioExpression.TryParse("  Gold - Price * Gold > min(Karma, 2)  ", out ScenarioExpression expression, out _),
                Is.True);

            Assert.That(expression.VariableKeys, Is.EqualTo(new[] { "Gold", "Price", "Karma" }));
            Assert.That(expression.Source, Is.EqualTo("Gold - Price * Gold > min(Karma, 2)"));
            Assert.That(expression.UsesRandom, Is.False);
        }

        private static VariableType? Types(string key)
        {
            switch (key)
            {
                case "Gold": return VariableType.Int;
                case "Affinity": return VariableType.Float;
                case "HasMap": return VariableType.Bool;
                case "Name": return VariableType.String;
                default: return null;
            }
        }

        private static List<object> Roll(ScenarioExpression expression, uint seed, int count)
        {
            var inputs = new ScenarioExpressionInputs { Blackboard = new ScenarioBlackboard(), Random = new ScenarioRandom(seed) };
            var values = new List<object>();
            for (int index = 0; index < count; index++)
            {
                Assert.That(expression.TryEvaluate(inputs, out object value, out string error), Is.True, error);
                values.Add(value);
            }
            return values;
        }

        private static object Evaluate(string text, ScenarioBlackboard blackboard)
            => Evaluate(text, new ScenarioExpressionInputs { Blackboard = blackboard });

        private static object Evaluate(string text, ScenarioExpressionInputs inputs)
        {
            Assert.That(ScenarioExpression.TryParse(text, out ScenarioExpression expression, out ScenarioExpressionError parseError),
                Is.True, parseError?.Message);
            Assert.That(expression.TryEvaluate(inputs, out object result, out string error), Is.True, error);
            return result;
        }

        private static ScenarioBlackboard Blackboard(params (string Key, object Value)[] values)
        {
            var blackboard = new ScenarioBlackboard();
            foreach ((string key, object value) in values)
            {
                switch (value)
                {
                    case bool boolValue: blackboard.SetBool(key, boolValue); break;
                    case int intValue: blackboard.SetInt(key, intValue); break;
                    case float floatValue: blackboard.SetFloat(key, floatValue); break;
                    case string stringValue: blackboard.SetString(key, stringValue); break;
                    default: throw new ArgumentException(key);
                }
            }
            return blackboard;
        }
    }
}