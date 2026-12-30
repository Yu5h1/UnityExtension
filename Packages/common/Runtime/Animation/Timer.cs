using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Scripting.APIUpdating;

namespace Yu5h1Lib.Behaviours
{
    using CoreTimer = Yu5h1Lib.Timer;
    [MovedFrom("TimerBehaviour")]
	public class Timer : MonoBehaviour
	{
        [SerializeField,AlwaysExpanded] private CoreTimer timer;

        [SerializeField] private UnityEvent<CoreTimer> _Repeated = new UnityEvent<CoreTimer>();
        [SerializeField] private UnityEvent<CoreTimer> _FinalRepetition = new UnityEvent<CoreTimer>();
        [SerializeField] private UnityEvent<CoreTimer> _Completed = new UnityEvent<CoreTimer>();
        [SerializeField] private UnityEvent<float> _Progressed = new UnityEvent<float>();

        private void Awake()
        {
            Register();
        }
        public void Start()
        {
            if (!enabled)
                enabled = true;
            timer.Start();
        }
        /// <summary>Starts the next run and keeps the time the previous run overshot. See <see cref="CoreTimer.Continue"/>.</summary>
        public void Continue()
        {
            if (!enabled)
                enabled = true;
            timer.Continue();
        }
        private void OnEnable()
        {
            Start();
        }
        private void Update()
        {
            timer.Tick();
        }
        private void OnDisable()
        {
       
        }
        private void OnCompleted(CoreTimer t)
        {
            _Progressed?.Invoke(1f);
            _Completed?.Invoke(t);
        }
        private void OnProgressed(CoreTimer t) => _Progressed?.Invoke(Mathf.Clamp01(t.normalized));
        private void OnRepeated(CoreTimer t) => _Repeated?.Invoke(t);
        private void OnFinalRepetition(CoreTimer t) => _FinalRepetition?.Invoke(t);
        
        public void Stop(bool notify) => timer.Stop(notify);
        [ContextMenu(nameof(Stop))]
        public void Stop() => timer.Stop(true);


        public void Register()
        {
            Unregister();
            timer.Completed += OnCompleted;
            timer.Repeated += OnRepeated;
            timer.FinalRepetition += OnFinalRepetition;
            timer.Update += OnProgressed;
        }
        public void Unregister()
        {
            timer.Completed -= OnCompleted;
            timer.Repeated -= OnRepeated;
            timer.FinalRepetition -= OnFinalRepetition;            
            timer.Update -= OnProgressed;
        }


        public void Log(string message) => message.print();
    } 
}
