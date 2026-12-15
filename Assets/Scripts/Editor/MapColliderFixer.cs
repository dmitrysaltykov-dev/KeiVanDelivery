#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools > Map > Fix Colliders
/// Rebuilds colliders for the old asset-store map:
///  - removes the generated (wrong size / wrong rotation) colliders
///  - adds a BoxCollider per mesh, fitted to the mesh bounds in the object's LOCAL space,
///    so the box always has the same rotation and size as the building you see.
/// Everything is registered in Undo, so Ctrl+Z restores the old colliders.
/// Put this file in a folder named "Editor".
/// </summary>
public class MapColliderFixer : EditorWindow
{
    private enum Mode { Box, Mesh }

    private GameObject root;
    private Mode mode = Mode.Box;
    private bool removeExisting = true;
    private float shrink = 0.05f;
    private string skipKeywords = "road,street,ground,terrain,grass,sidewalk,asphalt,floor,water";
    private float scaleFactor = 2f;
    private string report = "";

    [MenuItem("Tools/Map/Fix Colliders")]
    private static void Open()
    {
        GetWindow<MapColliderFixer>("Map Colliders");
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "1) Drag the map ROOT object here.\n" +
            "2) (Optional) scale the whole map up uniformly.\n" +
            "3) Rebuild colliders.\n" +
            "Do NOT put the car or any Rigidbody under the map root before scaling.",
            MessageType.Info);

        root = (GameObject)EditorGUILayout.ObjectField("Map root", root, typeof(GameObject), true);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Scale", EditorStyles.boldLabel);
        scaleFactor = EditorGUILayout.FloatField("Scale multiplier", scaleFactor);
        using (new EditorGUI.DisabledScope(root == null || scaleFactor <= 0f))
        {
            if (GUILayout.Button("Scale map root uniformly"))
            {
                Undo.RecordObject(root.transform, "Scale map");
                root.transform.localScale *= scaleFactor;
                report = "Map root scaled x" + scaleFactor + ". Now rebuild colliders.";
            }
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Colliders", EditorStyles.boldLabel);
        mode = (Mode)EditorGUILayout.EnumPopup("Collider type", mode);
        removeExisting = EditorGUILayout.Toggle("Remove old colliders", removeExisting);
        shrink = EditorGUILayout.Slider("Shrink box (units)", shrink, 0f, 1f);
        skipKeywords = EditorGUILayout.TextField("Skip names containing", skipKeywords);

        using (new EditorGUI.DisabledScope(root == null))
        {
            if (GUILayout.Button("Rebuild colliders")) Rebuild();
        }

        if (!string.IsNullOrEmpty(report))
            EditorGUILayout.HelpBox(report, MessageType.None);
    }

    private void Rebuild()
    {
        string[] skip = skipKeywords.ToLowerInvariant()
            .Split(new[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).ToArray();

        bool IsSkipped(GameObject go)
        {
            string n = go.name.ToLowerInvariant();
            return skip.Any(k => n.Contains(k));
        }

        int removed = 0, added = 0, skipped = 0;
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();

        if (removeExisting)
        {
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            {
                if (c is TerrainCollider || IsSkipped(c.gameObject)) continue;
                Undo.DestroyObjectImmediate(c);
                removed++;
            }
        }

        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            if (IsSkipped(mf.gameObject)) { skipped++; continue; }
            if (mf.GetComponent<Collider>() != null) continue;   // already has one (kept ones)

            if (mode == Mode.Box)
            {
                var bc = Undo.AddComponent<BoxCollider>(mf.gameObject);
                Bounds b = mf.sharedMesh.bounds;      // LOCAL space -> same rotation as the model
                bc.center = b.center;
                bc.size = new Vector3(
                    Mathf.Max(0.01f, b.size.x - shrink),
                    Mathf.Max(0.01f, b.size.y),
                    Mathf.Max(0.01f, b.size.z - shrink));
            }
            else
            {
                var mc = Undo.AddComponent<MeshCollider>(mf.gameObject);
                mc.sharedMesh = mf.sharedMesh;
            }
            added++;
        }

        Undo.CollapseUndoOperations(group);
        report = "Removed " + removed + " old colliders, added " + added + ", skipped " + skipped + " (ground/roads).";
        Debug.Log("[MapColliderFixer] " + report);
    }
}
#endif
