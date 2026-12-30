using UnityEngine;

namespace Yu5h1Lib.CameraControl
{
    /// <summary>
    /// One picture a camera can draw: where it is, which way it looks and its lens. It is a finished result, not a
    /// target and a distance, so any kind of shot can be written as one. It carries both the field of view and the
    /// orthographic size; the camera's projection, which a pose never changes, decides which of the two shows.
    /// </summary>
    public struct CameraPose
    {
        public Vector3 position;
        public Quaternion rotation;
        public float fieldOfView;
        public float orthographicSize;
        public float nearClipPlane;
    }

    /// <summary>
    /// Replaces the picture a <see cref="CameraController"/> draws. It receives the controller's own pose and the time
    /// this evaluation advances by, and returns the pose to write. See <see cref="CameraController.poseOverride"/>.
    /// </summary>
    public delegate CameraPose CameraPoseOverride(CameraPose ownPose, float elapsed);
}
