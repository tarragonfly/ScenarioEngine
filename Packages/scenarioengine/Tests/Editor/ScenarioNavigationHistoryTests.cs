using NUnit.Framework;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioNavigationHistoryTests
    {
        [Test]
        public void GoBack_RestoresExactLocation()
        {
            var history = new ScenarioNavigationHistory();
            history.Record(ScenarioNavigationLocation.ForText("A", 4, 2));
            history.Record(ScenarioNavigationLocation.ForCommand("B", 7));

            bool moved = history.TryGoBack(out ScenarioNavigationLocation location);

            Assert.That(moved, Is.True);
            Assert.That(location.ScenarioId, Is.EqualTo("A"));
            Assert.That(location.Line, Is.EqualTo(4));
            Assert.That(location.Column, Is.EqualTo(2));
            Assert.That(history.CanGoForward, Is.True);
        }

        [Test]
        public void GoForward_ReturnsToLocationLeftThroughBack()
        {
            var history = new ScenarioNavigationHistory();
            history.Record(ScenarioNavigationLocation.ForCommand("A", 1));
            history.Record(ScenarioNavigationLocation.ForCommand("B", 2));
            history.TryGoBack(out _);

            bool moved = history.TryGoForward(out ScenarioNavigationLocation location);

            Assert.That(moved, Is.True);
            Assert.That(location.ScenarioId, Is.EqualTo("B"));
            Assert.That(location.CommandIndex, Is.EqualTo(2));
        }

        [Test]
        public void Record_AfterGoBack_ClearsForwardHistory()
        {
            var history = new ScenarioNavigationHistory();
            history.Record(ScenarioNavigationLocation.ForCommand("A", -1));
            history.Record(ScenarioNavigationLocation.ForCommand("B", -1));
            history.TryGoBack(out _);

            history.Record(ScenarioNavigationLocation.ForCommand("C", -1));

            Assert.That(history.CanGoForward, Is.False);
            Assert.That(history.Current.ScenarioId, Is.EqualTo("C"));
        }

        [Test]
        public void Record_SameLocation_DoesNotDuplicateHistory()
        {
            var history = new ScenarioNavigationHistory();
            history.Record(ScenarioNavigationLocation.ForCommand("A", 0));
            history.Record(ScenarioNavigationLocation.ForCommand("A", 0));

            Assert.That(history.BackCount, Is.EqualTo(0));
        }

        [Test]
        public void Locations_DistinguishAssetIdentityForDuplicateIds()
        {
            var first = new ScenarioNavigationLocation("Intro", 0, assetGuid: "guid-1");
            var second = new ScenarioNavigationLocation("Intro", 0, assetGuid: "guid-2");

            Assert.That(first, Is.Not.EqualTo(second),
                "Duplicate scenario IDs must stay distinct by asset identity.");
        }

    }
}