using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// Dựng NPC cho Main Scene (menu Tools/VR SWAT/Main Scene/Setup NPCs): bake NavMesh, đặt 2 đồng đội, 5 nghi phạm,
/// 3 con tin vào object "NPCs", tạo Squad + menu lệnh VR. Chạy lại được (xóa "NPCs" cũ rồi đặt lại).
/// Tool KHÔNG tự lưu scene: xem xong bấm Ctrl+S. Báo cáo vị trí: Logs/NPCSetup.txt.
/// </summary>
public static class MainSceneNPCSetup
{
    private const string ScenePath = "Assets/Scenes/Main Scene.unity";
    private const string NavMeshAssetPath = "Assets/Scenes/Main Scene NavMesh.asset";
    private const string ReportPath = "Logs/NPCSetup.txt";
    private const string RootName = "NPCs";
    private const float Floor2 = 2.69f;

    private class Spawn
    {
        public string Name;
        public string Prefab;
        public Vector3 LookAt;
        public Vector3[] Candidates; // theo thứ tự ưu tiên
    }

    private static Vector3 Down(float x, float z) => new Vector3(x, 0f, z);
    private static Vector3 Up(float x, float z) => new Vector3(x, Floor2, z);

    // Toạ độ world. Tầng 1: sảnh người chơi (z âm), bếp + phòng khách (x > 6). Tầng 2: phòng lớn (x > 4.5),
    // phòng sofa (-x, -z), phòng ngủ nhỏ (-x, +z).
    private static readonly Spawn[] Spawns =
    {
        new Spawn { Name = "Teammate 1", Prefab = "Teammate", LookAt = Down(1.4f, 5f),
            Candidates = new[] { Down(1.2f, -5.2f), Down(1f, -4.3f), Down(0.5f, -3f), Down(2f, -2f) } },
        new Spawn { Name = "Teammate 2", Prefab = "Teammate", LookAt = Down(3.2f, 5f),
            Candidates = new[] { Down(3.3f, -5.2f), Down(3.5f, -4.3f), Down(4f, -3f), Down(2f, -1.5f) } },

        new Spawn { Name = "Enemy 1 (phong khach)", Prefab = "Enemy", LookAt = Down(7f, 2f),
            Candidates = new[] { Down(8f, 4.8f), Down(8f, 1.5f), Down(10.8f, 0.8f), Down(7.5f, 4f) } },
        new Spawn { Name = "Enemy 2 (bep)", Prefab = "Enemy", LookAt = Down(6f, -3.7f),
            Candidates = new[] { Down(9f, -1.5f), Down(9f, -4.5f), Down(7.5f, -2.5f), Down(10.5f, -3f) } },
        new Spawn { Name = "Enemy 3 (tang 2)", Prefab = "Enemy", LookAt = Up(5f, -1f),
            Candidates = new[] { Up(9f, -3f), Up(8f, -4f), Up(7f, -2f), Up(10f, -1f), Down(10.5f, -5f) } },
        new Spawn { Name = "Enemy 4 (tang 2)", Prefab = "Enemy", LookAt = Up(6f, -1f),
            Candidates = new[] { Up(7f, 2.5f), Up(9f, 2f), Up(6.5f, 0.5f), Up(10f, 3f), Down(4.5f, 5.2f) } },
        new Spawn { Name = "Enemy 5 (tang 2)", Prefab = "Enemy", LookAt = Up(-1f, 0f),
            Candidates = new[] { Up(-2f, 2.5f), Up(-2.5f, 4f), Up(0f, -0.8f), Up(5.5f, 4f), Down(-3f, -3.5f), Down(1.5f, 4.5f) } },

        new Spawn { Name = "Hostage 1 (phong khach)", Prefab = "Hostage", LookAt = Down(8f, 3f),
            Candidates = new[] { Down(10.8f, 5f), Down(11f, 1f), Down(7f, 5f), Down(10f, 4.5f) } },
        new Spawn { Name = "Hostage 2 (tang 2)", Prefab = "Hostage", LookAt = Up(-1f, -2f),
            Candidates = new[] { Up(-3.5f, -4f), Up(-2.5f, -3.5f), Up(10.5f, -4.8f), Up(11f, 0f), Down(11f, -5f) } },
        new Spawn { Name = "Hostage 3 (tang 2)", Prefab = "Hostage", LookAt = Up(-1f, 2f),
            Candidates = new[] { Up(-3.5f, 4.8f), Up(-2f, 5f), Up(6f, -4.5f), Up(5.5f, 1f), Down(-3.5f, -3.5f), Down(11f, -2.5f) } },
    };

    [MenuItem("Tools/VR SWAT/Main Scene/Setup NPCs")]
    public static void Setup()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError("[MainScene NPC] Thoát Play mode rồi chạy lại.");
            return;
        }
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            scene = EditorSceneManager.OpenScene(ScenePath);
        }
        GameObject player = GameObject.FindWithTag("Player");
        if (player == null) { Debug.LogError("[MainScene NPC] Scene không có object tag Player."); return; }

        GameObject old = GameObject.Find(RootName);
        if (old != null) Undo.DestroyObjectImmediate(old); // xóa trước khi bake để NPC cũ không khoét NavMesh

        BakeNavMesh(player);

        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Setup NPCs");
        var report = new StringBuilder();
        report.AppendLine($"player {player.transform.position}, NavMesh {NavMesh.CalculateTriangulation().indices.Length / 3} tam giác");

        var used = new List<Vector3>();
        foreach (Spawn spawn in Spawns) Place(spawn, root.transform, player.transform.position, used, report);

        SquadCommandMenuSetup.Create(); // panel lệnh + object Squad (SquadController)
        EditorSceneManager.MarkSceneDirty(scene);

        Directory.CreateDirectory("Logs");
        File.WriteAllText(ReportPath, report.ToString());
        Selection.activeGameObject = root;
        Debug.Log($"[MainScene NPC] Xong. Xem lại rồi bấm Ctrl+S.\n{report}");
    }

    private static void BakeNavMesh(GameObject player)
    {
        NavMeshSurface surface = Object.FindAnyObjectByType<NavMeshSurface>();
        if (surface == null)
        {
            surface = new GameObject("NavMesh").AddComponent<NavMeshSurface>();
            Undo.RegisterCreatedObjectUndo(surface.gameObject, "Setup NPCs");
        }
        surface.collectObjects = CollectObjects.All;
        surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;

        // Người chơi và đồ cầm được (súng, đồ vật) không được khoét lỗ NavMesh.
        IgnoreInBake(player.transform.root.gameObject);
        foreach (Rigidbody body in Object.FindObjectsByType<Rigidbody>(FindObjectsSortMode.None))
            if (body.GetComponentInParent<NavMeshModifier>() == null)
                IgnoreInBake(body.gameObject);

        surface.RemoveData();
        surface.BuildNavMesh();
        NavMeshData data = surface.navMeshData;
        surface.RemoveData();
        AssetDatabase.DeleteAsset(NavMeshAssetPath);
        AssetDatabase.CreateAsset(data, NavMeshAssetPath);
        surface.navMeshData = data;
        surface.AddData();
        EditorUtility.SetDirty(surface);
        AssetDatabase.SaveAssets();
    }

    private static void IgnoreInBake(GameObject go)
    {
        if (!go.TryGetComponent(out NavMeshModifier modifier)) modifier = Undo.AddComponent<NavMeshModifier>(go);
        modifier.ignoreFromBuild = true;
    }

    private static void Place(Spawn spawn, Transform parent, Vector3 player, List<Vector3> used, StringBuilder report)
    {
        // Lượt 1: chỗ đi bộ tới được từ người chơi. Lượt 2: chỗ có NavMesh (sau cửa đóng...), kèm cảnh báo.
        Vector3 point = default;
        bool found = false, reachable = false;
        for (int pass = 0; pass < 2 && !found; pass++)
        {
            foreach (Vector3 candidate in spawn.Candidates)
            {
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 0.8f, NavMesh.AllAreas)) continue;
                if (Mathf.Abs(hit.position.y - candidate.y) > 0.4f) continue; // trên giường / bàn / khác tầng
                if (used.Exists(u => Vector3.Distance(u, hit.position) < 1f)) continue;
                reachable = Reachable(player, hit.position);
                if (pass == 0 && !reachable) continue;
                point = hit.position;
                found = true;
                break;
            }
        }
        if (!found)
        {
            report.AppendLine($"LỖI {spawn.Name}: không chỗ nào có NavMesh, chưa đặt.");
            return;
        }

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/NPC/{spawn.Prefab}.prefab");
        var npc = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        npc.name = spawn.Name;
        Vector3 look = spawn.LookAt - point;
        look.y = 0f;
        npc.transform.SetPositionAndRotation(point, Quaternion.LookRotation(look.sqrMagnitude > 0.01f ? look : Vector3.forward));
        used.Add(point);

        string sight = spawn.Prefab == "Enemy" && !Physics.Linecast(point + Vector3.up * 1.6f,
            new Vector3(player.x, player.y + 1.6f, player.z), ~0, QueryTriggerInteraction.Ignore)
            ? " | CHÚ Ý: thấy người chơi ngay lúc bắt đầu" : "";
        report.AppendLine($"{spawn.Name}: {point}{(reachable ? "" : " | CẢNH BÁO: không đi tới được từ người chơi")}{sight}");
    }

    private static bool Reachable(Vector3 from, Vector3 to)
    {
        var path = new NavMeshPath();
        return NavMesh.SamplePosition(from, out NavMeshHit start, 1.5f, NavMesh.AllAreas)
               && NavMesh.CalculatePath(start.position, to, NavMesh.AllAreas, path)
               && path.status == NavMeshPathStatus.PathComplete;
    }
}
