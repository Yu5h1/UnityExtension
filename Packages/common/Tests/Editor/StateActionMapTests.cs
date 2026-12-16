// EditMode unit tests verifying StateActionMap<TState, TAction, TBinding> fallback policies,
// explicit per-action blocks, priority-ordered overlay layers, and serialization cache rebuilds.
using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;

namespace Yu5h1Lib.Tests
{
    public sealed class StateActionMapTests
    {
        private enum SampleState
        {
            Free = 0,
            Alert = 1,
            Locked = 2
        }

        private enum SampleAction
        {
            Attack = 0,
            Jump = 1,
            Guard = 2,
            EvadeLeft = 3,
            EvadeForward = 4,
            Unregistered = 5
        }

        [Serializable]
        private sealed class MapHolder
        {
            public StateActionMap<SampleState, SampleAction, string> Map =
                new StateActionMap<SampleState, SampleAction, string>();
        }

        [Test]
        public void UseCommonPolicy_FallsBackToCommonBindings_AndReturnsFalseWhenNeitherMapsAction()
        {
            var map = new StateActionMap<SampleState, SampleAction, string>()
                .SetCommon(SampleAction.Attack, "Common_Attack")
                .SetCommon(SampleAction.Jump, "Common_Jump")
                .SetStatePolicy(SampleState.Free, UnmappedActionPolicy.UseCommon)
                .SetStateAction(SampleState.Free, SampleAction.EvadeLeft, "Free_Evade_Left");

            Assert.IsTrue(map.TryResolve(SampleState.Free, SampleAction.Attack, out string attack, out StateActionResolutionSource attackSource));
            Assert.AreEqual("Common_Attack", attack);
            Assert.AreEqual(StateActionResolutionSource.CommonFallback, attackSource);

            Assert.IsTrue(map.TryResolve(SampleState.Free, SampleAction.EvadeLeft, out string evade, out StateActionResolutionSource evadeSource));
            Assert.AreEqual("Free_Evade_Left", evade);
            Assert.AreEqual(StateActionResolutionSource.StateOverride, evadeSource);

            Assert.IsFalse(map.TryResolve(SampleState.Free, SampleAction.Unregistered, out string missing, out StateActionResolutionSource missingSource));
            Assert.IsNull(missing);
            Assert.AreEqual(StateActionResolutionSource.None, missingSource);
        }

        [Test]
        public void FlippingStatePolicyToIgnore_BlocksUnmappedActions_WhilePreservingExplicitOverrides()
        {
            var map = new StateActionMap<SampleState, SampleAction, string>()
                .SetCommon(SampleAction.Attack, "Common_Attack")
                .SetCommon(SampleAction.Jump, "Common_Jump")
                .SetCommon(SampleAction.Guard, "Common_Guard")
                .SetStatePolicy(SampleState.Alert, UnmappedActionPolicy.UseCommon)
                .SetStateAction(SampleState.Alert, SampleAction.Guard, "Alert_Guard");

            Assert.IsTrue(map.TryResolve(SampleState.Alert, SampleAction.Attack, out _, out StateActionResolutionSource beforeSource));
            Assert.AreEqual(StateActionResolutionSource.CommonFallback, beforeSource);

            map.SetStatePolicy(SampleState.Alert, UnmappedActionPolicy.Ignore);

            Assert.IsFalse(map.TryResolve(SampleState.Alert, SampleAction.Attack, out string attack, out StateActionResolutionSource attackSource));
            Assert.IsNull(attack);
            Assert.AreEqual(StateActionResolutionSource.IgnoredByStatePolicy, attackSource);

            Assert.IsFalse(map.TryResolve(SampleState.Alert, SampleAction.Jump, out _, out StateActionResolutionSource jumpSource));
            Assert.AreEqual(StateActionResolutionSource.IgnoredByStatePolicy, jumpSource);

            Assert.IsTrue(map.TryResolve(SampleState.Alert, SampleAction.Guard, out string guard, out StateActionResolutionSource guardSource));
            Assert.AreEqual("Alert_Guard", guard);
            Assert.AreEqual(StateActionResolutionSource.StateOverride, guardSource);
        }

        [Test]
        public void BlockStateAction_BlocksSingleActionInsideUseCommonState_WithoutAffectingSiblings()
        {
            var map = new StateActionMap<SampleState, SampleAction, string>()
                .SetCommon(SampleAction.Attack, "Common_Attack")
                .SetCommon(SampleAction.Jump, "Common_Jump")
                .SetStatePolicy(SampleState.Free, UnmappedActionPolicy.UseCommon)
                .BlockStateAction(SampleState.Free, SampleAction.Jump);

            Assert.IsFalse(map.TryResolve(SampleState.Free, SampleAction.Jump, out string blocked, out StateActionResolutionSource blockedSource));
            Assert.IsNull(blocked);
            Assert.AreEqual(StateActionResolutionSource.ExplicitlyBlocked, blockedSource);

            Assert.IsTrue(map.TryResolve(SampleState.Free, SampleAction.Attack, out string attack, out StateActionResolutionSource attackSource));
            Assert.AreEqual("Common_Attack", attack);
            Assert.AreEqual(StateActionResolutionSource.CommonFallback, attackSource);
        }

        [Test]
        public void OverlayLayers_OverrideByPriorityAndBlockWithoutMutatingBase_AndRestoreCleanlyOnRemoval()
        {
            var baseMap = new StateActionMap<SampleState, SampleAction, string>()
                .SetCommon(SampleAction.Attack, "Base_Attack")
                .SetCommon(SampleAction.Guard, "Base_Guard")
                .SetStatePolicy(SampleState.Free, UnmappedActionPolicy.UseCommon)
                .SetStatePolicy(SampleState.Alert, UnmappedActionPolicy.Ignore)
                .SetStateAction(SampleState.Alert, SampleAction.Guard, "Base_Alert_Guard");

            var weaponOverlay = new StateActionMap<SampleState, SampleAction, string>()
                .SetCommon(SampleAction.Attack, "Weapon_Common_Attack")
                .SetStateAction(SampleState.Alert, SampleAction.EvadeLeft, "Weapon_Alert_Step");

            var sealOverlay = new StateActionMap<SampleState, SampleAction, string>()
                .BlockStateAction(SampleState.Alert, SampleAction.EvadeLeft)
                .BlockStateAction(SampleState.Free, SampleAction.Attack);

            baseMap.PushOverlay(weaponOverlay);

            Assert.IsTrue(baseMap.TryResolve(SampleState.Free, SampleAction.Attack, out string freeAttack, out StateActionResolutionSource freeAttackSource));
            Assert.AreEqual("Weapon_Common_Attack", freeAttack);
            Assert.AreEqual(StateActionResolutionSource.LayerCommonFallback, freeAttackSource);

            Assert.IsTrue(baseMap.TryResolve(SampleState.Alert, SampleAction.EvadeLeft, out string alertEvade, out StateActionResolutionSource alertEvadeSource));
            Assert.AreEqual("Weapon_Alert_Step", alertEvade);
            Assert.AreEqual(StateActionResolutionSource.LayerOverride, alertEvadeSource);

            Assert.IsFalse(baseMap.TryResolve(SampleState.Alert, SampleAction.Attack, out _, out StateActionResolutionSource alertAttackSource));
            Assert.AreEqual(StateActionResolutionSource.IgnoredByStatePolicy, alertAttackSource);

            baseMap.PushOverlay(sealOverlay);
            Assert.IsFalse(baseMap.TryResolve(SampleState.Alert, SampleAction.EvadeLeft, out _, out StateActionResolutionSource sealedEvadeSource));
            Assert.AreEqual(StateActionResolutionSource.ExplicitlyBlocked, sealedEvadeSource);
            Assert.IsFalse(baseMap.TryResolve(SampleState.Free, SampleAction.Attack, out _, out StateActionResolutionSource sealedAttackSource));
            Assert.AreEqual(StateActionResolutionSource.ExplicitlyBlocked, sealedAttackSource);

            Assert.IsTrue(baseMap.RemoveOverlay(sealOverlay));
            Assert.IsTrue(baseMap.TryResolve(SampleState.Alert, SampleAction.EvadeLeft, out alertEvade, out _));
            Assert.AreEqual("Weapon_Alert_Step", alertEvade);

            baseMap.ClearOverlays();
            Assert.IsTrue(baseMap.TryResolve(SampleState.Free, SampleAction.Attack, out freeAttack, out freeAttackSource));
            Assert.AreEqual("Base_Attack", freeAttack);
            Assert.AreEqual(StateActionResolutionSource.CommonFallback, freeAttackSource);
            Assert.IsFalse(baseMap.TryResolve(SampleState.Alert, SampleAction.EvadeLeft, out _, out alertEvadeSource));
            Assert.AreEqual(StateActionResolutionSource.IgnoredByStatePolicy, alertEvadeSource);
        }

        [Test]
        public void Overlay_ExplicitSetStatePolicy_OverridesBasePolicyUntilRemoved()
        {
            var baseMap = new StateActionMap<SampleState, SampleAction, string>()
                .SetCommon(SampleAction.Attack, "Base_Attack")
                .SetStatePolicy(SampleState.Alert, UnmappedActionPolicy.Ignore);

            var berserkOverlay = new StateActionMap<SampleState, SampleAction, string>()
                .SetStatePolicy(SampleState.Alert, UnmappedActionPolicy.UseCommon);

            Assert.IsFalse(baseMap.TryResolve(SampleState.Alert, SampleAction.Attack, out _));

            baseMap.PushOverlay(berserkOverlay);
            Assert.IsTrue(baseMap.TryResolve(SampleState.Alert, SampleAction.Attack, out string binding, out StateActionResolutionSource source));
            Assert.AreEqual("Base_Attack", binding);
            Assert.AreEqual(StateActionResolutionSource.CommonFallback, source);

            baseMap.RemoveOverlay(berserkOverlay);
            Assert.IsFalse(baseMap.TryResolve(SampleState.Alert, SampleAction.Attack, out _, out source));
            Assert.AreEqual(StateActionResolutionSource.IgnoredByStatePolicy, source);
        }

        [Test]
        public void RuntimeViews_KeepLocalLayersSeparateAndTrackLiveChanges()
        {
            var template = new StateActionMap<SampleState, SampleAction, string>()
                .SetCommon(SampleAction.Attack, "Light")
                .SetStatePolicy(SampleState.Alert, UnmappedActionPolicy.Ignore)
                .SetStateAction(SampleState.Free, SampleAction.Guard, "Base");
            var first = template.CreateRuntimeView();
            var second = template.CreateRuntimeView();
            var layer = new StateActionMap<SampleState, SampleAction, string>()
                .SetCommon(SampleAction.Guard, "Fallback")
                .SetStateAction(SampleState.Alert, SampleAction.Guard, "Step");
            first.PushOverlay(layer);
            Assert.IsTrue(first.TryResolve(SampleState.Free, SampleAction.Guard, out string guard));
            Assert.AreEqual("Base", guard);
            Assert.IsTrue(first.TryResolve(SampleState.Alert, SampleAction.Guard, out guard));
            Assert.AreEqual("Step", guard);
            Assert.IsFalse(second.TryResolve(SampleState.Alert, SampleAction.Guard, out _));

            layer.BlockStateAction(SampleState.Alert, SampleAction.Guard);
            Assert.IsFalse(first.TryResolve(SampleState.Alert, SampleAction.Guard, out _, out var source));
            Assert.AreEqual(StateActionResolutionSource.ExplicitlyBlocked, source);
            template.SetStatePolicy(SampleState.Alert, UnmappedActionPolicy.UseCommon);
            Assert.IsTrue(second.TryResolve(SampleState.Alert, SampleAction.Attack, out _));
            template.PushOverlay(new StateActionMap<SampleState, SampleAction, string>()
                .SetCommon(SampleAction.Attack, "Heavy"));
            Assert.IsTrue(first.TryResolve(SampleState.Alert, SampleAction.Attack, out string attack));
            Assert.AreEqual("Heavy", attack);
            first.ClearOverlays();
            Assert.IsTrue(first.TryResolve(SampleState.Alert, SampleAction.Attack, out attack));
            Assert.AreEqual("Heavy", attack);
            template.CopyFrom(template);
            template.ClearOverlays();
            Assert.IsTrue(first.TryResolve(SampleState.Alert, SampleAction.Attack, out attack));
            Assert.AreEqual("Light", attack);
        }

        [Test]
        public void WarmQueries_AllocateNoManagedMemory()
        {
            var map = new StateActionMap<SampleState, SampleAction, string>()
                .SetCommon(SampleAction.Attack, "Light")
                .SetStatePolicy(SampleState.Alert, UnmappedActionPolicy.Ignore);
            map.PushOverlay(new StateActionMap<SampleState, SampleAction, string>()
                .BlockStateAction(SampleState.Free, SampleAction.Jump));
            map.TryResolve(SampleState.Free, SampleAction.Attack, out _);
            map.TryResolve(SampleState.Free, SampleAction.Jump, out _);
            map.TryResolve(SampleState.Alert, SampleAction.Attack, out _);

            Assert.That(() =>
            {
                for (int i = 0; i < 256; i++)
                {
                    map.TryResolve(SampleState.Free, SampleAction.Attack, out _);
                    map.TryResolve(SampleState.Free, SampleAction.Jump, out _);
                    map.TryResolve(SampleState.Alert, SampleAction.Attack, out _);
                }
            }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void JsonUtilityRoundTrip_RebuildsLookupCachesViaISerializationCallbackReceiver()
        {
            var holder = new MapHolder();
            holder.Map
                .SetCommon(SampleAction.Attack, "Light")
                .SetStatePolicy(SampleState.Alert, UnmappedActionPolicy.Ignore)
                .SetStateAction(SampleState.Alert, SampleAction.Guard, "Alert_Guard")
                .BlockStateAction(SampleState.Free, SampleAction.EvadeForward);

            string json = JsonUtility.ToJson(holder);
            MapHolder restored = JsonUtility.FromJson<MapHolder>(json);

            Assert.IsTrue(restored.Map.TryResolve(SampleState.Free, SampleAction.Attack, out string atk, out _));
            Assert.AreEqual("Light", atk);
            Assert.IsFalse(restored.Map.TryResolve(SampleState.Free, SampleAction.EvadeForward, out _, out StateActionResolutionSource blk));
            Assert.AreEqual(StateActionResolutionSource.ExplicitlyBlocked, blk);
            Assert.IsTrue(restored.Map.TryResolve(SampleState.Alert, SampleAction.Guard, out string grd, out _));
            Assert.AreEqual("Alert_Guard", grd);
            Assert.IsFalse(restored.Map.TryResolve(SampleState.Alert, SampleAction.Attack, out _, out StateActionResolutionSource ign));
            Assert.AreEqual(StateActionResolutionSource.IgnoredByStatePolicy, ign);
        }
    }
}
