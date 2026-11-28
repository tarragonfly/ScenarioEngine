using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioTreeTests
    {
        [Test]
        public void Build_NestedPaths_CreatesSourceAndFolderHierarchy()
        {
            ScenarioProjectIndex index = CreateIndex();

            List<TreeViewItemData<ScenarioTreeItem>> roots = ScenarioTree.Build(index.Entries);

            Assert.That(roots, Has.Count.EqualTo(2));
            Assert.That(roots[0].data.Name, Is.EqualTo("Asset Scenarios"));
            TreeViewItemData<ScenarioTreeItem> assetFolder = roots[0].children.ElementAt(0);
            Assert.That(assetFolder.data.Name, Is.EqualTo("ActOne"));
            Assert.That(assetFolder.children.ElementAt(0).data.Name, Is.EqualTo("Opening"));
            Assert.That(roots[1].data.Name, Is.EqualTo("Text Scenarios"));
            Assert.That(roots[1].children.ElementAt(0).data.Name, Is.EqualTo("Dialogue"));
        }

        [Test]
        public void Build_FilteredEntries_PreservesMatchingEntryAncestors()
        {
            ScenarioProjectIndex index = CreateIndex();

            List<TreeViewItemData<ScenarioTreeItem>> roots = ScenarioTree.Build(index.Search("Opening"));

            Assert.That(roots, Has.Count.EqualTo(1));
            Assert.That(roots[0].data.Name, Is.EqualTo("Asset Scenarios"));
            TreeViewItemData<ScenarioTreeItem> assetFolder = roots[0].children.ElementAt(0);
            Assert.That(assetFolder.data.Name, Is.EqualTo("ActOne"));
            Assert.That(assetFolder.children.ElementAt(0).data.Entry.ScenarioId, Is.EqualTo("Opening"));
        }

        private static ScenarioProjectIndex CreateIndex()
        {
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            var index = new ScenarioProjectIndex();
            index.Entries.Add(new ScenarioProjectIndexEntry
            {
                ScenarioId = "Opening",
                SourceKind = ScenarioSourceKind.SoScenario,
                AssetPath = $"{settings.SoScenariosRootPath.TrimEnd('/')}/ActOne/Opening.asset",
            });
            index.Entries.Add(new ScenarioProjectIndexEntry
            {
                ScenarioId = "Dialogue",
                SourceKind = ScenarioSourceKind.TextScenario,
                AssetPath = $"{settings.TextScenariosRootPath.TrimEnd('/')}/Dialogue.scn",
            });
            return index;
        }
    }
}