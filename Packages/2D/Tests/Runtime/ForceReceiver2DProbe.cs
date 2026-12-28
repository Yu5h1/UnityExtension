using UnityEngine;

namespace Yu5h1Lib.Tests
{
    /// <summary>Records the pushes it receives.</summary>
    public class ForceReceiver2DProbe : MonoBehaviour, IForceReceiver2D
    {
        public Vector2 received;
        public int count;

        public void AddForce(Vector2 force)
        {
            received += force;
            count++;
        }
    }
}
