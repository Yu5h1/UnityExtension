using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Yu5h1Lib.EditorExtension;
using Object = UnityEngine.Object;

namespace Yu5h1Lib.Tests
{
    public class MotionIntervalTests
    {
        static MotionIntervals MakeIntervals()
        {
            var intervals = ScriptableObject.CreateInstance<MotionIntervals>();
            intervals.Set(null, 30f, 15, 0.5f, new[]
            {
                new MotionInterval
                {
                    name = "uncontrollable",
                    startFrame = 0,
                    endFrame = 10,
                    startTime = 0f,
                    endTime = 10f / 30f
                },
                new MotionInterval
                {
                    name = "可取消",
                    startFrame = 10,
                    endFrame = 15,
                    startTime = 10f / 30f,
                    endTime = 0.5f,
                    underControl = true,
                    cancellable = true
                }
            });
            return intervals;
        }

        [Test]
        public void IntervalsAnswerNormalizedTimeAndControlFlags()
        {
            var intervals = MakeIntervals();
            try
            {
                Assert.AreEqual(2, intervals.intervals.Count);
                Assert.IsTrue(intervals.TryFind("uncontrollable", out var locked));
                Assert.AreEqual(0f, intervals.NormalizedStart(locked), 1e-6f);
                Assert.AreEqual(10f / 15f, intervals.NormalizedEnd(locked), 1e-6f);
                Assert.IsFalse(intervals.TryFind("missing", out _));

                Assert.IsFalse(intervals.IsUnderControl(0.1f));
                Assert.IsFalse(intervals.IsCancellable(0.1f));
                Assert.IsTrue(intervals.IsUnderControl(0.4f));
                Assert.IsTrue(intervals.IsCancellable(0.4f));
                Assert.IsTrue(intervals.IsCancellable(0.5f));
                Assert.IsTrue(intervals.AtNormalized(1f).Any(item => item.cancellable));
                Assert.IsFalse(intervals.IsUnderControl(0.6f));
                Assert.AreEqual(1, intervals.AtNormalized(0.5f).Count());
            }
            finally
            {
                Object.DestroyImmediate(intervals);
            }
        }

        [Test]
        public void IntervalBoundaryBelongsToTheLaterInterval()
        {
            var intervals = MakeIntervals();
            try
            {
                var boundary = 10f / 30f;
                var holding = intervals.At(boundary).ToList();
                Assert.AreEqual(1, holding.Count);
                Assert.AreEqual(10, holding[0].startFrame);
            }
            finally
            {
                Object.DestroyImmediate(intervals);
            }
        }

        [Test]
        public void SettingsWithoutIntervalSourceKeepAnEmptyList()
        {
            var settings = ScriptableObject.CreateInstance<HumanoidImportSettings>();
            try
            {
                Assert.IsNotNull(settings.intervals);
                Assert.IsEmpty(settings.intervals);
            }
            finally
            {
                Object.DestroyImmediate(settings);
            }
        }
    }
}
