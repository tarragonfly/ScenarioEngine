using NUnit.Framework;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class EngineAssetLookupTests
    {
        [Test]
        public void LoadIcon_FindsTheScenarioIcon()
        {
            Assert.That(ScenarioImporter.LoadIcon(), Is.Not.Null);
        }

        [TestCase("")]
        [TestCase(null)]
        public void TryLoadPanelSettings_EmptyPathLoadsTheAssetThatComesWithTheEngine(string path)
        {
            bool loaded = ScenarioPreviewSceneGenerator.TryLoadPanelSettings(path, out PanelSettings panelSettings,
                out string problem);

            Assert.That(loaded, Is.True, problem);
            Assert.That(panelSettings.themeStyleSheet, Is.Not.Null);
        }

        [Test]
        public void TryLoadPanelSettings_ReportsAPathWithNoPanelSettings()
        {
            bool loaded = ScenarioPreviewSceneGenerator.TryLoadPanelSettings("Assets/NoSuchPanelSettings.asset",
                out PanelSettings panelSettings, out string problem);

            Assert.That(loaded, Is.False);
            Assert.That(panelSettings, Is.Null);
            Assert.That(problem, Does.Contain("Assets/NoSuchPanelSettings.asset"));
        }
    }
}