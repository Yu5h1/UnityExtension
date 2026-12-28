using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>
    ///   A 2D object that takes pushes itself, such as one that drives its own velocity. Pushing components call this
    ///   instead of adding force to the <see cref="Rigidbody2D"/>.
    /// </summary>
    public interface IForceReceiver2D
    {
        void AddForce(Vector2 force);
    }
}
