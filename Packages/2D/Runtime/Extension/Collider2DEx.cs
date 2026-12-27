using System.ComponentModel;
using UnityEngine;
using Yu5h1Lib.Graphic2D;

namespace Yu5h1Lib
{
    [EditorBrowsable(EditorBrowsableState.Never), Browsable(false)]
    public static class Collider2DEx
    {
        public static void IgnoreCollisionWith(this Tags tags, params Collider2D[] colliders)
        {
            foreach (var obj in tags.FindMatchedGameObjects())
                foreach (var tagged in obj.GetComponents<Collider2D>())
                    foreach (var collider in colliders)
                        Physics2D.IgnoreCollision(tagged, collider);
        }

        public static Vector2 GetSize(this Collider2D c) => c switch
        {
            CapsuleCollider2D capsule => capsule.size,
            BoxCollider2D box => box.size,
            CircleCollider2D circle => Vector2.one * circle.radius,
            _ => c.bounds.size
        };
        public static Vector2 GetPoint(this Collider2D c, Vector2 direction) => c switch
        {
            CapsuleCollider2D capsule => GetCapsulePoint(capsule, direction),
            BoxCollider2D box => GetBoxPoint(box, direction),
            CircleCollider2D circle => GetCirclePoint(circle, direction),
            _ => c.ClosestPoint((Vector2)c.bounds.center + (direction * c.bounds.size.magnitude * 2))
        };
        public static bool CompareLayer(this Collider2D col, LayerMask layerMask)
            => col.gameObject.CompareLayer(layerMask);
        public static bool CompareLayer(this Collider2D col, string layerName)
            => col.gameObject.CompareLayer(layerName);

        private static Vector2 GetBoxPoint(BoxCollider2D box, Vector2 direction)
        {
            var offset = box.offset;
            var size = box.size * 0.5f;
            var center = (Vector2)box.transform.TransformPoint(offset);

            var rotation = box.transform.rotation;
            var localDirection = Quaternion.Inverse(rotation) * direction;

            Vector2 localPoint = new Vector2(
                localDirection.x > 0 ? size.x : -size.x,
                localDirection.y > 0 ? size.y : -size.y
            );

            float scale = Mathf.Min(
                Mathf.Abs(size.x / localDirection.x),
                Mathf.Abs(size.y / localDirection.y)
            );

            Vector2 worldPoint = center + (Vector2)(rotation * (localDirection * scale));
            return worldPoint;
        }

        private static Vector2 GetCirclePoint(CircleCollider2D circle, Vector2 direction)
        {
            var offset = circle.offset;
            var radius = circle.radius;
            var center = (Vector2)circle.transform.TransformPoint(offset);

            return center + direction.normalized * radius;
        }

        private static Vector2 GetCapsulePoint(CapsuleCollider2D capsule, Vector2 direction)
        {
            var offset = capsule.offset;
            var size = capsule.size * 0.5f;
            var center = (Vector2)capsule.transform.TransformPoint(offset);

            direction = direction.normalized;

            if (capsule.direction == CapsuleDirection2D.Vertical)
            {
                float radius = size.x;
                float height = size.y - 2 * radius;
                Vector2 localDir = new Vector2(direction.x, Mathf.Abs(direction.y));

                if (direction.y > 0)
                {
                    Vector2 topCenter = center + Vector2.up * height;
                    return topCenter + direction.normalized * radius;
                }
                else if (direction.y < 0)
                {
                    Vector2 bottomCenter = center + Vector2.down * height;
                    return bottomCenter + direction.normalized * radius;
                }
                else
                {
                    return center + direction * radius;
                }
            }
            else // Horizontal Capsule
            {
                float radius = size.y;
                float width = size.x - 2 * radius;
                Vector2 localDir = new Vector2(Mathf.Abs(direction.x), direction.y);

                if (direction.x > 0)
                {
                    Vector2 rightCenter = center + Vector2.right * width;
                    return rightCenter + direction.normalized * radius;
                }
                else if (direction.x < 0)
                {
                    Vector2 leftCenter = center + Vector2.left * width;
                    return leftCenter + direction.normalized * radius;
                }
                else
                {
                    return center + direction * radius;
                }
            }
        }
        public static bool TryGetPath(this Collider2D collider,out Vector2[][] paths,bool worldSpace = false)
        {
            paths = new Vector2[0][];
            if (collider == null) return false;

            switch (collider)
            {
                case CompositeCollider2D composite:
                    paths = new Vector2[composite.pathCount][]; 
                    for (int i = 0; i < paths.Length; i++)
                    {
                        paths[i] = new Vector2[composite.GetPathPointCount(i)];
                        composite.GetPath(i, paths[i]);
                    }
                    break;
            }
            if (worldSpace)
            {
                for (int i = 0; i < paths.Length; i++)
                    for (int j = 0; j < paths[i].Length; j++)
                        paths[i][j] = collider.transform.TransformPoint(paths[i][j]);
            }
            return paths.Length > 0;
        }

        public static bool TryGetClosetLine(this Vector2[][] paths,Vector2 p,out Line result,out Vector2 proj, float minDistance = float.MaxValue)
        {
            result = default;
            proj = default;
            var closestDistanceFound = minDistance;
            for (int i = 0; i < paths.Length; i++)
            {
                var path = paths[i];

                if (path.IsEmpty() || path.Length <= 1) continue;

                for (int j = 0; j < path.Length; j++)
                {
                    var line = new Line(path[j], path[(j + 1) % path.Length]);
                    Debug.DrawLine(line.begin, line.end, Color.yellow);                    
                    float distance = line.DistanceToPoint(p, out Vector2 currentproj);
                    if (distance < closestDistanceFound)
                    {
                        closestDistanceFound = distance;
                        result = line;
                        proj = currentproj;
                    }
                }
            }
            return closestDistanceFound < minDistance;
        }
    }
}
