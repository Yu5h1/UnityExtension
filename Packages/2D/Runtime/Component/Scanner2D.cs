using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace Yu5h1Lib
{
    /// <summary>Finds the first collider in range that passes the tag and layer filter and is not behind an obstacle.</summary>
    [DisallowMultipleComponent]
    public class Scanner2D : BaseMonoBehaviour
    {
        [SerializeField, ReadOnly]
        private Transform _target;
        public Transform target => _target;

        [SerializeField] private CollierCastInfo2D castInfo;
        [SerializeField] private TagOption Tag;
        [SerializeField] private bool InfiniteDistance;
        [SerializeField] private Vector2 _direction;
        [SerializeField] private LayerMask _ObstacleMask;
        public LayerMask ObstacleMask => _ObstacleMask;
        [ReadOnly]
        private Vector2 _offset;
        public Vector2 offset => useCircleCast ? transform.position : transform.TransformPoint(_offset);
#pragma warning disable 0109
        public new Collider2D collider => castInfo.collider;
#pragma warning restore 0109
        public RaycastHit2D[] results => castInfo.results;
        public float distance => castInfo.distance;

        public Vector2 size { get; private set; }
        [SerializeField]
        private bool _useCircleCast;
        public bool useCircleCast
        {
            get => _useCircleCast;
            private set => _useCircleCast = value;
        }

        public RaycastHit2D result =>  results.IsValid(resultIndex) ? results[resultIndex] : default;

        private int _resultIndex = -1;
        public int resultIndex
        {
            get => _resultIndex;
            protected set
            {

                if (_resultIndex == value)
                    return;
                Transform last = result.transform;
                _resultIndex = value;
                _target = result.transform;
            }
        }

       
        private void Reset()
        {
            Tag = new TagOption();
            castInfo = new CollierCastInfo2D();
            castInfo.filter.useTriggers = false;
            castInfo.filter.useLayerMask = true;
            castInfo.layerMask = Physics2D.DefaultRaycastLayers;
            _direction = Vector2.zero;
            useCircleCast = true;
            castInfo.distance = 10;

            if (transform.TryGetComponentInChildren<Collider2D>("scanner", out Collider2D collider))
                castInfo.collider = collider;
        }

        protected override void OnInitializing()
        {
            castInfo.Init();
            if (collider)
            {
                collider.isTrigger = true;
                _offset = collider.transform.InverseTransformPoint(collider.GetPoint(collider.transform.TransformDirection(-_direction)));
                size = collider.GetSize();
            }
        }
        private void Start()
        {
            Init();
        }
        private int Cast(Vector2 dir)
        {
            if (!useCircleCast && collider)
                return castInfo.Cast(dir);
            return InfiniteDistance ?
                   Physics2D.CircleCast(transform.position, castInfo.distance, Vector2.zero, castInfo.filter, results) :
                   Physics2D.CircleCast(transform.position, castInfo.distance, Vector2.zero, castInfo.filter, results, castInfo.distance);
        }

        public bool Scan(out RaycastHit2D hit)
        {
            hit = default(RaycastHit2D);
            if (!IsAvailable())
                return false;
            var dir = _direction.IsZero() ? Vector2.zero : (Vector2)transform.TransformDirection(_direction);

            for (int i = 0; i < Cast(dir); i++)
            {
                if (Tag.Compare(results[i].transform.gameObject))
                {
                    var closetpoint = results[i].collider.ClosestPoint(offset);
#if UNITY_EDITOR
                    Debug.DrawLine(offset, closetpoint, Color.yellow);
#endif
                    var obstacleHit = default(RaycastHit2D);
                    if (_ObstacleMask.value != 0)
                    {
                        obstacleHit = Physics2D.Linecast(offset, closetpoint, _ObstacleMask);
#if UNITY_EDITOR
                        if (obstacleHit) 
                        {
                            Debug.DrawLine(offset, obstacleHit.point, Color.blue);
                        }
#endif
                    }
                    if (!obstacleHit || obstacleHit.collider.excludeLayers.Contains(2)) //obstacle "Ignore Raycast"
                    {

                        hit = results[i];
                        resultIndex = i;

                        return true;
                    }
                }
            }
            resultIndex = -1;
            return false;
        }
        public bool ObstacleHitTest(Vector2 start,Vector2 end,out RaycastHit2D obstacleHit)
        {
            obstacleHit = default;
            if (!IsAvailable() || _ObstacleMask.value == 0 )
                return false;
            var hit = Physics2D.Linecast(start, end, _ObstacleMask);
            if (hit && !hit.collider.excludeLayers.Contains(2)) //obstacle "Ignore Raycast"
                obstacleHit = hit;

            return obstacleHit;
        }

    }
}
