using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;

/// <summary>
/// Không cho NPC (đồng đội, nghi phạm, con tin) đi xuyên cánh cửa đang đóng.
/// NavMesh nối thông qua mọi cửa (Door Standard có NavMeshModifier Ignore From Build, chỉ cửa khóa mới có lockBlocker
/// cắt NavMesh), nên agent vẫn tìm đường qua cửa đóng. Component này dò đoạn đường sắp đi (agent.path):
/// - Đường cắt mặt một cửa chưa mở đủ rộng (cánh cửa còn chắn lối) trong TriggerDistance: dừng agent trước cửa, quay mặt
///   về tay nắm, vươn tay trái (NPCWeaponHolder.ReachLeftHand), door.Request(Open) rồi chờ cửa mở >= PassAngle mới đi tiếp.
/// - Cửa khóa: KHÔNG tự mở (không ai mở được cửa khóa trừ người chơi / lệnh phá khóa): đứng lại trước cửa,
///   gọi OnDoorLocked một lần (đồng đội báo "Door is locked."). Bình thường đường không qua cửa khóa (lockBlocker cắt NavMesh).
/// - Người chơi / đồng đội khác đang giữ cửa (Busy): đứng chờ, thử lại.
/// - Đường đổi hướng không qua cửa đó nữa (lệnh mới) thì thôi chờ.
/// NPC (không phải Teammate) và Hostage tự thêm component này lúc Awake; Teammate thêm lớp con TeammateDoorPassage. Chạy trước NPCLocomotion để frame bị chặn không dời thân.
/// </summary>
[DefaultExecutionOrder(-10)]
[DisallowMultipleComponent]
public class NPCDoorPassage : MonoBehaviour
{
    [Tooltip("Cánh cửa quay được từng này độ trở lên thì coi như lối đi đã thông.")]
    [SerializeField] private float _passAngle = 60f;
    [Tooltip("Dừng lại khi còn cách mặt cửa (theo đường đi) chừng này m. Cộng thêm theo tốc độ để chạy cũng kịp dừng.")]
    [SerializeField] private float _triggerDistance = 0.9f;
    [Tooltip("Thời gian vươn tay tới tay nắm trước khi đẩy cửa (s).")]
    [SerializeField] private float _reachTime = 0.35f;
    [Tooltip("Tay bám cửa tối đa (s) sau khi đẩy.")]
    [SerializeField] private float _pushHoldTime = 0.6f;

    private const float ScanInterval = 0.1f;
    private const float SpanMargin = 0.3f;        // nới bề ngang ô cửa mỗi bên (m)
    private const float InDoorwayDistance = 0.2f; // đang đứng giữa khung cửa thì không chặn
    private const float MaxHeightDiff = 1.5f;     // cửa khác tầng thì bỏ
    private const float ScanRange = 10f;          // chỉ xét cửa trong bán kính này
    private const float RetryInterval = 0.25f;

    private NavMeshAgent _agent;
    private NPCAgentBase _agentBase; // NPC hoặc Hostage
    private NPCStun _stun;
    private NPCLocomotion _locomotion;
    private NPCWeaponHolder _holder;
    private Transform _lookPoint;
    private Transform _prevLook;
    private readonly Vector3[] _corners = new Vector3[32];
    private int _cornerCount;
    private readonly Dictionary<DoorController, float> _widths = new();

    private float _nextScan;
    private DoorController _door;   // cửa đang chờ
    private float _nextRequest;
    private bool _requested;
    private float _pushEnd;
    private bool _saidLocked;
    private bool _stoppedAgent;

    /// <summary>Cửa đang đứng chờ mở (null = không chờ).</summary>
    public DoorController WaitingDoor => _door;

    /// <summary>Số lần đã dừng trước cửa đóng (để test / debug).</summary>
    public int StopCount { get; private set; }

    private void Awake()
    {
        _agent = GetComponent<NavMeshAgent>();
        _stun = GetComponent<NPCStun>();
        _locomotion = GetComponent<NPCLocomotion>();
        _agentBase = GetComponent<NPCAgentBase>();
        _holder = GetComponentInChildren<NPCWeaponHolder>();
        _lookPoint = new GameObject($"{name}_DoorLook").transform;
    }

    // Cửa mở phải cắt NavMesh để đường đi vòng qua cánh (xem NPCDoorLeafObstacle).
    private void Start()
    {
        foreach (DoorController door in DoorController.All) NPCDoorLeafObstacle.Ensure(door);
    }

    private void OnDisable() => EndWait();

    private void OnDestroy()
    {
        if (_lookPoint != null) Destroy(_lookPoint.gameObject);
    }

    private void Update()
    {
        if (_agent == null || !_agent.enabled || !_agent.isOnNavMesh || IsDead)
        {
            EndWait();
            return;
        }

        if (_door == null)
        {
            if (Time.time < _nextScan) return;
            _nextScan = Time.time + ScanInterval;
            DoorController blocking = FindBlockingDoor();
            if (blocking != null) BeginWait(blocking);
            return;
        }

        TickWait();
    }

    // ---------- Chờ cửa ----------

    private void BeginWait(DoorController door)
    {
        _door = door;
        _nextRequest = Time.time + _reachTime;
        _requested = false;
        _saidLocked = false;
        StopCount++;
        if (_stun == null) _stun = GetComponent<NPCStun>();
        if (_locomotion != null)
        {
            _prevLook = _locomotion.LookTarget;
            _locomotion.LookTarget = _lookPoint;
        }
        _lookPoint.position = HandlePoint(door);
        Hold();
        Debug.Log($"[{CallSign}] Dừng trước cửa {door.name} ({door.State}), mở cửa rồi mới đi.", this);
    }

    private void TickWait()
    {
        DoorController door = _door;

        // Lối đã thông, hoặc đường không còn qua cửa này (lệnh mới / đi chỗ khác).
        if (IsPassable(door) || !PathCrosses(door))
        {
            EndWait();
            return;
        }

        Hold();
        Vector3 handle = HandlePoint(door);
        _lookPoint.position = handle;

        if (door.State == DoorState.Locked)
        {
            ReleaseHand();
            if (!_saidLocked) OnDoorLocked(door);
            _saidLocked = true;
            return;
        }

        if (!_requested)
        {
            Reach(handle);
            if (Time.time < _nextRequest) return;
            switch (door.Request(DoorAction.Open, Actor, transform.position))
            {
                case DoorRequestResult.Accepted:
                    _requested = true;
                    _pushEnd = Time.time + _pushHoldTime;
                    break;
                default:
                    // Busy: người chơi / đồng đội khác đang giữ hoặc đang mở cửa: thu tay, chờ rồi thử lại.
                    ReleaseHand();
                    _nextRequest = Time.time + RetryInterval;
                    break;
            }
            return;
        }

        // Đã đẩy: tay bám tay nắm một lúc. Cửa dừng mà vẫn chưa đủ rộng (vd. người chơi chặn) thì đẩy lại.
        if (Time.time < _pushEnd) Reach(handle);
        else ReleaseHand();
        if (!door.IsMoving)
        {
            door.Release(Actor);
            _requested = false;
            _nextRequest = Time.time + RetryInterval;
        }
    }

    private void EndWait()
    {
        if (_door != null)
        {
            _door.Release(Actor);
            if (_locomotion != null && _locomotion.LookTarget == _lookPoint) _locomotion.LookTarget = _prevLook;
            ReleaseHand();
        }
        _door = null;
        _requested = false;
        _prevLook = null;
        if (_stoppedAgent && _agent != null && _agent.enabled && _agent.isOnNavMesh
            && (_stun == null || !_stun.IsStunned) && !IsDead)
            _agent.isStopped = false;
        _stoppedAgent = false;
        _nextScan = 0f;
    }

    /// <summary>Giữ agent đứng yên (gán lại mỗi frame vì clip quay / hết choáng có thể bật lại agent).</summary>
    private void Hold()
    {
        if (_agent.isStopped) return;
        _agent.isStopped = true;
        _stoppedAgent = true;
    }

    private void Reach(Vector3 handle)
    {
        if (_holder == null) return;
        Vector3 toMe = transform.position - handle;
        toMe.y = 0f;
        _holder.ReachLeftHand(handle + (toMe.sqrMagnitude > 0.0001f ? toMe.normalized * 0.05f : Vector3.zero));
    }

    private void ReleaseHand()
    {
        if (_holder != null) _holder.ReleaseLeftHand();
    }

    // ---------- Dò cửa trên đường đi ----------

    private bool IsPassable(DoorController door) =>
        door.State == DoorState.Breached || (door.State == DoorState.Open && Mathf.Abs(door.Angle) >= _passAngle);

    private DoorController FindBlockingDoor()
    {
        if (_agent.pathPending || !_agent.hasPath || _agent.isStopped) return null;
        ReadCorners();
        float reach = _triggerDistance + _agent.speed * 0.15f;
        DoorController best = null;
        float bestDist = float.PositiveInfinity;
        foreach (DoorController door in DoorController.All)
        {
            if (door == null || IsPassable(door)) continue;
            if ((door.transform.position - transform.position).sqrMagnitude > ScanRange * ScanRange) continue;
            float d = CrossDistance(door, reach);
            if (d < bestDist) { bestDist = d; best = door; }
        }
        return best;
    }

    /// <summary>Đường hiện tại (agent dừng vẫn giữ path; lệnh mới thì là path mới) còn đi qua cửa này không.</summary>
    private bool PathCrosses(DoorController door)
    {
        if (_agent.pathPending) return true;
        if (!_agent.hasPath) return false;
        ReadCorners();
        return CrossDistance(door, float.PositiveInfinity) < float.PositiveInfinity;
    }

    private void ReadCorners() => _cornerCount = _agent.path.GetCornersNonAlloc(_corners);

    /// <summary>
    /// Quãng đường (theo path của agent, tính từ vị trí hiện tại) tới chỗ đường cắt mặt ô cửa; không cắt trong
    /// maxDistance thì +vô cực. Đang đứng ngay trong khung cửa thì không tính (đã đang đi qua).
    /// </summary>
    private float CrossDistance(DoorController door, float maxDistance)
    {
        int n = _cornerCount;
        if (n < 2) return float.PositiveInfinity;

        Transform dt = door.transform;
        float hingeX = door.HingeLocalPosition.x;
        float farX = hingeX + door.LeafAxisSign * LeafWidth(door);
        float lo = Mathf.Min(hingeX, farX) - SpanMargin, hi = Mathf.Max(hingeX, farX) + SpanMargin;

        Vector3 me = dt.InverseTransformPoint(transform.position);
        if (Mathf.Abs(me.z) < InDoorwayDistance && me.x > lo && me.x < hi) return float.PositiveInfinity;

        Vector3 prevWorld = transform.position;
        Vector3 prev = me;
        float travelled = 0f;
        for (int i = 1; i < n && travelled <= maxDistance; i++)
        {
            Vector3 curWorld = _corners[i];
            Vector3 cur = dt.InverseTransformPoint(curWorld);
            float seg = Vector3.Distance(prevWorld, curWorld);
            if ((prev.z > 0f) != (cur.z > 0f) && Mathf.Abs(prev.z - cur.z) > 0.0001f)
            {
                float t = prev.z / (prev.z - cur.z);
                float x = Mathf.Lerp(prev.x, cur.x, t);
                Vector3 hitWorld = Vector3.Lerp(prevWorld, curWorld, t);
                float dist = travelled + seg * t;
                if (x > lo && x < hi && Mathf.Abs(hitWorld.y - dt.position.y) < MaxHeightDiff && dist <= maxDistance)
                    return dist;
            }
            travelled += seg;
            prevWorld = curWorld;
            prev = cur;
        }
        return float.PositiveInfinity;
    }

    /// <summary>Bề ngang cánh cửa: khoảng cách ngang bản lề -> tay nắm (không đổi khi cửa quay) + mép, mặc định 0.9 m.</summary>
    private float LeafWidth(DoorController door)
    {
        if (_widths.TryGetValue(door, out float w)) return w;
        w = 0.9f;
        Transform handle = TeammateNodeUtils.FindDoorHandle(door, 1f) ?? TeammateNodeUtils.FindDoorHandle(door, -1f);
        if (handle != null && handle != door.transform)
        {
            Vector3 hinge = door.transform.TransformPoint(door.HingeLocalPosition);
            Vector3 d = handle.position - hinge;
            d.y = 0f;
            w = Mathf.Clamp(d.magnitude + 0.1f, 0.6f, 1.6f);
        }
        _widths[door] = w;
        return w;
    }

    private Vector3 HandlePoint(DoorController door)
    {
        float side = TeammateNodeUtils.DoorSide(door, transform.position);
        Transform handle = TeammateNodeUtils.FindDoorHandle(door, side);
        return TeammateNodeUtils.DoorHandlePoint(door, handle, side);
    }

    private bool IsDead => _agentBase != null && _agentBase.IsDead;

    /// <summary>Đường đi bị cửa khóa chặn (gọi một lần mỗi lần chờ). Mặc định chỉ đứng lại.</summary>
    protected virtual void OnDoorLocked(DoorController door) { }

    /// <summary>Ai giữ cửa khi Request(Open) (Teammate: chính Teammate, trùng actor với node Open Door).</summary>
    protected virtual Object Actor => this;

    protected virtual string CallSign => name;

    /// <summary>Thêm component nếu chưa có (Teammate đã có lớp con thì thôi).</summary>
    public static void Ensure(GameObject npc)
    {
        if (npc != null && !npc.TryGetComponent(out NPCDoorPassage _)) npc.AddComponent<NPCDoorPassage>();
    }
}
