using NUnit.Framework;
using UnityEngine;
using Yu5h1Lib.CameraControl;

namespace Yu5h1Lib.Tests
{
    public class CameraShotPlayerTests
    {
        private static CameraPose At(float x, float fieldOfView = 60f) => new CameraPose
        {
            position = new Vector3(x, 0f, 0f),
            rotation = Quaternion.identity,
            fieldOfView = fieldOfView,
            orthographicSize = 5f,
            nearClipPlane = 0.3f,
        };

        private static CameraShotTiming Timing(float duration, CameraShotStart start = CameraShotStart.Fixed, float delay = 0f)
            => new CameraShotTiming { duration = duration, start = start, delay = delay };

        /// <summary>Draws the way a controller does: what comes back is the picture drawn last from then on.</summary>
        private sealed class Screen
        {
            public readonly CameraShotPlayer player = new CameraShotPlayer();
            public CameraPose basePose = At(0f);
            public CameraPose drawn = At(0f);

            public float Step(float delta) => Step(delta, delta);

            public float Step(float delayDelta, float moveDelta)
            {
                drawn = player.Evaluate(basePose, drawn, delayDelta, moveDelta);
                return drawn.position.x;
            }
        }

        private static void Near(float expected, float actual) => Assert.That(actual, Is.EqualTo(expected).Within(1e-4f));

        [Test]
        public void Idle_DrawsTheBasePose()
        {
            var screen = new Screen { basePose = At(7f) };

            Near(7f, screen.Step(0.1f));

            Assert.That(screen.player.isActive, Is.False);
            Assert.That(screen.player.isTransitioning, Is.False);
        }

        [Test]
        public void FixedStart_CoversTheWayFromTheStartToTheMovingTarget()
        {
            var screen = new Screen();
            var target = 10f;
            screen.player.Play(() => At(target, 40f), Timing(1f));

            Near(0f, screen.Step(0f));
            Near(2.5f, screen.Step(0.25f));
            target = 20f;
            Near(10f, screen.Step(0.25f));
            Near(50f, screen.drawn.fieldOfView);
        }

        [Test]
        public void OffsetStart_KeepsUpWithTheMovingTarget()
        {
            var screen = new Screen();
            var target = 10f;
            screen.player.Play(() => At(target, 40f), Timing(1f, CameraShotStart.Offset));

            Near(0f, screen.Step(0f));
            Near(2.5f, screen.Step(0.25f));
            target = 20f;
            Near(15f, screen.Step(0.25f));
            Near(50f, screen.drawn.fieldOfView);
            Near(20f, screen.Step(0.5f));
        }

        [Test]
        public void Ease_ShapesBothStarts()
        {
            foreach (var start in new[] { CameraShotStart.Fixed, CameraShotStart.Offset })
            {
                var screen = new Screen();
                var timing = Timing(1f, start);
                timing.ease = t => t * t;
                screen.player.Play(() => At(16f), timing);
                screen.Step(0f);

                Near(1f, screen.Step(0.25f));
            }
        }

        [Test]
        public void Arrival_HoldsThePictureAndStopsAsking()
        {
            var screen = new Screen();
            var asked = 0;
            var arrived = 0;
            var target = 10f;
            screen.player.Play(() => { asked++; return At(target); }, Timing(0.5f), () => arrived++);
            screen.Step(0f);
            screen.Step(0.25f);

            Near(10f, screen.Step(0.25f));
            var askedOnArrival = asked;
            target = 30f;
            Near(10f, screen.Step(1f));

            Assert.That(arrived, Is.EqualTo(1));
            Assert.That(asked, Is.EqualTo(askedOnArrival));
            Assert.That(screen.player.isActive, Is.True);
            Assert.That(screen.player.isTransitioning, Is.False);
        }

        [Test]
        public void Replacing_ContinuesFromTheDrawnPicture_AndOnlyTheLastIsNotified()
        {
            var screen = new Screen();
            var first = 0;
            var second = 0;
            screen.player.Play(() => At(10f), Timing(1f), () => first++);
            screen.Step(0f);
            screen.Step(0.5f);

            screen.player.Play(() => At(-5f), Timing(1f), () => second++);
            Near(5f, screen.Step(0f));
            Near(0f, screen.Step(0.5f));
            Near(-5f, screen.Step(0.5f));

            Assert.That(first, Is.EqualTo(0));
            Assert.That(second, Is.EqualTo(1));
        }

        [Test]
        public void Return_EndsOnTheMovingBasePose_AndBecomesInactive()
        {
            var screen = new Screen();
            var returned = 0;
            screen.player.Play(() => At(10f), Timing(0f));
            Near(10f, screen.Step(0f));

            screen.player.Return(Timing(1f), () => returned++);
            Near(10f, screen.Step(0f));
            screen.basePose = At(2f);
            Near(6f, screen.Step(0.5f));
            screen.basePose = At(4f);
            Near(4f, screen.Step(0.5f));

            Assert.That(returned, Is.EqualTo(1));
            Assert.That(screen.player.isActive, Is.False);
            screen.basePose = At(9f);
            Near(9f, screen.Step(0.1f));
        }

        [Test]
        public void Return_WhileIdle_MovesFromTheDrawnPicture()
        {
            var screen = new Screen { drawn = At(8f) };

            screen.player.Return(Timing(1f));
            Assert.That(screen.player.isActive, Is.True);
            Near(8f, screen.Step(0f));
            Near(4f, screen.Step(0.5f));
        }

        [Test]
        public void PlayingFromANotification_IsSafe()
        {
            var screen = new Screen();
            var order = "";
            screen.player.Play(() => At(10f), Timing(0.5f), () =>
            {
                order += "a";
                screen.player.Return(Timing(0.5f), () =>
                {
                    order += "r";
                    screen.player.Play(() => At(-10f), Timing(0.5f), () => order += "b");
                });
            });
            screen.Step(0f);

            Near(10f, screen.Step(0.5f));
            Assert.That(screen.player.isTransitioning, Is.True);
            screen.Step(0f);
            Near(0f, screen.Step(0.5f));
            screen.Step(0f);
            Near(-10f, screen.Step(0.5f));

            Assert.That(order, Is.EqualTo("arb"));
            Assert.That(screen.player.isActive, Is.True);
            Assert.That(screen.player.isTransitioning, Is.False);
        }

        [Test]
        public void DelayAndMove_UseTheirOwnTime()
        {
            var screen = new Screen();
            screen.player.Play(() => At(10f), Timing(1f, delay: 0.5f));

            Near(0f, screen.Step(0.25f, 5f));
            Near(0f, screen.Step(0f, 5f));
            Assert.That(screen.player.isTransitioning, Is.True);
            Near(0f, screen.Step(0.25f, 5f));
            Near(5f, screen.Step(0f, 0.5f));
            Near(10f, screen.Step(0f, 0.5f));
        }

        [Test]
        public void ZeroTime_RepeatsWithoutAdvancingOrAsking()
        {
            var screen = new Screen();
            var asked = 0;
            screen.player.Play(() => { asked++; return At(16f); }, Timing(1f), null,
                (_, drawn, target, progress) => At(Mathf.Lerp(drawn.position.x, target.position.x, progress)));
            screen.Step(0f);
            var first = screen.Step(0.5f);
            var askedSoFar = asked;

            Near(first, screen.Step(0f));
            Near(first, screen.Step(0f));

            Near(8f, first);
            Assert.That(asked, Is.EqualTo(askedSoFar));
        }

        [Test]
        public void ATargetThatThrowsOnTheFirstStep_LeavesThePictureWhereItWas()
        {
            var screen = new Screen { drawn = At(6f) };
            screen.player.Play(() => At(10f), Timing(0f));
            screen.Step(0f);
            screen.drawn = At(6f);
            screen.player.Play(() => throw new System.InvalidOperationException(), Timing(1f));

            Assert.That(() => screen.Step(0f), Throws.InvalidOperationException);

            Near(6f, screen.Step(0f));
        }

        [Test]
        public void Mix_ReceivesTheStartTheDrawnPictureTheTargetAndTheEasedProgress()
        {
            var screen = new Screen { drawn = At(2f) };
            var timing = Timing(1f);
            timing.ease = t => t * t;
            var seen = default((float start, float drawn, float target, float progress));
            screen.player.Play(() => At(10f), timing, null, (start, drawn, target, progress) =>
            {
                seen = (start.position.x, drawn.position.x, target.position.x, progress);
                return At(5f);
            });
            screen.Step(0f);

            screen.Step(0.5f);

            Near(2f, seen.start);
            Near(5f, seen.drawn);
            Near(10f, seen.target);
            Near(0.25f, seen.progress);
        }

        [Test]
        public void ZeroDuration_Cuts()
        {
            var screen = new Screen();
            var arrived = 0;
            screen.player.Play(() => At(10f), default, () => arrived++);

            Near(10f, screen.Step(0f));

            Assert.That(arrived, Is.EqualTo(1));
            Assert.That(screen.player.isTransitioning, Is.False);
        }

        [Test]
        public void Cancel_GivesTheBasePoseBackWithoutNotice()
        {
            var screen = new Screen { basePose = At(3f) };
            var arrived = 0;
            screen.player.Play(() => At(10f), Timing(1f), () => arrived++);
            screen.Step(0f);
            screen.Step(0.5f);

            screen.player.Cancel();

            Near(3f, screen.Step(1f));
            Assert.That(arrived, Is.EqualTo(0));
            Assert.That(screen.player.isActive, Is.False);
        }
    }
}
