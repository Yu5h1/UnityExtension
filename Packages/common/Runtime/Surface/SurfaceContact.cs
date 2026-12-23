using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   One moment of two things meeting, in numbers. Whatever notices a contact turns it into this, and
    ///   <see cref="ContactPresenter"/> only ever reads this.
    /// </summary>
    public struct SurfaceContact
    {
        /// <summary>Identifies each side so that repeats of one pair can be told apart.</summary>
        public Object First;
        public Object Second;
        /// <summary>Null when the side carries no marker.</summary>
        public SurfaceProfile FirstSurface;
        public SurfaceProfile SecondSurface;
        /// <summary>Kilograms of each side, zero for one that cannot move. They set the pitch of its clips.</summary>
        public float FirstMass;
        public float SecondMass;
        public Vector3 Point;
        /// <summary>Points out of the second side towards the first.</summary>
        public Vector3 Normal;
        /// <summary>Speed at which the two sides close in on each other along <see cref="Normal"/>.</summary>
        public float Speed;
        /// <summary>
        ///   Kilograms that take part in this strike, which with <see cref="Speed"/> decides how loud it is. Whoever
        ///   notices the contact sets it: a body struck at one end brings less than its own mass.
        /// </summary>
        public float EffectiveMass;
        /// <summary>
        ///   A foot set down or a body landing. It plays the step clips of each side, has no speed gate of its own,
        ///   stays under the step loudness limit and takes no voice from the other contacts.
        /// </summary>
        public bool Footfall;

        public float Energy => 0.5f * EffectiveMass * Speed * Speed;

        public bool IsSamePair(in SurfaceContact other)
        {
            return (First == other.First && Second == other.Second) || (First == other.Second && Second == other.First);
        }
    }
}
