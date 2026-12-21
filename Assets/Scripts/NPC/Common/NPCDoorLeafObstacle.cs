using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;

/// <summary>
/// Cho NavMesh biết cánh cửa đang mở: gắn NavMeshObstacle (carving) lên cánh để đường đi của NPC vòng qua mép cánh.
/// Không có nó thì đường đi xuyên qua cánh trong khi NPCLocomotion.PushOutOfSolids đẩy thân ra, NPC kẹt tại chỗ.
/// Chỉ cắt NavMesh khi lối đã thông (mở >= MinOpenAngle) và cửa không tự quay: cửa đóng / hé phải để đường đi xuyên qua,
/// thì NPCDoorPassage mới biết mà mở. NPCDoorPassage tự gắn component này vào mọi cửa.
///
/// Phần cắt luôn rộng hơn cánh thật một bán kính agent mỗi bên. Cửa mở ra hành lang hẹp (1.8 m, cánh 1.2 m) thì cắt đứt luôn
/// hành lang, NPC vừa mở cửa xong là kẹt. Nên cắt xong phải kiểm tra lại: chỗ nào trước đó đi tới được mà giờ mất đường thì
/// co ngắn phần cắt từ mép ngoài của cánh (NPCLocomotion tự trượt thân qua mép), co hết mà vẫn đứt thì thôi không cắt.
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

    private const float CheckDelay = 0.3f;  // chờ NavMesh cắt xong
    private const float ShrinkStep = 0.25f; // mỗi lần co bớt (m)
    private const float MinLength = 0.3f;

    private int _axis;
    private float _towardHinge, _axisScale;
    private Vector3 _fullCenter, _fullSize;
    private bool _carving, _gaveUp;
    private float _checkAt = -1f;
    private readonly List<Vector3> _reachable = new(); // các chỗ quanh cửa nối với nhau trước khi cắt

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

        _axis = axis;
        _towardHinge = towardHinge;
        _axisScale = Mathf.Max(0.01f, Mathf.Abs(scale[axis]));
        _fullCenter = center;
        _fullSize = size;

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
        if (carve != _carving)
        {
            _carving = carve;
            _gaveUp = false;
            if (carve)
            {
                RememberReachable();
                _obstacle.center = _fullCenter;
                _obstacle.size = _fullSize;
                _checkAt = Time.time + CheckDelay;
            }
            _obstacle.enabled = carve;
        }
        if (_carving && !_gaveUp && _checkAt > 0f && Time.time >= _checkAt) CheckNotCutOff();
    }

    private void RememberReachable()
    {
        _reachable.Clear();
        Vector3 centre = _obstacle.transform.position;
        centre.y = _door.transform.position.y;
        foreach (float radius in new[] { 1.5f, 2.2f, 3f })
            for (int i = 0; i < 360; i += 45)
                Remember(centre + Quaternion.Euler(0f, i, 0f) * Vector3.forward * radius, centre.y);
        // NPC đang đứng quanh cửa: đừng để cánh cửa nhốt họ vào góc.
        foreach (NPCAgentBase agent in NPCAgentBase.All)
            if (agent != null && !agent.IsDead && Vector3.Distance(agent.transform.position, centre) < 4f) Remember(agent.transform.position, centre.y);
    }

    private void Remember(Vector3 p, float floor)
    {
        if (!NavMesh.SamplePosition(p, out NavMeshHit hit, 0.3f, NavMesh.AllAreas) || Mathf.Abs(hit.position.y - floor) > 0.5f) return;
        if (_reachable.Count == 0 || Connected(_reachable[0], hit.position)) _reachable.Add(hit.position);
    }

    /// <summary>Cắt xong mà có chỗ mất đường: co phần cắt lại rồi kiểm tra tiếp.</summary>
    private void CheckNotCutOff()
    {
        _checkAt = -1f;
        Vector3? from = null;
        bool cut = false;
        foreach (Vector3 p in _reachable)
        {
            // Chỗ nằm gọn trong phần bị cắt thì bỏ qua.
            if (!NavMesh.SamplePosition(p, out NavMeshHit hit, 0.35f, NavMesh.AllAreas)) continue;
            if (from == null) from = hit.position;
            else if (!Connected(from.Value, hit.position)) { cut = true; break; }
        }
        if (!cut) return;

        Vector3 size = _obstacle.size, center = _obstacle.center;
        float step = ShrinkStep / _axisScale;
        if ((size[_axis] - step) * _axisScale < MinLength)
        {
            _gaveUp = true;
            _obstacle.enabled = false;
            return;
        }
        size[_axis] -= step;
        center[_axis] += _towardHinge * step * 0.5f;
        _obstacle.size = size;
        _obstacle.center = center;
        _checkAt = Time.time + CheckDelay;
    }

    private static bool Connected(Vector3 a, Vector3 b)
    {
        var path = new NavMeshPath();
        return NavMesh.CalculatePath(a, b, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
    }

    private BoxCollider FindLeaf()
    {
        BoxCollider[] boxes = GetComponentsInChildren<BoxCollider>().Where(c => !c.isTrigger).ToArray();
        return boxes.FirstOrDefault(c => c.name == "Door")
               ?? boxes.OrderByDescending(c => c.bounds.size.sqrMagnitude).FirstOrDefault();
    }
}
