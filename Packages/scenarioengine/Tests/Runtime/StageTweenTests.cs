using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

using NUnit.Framework;

using UnityEngine;
using UnityEngine.TestTools;

namespace ScenarioEngine.Tests
{
    public sealed class StageTweenTests
    {
        [Test]
        public void Advance_AppliesEasedProgressUntilItsSecondsHavePassed()
        {
            List<float> applied = new List<float>();
            int completions = 0;
            StageTween tween = new StageTween(2f, progress => progress * progress, Record(applied), () => completions++);

            tween.Advance(1f);

            Assert.That(applied, Is.EqualTo(new[] { 0.25f }));
            Assert.That(tween.IsAlive, Is.True);
            Assert.That(completions, Is.Zero);

            tween.Advance(1f);

            Assert.That(applied, Is.EqualTo(new[] { 0.25f, 1f }));
            Assert.That(tween.IsAlive, Is.False);
            Assert.That(completions, Is.EqualTo(1));
        }

        [Test]
        public void Complete_JumpsToTheEndOnceAndLaterCallsChangeNothing()
        {
            List<float> applied = new List<float>();
            int completions = 0;
            StageTween tween = new StageTween(2f, StageTween.EaseOutQuad, Record(applied), () => completions++);

            tween.Complete();
            tween.Complete();
            tween.Advance(5f);

            Assert.That(applied, Is.EqualTo(new[] { 1f }));
            Assert.That(completions, Is.EqualTo(1));
        }

        [Test]
        public void Advance_EndsTheTweenWhenItsTargetIsGone()
        {
            int ends = 0;
            StageTween tween = new StageTween(2f, StageTween.EaseOutQuad, _ => false, () => ends++);

            tween.Advance(0.5f);
            tween.Advance(0.5f);

            Assert.That(tween.IsAlive, Is.False);
            Assert.That(ends, Is.EqualTo(1));
        }

        [Test]
        public void Advance_EndsTheTweenAndLogsWhenApplyingThrows()
        {
            int ends = 0;
            StageTween tween = new StageTween(2f, StageTween.EaseOutQuad,
                _ => throw new InvalidOperationException("look failed"), () => ends++);
            LogAssert.Expect(LogType.Error, new Regex(@"\[StageTween\].*look failed"));

            tween.Advance(0.5f);
            tween.Advance(0.5f);

            Assert.That(tween.IsAlive, Is.False);
            Assert.That(ends, Is.EqualTo(1));
        }

        [Test]
        public void Complete_RunsItsEndStepOnceWhenApplyingThrowsCancellation()
        {
            int ends = 0;
            StageTween tween = new StageTween(1f, StageTween.EaseOutQuad,
                _ => throw new OperationCanceledException("look cancelled"), () => ends++);
            LogAssert.Expect(LogType.Error, new Regex(@"\[StageTween\].*look cancelled"));

            tween.Advance(1f);
            tween.Complete();

            Assert.That(tween.IsAlive, Is.False);
            Assert.That(ends, Is.EqualTo(1));
        }

        [TestCase(0f, 0f, 0f)]
        [TestCase(0.5f, 0.75f, 0.5f)]
        [TestCase(1f, 1f, 1f)]
        public void Eases_MatchOutQuadAndInOutSine(float progress, float outQuad, float inOutSine)
        {
            Assert.That(StageTween.EaseOutQuad(progress), Is.EqualTo(outQuad).Within(0.0001f));
            Assert.That(StageTween.EaseInOutSine(progress), Is.EqualTo(inOutSine).Within(0.0001f));
        }

        private static Func<float, bool> Record(List<float> applied)
        {
            return progress =>
            {
                applied.Add(progress);
                return true;
            };
        }
    }
}