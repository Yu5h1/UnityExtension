// Runs only in the Unity Editor's Play Mode, where the real engine and package paths can both be verified.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DG.Tweening;
using NUnit.Framework;
using UnityEditor.PackageManager;
using UnityEngine;
using Yu5h1Lib.Motion;
using Tween = Yu5h1Lib.Motion.Tween;

namespace Yu5h1Lib.Tests
{
    /// <summary>Verifies the installed provider through the same creation and grouping API used by a host.</summary>
    public sealed class DOTweenRunnerTests
    {
        private readonly DOTweenRunner _runner = new DOTweenRunner();
        private Tween.IRunner _previous;

        [SetUp]
        public void SelectRunner()
        {
            Assert.IsTrue(Application.isPlaying);
            try { _previous = Tween.Default; }
            catch (InvalidOperationException) { _previous = null; }
            Tween.Default = _runner;
        }

        [TearDown]
        public void RestoreRunner()
        {
            if (_previous != null)
                Tween.Default = _previous;
        }

        [Test]
        public void ReplayMotionDelivery()
        {
            var package = PackageInfo.FindForAssembly(typeof(DOTweenRunner).Assembly);
            var core = PackageInfo.FindForAssetPath("Packages/com.yu5h1.library/package.json");
            Assert.AreEqual("com.yu5h1.dotweenextension", package.name);
            Assert.AreSame(typeof(Tween).Assembly, typeof(Easing).Assembly);
            string source = Environment.GetEnvironmentVariable("YU5H1_MOTION_ROOT")
                ?? Path.GetFullPath(Path.Combine(package.resolvedPath, "../../../../../Motion"));
            string path = Path.GetFullPath($"Logs/DOTweenReplay-{DateTime.UtcNow:yyyyMMdd-HHmmss}.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using var output = new StreamWriter(path);
            output.WriteLine($"Unity {Application.unityVersion} {Application.platform} PlayMode");
            output.WriteLine($"{package.name} {package.version} {package.resolvedPath}");
            output.WriteLine($"{core.name} {core.version} {core.resolvedPath}");
            output.WriteLine($"DOTween {DOTween.Version}");
            output.WriteLine($"Motion {source}");
            foreach (var type in new[] { typeof(Tween), typeof(DOTween), typeof(DOTweenRunner), typeof(TweenReplay) })
            {
                string location = type.Assembly.Location;
                output.WriteLine($"{type.Assembly.FullName} {location} {TweenReplay.Hash(location)}");
            }
            string runtime = Path.Combine(core.resolvedPath, "Runtime/Yu5h1Lib.Runtime.dll");
            Assert.AreEqual(TweenReplay.Hash(runtime), TweenReplay.Hash(typeof(Tween).Assembly.Location));
            TweenReplay.Run(source, _runner, _runner.Tick, output);
            Debug.Log($"Motion Tween replay passed. Trace {path}");
        }

        [Test]
        public void PersistentTimelineAndRecycledCallbacks()
        {
            var target = new object();
            var prior = new List<string>();
            DG.Tweening.Tween recycled = null;
            for (int owner = 0; owner < 2; owner++)
            {
                var log = new List<string>();
                var settings = new TweenReplay.Settings { Duration = 2, Ease = Easing.EaseIn };
                Tween.IHandle<float> handle = null;
                handle = Tween.Create(target, settings, 0f, 1f, value =>
                    log.Add(FormattableString.Invariant($"write {value:R} {handle.IsPlaying}")));
                handle.Played += () => log.Add("play");
                handle.Completed += () => log.Add("end");
                handle.Rewound += () => log.Add("start");
                handle.StepCompleted += () => log.Add("step");
                var timeline = DOTween.TweensByTarget(handle).Single();
                if (owner > 0)
                    Assert.AreSame(recycled, timeline, "The test must witness a real resource recycle.");

                for (int pass = 0; pass < 2; pass++)
                {
                    handle.Play();
                    _runner.Tick(1);
                    handle.PlayBackwards();
                    _runner.Tick(0.5);
                    _runner.Tick(0.6);
                    handle.Play();
                    _runner.Tick(2);
                    Assert.IsTrue(timeline.IsComplete());
                    Assert.IsTrue(handle.IsValid);
                    Assert.AreSame(timeline, DOTween.TweensByTarget(handle).Single());
                    handle.PlayBackwards();
                    _runner.Tick(2);
                    CollectionAssert.AreEqual(new[] {
                        "play", "write 0.25 True", "write 0.0625 True", "write 0 False", "start",
                        "play", "write 1 False", "end", "play", "write 0 False", "start"
                    }, log);
                    log.Clear();
                }
                handle.Play();
                _runner.Tick(0.5);
                log.Clear();
                handle.Stop();
                Assert.IsFalse(timeline.IsActive());
                Assert.IsFalse(handle.IsValid);
                for (int pass = 0; pass < 2; pass++)
                {
                    handle.Play();
                    handle.PlayBackwards();
                    handle.Pause();
                    handle.Complete();
                    handle.Rewind();
                    handle.To = 9;
                    handle.From = 8;
                    handle.Stop();
                    _runner.Tick(1);
                }
                Assert.AreEqual(0, handle.From);
                Assert.AreEqual(1, handle.To);
                Assert.IsEmpty(log);
                Assert.IsEmpty(prior, "A recycled resource notified its previous owner.");
                prior = log;
                recycled = timeline;
            }
        }

        [Test]
        public void ExternalKillReleasesHandle()
        {
            var target = new object();
            var handle = Tween.Create(target, new TweenReplay.Settings(), 0f, 1f, _ => Assert.Fail("Unexpected write"));
            handle.Play();
            DOTween.TweensByTarget(handle).Single().Kill(false);
            Assert.IsFalse(handle.IsValid);
            Tween.StopByTarget(target);
            _runner.Tick(1);
        }

        [Test]
        public void StopFromWriterInvalidatesGroupBeforeEvents()
        {
            object target = new object();
            var log = new List<string>();
            var first = Tween.Create(target, new TweenReplay.Settings(), 0d, 1d, value =>
            {
                log.Add("write");
                Tween.StopByTarget(target);
            });
            first.Completed += () => log.Add("late");
            var second = Tween.Create(target, new TweenReplay.Settings(), 0d, 1d, value => log.Add("late"));
            first.Play();
            second.Play();
            _runner.Tick(1);
            Assert.IsFalse(first.IsValid || second.IsValid);
            CollectionAssert.AreEqual(new[] { "write" }, log);
        }

        [Test]
        public void SelectClockAndIsolateRunners()
        {
            object target = new object();
            var other = new DOTweenRunner();
            var scaled = Tween.Create(target, new TweenReplay.Settings(), 0d, 1d, _ => { });
            var unscaled = Tween.Create(target, new TweenReplay.Settings { UnscaledTime = true }, 0d, 1d, _ => { });
            var separate = other.Create(target, new TweenReplay.Settings(), 0d, 1d, _ => { });
            try
            {
                scaled.Play();
                unscaled.Play();
                separate.Play();
                _runner.Tick(0, 0.25);
                Assert.AreEqual(0, scaled.Position);
                Assert.AreEqual(0.25, unscaled.Position);
                Assert.AreEqual(0, separate.Position);
                Tween.StopByTarget(target);
                Assert.IsTrue(separate.IsPlaying);
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    Tween.Create(target, new TweenReplay.Settings { Cycles = 2 }, 0d, 1d, _ => { }));
            }
            finally
            {
                Tween.StopByTarget(target);
                separate.Stop();
            }
        }
    }
}
#endif
