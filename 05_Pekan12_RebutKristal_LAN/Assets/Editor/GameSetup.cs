using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Menyusun scene Arena, prefab, material, dan NetworkManager untuk game Rebut Kristal.
// Menu: Rebut Kristal > Setup Scene / Build macOS / Build Windows
public static class GameSetup
{
    const string ScenePath = "Assets/Scenes/Arena.unity";
    const string PrefabDir = "Assets/Prefabs";
    const string MatDir = "Assets/Materials";

    [MenuItem("Rebut Kristal/Setup Scene")]
    public static void SetupScene()
    {
        foreach (var f in new[] { "Scenes", "Scripts", "Prefabs", "Materials" })
            if (!AssetDatabase.IsValidFolder("Assets/" + f)) AssetDatabase.CreateFolder("Assets", f);

        var floorMat = Mat("Lantai", new Color(0.16f, 0.22f, 0.28f));
        var lineMat = Mat("GarisArena", new Color(0.24f, 0.32f, 0.40f));
        var wallMat = Mat("Dinding", new Color(0.33f, 0.40f, 0.48f));
        var playerMat = Mat("Pemain", Color.white, 0.6f);
        var kristalMat = Mat("Kristal", new Color(0.30f, 0.80f, 1.00f), 0.8f, new Color(0.10f, 0.45f, 0.70f));
        var emasMat = Mat("KristalEmas", new Color(1.00f, 0.78f, 0.15f), 0.9f, new Color(0.60f, 0.40f, 0.00f));
        var bomMat = Mat("Bom", new Color(0.12f, 0.12f, 0.14f), 0.7f);
        var sumbuMat = Mat("SumbuBom", new Color(1.00f, 0.30f, 0.25f), 0.3f, new Color(0.8f, 0.1f, 0.05f));

        // ----- Prefab -----
        var player = BuildPlayer(playerMat);
        var kristal = BuildCollectible("Kristal", CollectibleKind.Kristal, PrimitiveType.Cube, kristalMat, 0.55f, null);
        var emas = BuildCollectible("KristalEmas", CollectibleKind.KristalEmas, PrimitiveType.Cube, emasMat, 0.75f, null);
        var bom = BuildCollectible("Bom", CollectibleKind.Bom, PrimitiveType.Sphere, bomMat, 0.8f, sumbuMat);

        // ----- Scene -----
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        var arena = new GameObject("Arena");
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Lantai";
        floor.transform.SetParent(arena.transform);
        float size = GameManager.ArenaHalfSize * 2f;
        floor.transform.localScale = new Vector3(size / 10f, 1f, size / 10f);
        floor.GetComponent<Renderer>().sharedMaterial = floorMat;

        // Garis bantu lantai (petak 3x3 unit).
        for (int i = -2; i <= 2; i++)
        {
            Line(arena.transform, new Vector3(i * 3f, 0.01f, 0f), new Vector3(0.06f, 0.01f, size), lineMat);
            Line(arena.transform, new Vector3(0f, 0.01f, i * 3f), new Vector3(size, 0.01f, 0.06f), lineMat);
        }

        // Dinding pembatas.
        float h = GameManager.ArenaHalfSize;
        Wall(arena.transform, new Vector3(0, 0.5f, h + 0.25f), new Vector3(size + 1f, 1f, 0.5f), wallMat);
        Wall(arena.transform, new Vector3(0, 0.5f, -h - 0.25f), new Vector3(size + 1f, 1f, 0.5f), wallMat);
        Wall(arena.transform, new Vector3(h + 0.25f, 0.5f, 0), new Vector3(0.5f, 1f, size), wallMat);
        Wall(arena.transform, new Vector3(-h - 0.25f, 0.5f, 0), new Vector3(0.5f, 1f, size), wallMat);

        var cam = Camera.main;
        cam.transform.position = new Vector3(0f, 19f, -13.5f);
        cam.transform.rotation = Quaternion.Euler(55f, 0f, 0f);
        cam.fieldOfView = 52f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.07f, 0.09f, 0.12f);

        var light = Object.FindAnyObjectByType<Light>();
        light.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
        light.intensity = 1.1f;
        light.shadows = LightShadows.Soft;

        // GameManager (NetworkObject di scene).
        var gmGo = new GameObject("GameManager");
        gmGo.AddComponent<NetworkObject>();
        var gm = gmGo.AddComponent<GameManager>();
        gm.KristalPrefab = kristal;
        gm.KristalEmasPrefab = emas;
        gm.BomPrefab = bom;

        // NetworkManager + Unity Transport.
        var nmGo = new GameObject("NetworkManager");
        var nm = nmGo.AddComponent<NetworkManager>();
        var utp = nmGo.AddComponent<UnityTransport>();
        nm.NetworkConfig ??= new NetworkConfig();
        nm.NetworkConfig.NetworkTransport = utp;
        nm.NetworkConfig.EnableSceneManagement = true;
        nm.NetworkConfig.ConnectionApproval = true;
        nm.NetworkConfig.PlayerPrefab = player;
        nm.NetworkConfig.TickRate = 30;

        var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>("Assets/DefaultNetworkPrefabs.asset");
        foreach (var p in new[] { player, kristal, emas, bom })
            if (!list.Contains(p)) list.Add(new NetworkPrefab { Prefab = p });
        EditorUtility.SetDirty(list);
        nm.NetworkConfig.Prefabs.NetworkPrefabsLists = new List<NetworkPrefabsList> { list };

        utp.SetConnectionData("127.0.0.1", 7777, "0.0.0.0");
        utp.MaxConnectAttempts = 10;
        nmGo.AddComponent<NetworkMenu>();
        nmGo.AddComponent<AutoDemo>();
        EditorUtility.SetDirty(nm);
        EditorUtility.SetDirty(utp);

        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

        PlayerSettings.productName = "Rebut Kristal";
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 1280;
        PlayerSettings.defaultScreenHeight = 720;
        PlayerSettings.resizableWindow = true;
        PlayerSettings.runInBackground = true;
        PlayerSettings.visibleInBackground = true;

        AssetDatabase.SaveAssets();
        Debug.Log("[GameSetup] Scene siap: " + ScenePath);
    }

    static GameObject BuildPlayer(Material mat)
    {
        var root = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        root.name = "Player";
        root.GetComponent<Renderer>().sharedMaterial = mat;
        Object.DestroyImmediate(root.GetComponent<Collider>());

        // "Mata" penunjuk arah hadap.
        var eye = GameObject.CreatePrimitive(PrimitiveType.Cube);
        eye.name = "Arah";
        eye.transform.SetParent(root.transform);
        eye.transform.localPosition = new Vector3(0f, 0.45f, 0.42f);
        eye.transform.localScale = new Vector3(0.6f, 0.18f, 0.2f);
        eye.GetComponent<Renderer>().sharedMaterial = Mat("Visor", new Color(0.08f, 0.1f, 0.12f), 0.9f);
        Object.DestroyImmediate(eye.GetComponent<Collider>());

        root.AddComponent<NetworkObject>();
        var nt = root.AddComponent<NetworkTransform>();
        nt.SyncRotAngleX = false;
        nt.SyncRotAngleZ = false;
        nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
        nt.Interpolate = true;
        root.AddComponent<PlayerController>();
        return SavePrefab(root, "Player");
    }

    static GameObject BuildCollectible(string name, CollectibleKind kind, PrimitiveType shape,
                                       Material mat, float scale, Material accent)
    {
        var root = new GameObject(name);
        var vis = GameObject.CreatePrimitive(shape);
        vis.name = "Visual";
        vis.transform.SetParent(root.transform);
        vis.transform.localScale = Vector3.one * scale;
        vis.GetComponent<Renderer>().sharedMaterial = mat;
        Object.DestroyImmediate(vis.GetComponent<Collider>());
        if (accent != null)
        {
            var fuse = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            fuse.name = "Sumbu";
            fuse.transform.SetParent(vis.transform);
            fuse.transform.localPosition = new Vector3(0f, 0.55f, 0f);
            fuse.transform.localScale = new Vector3(0.18f, 0.15f, 0.18f);
            fuse.GetComponent<Renderer>().sharedMaterial = accent;
            Object.DestroyImmediate(fuse.GetComponent<Collider>());
        }
        root.AddComponent<NetworkObject>();
        root.AddComponent<Collectible>().Kind = kind;
        return SavePrefab(root, name);
    }

    static GameObject SavePrefab(GameObject go, string name)
    {
        var prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabDir}/{name}.prefab");
        Object.DestroyImmediate(go);
        return prefab;
    }

    static void Line(Transform parent, Vector3 pos, Vector3 scale, Material mat)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = "Garis";
        g.transform.SetParent(parent);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
        Object.DestroyImmediate(g.GetComponent<Collider>());
    }

    static void Wall(Transform parent, Vector3 pos, Vector3 scale, Material mat)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = "Dinding";
        g.transform.SetParent(parent);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
    }

    static Material Mat(string name, Color color, float smooth = 0.2f, Color? emission = null)
    {
        string path = $"{MatDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Standard"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.color = color;
        mat.SetFloat("_Glossiness", smooth);
        if (emission.HasValue)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission.Value);
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }

    [MenuItem("Rebut Kristal/Build macOS")]
    public static void BuildMac() => Build(BuildTarget.StandaloneOSX, "Builds/macOS/RebutKristal.app");

    [MenuItem("Rebut Kristal/Build Windows")]
    public static void BuildWindows() => Build(BuildTarget.StandaloneWindows64, "Builds/Windows/RebutKristal.exe");

    static void Build(BuildTarget target, string path)
    {
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = path,
            target = target,
            options = BuildOptions.None,
        });
        Debug.Log("[GameSetup] Build result: " + report.summary.result);
        if (Application.isBatchMode && report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            EditorApplication.Exit(1);
    }

    public static void SetupAndBuild()
    {
        SetupScene();
        BuildMac();
    }
}
