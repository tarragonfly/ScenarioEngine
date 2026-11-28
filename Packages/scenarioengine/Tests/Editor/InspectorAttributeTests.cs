using NUnit.Framework;

using ScenarioEngine.Inspector;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.TestFramework;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class InspectorAttributeTests : UITestFixture
    {
        private const string FirstCommand = "Commands.Array.data[0]";
        private const string FirstChoice = FirstCommand + ".Choices.Array.data[0]";

        private SoScenario _scenario;
        private SerializedObject _serializedScenario;

        [SetUp]
        public void SetUp()
        {
            _scenario = ScriptableObject.CreateInstance<SoScenario>();
        }

        [TearDown]
        public void TearDown()
        {
            _serializedScenario?.Dispose();
            Object.DestroyImmediate(_scenario);
        }

        [Test]
        public void Condition_ReadsABoolMemberAndComparesAValue()
        {
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry { TargetType = ScenarioTargetType.TextScenario, AvailabilityCondition = new ConditionGroup { Expression = "Gold > 1" } });
            SerializeScenarioWith(choice);

            Assert.That(IsMet(FirstChoice + ".AvailabilityCondition", new HideIfAttribute(nameof(ConditionGroup.UsesExpression))), Is.True);
            Assert.That(IsMet(FirstChoice, new ShowIfAttribute(nameof(ChoiceEntry.TargetType), ScenarioTargetType.TextScenario)), Is.True);
            Assert.That(IsMet(FirstChoice, new ShowIfAttribute(nameof(ChoiceEntry.TargetType), ScenarioTargetType.SoScenario)), Is.False);
        }

        [Test]
        public void Condition_CallsAStaticMethodOfABaseClass()
        {
            SerializeScenarioWith(new CommandTextDialogue());

            Assert.That(IsMet(FirstCommand, new ShowIfAttribute(nameof(CommandBase.AreStableIdFieldsVisible))),
                Is.EqualTo(CommandBase.AreStableIdFieldsVisible()));
        }

        [Test]
        public void Condition_ReportsAMissingMemberAndANonBoolWithoutAValue()
        {
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry());
            SerializeScenarioWith(choice);

            Assert.That(MemberCondition.TryEvaluate(_serializedScenario, FirstChoice, new ShowIfAttribute("NoSuchMember"), out _, out string missing), Is.False);
            Assert.That(missing, Is.EqualTo("'NoSuchMember' is not a field, property or parameterless method of ChoiceEntry."));

            Assert.That(MemberCondition.TryEvaluate(_serializedScenario, FirstChoice, new ShowIfAttribute(nameof(ChoiceEntry.TargetType)), out _, out string notBool), Is.False);
            Assert.That(notBool, Does.Contain("is not a bool"));
        }

        [Test]
        public void Condition_ComparesNumbersAndEnumsAcrossTypesAndReportsOtherMismatches()
        {
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry { TargetType = ScenarioTargetType.TextScenario });
            SerializeScenarioWith(new CommandDelay { DelaySeconds = 2f }, choice);
            const string choicePath = "Commands.Array.data[1].Choices.Array.data[0]";

            Assert.That(IsMet(FirstCommand, new ShowIfAttribute(nameof(CommandDelay.DelaySeconds), 2)), Is.True);
            Assert.That(IsMet(FirstCommand, new ShowIfAttribute(nameof(CommandDelay.DelaySeconds), 3)), Is.False);
            Assert.That(IsMet(choicePath, new ShowIfAttribute(nameof(ChoiceEntry.TargetType), (int)ScenarioTargetType.TextScenario)), Is.True);

            Assert.That(MemberCondition.TryEvaluate(_serializedScenario, FirstCommand,
                new ShowIfAttribute(nameof(CommandDelay.DelaySeconds), "2"), out _, out string mismatch), Is.False);
            Assert.That(mismatch, Is.EqualTo("'DelaySeconds' is Single, so it can't be compared with the String value '2'."));
        }

        [Test]
        public void FieldOwnerPath_IsTheObjectThatDeclaresTheField()
        {
            CommandGoToBranch branch = new CommandGoToBranch();
            branch.Condition.Conditions.Add(new ScenarioCondition());
            SerializeScenarioWith(branch);

            Assert.That(FieldOwner.PathOf(_serializedScenario.FindProperty(nameof(SoScenario.ScenarioId))), Is.Empty);
            Assert.That(FieldOwner.PathOf(_serializedScenario.FindProperty(FirstCommand)), Is.Empty,
                "A list item belongs to the object that declares the list.");
            Assert.That(FieldOwner.PathOf(_serializedScenario.FindProperty(FirstCommand + ".Condition.Conditions.Array.data[0].VariableKey")),
                Is.EqualTo(FirstCommand + ".Condition.Conditions.Array.data[0]"));
        }

        [Test]
        public void FieldLayout_PutsRowFieldsOnOneLineAndFoldoutFieldsInTheirFoldout()
        {
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry());
            SerializeScenarioWith(choice);
            VisualElement fields = new VisualElement();

            FieldLayout.AddFields(fields, _serializedScenario.FindProperty(FirstChoice), typeof(ChoiceEntry));

            VisualElement topRow = FindField(fields, FirstChoice + ".ChoiceId").parent;
            Assert.That(topRow.style.flexDirection.value, Is.EqualTo(FlexDirection.Row));
            Assert.That(FindField(fields, FirstChoice + ".Label").parent, Is.SameAs(topRow));
            Assert.That(FindField(fields, FirstChoice + ".TargetType").parent, Is.Not.SameAs(topRow), "Each row name gets its own line.");
            Assert.That(FindField(fields, FirstChoice + ".StableLabelLineId").parent, Is.SameAs(fields));

            Foldout availability = FindField(fields, FirstChoice + ".UnavailableBehavior").GetFirstAncestorOfType<Foldout>();
            Assert.That(availability.text, Is.EqualTo("Availability"));
            Assert.That(FindField(fields, FirstChoice + ".Assignments").GetFirstAncestorOfType<Foldout>().text, Is.EqualTo("When picked"));
        }

        [Test]
        public void BoundFields_HideByConditionShowAPickerAndDisableReadOnlyFields()
        {
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry { TargetType = ScenarioTargetType.TextScenario, TextScenarioId = "Opening", StableLabelLineId = "line-1" });
            SerializeScenarioWith(choice);
            VisualElement fields = new VisualElement();
            FieldLayout.AddFields(fields, _serializedScenario.FindProperty(FirstChoice), typeof(ChoiceEntry));
            rootVisualElement.Add(fields);
            fields.Bind(_serializedScenario);
            simulate.FrameUpdate();

            Assert.That(DrawnContent(fields, FirstChoice + ".SoScenarioId").style.display.value, Is.EqualTo(DisplayStyle.None));
            VisualElement textScenarioId = DrawnContent(fields, FirstChoice + ".TextScenarioId");
            Assert.That(textScenarioId.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(textScenarioId.Q<DropdownChoiceField>().value, Is.EqualTo("Opening"));
            Assert.That(FindField(fields, FirstChoice + ".StableLabelLineId").Q<TextField>().enabledInHierarchy, Is.False);
        }

        [Test]
        public void ErrorIf_ShowsItsMessageOnlyWhileTheConditionIsMet()
        {
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry { ChoiceId = "Buy" });
            choice.Choices.Add(new ChoiceEntry { ChoiceId = "Buy" });
            SerializeScenarioWith(choice, new CommandChoice());

            Assert.That(ChoicesError(0).style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(ChoicesError(0).text, Is.EqualTo("One or more Choice IDs are duplicated."));
            Assert.That(ChoicesError(1).style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        private void SerializeScenarioWith(params CommandBase[] commands)
        {
            _scenario.Commands.AddRange(commands);
            _serializedScenario = new SerializedObject(_scenario);
        }

        private bool IsMet(string ownerPath, MemberConditionAttribute condition)
        {
            Assert.That(MemberCondition.TryEvaluate(_serializedScenario, ownerPath, condition, out bool met, out string problem), Is.True, problem);
            return met;
        }

        private HelpBox ChoicesError(int commandIndex)
        {
            PropertyField choices = new PropertyField(_serializedScenario.FindProperty($"Commands.Array.data[{commandIndex}].Choices"));
            rootVisualElement.Add(choices);
            choices.Bind(_serializedScenario);
            simulate.FrameUpdate();
            return choices.Q<HelpBox>();
        }

        private static PropertyField FindField(VisualElement fields, string propertyPath)
        {
            PropertyField field = fields.Query<PropertyField>().Where(candidate => candidate.bindingPath == propertyPath).First();
            Assert.That(field, Is.Not.Null, propertyPath);
            return field;
        }

        private static VisualElement DrawnContent(VisualElement fields, string propertyPath)
        {
            PropertyField field = FindField(fields, propertyPath);
            Assert.That(field.childCount, Is.GreaterThan(0), $"{propertyPath} was bound without content.");
            return field[0];
        }
    }
}