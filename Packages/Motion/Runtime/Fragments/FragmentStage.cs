// Scene-local pool lifetime is independent of bound source lifetimes.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Yu5h1Lib.Recycling;

namespace Yu5h1Lib
{
    /// <summary>Owns the fixed set of pieces for one data revision and movement mode.</summary>
    internal sealed class FragmentPool
    {
        internal readonly FragmentStage Stage;
        internal readonly Recycler<FragmentGroup> Groups;
        internal readonly FragmentMotion Motion;
        private readonly GameObject template;
        private readonly int bodies;
        private bool retired;

        internal FragmentPool(FragmentStage stage, FragmentData data, FragmentMotion motion)
        {
            Stage = stage;
            Motion = motion;
            template = data.Template;
            bodies = motion == FragmentMotion.Procedural ? 0 : data.PieceCount;
            Groups = new Recycler<FragmentGroup>(this, Create, group => group.Dispose()) { MaxAvailable = 0 };
        }

        private FragmentGroup Create() => new(this, template);

        internal void Warm(int prewarm, int retained)
        {
            Groups.MaxAvailable = Mathf.Max(Groups.MaxAvailable, retained);
            Groups.Prewarm(prewarm - Groups.CountActive);
        }

        internal FragmentGroup Reserve(int capacity, int budget)
        {
            if (retired || Groups.CountActive >= capacity || (bodies > 0 && Stage.BodyCount > budget - bodies)) return null;
            FragmentGroup group;
            int parked = Groups.CountAvailable;
            do
            {
                group = Groups.Get();
                if (group.Intact)
                {
                    Stage.BodyCount += bodies;
                    return group;
                }
                Groups.Discard(group);
            }
            while (parked-- > 0);
            return null;
        }

        internal void Return(FragmentGroup group, bool discard)
        {
            Stage.BodyCount -= bodies;
            if (discard || retired) Groups.Discard(group);
            else Groups.Return(group);
        }

        internal void Retire()
        {
            retired = true;
            Groups.Clear();
        }
    }

    /// <summary>Advances a snapshot of playback generations so listeners can cancel and replay safely.</summary>
    [AddComponentMenu("")]
    internal sealed class FragmentStage : MonoBehaviour
    {
        private static readonly Dictionary<Scene, FragmentStage> stages = new();
        private readonly Dictionary<(FragmentData, int, FragmentMotion), FragmentPool> pools = new();
        private readonly List<(FragmentData data, int version, FragmentMotion motion)> expired = new();
        private readonly List<FragmentGroup> active = new();
        private readonly List<(FragmentGroup group, int id)> pending = new();
        private bool closing;
        internal Transform Parking { get; private set; }
        internal int BodyCount { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Initialize() => stages.Clear();

        internal static FragmentPool Get(Scene scene, FragmentData data, FragmentMotion motion)
        {
            if (!stages.TryGetValue(scene, out var stage) || !stage)
            {
                var root = new GameObject("Fragment Stage");
                SceneManager.MoveGameObjectToScene(root, scene);
                stage = root.AddComponent<FragmentStage>();
                var parking = new GameObject("Standby");
                parking.SetActive(false);
                parking.transform.SetParent(root.transform, false);
                stage.Parking = parking.transform;
                stages[scene] = stage;
            }
            if (stage.closing) return null;
            var key = (data, data.Version, motion);
            if (!stage.pools.TryGetValue(key, out var pool))
            {
                stage.Prune(data);
                pool = new FragmentPool(stage, data, motion);
                stage.pools.Add(key, pool);
            }
            return pool;
        }

        private void Prune(FragmentData data)
        {
            foreach (var key in pools.Keys)
                if (!key.Item1 || (key.Item1 == data && key.Item2 != data.Version))
                    expired.Add(key);
            foreach (var key in expired)
            {
                pools[key].Retire();
                pools.Remove(key);
            }
            expired.Clear();
        }

        internal void Add(FragmentGroup group) => active.Add(group);
        internal void Remove(FragmentGroup group) => active.Remove(group);

        private void Update()
        {
            pending.Clear();
            foreach (var group in active) pending.Add((group, group.Id));
            foreach (var (group, id) in pending)
                if (group.Matches(id)) group.Tick(Time.deltaTime);
            pending.Clear();
        }

        private void OnDisable()
        {
            closing = true;
            while (active.Count > 0)
                active[active.Count - 1].Finish(FragmentEnd.SceneUnloaded);
            foreach (var pool in pools.Values) pool.Retire();
            pools.Clear();
        }

        private void OnDestroy()
        {
            if (stages.TryGetValue(gameObject.scene, out var stage) && stage == this)
                stages.Remove(gameObject.scene);
        }
    }
}
