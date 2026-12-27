using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Yu5h1Lib
{
    /// <summary>Makes a collider ignore collisions with every object that has one of the given tags.</summary>
    public class Collider2DAddon : MonoBehaviour
    {
        [SerializeField]
        private Collider2D _collider;
#pragma warning disable 0109
        public new Collider2D collider { get => _collider; protected set => _collider = value; }
#pragma warning restore 0109

        [SerializeField]
        private Tags ignoreCollisionByTags;
        private void Start()
        {
            ignoreCollisionByTags.IgnoreCollisionWith(collider);
        }

     
    }
}
