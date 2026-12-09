using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;

/// <summary>
/// Cho NavMesh biết cánh cửa đang mở: gắn NavMeshObstacle (carving) lên cánh để đường đi của NPC vòng qua mép cánh.
/// Không có nó thì đường đi xuyên qua cánh trong khi NPCLocomotion.PushOutOfSolids đẩy thân ra, NPC kẹt tại chỗ.
/// Chỉ cắt NavMesh khi lối đã thông (mở >= MinOpenAngle) và cửa không tự quay: cửa đóng / hé phải để đường đi xuyên qua,
/// thì NPCDoorPassage mới biết mà mở. NPCDoorPassage tự gắn component này vào mọi cửa.
/// </summary>
[DisallowMultipleComponent]
public class NPCDoorLeafObstacle : MonoBehaviour
{
    private const float MinOpenAngle = 60f; // trùng PassAngle của NPCDoorPassage
    private const float HingeTrim = 0.2f;   // bỏ đoạn sát bản lề (m) để phần cắt (nới thêm bán kính agent) không hẹp ô cửa

    /// <summary>Tắt để so sánh trong test (mặc định bật).</summary>
    public static bool CarvingEnabled = true;

    private DoorController _door;
    private NavMeshObstacle _obstacle;

    /// <summary>Vật cản trên cánh cửa (null nếu cửa không có BoxCollider cánh).</summary>
    public NavMeshObstacle Obstacle => _obstacle;

    public static void Ensure(DoorController door)
    {
        if (door != null && !door.TryGetComponent(out NPCDoorLeafObstacle _)) door.gameObject.AddComponent<NPCDoorLeafObstacle>();
    }

    private void Awake()
    {
        _door = GetComponent<DoorController>();
        BoxCollider leaf = FindLeaf();
        if (_door == null || leaf == null) return;

        Transform t = leaf.transform;
        Vector3 center = leaf.center;
        Vector3 size = leaf.size;
        Vector3 scale = t.lossyScale;
        // Trục bề ngang của cánh: trục nằm ngang dài hơn trong toạ độ local của collider.
        int axis = Mathf.Abs(size.x * scale.x) >= Mathf.Abs(size.z * scale.z) ? 0 : 2;
        float trim = Mathf.Min(HingeTrim / Mathf.Max(0.01f, Mathf.Abs(scale[axis])), size[axis] * 0.5f);
        Vector3 hinge = t.InverseTransformPoint(_door.transform.TransformPoint(_door.HingeLocalPosition));
        float towardHinge = Mathf.Sign(hinge[axis] - center[axis]);
        size[axis] -= trim;
        center[axis] -= towardHinge * trim * 0.5f;

        _obstacle = leaf.gameObject.AddComponent<NavMeshObstacle>();
        _obstacle.enabled = false;
        _obstacle.shape = NavMeshObstacleShape.Box;
        _obstacle.center = center;
        _obstacle.size = size;
        _obstacle.carving = true;
        _obstacle.carveOnlyStationary = true;
        _obstacle.carvingTimeToStationary = 0.1f;
    }

    private void Update()
    {
        if (_obstacle == null) return;
        bool open = _door.State == DoorState.Breached || _door.State == DoorState.Open;
        bool carve = CarvingEnabled && open && !_door.IsMoving && Mathf.Abs(_door.Angle) >= MinOpenAngle;
        if (_obstacle.enabled != carve) _obstacle.enabled = carve;
    }

    private BoxCollider FindLeaf()
    {
        BoxCollider[] boxes = GetComponentsInChildren<BoxCollider>().Where(c => !c.isTrigger).ToArray();
        return boxes.FirstOrDefault(c => c.name == "Door")
               ?? boxes.OrderByDescending(c => c.bounds.size.sqrMagnitude).FirstOrDefault();
    }
}
