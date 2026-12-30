using UnityEngine;
using UnityEngine.Events;

namespace Yu5h1Lib.Behaviours
{
    using CoreRepeater = Yu5h1Lib.Repeater;

    /// <summary>
    /// Component form of <see cref="RepeaterObject"/>: counts how many times to run again, saves with a Prefab,
    /// starts over whenever it is enabled and reports once when the whole sequence has finished.
    /// </summary>
    public class Repeater : MonoBehaviour
    {
        [SerializeField, AlwaysExpanded] private CoreRepeater repeater = new CoreRepeater();

        /// <summary>Fired after each counted repetition.</summary>
        [SerializeField] private UnityEvent _resolving = new UnityEvent();

        /// <summary>Fired on the repetition that uses up the count.</summary>
        [SerializeField] private UnityEvent _resolved = new UnityEvent();

        /// <summary>Fired once, on the first call after the count has been used up.</summary>
        [SerializeField] private UnityEvent _finished = new UnityEvent();

        private bool isFinished;

        private void OnEnable() => Reset();

        /// <summary>Counts one repetition, or reports that the sequence has finished when none is left.</summary>
        public void Resolve()
        {
            if (!repeater.TryResolve(out _))
            {
                if (isFinished)
                    return;
                isFinished = true;
                _finished.Invoke();
                return;
            }
            _resolving.Invoke();
            if (repeater.IsResolved)
                _resolved.Invoke();
        }

        /// <summary>Starts a new sequence without requiring the object to be disabled.</summary>
        public void Reset()
        {
            repeater.Reset();
            isFinished = false;
        }
    }
}
