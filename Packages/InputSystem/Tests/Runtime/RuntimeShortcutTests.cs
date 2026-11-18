// Exercises the shared service against native Input Actions and an injected keyboard.
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Yu5h1Lib.Tests
{
    /// <summary>Verifies shortcut editing, capture and ownership using the actual runtime backend.</summary>
    public class RuntimeShortcutTests
    {
        private readonly List<InputAction> _actions = new List<InputAction>();
        private ShortcutService _service;
        private Keyboard _keyboard;
        private InputSettings.BackgroundBehavior _background;
        private InputSettings.EditorInputBehaviorInPlayMode _editorInput;

        [SetUp]
        public void SetUp()
        {
            _background = InputSystem.settings.backgroundBehavior;
            _editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _service = new ShortcutService();
        }

        [TearDown]
        public void TearDown()
        {
            _service.Dispose();
            foreach (var action in _actions) action.Dispose();
            _actions.Clear();
            InputSystem.RemoveDevice(_keyboard);
            InputSystem.settings.backgroundBehavior = _background;
            InputSystem.settings.editorInputBehaviorInPlayMode = _editorInput;
        }

        [UnityTest]
        public IEnumerator RebindDispatchesOnlyTheNewKeyWithoutFiringDuringCapture()
        {
            var loopCalls = 0;
            var otherCalls = 0;
            var action = Register("scroll.loop", "l", () => loopCalls++);
            Register("scroll.other", "o", () => otherCalls++);
            yield return Press(Key.L);
            Assert.That(loopCalls, Is.EqualTo(1));

            ShortcutEditResult? completion = null;
            var notifications = 0;
            _service.Changed += () => notifications++;
            Assert.That(_service.StartRecording("scroll.loop", result => completion = result), Is.EqualTo(ShortcutEditResult.Success));
            Assert.That(_service.RecordingId, Is.EqualTo("scroll.loop"));
            Assert.That(action.enabled, Is.False);
            yield return Press(Key.N);
            Assert.That(completion, Is.EqualTo(ShortcutEditResult.Success));
            Assert.That(_service.RecordingId, Is.Null);
            Assert.That(action.bindings[0].overridePath, Is.EqualTo("<Keyboard>/n"));
            Assert.That(notifications, Is.EqualTo(2));
            Assert.That(loopCalls, Is.EqualTo(1));

            yield return Press(Key.L);
            Assert.That(loopCalls, Is.EqualTo(1));
            yield return Press(Key.N);
            Assert.That(loopCalls, Is.EqualTo(2));
            yield return Press(Key.O);
            Assert.That(otherCalls, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ConflictingCapturePreservesBindingsAndDoesNotRunEitherCommand()
        {
            var calls = 0;
            var first = Register("first", "a", () => calls++, "scroll");
            Register("second", "b", () => calls++, "scroll");
            _service.ActiveScope = "scroll";

            ShortcutEditResult? completion = null;
            _service.StartRecording("first", result => completion = result);
            Assert.That(_service.StartRecording("second"), Is.EqualTo(ShortcutEditResult.RecordingInProgress));
            yield return Press(Key.B);
            Assert.That(completion, Is.EqualTo(ShortcutEditResult.Conflict));
            Assert.That(first.bindings[0].overridePath, Is.Null);
            Assert.That(calls, Is.Zero);
            yield return Press(Key.B);
            Assert.That(calls, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ScopeChangesAndCancellationRestoreDispatch()
        {
            var scrollCalls = 0;
            var chatCalls = 0;
            var scroll = Register("scroll.loop", "l", () => scrollCalls++, "scroll");
            Register("chat.latest", "l", () => chatCalls++, "chat");
            Assert.That(scroll.enabled, Is.False);
            _service.ActiveScope = "scroll";
            yield return Press(Key.L);
            Assert.That(scrollCalls, Is.EqualTo(1));
            Assert.That(chatCalls, Is.Zero);

            ShortcutEditResult? completion = null;
            _service.StartRecording("scroll.loop", result => completion = result);
            Assert.That(_service.CancelRecording(), Is.True);
            Assert.That(completion, Is.EqualTo(ShortcutEditResult.Cancelled));
            Assert.That(scroll.bindings[0].overridePath, Is.Null);
            yield return Press(Key.L);
            Assert.That(scrollCalls, Is.EqualTo(2));

            completion = null;
            _service.StartRecording("scroll.loop", result => completion = result);
            _service.ActiveScope = "chat";
            Assert.That(completion, Is.EqualTo(ShortcutEditResult.Cancelled));
            Assert.That(scroll.enabled, Is.False);
            yield return Press(Key.L);
            Assert.That(scrollCalls, Is.EqualTo(2));
            Assert.That(chatCalls, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator HostCanSaveAndRestoreClearedAndChangedBindingsById()
        {
            Register("scroll.loop", "l", () => { });
            Register("scroll.next", "n", () => { });
            Assert.That(_service.SetOverride("scroll.loop", ""), Is.EqualTo(ShortcutEditResult.Success));
            Assert.That(_service.SetOverride("scroll.next", "<Keyboard>/l"), Is.EqualTo(ShortcutEditResult.Success));
            var stored = new Dictionary<string, string>();
            foreach (var command in _service.Commands) stored.Add(command.Id, command.OverridePath);
            _service.Dispose();
            _service = new ShortcutService();

            var loopCalls = 0;
            var nextCalls = 0;
            Register("scroll.next", "n", () => nextCalls++, initialOverridePath: stored["scroll.next"]);
            Register("scroll.loop", "l", () => loopCalls++, initialOverridePath: stored["scroll.loop"]);
            yield return Press(Key.L);
            yield return Press(Key.N);
            Assert.That(loopCalls, Is.Zero);
            Assert.That(nextCalls, Is.EqualTo(1));
            Assert.That(_service.SetOverride("scroll.loop", null), Is.EqualTo(ShortcutEditResult.Conflict));
            Assert.That(_service.SetOverride("scroll.next", null), Is.EqualTo(ShortcutEditResult.Success));
            Assert.That(_service.SetOverride("scroll.loop", null), Is.EqualTo(ShortcutEditResult.Success));
            Assert.That(_service.TryGet("scroll.loop", out var state), Is.True);
            Assert.That(state.OverridePath, Is.Null);
            Assert.That(state.EffectivePath, Is.EqualTo("<Keyboard>/l"));
            yield return Press(Key.L);
            Assert.That(loopCalls, Is.EqualTo(1));
        }

        [Test]
        public void LockedInvalidAndOverlappingBindingsAreRejected()
        {
            Register("global.help", "h", () => { }, lockedReason: "Reserved");
            var scroll = Register("scroll.loop", "l", () => { }, "scroll");
            Assert.That(_service.TryGet("global.help", out var state), Is.True);
            Assert.That(state.LockedReason, Is.EqualTo("Reserved"));
            Assert.That(_service.StartRecording("global.help"), Is.EqualTo(ShortcutEditResult.Locked));
            Assert.That(_service.SetOverride("global.help", ""), Is.EqualTo(ShortcutEditResult.Locked));
            Assert.That(_service.SetOverride("scroll.loop", "<keyboard>/H"), Is.EqualTo(ShortcutEditResult.Conflict));
            Assert.That(_service.SetOverride("scroll.loop", "<Keyboard>/"), Is.EqualTo(ShortcutEditResult.InvalidBinding));
            Assert.That(_service.SetOverride("scroll.loop", "<Keyboard>/anyKey"), Is.EqualTo(ShortcutEditResult.InvalidBinding));
            Assert.That(_service.SetOverride("missing", ""), Is.EqualTo(ShortcutEditResult.NotFound));
            Assert.That(scroll.bindings[0].overridePath, Is.Null);
        }

        [Test]
        public void UnregisterAndDisposeReleaseActionsAndRecording()
        {
            var action = Register("scroll.loop", "l", () => { });
            var other = Register("scroll.next", "n", () => { });
            ShortcutEditResult? completion = null;
            _service.StartRecording("scroll.loop", result => completion = result);
            Assert.That(_service.Unregister("scroll.loop"), Is.True);
            Assert.That(completion, Is.EqualTo(ShortcutEditResult.Cancelled));
            Assert.That(_service.TryGet("scroll.loop", out _), Is.False);
            Assert.That(action.enabled, Is.False);
            Assert.That(other.enabled, Is.True);
            completion = null;
            Assert.That(_service.StartRecording("scroll.next", result => completion = result), Is.EqualTo(ShortcutEditResult.Success));
            _service.Dispose();
            Assert.That(other.enabled, Is.False);
            Assert.That(_service.RecordingId, Is.Null);
            Assert.That(completion, Is.EqualTo(ShortcutEditResult.Cancelled));
            Assert.That(_service.Commands, Is.Empty);
            _service.Dispose();
        }

        [Test]
        public void DuplicateIdSourceAndConflictsLeaveRegistrationUnchanged()
        {
            var action = Register("scroll.loop", "l", () => { }, "scroll");
            Assert.Throws<System.ArgumentException>(() => Register("scroll.loop", "m", () => { }, "scroll"));
            Assert.Throws<System.ArgumentException>(() =>
                _service.Register("other", "Other", new InputSystemShortcutBinding(action), () => { }, "chat"));
            Assert.Throws<System.ArgumentException>(() => Register("scroll.duplicate", "l", () => { }, "scroll"));
            Assert.That(_service.TryGet("scroll.duplicate", out _), Is.False);
            Assert.That(_service.TryGet("other", out _), Is.False);
            Assert.That(action.enabled, Is.False);
            _service.ActiveScope = "scroll";
            Assert.That(action.enabled, Is.True);
        }

        [Test]
        public void ObserversReadTheSameBindingAfterEditClearAndReset()
        {
            Register("scroll.loop", "l", () => { });
            var firstObserver = new List<string>();
            var secondObserver = new List<string>();
            _service.Changed += () =>
            {
                _service.TryGet("scroll.loop", out var state);
                firstObserver.Add(state.OverridePath);
            };
            _service.Changed += () =>
            {
                _service.TryGet("scroll.loop", out var state);
                secondObserver.Add(state.OverridePath);
            };
            _service.SetOverride("scroll.loop", "<Keyboard>/n");
            _service.SetOverride("scroll.loop", "");
            _service.SetOverride("scroll.loop", null);
            Assert.That(firstObserver, Is.EqualTo(new string[] { "<Keyboard>/n", "", null }));
            Assert.That(secondObserver, Is.EqualTo(firstObserver));
        }

        [UnityTest]
        public IEnumerator CancellingOrDisposingCaptureRemovesTheNativeInputListener()
        {
            var calls = 0;
            var action = Register("scroll.loop", "l", () => calls++);
            _service.StartRecording("scroll.loop");
            _service.CancelRecording();
            yield return Press(Key.N);
            Assert.That(action.bindings[0].overridePath, Is.Null);
            yield return Press(Key.L);
            Assert.That(calls, Is.EqualTo(1));

            _service.StartRecording("scroll.loop");
            _service.Dispose();
            yield return Press(Key.M);
            yield return Press(Key.L);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(action.bindings[0].overridePath, Is.Null);
        }

        [UnityTest]
        public IEnumerator CapturingHeldKeyOrEscapeDoesNotExecuteTheCommand()
        {
            var calls = 0;
            var action = Register("scroll.loop", "l", () => calls++);
            _service.StartRecording("scroll.loop");
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.Escape));
            yield return null;
            yield return null;
            Assert.That(_service.RecordingId, Is.Null);
            Assert.That(action.bindings[0].overridePath, Is.EqualTo("<Keyboard>/escape"));
            Assert.That(calls, Is.Zero);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            yield return Press(Key.Escape);
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void BackendRejectsActionsOutsideItsSingleKeyContract()
        {
            var action = new InputAction("composite", InputActionType.Button);
            _actions.Add(action);
            action.AddBinding("<Keyboard>/l");
            action.AddBinding("<Keyboard>/n");
            Assert.Throws<System.ArgumentException>(() => new InputSystemShortcutBinding(action));

            var enabled = new InputAction("enabled", InputActionType.Button, "<Keyboard>/l");
            _actions.Add(enabled);
            enabled.Enable();
            Assert.Throws<System.ArgumentException>(() => new InputSystemShortcutBinding(enabled));
        }

        private InputAction Register(string id, string key, System.Action execute, string scope = null,
            string lockedReason = null, string initialOverridePath = null)
        {
            var action = new InputAction(id, InputActionType.Button, "<Keyboard>/" + key);
            _actions.Add(action);
            _service.Register(id, id, new InputSystemShortcutBinding(action), execute, scope, lockedReason, initialOverridePath);
            return action;
        }

        private IEnumerator Press(Key key)
        {
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
        }
    }
}
