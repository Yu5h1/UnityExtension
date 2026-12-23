using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Yu5h1Lib.Tests
{
    /// <summary>
    ///   Sliding loops through <see cref="SlideReporter"/> and <see cref="ContactPresenter"/>. Sound output is muted;
    ///   playback state is still observable.
    /// </summary>
    public class SlideSoundTests
    {
        private static readonly int[] Rates = { 30, 60, 100, 110, 120, 144, 165, 240, 500, 1000, 0 };
        private static readonly int[] Varying = { 30, 45, 60, 90, 144, 240, 600, 1000 };
        private static readonly Vector3 Size = new Vector3(0.3f, 0.1f, 0.2f);

        private readonly List<Object> _created = new List<Object>();
        private ContactPresenter _presenter;
        private SurfaceProfile _soft;
        private float _volume;

        [SetUp]
        public void SetUp()
        {
            _volume = AudioListener.volume;
            AudioListener.volume = 0f;
            foreach (ContactPresenter leftover in ObjectUtility.FindObjects<ContactPresenter>())
            {
                Object.DestroyImmediate(leftover.gameObject);
            }
            ContactPresenter.RemoveInstanceCache();
            _soft = Create(ScriptableObject.CreateInstance<SurfaceProfile>());
            _soft.SlideClip = Create(AudioClip.Create("slide", 44100, 1, 44100, false));
            Create(new GameObject("Listener")).AddComponent<AudioListener>();
            _presenter = Create(new GameObject("Presenter")).AddComponent<ContactPresenter>();
            GameObject floor = Create(GameObject.CreatePrimitive(PrimitiveType.Cube));
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(200f, 1f, 200f);
            floor.AddComponent<Surface>().Profile = _soft;
            Physics.SyncTransforms();
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureDeltaTime = 0f;
            foreach (Object item in _created)
            {
                if (item != null) Object.DestroyImmediate(item);
            }
            _created.Clear();
            ContactPresenter.RemoveInstanceCache();
            AudioListener.volume = _volume;
        }

        private T Create<T>(T item) where T : Object
        {
            _created.Add(item);
            return item;
        }

        /// <summary>A box that is only drawn and placed, as a mirrored one is.</summary>
        private GameObject Placed(float x, float z)
        {
            GameObject box = Create(GameObject.CreatePrimitive(PrimitiveType.Cube));
            Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.localScale = Size;
            box.transform.position = new Vector3(x, Size.y * 0.5f, z);
            box.AddComponent<Surface>().Profile = _soft;
            box.AddComponent<Rigidbody>().isKinematic = true;
            box.AddComponent<SlideReporter>();
            return box;
        }

        private int Sounding => _presenter.SlideVoices.Count(voice => voice.isPlaying && voice.volume > 0f);

        /// <summary>Runs frames at a rate for some seconds, moving things before each.</summary>
        private static IEnumerator Run(int rate, float seconds, System.Action<float, float> move, System.Action<float> look)
        {
            var random = new System.Random(rate + 1);
            float time = 0f;
            while (time < seconds)
            {
                float deltaTime = 1f / (rate > 0 ? rate : Varying[random.Next(Varying.Length)]);
                Time.captureDeltaTime = deltaTime;
                move(time, deltaTime);
                yield return null;
                time += Time.deltaTime;
                look(time);
            }
        }

        [UnityTest]
        public IEnumerator APlacedThingSoundsAllTheWayAndFadesWhenItStops([ValueSource(nameof(Rates))] int rate)
        {
            GameObject box = Placed(0f, 0f);
            yield return null;
            int silent = 0;
            float quietAt = -1f;
            yield return Run(rate, 3f,
                (time, deltaTime) =>
                {
                    if (time < 2f) box.transform.position += Vector3.right * (2f * deltaTime);
                },
                time =>
                {
                    if (time > 0.3f && time < 2f && Sounding == 0) silent++;
                    if (time > 2f && quietAt < 0f && Sounding == 0) quietAt = time;
                });
            Assert.AreEqual(0, silent, "Unbroken while it moves.");
            Assert.That(quietAt, Is.InRange(2.05f, 2.8f), "Fades out once it stops.");
        }

        [UnityTest]
        public IEnumerator APushedBodySoundsWhileItIsPushed()
        {
            GameObject box = Create(new GameObject("Box"));
            box.transform.position = new Vector3(0f, Size.y * 0.5f, 0f);
            box.AddComponent<BoxCollider>().size = Size;
            box.AddComponent<Surface>().Profile = _soft;
            var drawn = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(drawn.GetComponent<Collider>());
            drawn.transform.SetParent(box.transform, false);
            drawn.transform.localScale = Size;
            Rigidbody body = box.AddComponent<Rigidbody>();
            box.AddComponent<SlideReporter>();
            Physics.SyncTransforms();

            float end = Time.time + 2f;
            float from = Time.time + 0.6f;
            int silent = 0;
            while (Time.time < end)
            {
                body.linearVelocity = new Vector3(1.5f, body.linearVelocity.y, 0f);
                yield return null;
                if (Time.time > from && Sounding == 0) silent++;
            }
            Assert.AreEqual(0, silent);
            body.linearVelocity = Vector3.zero;
            yield return new WaitForSeconds(0.8f);
            Assert.AreEqual(0, Sounding);
        }

        [UnityTest]
        public IEnumerator SwitchedOffOrMovedAwayItIsCutAtOnce()
        {
            GameObject box = Placed(0f, 0f);
            System.Action<float, float> move = (_, deltaTime) => box.transform.position += Vector3.right * (2f * deltaTime);
            yield return Run(60, 0.5f, move, _ => { });
            Assert.Greater(Sounding, 0);
            box.GetComponent<SlideReporter>().enabled = false;
            Assert.AreEqual(0, _presenter.SlideVoices.Count(voice => voice.isPlaying), "Switched off.");

            box.GetComponent<SlideReporter>().enabled = true;
            yield return Run(60, 0.5f, move, _ => { });
            Assert.Greater(Sounding, 0);
            box.transform.position += Vector3.forward * 5f;
            yield return null;
            Assert.AreEqual(0, _presenter.SlideVoices.Count(voice => voice.isPlaying), "Moved away.");
        }

        [UnityTest]
        public IEnumerator LyingStillOrSpinningOnTheSpotIsQuiet()
        {
            Placed(0f, 0f);
            GameObject spun = Placed(2f, 0f);
            int heard = 0;
            yield return Run(60, 1f, (_, deltaTime) => spun.transform.Rotate(0f, 720f * deltaTime, 0f),
                _ => heard += Sounding);
            Assert.AreEqual(0, heard);
        }

        [UnityTest]
        public IEnumerator SlidingUnderWaterIsQuiet()
        {
            GameObject sheet = Create(new GameObject("Water"));
            sheet.transform.position = new Vector3(0f, Size.y * 2f, 0f);
            sheet.AddComponent<Surface>().Profile = _soft;
            sheet.AddComponent<WaterArea>().Size = new Vector2(20f, 20f);
            GameObject box = Placed(0f, 0f);
            int heard = 0;
            yield return Run(60, 1f, (_, deltaTime) => box.transform.position += Vector3.right * (2f * deltaTime),
                _ => heard += Sounding);
            Assert.AreEqual(0, heard);
        }

        [UnityTest]
        public IEnumerator ManyThingsSlidingKeepToTheVoiceLimit()
        {
            List<GameObject> boxes = Enumerable.Range(0, 10).Select(i => Placed(0f, i)).ToList();
            yield return Run(60, 0.5f,
                (_, deltaTime) => boxes.ForEach(box => box.transform.position += Vector3.right * (2f * deltaTime)),
                _ => { });
            Assert.AreEqual(_presenter.MaxSlideVoices, _presenter.SlideVoices.Count);
            Assert.AreEqual(_presenter.MaxSlideVoices, Sounding);
        }
    }
}
