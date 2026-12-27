using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using Yu5h1Lib.EditorExtension;
using Yu5h1Lib;
using Yu5h1Lib.Graphic2D;

[CustomEditor(typeof(Collider2DAddon))]
public class Collider2DAddonEditor : Editor<Collider2DAddon>
{
    Transform transform => targetObject.transform;
    Collider2D collider => targetObject.collider;

    Vector2[][] paths;

    private void OnEnable()
    {
        if (!collider)
            return;
    }

    private void OnSceneGUI()
    {
        DrawOutlines();
    }
    public void DrawOutlines()
    {
        if (!(collider is CompositeCollider2D composite) || !composite.TryGetPath(out paths,true))
            return;
        Vector2 p = Event.current.GetSceneViewMouseWorldPosition();

        if (paths.TryGetClosetLine(p,out Line result,out Vector2 proj,2))
        {
            result.Draw(Color.red);
            Handles.DrawLine(p, proj, 2);
        }

    }

}
