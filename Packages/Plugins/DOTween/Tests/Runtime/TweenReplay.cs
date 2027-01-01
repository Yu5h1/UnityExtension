// Reads the Motion delivery verbatim and compares public handle observations with its listed fields.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using NUnit.Framework;
using Yu5h1Lib.Motion;

namespace Yu5h1Lib.Tests
{
    /// <summary>Replays the pinned scalar cases without deriving expected samples or transitions.</summary>
    internal static class TweenReplay
    {
        internal sealed class Settings : Tween.ISettings
        {
            public double Duration { get; set; } = 1;
            public double Delay { get; set; }
            public string Ease { get; set; } = Easing.Linear;
            public int Cycles { get; set; } = 1;
            public Tween.LoopMode LoopMode => Tween.LoopMode.Restart;
            public bool UnscaledTime { get; set; }
        }

        internal static string Hash(string path)
        {
            using var sha = SHA256.Create();
            using var file = File.OpenRead(path);
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
        }

        private static XElement Read(string path)
        {
            using var reader = JsonReaderWriterFactory.CreateJsonReader(File.ReadAllBytes(path), XmlDictionaryReaderQuotas.Max);
            return XElement.Load(reader);
        }

        private static double Number(XElement field) => double.Parse(field.Value, CultureInfo.InvariantCulture);

        public static void Run(string source, Tween.IRunner runner, Action<double> tick, TextWriter trace)
        {
            string manifest = Path.Combine(source, "Documentation/ModuleSpec/manifest.json");
            string hash = Hash(manifest);
            Assert.That(hash, Is.EqualTo("1144bd67fdce12869ae8057e90a182f1d26d4084194f00e62e35c2763bee20e4")
                .Or.EqualTo("915a8a50cfa47d02b02dce73c5323af6980b0d6f3bf5ed894155333e9af2a3d0"));
            trace.WriteLine($"manifest {hash}");
            var files = Read(manifest).Element("files").Elements().ToDictionary(x => (string)x.Attribute("item"), x => x.Value);
            foreach (var path in new[] { "Documentation/ModuleSpec/Tween.md", "Documentation/ModuleSpec/Interpolation.md",
                         "tests/fixtures/tween_control.json", "tests/fixtures/easing.json" })
            {
                Assert.AreEqual(files[path], Hash(Path.Combine(source, path)), path);
                trace.WriteLine($"{path} {files[path]}");
            }

            Tween.Default = runner;
            VerifyCurves(Read(Path.Combine(source, "tests/fixtures/easing.json")), tick, trace);
            var fixture = Read(Path.Combine(source, "tests/fixtures/tween_control.json"));
            Assert.AreEqual("1", (string)fixture.Element("schemaVersion"));
            Assert.AreEqual("1.0.0", (string)fixture.Element("specification"));
            double tolerance = Number(fixture.Element("tolerance").Element("absolute"));
            int cases = 0, steps = 0;
            foreach (var scenario in fixture.Element("cases").Elements())
            {
                steps += RunCase(scenario, tick, tolerance, trace);
                cases++;
            }
            Assert.AreEqual(14, cases);
            Assert.AreEqual(123, steps);
            trace.WriteLine($"PASS {cases} cases {steps} steps tolerance={tolerance:R}");
        }

        private static void VerifyCurves(XElement fixture, Action<double> tick, TextWriter trace)
        {
            double tolerance = Number(fixture.Element("tolerance").Element("absolute"));
            var samples = fixture.Element("cases").Elements().ToArray();
            int played = 0;
            foreach (var sample in samples)
            {
                string name = (string)sample.Element("name");
                string curve = (string)sample.Element("curve");
                double time = Number(sample.Element("input"));
                double expected = Number(sample.Element("output"));
                Assert.AreEqual(expected, Easing.Evaluate(curve, time), tolerance, name);
                if (time < 0 || time > 1)
                    continue;
                double actual = double.NaN;
                var handle = Tween.Create(null, new Settings { Ease = curve }, 0d, 1d, value => actual = value);
                try
                {
                    if (time == 0)
                        handle.Rewind();
                    else
                    {
                        handle.Play();
                        tick(time);
                    }
                    Assert.AreEqual(expected, actual, tolerance, name);
                    trace.WriteLine(FormattableString.Invariant($"curve {name} {actual:R}"));
                    played++;
                }
                finally
                {
                    handle.Stop();
                }
            }
            var rejected = fixture.Element("rejected").Elements().ToArray();
            foreach (var sample in rejected)
                Assert.Catch<ArgumentException>(() => Easing.Evaluate((string)sample.Element("curve"), Number(sample.Element("input"))));
            trace.WriteLine($"PASS Easing {samples.Length} samples {rejected.Length} rejections {played} via runner");
        }

        private static int RunCase(XElement scenario, Action<double> tick, double tolerance, TextWriter trace)
        {
            string name = (string)scenario.Element("name");
            var handles = new Dictionary<string, Observation>();
            var targets = new Dictionary<string, object>();
            int index = 0;
            try
            {
                foreach (var step in scenario.Element("steps").Elements())
                {
                    string op = (string)step.Element("op");
                    string id = (string)step.Element("handle");
                    string key = (string)step.Element("target");
                    object target = null;
                    if (key != null && !targets.TryGetValue(key, out target))
                        targets.Add(key, target = new object());
                    foreach (var observer in handles.Values)
                        observer.Clear();
                    var expect = step.Element("expect");
                    string label = $"{name}/{++index} {op}";
                    trace.WriteLine($"{label} {id ?? key}");
                    switch (op)
                    {
                        case "create":
                            var item = new Observation();
                            if ((bool?)expect?.Element("rejected") == true)
                            {
                                var ex = Assert.Catch<ArgumentException>(() => item.Create(step, target), label);
                                Assert.IsNull(item.Handle, label);
                                Assert.IsEmpty(item.Writes, label);
                                Assert.IsNotEmpty(ex.ParamName, label);
                                trace.WriteLine($"  refused {id} {ex.ParamName}");
                                continue;
                            }
                            item.Create(step, target);
                            handles.Add(id, item);
                            break;
                        case "play": handles[id].Handle.Play(); break;
                        case "playBackwards": handles[id].Handle.PlayBackwards(); break;
                        case "pause": handles[id].Handle.Pause(); break;
                        case "stop": handles[id].Handle.Stop(); break;
                        case "complete": handles[id].Handle.Complete(); break;
                        case "rewind": handles[id].Handle.Rewind(); break;
                        case "setFrom": handles[id].Handle.From = Number(step.Element("value")); break;
                        case "setTo": handles[id].Handle.To = Number(step.Element("value")); break;
                        case "pauseByTarget": Tween.PauseByTarget(target); break;
                        case "stopByTarget": Tween.StopByTarget(target); break;
                        case "tick": tick(Number(step.Element("dt"))); break;
                        default: throw new InvalidDataException(label);
                    }
                    foreach (var pair in handles)
                        pair.Value.Record(pair.Key, trace);
                    if (expect != null)
                        foreach (var entry in expect.Elements())
                            handles[entry.Name.LocalName].Compare(entry, tolerance, label + " " + entry.Name);
                }
                trace.WriteLine($"PASS {name} {index}");
                return index;
            }
            finally
            {
                foreach (var item in handles.Values)
                    item.Handle.Stop();
            }
        }

        private sealed class Observation
        {
            internal Tween.IHandle<double> Handle;
            internal readonly List<double> Writes = new List<double>();
            private readonly List<string> _events = new List<string>();
            private readonly List<string> _order = new List<string>();

            public void Clear()
            {
                Writes.Clear();
                _events.Clear();
                _order.Clear();
            }

            public void Create(XElement step, object target)
            {
                var input = step.Element("settings");
                var settings = new Settings
                {
                    Duration = Number(input.Element("duration")),
                    Delay = Number(input.Element("delay")),
                    Ease = (string)input.Element("ease"),
                    Cycles = (int)input.Element("cycles")
                };
                Handle = Tween.Create(target, settings, Number(step.Element("from")), Number(step.Element("to")), value =>
                {
                    Writes.Add(value);
                    _order.Add("write");
                });
                Handle.Played += () => Event("Played");
                Handle.Rewound += () => Event("Rewound");
                Handle.Completed += () => Event("Completed");
                Handle.StepCompleted += () => Event("StepCompleted");
            }

            private void Event(string name)
            {
                _events.Add(name);
                _order.Add(name);
            }

            public void Record(string id, TextWriter trace)
            {
                string values = string.Join(",", Writes.Select(x => x.ToString("R", CultureInfo.InvariantCulture)));
                trace.WriteLine(FormattableString.Invariant($"  {id} p={Handle.Position:R} playing={Handle.IsPlaying} valid={Handle.IsValid} backwards={Handle.IsBackwards} writes=[{values}] order=[{string.Join(",", _order)}]"));
                Assert.That(_order.Take(Writes.Count), Is.All.EqualTo("write"), id + " write before event");
            }

            public void Compare(XElement entry, double tolerance, string label)
            {
                foreach (var field in entry.Elements())
                {
                    string message = label + " " + field.Name;
                    switch (field.Name.LocalName)
                    {
                        case "playing": Assert.AreEqual((bool)field, Handle.IsPlaying, message); break;
                        case "valid": Assert.AreEqual((bool)field, Handle.IsValid, message); break;
                        case "backwards": Assert.AreEqual((bool)field, Handle.IsBackwards, message); break;
                        case "position": Assert.AreEqual(Number(field), Handle.Position, tolerance, message); break;
                        case "events": CollectionAssert.AreEqual(field.Elements().Select(e => e.Value), _events, message); break;
                        case "writes":
                            var values = field.Elements().Select(Number).ToArray();
                            Assert.AreEqual(values.Length, Writes.Count, message);
                            for (int i = 0; i < values.Length; i++)
                                Assert.AreEqual(values[i], Writes[i], tolerance, message);
                            break;
                        default: throw new InvalidDataException(message);
                    }
                }
            }
        }
    }
}
