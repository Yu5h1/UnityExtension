using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Velocity operations on this body, in its own local directions, for events to call.</summary>
    public class RigibodyOperator2D : Rigidbody2DBehaviour
    {
        public void Stop()
        {
            velocity = Vector3.zero;
            rigidbody.angularVelocity = 0;
        }
        public void SetVelocity(Vector2 v)
        {
            velocity = transform.TransformDirection(v);
        }
        public void AddVelocityX(float X)
        {
            velocity += (Vector2)transform.TransformDirection(new Vector3(X,0,0));
        }
        public void AddVelocityY(float Y)
        {
            velocity += (Vector2)transform.TransformDirection(new Vector3(0, Y, 0));
        }
        public void SetVelocityX(float X)
        {
            velocity = (Vector2)transform.TransformDirection(new Vector3(X, 0, 0));
        }
        public void SetVelocityY(float Y)
        {
            velocity = (Vector2)transform.TransformDirection(new Vector3(0, Y, 0));
        }
    }
}
