using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Yu5h1Lib.Tests
{
    /// <summary>
    ///   Rigidbody contacts through <see cref="RigidbodyContactReporter"/> and <see cref="ContactPresenter"/>,
    ///   stepped by the real physics loop. Sound output is muted; playback state is still observable.
    /// </summary>
    public class SurfaceContactTests
    {
        private const float BoxMass = 1.5f;
        private static readonly Vector3 BoxSize = new Vector3(0.3f, 0.1f, 0.2f);

        private readonly List<Object> _created = new List<Object>();
        private readonly List<ContactPresenter.Presentation> _presented = new List<ContactPresenter.Presentation>();
        private ContactPresenter _presenter;
        private SurfaceProfile _soft;
        private SurfaceProfile _hard;
        private float _volume;
        private static int _scenes;

        /// <summary>
        ///   Each test starts in an empty scene of its own, whatever an earlier test left loaded. The scene of the
        ///   test runner stays: unloading it would end the run without a result.
        /// </summary>
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            Scene clean = SceneManager.CreateScene($"SurfaceContactTests{_scenes++}");
            SceneManager.SetActiveScene(clean);
            for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
            {
                Scene other = SceneManager.GetSceneAt(i);
                if (other != clean && other.isLoaded && !HoldsTestRunner(other)) yield return SceneManager.UnloadSceneAsync(other);
            }
            _volume = AudioListener.volume;
            AudioListener.volume = 0f;
            _soft = Profile("soft", 0.6f, false);
            _hard = Profile("hard", 1f, true);
            foreach (ContactPresenter leftover in ObjectUtility.FindObjects<ContactPresenter>())
            {
                Object.DestroyImmediate(leftover.gameObject);
            }
            ContactPresenter.RemoveInstanceCache();
            Create(new GameObject("Listener")).AddComponent<AudioListener>();
            _presenter = Create<GameObject>(new GameObject("Presenter")).AddComponent<ContactPresenter>();
            _presented.Clear();
            _presenter.Presented += _presented.Add;
        }

        private static bool HoldsTestRunner(Scene scene)
        {
            return scene.GetRootGameObjects().Any(root => root.GetComponents<MonoBehaviour>()
                .Any(item => item != null && item.GetType().Assembly == typeof(UnityTestAttribute).Assembly));
        }

        [TearDown]
        public void TearDown()
        {
            foreach (Object item in _created)
            {
                if (item != null) Object.DestroyImmediate(item);
            }
            _created.Clear();
            ContactPresenter.RemoveInstanceCache();
            AudioListener.volume = _volume;
        }

        [UnityTest]
        public IEnumerator FlatDrop_ReportsTheFallSpeed_Once()
        {
            Floor(_hard);
            foreach (float height in new[] { 0.5f, 1f, 2f })
            {
                _presented.Clear();
                GameObject box = Box(height, _soft);
                yield return WaitForPhysics(1.5f);

                Assert.GreaterOrEqual(_presented.Count, 1);
                Assert.AreEqual(1, _presented.Count(item => item.Contact.Energy * 10f > _presented[0].Contact.Energy),
                    $"One flat drop from {height} m strikes once; only a small rebound may follow: " + string.Join("; ",
                        _presented.Select(item => $"v={item.Contact.Speed:F2} m={item.Contact.EffectiveMass:F2}")));
                float expected = Mathf.Sqrt(2f * -Physics.gravity.y * height);
                Assert.That(_presented[0].Contact.Speed, Is.EqualTo(expected).Within(expected * 0.1f));
                Assert.That(_presented[0].Contact.EffectiveMass, Is.EqualTo(BoxMass).Within(BoxMass * 0.1f));
                Object.DestroyImmediate(box);
                yield return WaitForPhysics(0.2f);
            }
        }

        [UnityTest]
        public IEnumerator RestingBox_StaysSilent_ForTenSeconds()
        {
            Floor(_hard);
            Box(0f, _soft);
            yield return WaitForPhysics(10f);

            Assert.AreEqual(0, _presented.Count);
        }

        [UnityTest]
        public IEnumerator HigherDrop_IsLouder_AndBothSidesAnswerWithTheirOwnClips()
        {
            Floor(_hard);
            GameObject low = Box(0.3f, _soft);
            yield return WaitForPhysics(1f);
            Object.DestroyImmediate(low);
            Box(1.5f, _soft);
            yield return WaitForPhysics(1.5f);

            Assert.AreEqual(2, _presented.Count);
            Assert.Greater(_presented[1].FirstVolume, _presented[0].FirstVolume * 1.5f);
            StringAssert.StartsWith("soft", _presented[1].FirstClip.name);
            StringAssert.StartsWith("hard", _presented[1].SecondClip.name);
            Assert.IsFalse(_presented[0].Heavy);
            Assert.IsTrue(_presented[1].Heavy);
        }

        [UnityTest]
        public IEnumerator Sparks_NeedTwoHardSides()
        {
            _presenter.Sparks = Create<GameObject>(new GameObject("Sparks")).AddComponent<ParticleSystem>();
            _soft.Sparks = true;
            Floor(_soft);
            GameObject onSoft = Box(1f, _hard);
            yield return WaitForPhysics(1.2f);
            Assert.AreEqual(0, _presented[0].Sparks);

            Object.DestroyImmediate(onSoft);
            foreach (Object item in _created)
            {
                if (item is GameObject floor && floor != null && floor.name == "Floor") Object.DestroyImmediate(floor);
            }
            Floor(_hard);
            Box(1f, _hard);
            yield return WaitForPhysics(1.2f);
            Assert.Greater(_presented[1].Sparks, 0);
        }

        [UnityTest]
        public IEnumerator TwoFallingBodies_ReportTheirPairOnce()
        {
            Floor(_hard);
            Box(0f, _soft);
            yield return WaitForPhysics(0.5f);
            _presented.Clear();
            Box(1f, _hard);
            yield return WaitForPhysics(1f);

            int between = 0;
            foreach (ContactPresenter.Presentation presentation in _presented)
            {
                if (presentation.Contact.Second is Rigidbody && between++ == 0)
                {
                    Assert.That(presentation.Contact.EffectiveMass, Is.EqualTo(BoxMass * 0.5f).Within(BoxMass * 0.05f));
                }
            }
            Assert.AreEqual(1, between, "Both reporters see one collision; it must sound once.");
        }

        [UnityTest]
        public IEnumerator IgnoredPair_StaysSilent()
        {
            GameObject floor = Floor(_hard);
            GameObject box = Box(1f, _soft);
            box.AddComponent<IgnoreOnContact>().Target = floor.GetComponent<Collider>();
            yield return WaitForPhysics(1.5f);

            Assert.AreEqual(0, _presented.Count);
        }

        [UnityTest]
        public IEnumerator ManyContactsAtOnce_StayWithinTheVoiceLimit()
        {
            _presenter.MaxVoices = 6;
            Floor(_hard);
            for (int i = 0; i < 12; i++)
            {
                Box(1f, _soft).transform.position += Vector3.right * (i - 6) * 0.5f;
            }
            Physics.SyncTransforms();
            yield return WaitForPhysics(1.2f);

            Assert.AreEqual(12, _presented.Count);
            Assert.AreEqual(6, _presenter.Voices.Count);
        }

        [UnityTest]
        public IEnumerator SlowContact_AndRepeatOfOnePair_AreSilent()
        {
            yield return null;
            var first = Create<GameObject>(new GameObject("First"));
            var second = Create<GameObject>(new GameObject("Second"));
            var contact = new SurfaceContact
            {
                First = first, Second = second, FirstSurface = _soft, SecondSurface = _hard,
                FirstMass = BoxMass, EffectiveMass = BoxMass, Normal = Vector3.up, Speed = 0.3f
            };
            _presenter.Report(contact);
            yield return null;
            Assert.AreEqual(0, _presented.Count, "A contact slower than the threshold must be silent.");

            contact.Speed = 2f;
            _presenter.Report(contact);
            yield return null;
            _presenter.Report(contact);
            yield return null;
            Assert.AreEqual(1, _presented.Count, "The same pair must not sound twice within the interval.");

            contact.Speed = 2.6f;
            _presenter.Report(contact);
            yield return null;
            Assert.AreEqual(1, _presented.Count, "A repeat less than three decibels stronger stays quiet.");

            contact.Speed = 3f;
            _presenter.Report(contact);
            yield return null;
            Assert.AreEqual(2, _presented.Count, "A repeat heard as louder must still sound.");
        }

        [UnityTest]
        public IEnumerator FirstHeavyStrikeOfAPair_SoundsEvenWhenBarelyStronger()
        {
            yield return null;
            var contact = new SurfaceContact
            {
                First = Create<GameObject>(new GameObject("First")),
                Second = Create<GameObject>(new GameObject("Second")),
                FirstSurface = _hard, SecondSurface = _hard, FirstMass = BoxMass, EffectiveMass = BoxMass,
                Normal = Vector3.up, Speed = 2.5f
            };
            _presenter.Report(contact);
            yield return null;
            contact.Speed = 3f;
            _presenter.Report(contact);
            yield return null;

            Assert.AreEqual(2, _presented.Count);
            Assert.IsFalse(_presented[0].Heavy);
            Assert.IsTrue(_presented[1].Heavy);
        }

        [UnityTest]
        public IEnumerator TiltedRod_IsHeardWhenItSlapsDownWithoutLettingGo()
        {
            Floor(_hard);
            Rod(35f);
            yield return WaitForPhysics(1.5f);

            float firstTouch = Mathf.Sqrt(2f * -Physics.gravity.y);
            Assert.That(_presented[0].Contact.Speed, Is.EqualTo(firstTouch).Within(firstTouch * 0.1f));
            Assert.Greater(_presented.Max(item => item.Contact.Speed), firstTouch * 1.3f);
        }

        /// <summary>
        ///   Contacts are read on every step, so what only touches, slides or rolls must stay below the threshold.
        ///   The distances only show that the bodies did move; how far a box dragged along a wall gets varies from
        ///   run to run, between about 2.7 and 4 metres.
        /// </summary>
        [UnityTest]
        public IEnumerator SlidRolledRubbedAndCarriedBodies_StaySilent()
        {
            Floor(_hard);
            Rigidbody shoved = Box(0f, _soft).GetComponent<Rigidbody>();
            GameObject ball = Create(GameObject.CreatePrimitive(PrimitiveType.Sphere));
            ball.transform.position = new Vector3(0f, 0.5f, 3f);
            ball.AddComponent<Surface>().Profile = _soft;
            ball.AddComponent<RigidbodyContactReporter>();
            Rigidbody rolled = ball.AddComponent<Rigidbody>();
            GameObject wall = Floor(_hard);
            wall.name = "Wall";
            wall.transform.localScale = new Vector3(20f, 1f, 1f);
            wall.transform.position = new Vector3(0f, 0.5f, -2f);
            Rigidbody rubbed = Box(0f, _soft).GetComponent<Rigidbody>();
            rubbed.position = rubbed.transform.position = new Vector3(0f, BoxSize.y * 0.5f, -2f - 0.5f - BoxSize.z * 0.5f);
            Rigidbody carrier = Box(0f, _soft).GetComponent<Rigidbody>();
            carrier.position = carrier.transform.position = new Vector3(0f, BoxSize.y * 0.5f, -6f);
            Rigidbody load = Box(BoxSize.y, _hard).GetComponent<Rigidbody>();
            load.position = load.transform.position = new Vector3(0f, BoxSize.y * 1.5f, -6f);
            Physics.SyncTransforms();
            yield return WaitForPhysics(1f);

            _presented.Clear();
            rolled.linearVelocity = Vector3.right * 3f;
            rolled.angularVelocity = Vector3.back * 6f;
            float end = Time.fixedTime + 2f;
            while (Time.fixedTime < end)
            {
                shoved.AddForce(Vector3.right * 20f);
                rubbed.AddForce(Vector3.forward * 5f);
                rubbed.linearVelocity = new Vector3(2f, rubbed.linearVelocity.y, rubbed.linearVelocity.z);
                carrier.linearVelocity = new Vector3(1f, carrier.linearVelocity.y, carrier.linearVelocity.z);
                yield return new WaitForFixedUpdate();
            }
            yield return null;

            Assert.Greater(shoved.position.x, 1f);
            Assert.Greater(rubbed.position.x, 2f);
            Assert.Greater(load.position.x, 1f);
            Assert.AreEqual(0, _presented.Count, string.Join("; ",
                _presented.Select(item => $"{item.Contact.First.name} v={item.Contact.Speed:F2}")));
        }

        [Test]
        public void OnlyWhatIsUnderWaterIsCovered()
        {
            var sheet = new GameObject("Water");
            try
            {
                sheet.transform.position = new Vector3(5f, 0.12f, 0f);
                var area = sheet.AddComponent<WaterArea>();
                area.Size = new Vector2(4f, 6f);

                var under = new SurfaceContact { Point = new Vector3(6f, 0f, 2f) };
                Assert.IsTrue(WaterArea.Cover(ref under));
                Assert.AreSame(sheet.transform, under.Second);
                Assert.AreEqual(0.12f, under.Point.y, 1e-4f);

                var above = new SurfaceContact { Point = new Vector3(6f, 0.5f, 2f) };
                var beside = new SurfaceContact { Point = new Vector3(8f, 0f, 2f) };
                Assert.IsFalse(WaterArea.Cover(ref above));
                Assert.IsFalse(WaterArea.Cover(ref beside));
            }
            finally
            {
                Object.DestroyImmediate(sheet);
            }
        }

        [UnityTest]
        public IEnumerator StrikeAtOneEnd_BringsOnlyPartOfTheMass()
        {
            Floor(_hard);
            Rod(35f);
            yield return WaitForPhysics(0.7f);

            Assert.That(_presented[0].Contact.EffectiveMass, Is.InRange(BoxMass * 0.2f, BoxMass * 0.7f));
        }

        [UnityTest]
        public IEnumerator CollidersOfOneBody_ShareOneStrike()
        {
            Floor(_hard);
            GameObject pair = Box(1f, _soft);
            var first = pair.GetComponent<BoxCollider>();
            first.center = Vector3.left * BoxSize.x;
            var second = pair.AddComponent<BoxCollider>();
            second.size = BoxSize;
            second.center = Vector3.right * BoxSize.x;
            Physics.SyncTransforms();
            yield return WaitForPhysics(1.2f);

            Assert.AreEqual(1, _presented.Count);
            Assert.That(_presented[0].Contact.EffectiveMass, Is.EqualTo(BoxMass).Within(BoxMass * 0.1f));
        }

        /// <summary>
        ///   A platform that turns without a reporter seems to close in on what it carries, since nothing tells the
        ///   reporter of the load about its turning. No impulse comes with that approach.
        /// </summary>
        [UnityTest]
        public IEnumerator BoxesCarriedByASeesawOrATurntable_StaySilent([Values(false, true)] bool reports)
        {
            foreach (bool seesaw in new[] { true, false })
            {
                Rigidbody platform = Platform(reports);
                var boxes = new List<Rigidbody>();
                float[] masses = { 0.5f, 1f, 20f, 0.5f, 5f };
                for (int i = 0; i < masses.Length; i++)
                {
                    GameObject box = Box(1f, _soft);
                    Vector3 size = i % 2 == 0 ? Vector3.one * 0.2f : new Vector3(0.6f, 0.02f, 0.6f);
                    box.GetComponent<BoxCollider>().size = size;
                    var body = box.GetComponent<Rigidbody>();
                    body.mass = masses[i];
                    body.position = box.transform.position = new Vector3((i - 2) * 1.2f, 1.001f + size.y * 0.5f, 0f);
                    boxes.Add(body);
                }
                Physics.SyncTransforms();
                yield return WaitForPhysics(1f);

                _presented.Clear();
                float start = Time.fixedTime;
                while (Time.fixedTime - start < 6f)
                {
                    float time = Time.fixedTime - start + Time.fixedDeltaTime;
                    float ease = Mathf.Min(1f, time / 2.4f);
                    platform.MoveRotation(seesaw
                        ? Quaternion.Euler(0f, 0f, ease * 14f * Mathf.Sin(time * Mathf.PI * 2f / 2.4f))
                        : Quaternion.Euler(0f, ease * 40f * time, 0f));
                    yield return new WaitForFixedUpdate();
                }
                yield return null;

                Assert.AreEqual(0, _presented.Count, (seesaw ? "Seesaw: " : "Turntable: ") + string.Join("; ",
                    _presented.Select(item => $"v={item.Contact.Speed:F2} m={item.Contact.EffectiveMass:F3}")));
                Object.DestroyImmediate(platform.gameObject);
                foreach (Rigidbody box in boxes) Object.DestroyImmediate(box.gameObject);
                yield return WaitForPhysics(0.2f);
            }
        }

        /// <summary>Stands in for a rule that tells the physics to ignore a pair as soon as it touches.</summary>
        private class IgnoreOnContact : MonoBehaviour
        {
            public Collider Target;

            private void OnCollisionEnter(Collision collision)
            {
                Physics.IgnoreCollision(GetComponent<Collider>(), Target);
            }
        }

        private static IEnumerator WaitForPhysics(float seconds)
        {
            float end = Time.fixedTime + seconds;
            while (Time.fixedTime < end) yield return new WaitForFixedUpdate();
            yield return null;
        }

        /// <summary>A thin metre-long bar whose lower end starts one metre above the floor.</summary>
        private void Rod(float angle)
        {
            GameObject rod = Box(1f, _soft);
            rod.GetComponent<BoxCollider>().size = new Vector3(1f, 0.02f, 0.08f);
            rod.GetComponent<Rigidbody>().collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rod.transform.SetPositionAndRotation(
                new Vector3(0f, 1f + 0.5f * Mathf.Sin(angle * Mathf.Deg2Rad) + 0.02f, 0f),
                Quaternion.Euler(0f, 0f, angle));
            Physics.SyncTransforms();
        }

        /// <summary>A kinematic board whose top face is one metre above the origin.</summary>
        private Rigidbody Platform(bool reports)
        {
            GameObject platform = Create(GameObject.CreatePrimitive(PrimitiveType.Cube));
            platform.name = "Platform";
            platform.transform.position = new Vector3(0f, 0.9f, 0f);
            platform.transform.localScale = new Vector3(6f, 0.2f, 2f);
            platform.AddComponent<Surface>().Profile = _hard;
            if (reports) platform.AddComponent<RigidbodyContactReporter>();
            Rigidbody body = platform.AddComponent<Rigidbody>();
            body.isKinematic = true;
            Physics.SyncTransforms();
            return body;
        }

        private T Create<T>(T item) where T : Object
        {
            _created.Add(item);
            return item;
        }

        private SurfaceProfile Profile(string name, float hardness, bool sparks)
        {
            SurfaceProfile profile = Create(ScriptableObject.CreateInstance<SurfaceProfile>());
            profile.Hardness = hardness;
            profile.Sparks = sparks;
            profile.ReferenceMass = BoxMass;
            profile.LightClips = new[] { Clip(name + "-light") };
            profile.HeavyClips = new[] { Clip(name + "-heavy") };
            return profile;
        }

        private AudioClip Clip(string name)
        {
            AudioClip clip = Create(AudioClip.Create(name, 22050, 1, 44100, false));
            clip.SetData(new float[22050], 0);
            return clip;
        }

        private GameObject Floor(SurfaceProfile surface)
        {
            GameObject floor = Create(GameObject.CreatePrimitive(PrimitiveType.Cube));
            floor.name = "Floor";
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(20f, 1f, 20f);
            floor.AddComponent<Surface>().Profile = surface;
            Physics.SyncTransforms();
            return floor;
        }

        /// <summary>A box whose lowest face starts <paramref name="height"/> above the floor.</summary>
        private GameObject Box(float height, SurfaceProfile surface)
        {
            GameObject box = Create(new GameObject("Box"));
            box.transform.position = new Vector3(0f, height + BoxSize.y * 0.5f, 0f);
            box.AddComponent<BoxCollider>().size = BoxSize;
            box.AddComponent<Surface>().Profile = surface;
            box.AddComponent<RigidbodyContactReporter>();
            Rigidbody body = box.AddComponent<Rigidbody>();
            body.mass = BoxMass;
            return box;
        }
    }
}
