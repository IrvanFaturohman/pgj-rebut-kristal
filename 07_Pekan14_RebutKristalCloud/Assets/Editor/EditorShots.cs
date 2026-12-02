using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Mengambil gambar jendela Editor (Hierarchy, Scene, Inspector, Project) untuk
// dokumentasi tahapan pembuatan. Dijalankan dalam mode GUI:
//   Unity -projectPath . -executeMethod EditorShots.Run -shotdir <folder>
public static class EditorShots
{
    static string dir;
    static readonly Queue<(float wait, Action act)> steps = new();
    static double nextTime;
    static EditorWindow current;

    public static void Run()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "-shotdir");
        dir = i >= 0 ? args[i + 1] : Path.GetFullPath("EditorShots");
        Directory.CreateDirectory(dir);

        EditorSceneManager.OpenScene("Assets/Scenes/Arena.unity");

        Add(3f, () => current = Open("UnityEditor.SceneHierarchyWindow", 380, 520));
        Add(1f, () => { Selection.activeGameObject = GameObject.Find("NetworkManager"); ExpandAll(); });
        Add(1.5f, () => Grab(current, "hierarchy"));

        Add(0.5f, () =>
        {
            current.Close();
            var sv = (SceneView)Open("UnityEditor.SceneView", 1100, 680);
            sv.drawGizmos = true;
            sv.LookAt(new Vector3(0f, 0f, -1f), Quaternion.Euler(52f, 0f, 0f), 13f, false, true);
            current = sv;
        });
        Add(2.5f, () => Grab(current, "scene"));

        Add(0.5f, () => { current.Close(); current = Open("UnityEditor.InspectorWindow", 520, 900); });
        Add(0.5f, () =>
        {
            // Lipat komponen bawaan agar OnlineSession dan CloudLeaderboard terlihat.
            var nmGo = GameObject.Find("NetworkManager");
            foreach (var c in nmGo.GetComponents<Component>())
                if (c is Transform || c is Unity.Netcode.NetworkManager)
                    UnityEditorInternal.InternalEditorUtility.SetIsInspectorExpanded(c, false);
            Selection.activeGameObject = nmGo;
        });
        Add(2f, () => Grab(current, "inspector_networkmanager"));
        Add(0.5f, () => Selection.activeGameObject = GameObject.Find("GameManager"));
        Add(2f, () => Grab(current, "inspector_gamemanager"));
        Add(0.5f, () =>
        {
            // Lipat komponen tampilan agar NetworkTransform & PlayerController terlihat.
            var pl = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player.prefab");
            foreach (var c in pl.GetComponents<Component>())
                if (c is Transform || c is MeshFilter || c is Renderer || c is Unity.Netcode.NetworkObject)
                    UnityEditorInternal.InternalEditorUtility.SetIsInspectorExpanded(c, false);
            Selection.activeObject = pl;
        });
        Add(2f, () => Grab(current, "inspector_player"));
        Add(0.5f, () => Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/KristalEmas.prefab"));
        Add(2f, () => Grab(current, "inspector_kristalemas"));
        Add(0.5f, () => Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Petir.prefab"));
        Add(2f, () => Grab(current, "inspector_petir"));

        Add(0.5f, () =>
        {
            current.Close();
            current = Open("UnityEditor.ProjectBrowser", 900, 420);
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>("Assets/Scripts/CloudLeaderboard.cs");
            EditorGUIUtility.PingObject(Selection.activeObject);
        });
        Add(2.5f, () => Grab(current, "project"));
        Add(0.5f, () => { current.Close(); Debug.Log("[EditorShots] SELESAI"); EditorApplication.Exit(0); });

        nextTime = EditorApplication.timeSinceStartup;
        EditorApplication.update += Tick;
    }

    static void Add(float wait, Action act) => steps.Enqueue((wait, act));

    static void Tick()
    {
        if (current != null) current.Repaint();
        if (EditorApplication.timeSinceStartup < nextTime || steps.Count == 0) return;
        var (wait, act) = steps.Dequeue();
        try { act(); }
        catch (Exception e) { Debug.LogError("[EditorShots] " + e); }
        nextTime = EditorApplication.timeSinceStartup + (steps.Count > 0 ? steps.Peek().wait : 0f);
    }

    static EditorWindow Open(string typeName, float w, float h)
    {
        var type = typeof(EditorWindow).Assembly.GetType(typeName);
        var win = (EditorWindow)ScriptableObject.CreateInstance(type);
        win.ShowUtility();
        win.position = new Rect(80, 80, w, h);
        win.Focus();
        return win;
    }

    static void ExpandAll()
    {
        foreach (var name in new[] { "Arena", "NetworkManager", "GameManager" })
        {
            var go = GameObject.Find(name);
            if (go != null) EditorGUIUtility.PingObject(go);
        }
    }

    static void Grab(EditorWindow win, string name)
    {
        var parentField = typeof(EditorWindow).GetField("m_Parent", BindingFlags.NonPublic | BindingFlags.Instance);
        var view = parentField.GetValue(win);
        var grab = view.GetType().GetMethod("GrabPixels", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);

        float ppp = EditorGUIUtility.pixelsPerPoint;
        var viewPos = (Rect)view.GetType().GetProperty("position", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).GetValue(view);
        int w = Mathf.RoundToInt(viewPos.width * ppp), h = Mathf.RoundToInt(viewPos.height * ppp);

        var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
        grab.Invoke(view, new object[] { rt, new Rect(0, 0, w, h) });
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        rt.Release();
        Debug.Log($"[EditorShots] {name} {w}x{h}");
    }
}
