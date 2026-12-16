using System;
using System.Reflection;
using UnityEngine;

namespace Yu5h1Lib.UnifiedSolver
{
    // The solver's simulation origin, for code that writes world positions into
    // the particle buffer or reads them out of it directly.
    //
    // A solver with a simulation origin (SolverManager.SimulationOrigin) keeps
    // particle positions relative to it; one without keeps world positions,
    // which is the same as an origin of (0,0,0). The members are found by
    // reflection, like SolverManagerAccess, so this package still compiles and
    // runs against a solver that has no origin.
    public static class SolverSpace
    {
        static readonly Func<SolverManager, Vector3> OriginGetter =
            ResolveOriginGetter();
        static readonly EventInfo RebasedEvent =
            ResolveRebasedEvent();

        // True when the installed solver has a simulation origin.
        public static bool Available => OriginGetter != null;

        // The simulation origin in world space; (0,0,0) without one.
        public static Vector3 Origin(SolverManager manager)
        {
            if (manager == null || OriginGetter == null)
                return Vector3.zero;
            return OriginGetter(manager);
        }

        // World position to the position the particle buffer holds.
        public static Vector3 ToSim(
            SolverManager manager,
            Vector3 world)
        {
            return world - Origin(manager);
        }

        // Particle buffer position to world position.
        public static Vector3 ToWorld(
            SolverManager manager,
            Vector3 sim)
        {
            return sim + Origin(manager);
        }

        // Called with delta = new origin - old origin after the origin moves.
        // Anything holding buffer positions of its own subtracts delta.
        // Returns false (and never calls back) without a simulation origin.
        public static bool SubscribeRebased(
            SolverManager manager,
            Action<Vector3> handler)
        {
            if (manager == null ||
                handler == null ||
                RebasedEvent == null)
            {
                return false;
            }
            RebasedEvent.AddEventHandler(manager, handler);
            return true;
        }

        public static void UnsubscribeRebased(
            SolverManager manager,
            Action<Vector3> handler)
        {
            if (manager == null ||
                handler == null ||
                RebasedEvent == null)
            {
                return;
            }
            RebasedEvent.RemoveEventHandler(manager, handler);
        }

        static Func<SolverManager, Vector3> ResolveOriginGetter()
        {
            PropertyInfo property =
                typeof(SolverManager).GetProperty(
                    "SimulationOrigin",
                    BindingFlags.Instance |
                    BindingFlags.Public);
            MethodInfo getter = property?.GetGetMethod();
            if (getter == null ||
                property.PropertyType != typeof(Vector3))
            {
                return null;
            }
            return (Func<SolverManager, Vector3>)
                Delegate.CreateDelegate(
                    typeof(Func<SolverManager, Vector3>),
                    getter,
                    false);
        }

        static EventInfo ResolveRebasedEvent()
        {
            EventInfo info =
                typeof(SolverManager).GetEvent(
                    "OriginRebased",
                    BindingFlags.Instance |
                    BindingFlags.Public);
            return info != null &&
                info.EventHandlerType == typeof(Action<Vector3>)
                    ? info
                    : null;
        }
    }
}
