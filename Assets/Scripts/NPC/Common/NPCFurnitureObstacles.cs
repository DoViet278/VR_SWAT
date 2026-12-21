using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Không cho NPC leo lên bàn trà, ghế lười, bồn cầu, chậu cây... NavMesh bake với Step Height 0.75 m (cần cho cầu thang /
/// bậc cửa) nên mặt trên của đồ thấp cũng đi được và nối với sàn: đường đi của NPC cắt qua bàn, thân bị đẩy ra rồi lại đi
/// vào, giật tại chỗ.
///
/// Lúc vào màn tìm mọi vật static cao MinHeight - MaxHeight mà giữa mặt trên có NavMesh, đặt NavMeshObstacle (carving)
/// đúng bằng vật đó để đường đi vòng qua. Obstacle nằm trong object riêng sinh lúc chạy, không sửa scene.
/// NPCAgentBase gọi Ensure.
/// </summary>
[DisallowMultipleComponent]
public class NPCFurnitureObstacles : MonoBehaviour
{
    private const float MinHeight = 0.28f; // thấp hơn (bậc cửa 0.23 m, thảm): bước qua được
    private const float MaxHeight = 1.2f;
    private const float MinWidth = 0.25f;
    private const float MaxWidth = 2.5f;   // rộng hơn: sàn, bục, chiếu nghỉ cầu thang
    private const float TopMargin = 0.3f;  // phần cắt cao hơn mặt trên ngần này (m) để xoá NavMesh trên đó

    private static NPCFurnitureObstacles s_Instance;

    /// <summary>Số vật đã chặn (test / debug).</summary>
    public static int Count => s_Instance != null ? s_Instance.transform.childCount : 0;

    /// <summary>Đảm bảo scene có đúng một NPCFurnitureObstacles.</summary>
    public static void Ensure()
    {
        if (!Application.isPlaying || s_Instance != null) return;
        s_Instance = new GameObject(nameof(NPCFurnitureObstacles)).AddComponent<NPCFurnitureObstacles>();
    }

    private void Start() // sau Awake / OnEnable của NavMeshSurface: NavMesh đã nạp
    {
        foreach (Collider col in FindObjectsByType<Collider>(FindObjectsSortMode.None))
            if (IsClimbable(col)) AddObstacle(col);
    }

    private static bool IsClimbable(Collider col)
    {
        if (col.isTrigger || !col.gameObject.isStatic || col is TerrainCollider) return false;
        Bounds b = col.bounds;
        if (b.size.y < MinHeight || b.size.y > MaxHeight) return false;
        if (Mathf.Min(b.size.x, b.size.z) < MinWidth || Mathf.Max(b.size.x, b.size.z) > MaxWidth) return false;
        // Có NavMesh ngay trên mặt: NPC đi lên được.
        return NavMesh.SamplePosition(new Vector3(b.center.x, b.max.y, b.center.z), out _, 0.15f, NavMesh.AllAreas);
    }

    private void AddObstacle(Collider col)
    {
        Transform t = col.transform;
        (Vector3 center, Vector3 size) = LocalBox(col);
        Vector3 scale = t.lossyScale;
        var go = new GameObject(col.name);
        go.transform.SetParent(transform);
        go.transform.SetPositionAndRotation(t.TransformPoint(center), t.rotation);
        Vector3 world = new(Mathf.Abs(size.x * scale.x), Mathf.Abs(size.y * scale.y), Mathf.Abs(size.z * scale.z));

        var obstacle = go.AddComponent<NavMeshObstacle>();
        obstacle.shape = NavMeshObstacleShape.Box;
        // Nới theo phương đứng (trục của vật có thể nằm ngang): chỉ cần phủ quá mặt trên.
        Vector3 up = go.transform.InverseTransformDirection(Vector3.up);
        int axis = Mathf.Abs(up.x) > 0.7f ? 0 : Mathf.Abs(up.z) > 0.7f ? 2 : 1;
        world[axis] += TopMargin * 2f;
        obstacle.size = world;
        obstacle.carving = true;
        obstacle.carveOnlyStationary = false; // đứng yên mãi: cắt ngay từ đầu
    }

    private static (Vector3 center, Vector3 size) LocalBox(Collider col) => col switch
    {
        BoxCollider box => (box.center, box.size),
        MeshCollider { sharedMesh: not null } mesh => (mesh.sharedMesh.bounds.center, mesh.sharedMesh.bounds.size),
        _ => (col.transform.InverseTransformPoint(col.bounds.center), col.transform.InverseTransformVector(col.bounds.size)),
    };
}
