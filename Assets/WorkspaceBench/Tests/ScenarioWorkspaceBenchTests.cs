using System;
using System.IO;
using System.Linq;

using NUnit.Framework;

using UnityEditor;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioWorkspaceBenchTests
    {
        private bool _existed;
        private string _settings;
        private byte[] _database;

        [OneTimeSetUp]
        public void GenerateStressScenarios()
        {
            _existed = Directory.Exists(ScenarioWorkspaceBench.StressScenariosRoot);
            _settings = EditorJsonUtility.ToJson(ScenarioEngineSettings.instance);
            _database = File.ReadAllBytes(ScenarioEngineSettings.instance.ScenarioDatabasePath);
            ScenarioWorkspaceBench.Generate();
        }

        [OneTimeTearDown]
        public void ClearStressScenarios()
        {
            if (!_existed) ScenarioWorkspaceBench.Clear();
            Assert.That(EditorJsonUtility.ToJson(ScenarioEngineSettings.instance), Is.EqualTo(_settings));
            Assert.That(File.ReadAllBytes(ScenarioEngineSettings.instance.ScenarioDatabasePath), Is.EqualTo(_database),
                "Stress scenario generation, validation and cleanup must never write the production database.");
        }

        [Test]
        public void Generate_InvalidStressScenariosReportDistinctFailuresWithoutUpdatingDatabase()
        {
            ScenarioWorkspaceBench.WithStressScenarios(true, () =>
            {
                string path = ScenarioEngineSettings.instance.ScenarioDatabasePath;
                byte[] before = File.ReadAllBytes(path);
                ScenarioValidationResult result = ScenarioBuildValidator.ValidateProject(true);
                string[] codes = result.Diagnostics.Select(item => item.Code).ToArray();
                Assert.That(codes, Does.Contain("SCN-ID-DUPLICATE"));
                Assert.That(codes, Does.Contain("SCN-CHARACTER-DUPLICATE"));
                Assert.That(codes, Does.Contain("SCN-SPEAKER"));
                Assert.That(codes, Does.Contain("SCN-VAR-TYPE-CONFLICT"));
                Assert.That(codes, Does.Contain("SCN-TARGET"));
                Assert.That(codes, Does.Contain("SCN-OLD-EXTENSION"));
                string[] cycles = result.Diagnostics.Where(item => item.Code == "SCN-CYCLE").Select(item => item.Message).ToArray();
                Assert.That(cycles, Has.Length.EqualTo(2));
                Assert.That(cycles, Has.Some.Contains("FixCycleA -> FixCycleB -> FixCycleA"));
                Assert.That(cycles, Has.Some.Contains("FixSelf -> FixSelf"));
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
                return true;
            });
        }

        [Test]
        public void Validate_CatalogIsFreshAndByteStableAcrossConsecutivePasses()
        {
            ScenarioWorkspaceBench.WithStressScenarios(false, () =>
            {
                string path = ScenarioEngineSettings.instance.ScenarioDatabasePath;
                ScenarioValidationResult first = ScenarioBuildValidator.ValidateProject(true);
                ScenarioBuildValidator.ValidatePlayerWiring(first);
                Assert.That(first.HasErrors, Is.False, string.Join("\n", first.Diagnostics));
                byte[] before = File.ReadAllBytes(path);
                ScenarioValidationResult second = ScenarioBuildValidator.ValidateProject(true);
                ScenarioBuildValidator.ValidatePlayerWiring(second);
                Assert.That(second.HasErrors, Is.False, string.Join("\n", second.Diagnostics));
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
                ScenarioDatabase database = AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(path);
                database.TextScenarios.Remove("FixLong");
                ScenarioBuildValidator.ValidatePlayerWiring(second);
                Assert.That(second.Diagnostics.Exists(item => item.Code == "SCN-DATABASE-STALE"), Is.True);
                Assert.That(ScenarioDatabaseUpdater.UpdateDatabase(first), Is.True);
                return true;
            });
        }

        [Test]
        public void WithStressScenarios_FailureRestoresAllScanSettings()
        {
            Assert.Throws<IOException>(() => ScenarioWorkspaceBench.WithStressScenarios<bool>(true,
                () => throw new IOException("Generated content failure")));
            Assert.That(EditorJsonUtility.ToJson(ScenarioEngineSettings.instance), Is.EqualTo(_settings));
        }
    }
}