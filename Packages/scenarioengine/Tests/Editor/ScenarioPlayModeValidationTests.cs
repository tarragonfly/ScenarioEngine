using System.IO;
using System.Text.RegularExpressions;

using NUnit.Framework;

using UnityEditor;

using UnityEngine;
using UnityEngine.TestTools;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioPlayModeValidationTests
    {
        private const string Root = "Assets/__ScenarioPlayModeValidationTests";
        private const string ScenarioPath = Root + "/Line.scn";
        private const string ImportedSource = "NAR: Imported";
        private const string SavedSource = "NAR: Saved but not imported";
        private string _settings;

        [SetUp]
        public void SetUp()
        {
            _settings = EditorJsonUtility.ToJson(ScenarioEngineSettings.instance);
            Assert.That(Directory.Exists(Root), Is.False);
            AssetDatabase.CreateFolder("Assets", "__ScenarioPlayModeValidationTests");
            File.WriteAllText(ScenarioPath, ImportedSource);
            LogAssert.Expect(LogType.Log, new Regex("'Line' imported successfully"));
            AssetDatabase.ImportAsset(ScenarioPath);
            ScenarioEngineSettings.instance.SoScenariosRootPath = Root;
            ScenarioEngineSettings.instance.TextScenariosRootPath = Root;
            ScenarioEngineSettings.instance.ScenarioDatabasePath = Root + "/MissingDatabase.asset";
            File.WriteAllText(ScenarioPath, SavedSource);
        }

        [TearDown]
        public void TearDown()
        {
            EditorJsonUtility.FromJsonOverwrite(_settings, ScenarioEngineSettings.instance);
            AssetDatabase.DeleteAsset(Root);
            ScenarioProjectIndex.Invalidate();
        }

        [Test]
        public void BlockOnErrors_LogsTheErrorAndTheBlockAndRefusesPlayMode()
        {
            LogAssert.Expect(LogType.Error, new Regex("SCN-DATABASE:"));
            LogAssert.Expect(LogType.Error, new Regex("Entering Play Mode was blocked"));

            bool mayEnter = ScenarioDatabaseUpdater.ValidateBeforePlayMode(ScenarioPlayModeValidation.BlockOnErrors);

            Assert.That(mayEnter, Is.False);
            Assert.That(ReadImportedSource(), Is.EqualTo(SavedSource));
        }

        [Test]
        public void LogErrorsAndEnter_LogsTheErrorAndAWarningAndAllowsPlayMode()
        {
            LogAssert.Expect(LogType.Error, new Regex("SCN-DATABASE:"));
            LogAssert.Expect(LogType.Warning, new Regex("Validation did not update the scenario database"));

            bool mayEnter = ScenarioDatabaseUpdater.ValidateBeforePlayMode(ScenarioPlayModeValidation.LogErrorsAndEnter);

            Assert.That(mayEnter, Is.True);
            Assert.That(ReadImportedSource(), Is.EqualTo(SavedSource));
        }

        [Test]
        public void Skip_AllowsPlayModeWithoutValidatingOrLogging()
        {
            bool mayEnter = ScenarioDatabaseUpdater.ValidateBeforePlayMode(ScenarioPlayModeValidation.Skip);

            Assert.That(mayEnter, Is.True);
            Assert.That(ReadImportedSource(), Is.EqualTo(ImportedSource));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void SettingsSavedWithoutAPlayModeValidation_LoadAsBlockOnErrors()
        {
            LogAssert.ignoreFailingMessages = true;
            ScenarioEngineSettings loaded = ScriptableObject.CreateInstance<ScenarioEngineSettings>();
            try
            {
                EditorJsonUtility.FromJsonOverwrite("{\"MonoBehaviour\":{\"TextScenariosRootPath\":\"Assets/Saved\"}}", loaded);

                Assert.That(loaded.TextScenariosRootPath, Is.EqualTo("Assets/Saved"));
                Assert.That(loaded.PlayModeValidation, Is.EqualTo(ScenarioPlayModeValidation.BlockOnErrors));
            }
            finally
            {
                Object.DestroyImmediate(loaded);
            }
        }

        private static string ReadImportedSource() => AssetDatabase.LoadAssetAtPath<TextAsset>(ScenarioPath).text;
    }
}
