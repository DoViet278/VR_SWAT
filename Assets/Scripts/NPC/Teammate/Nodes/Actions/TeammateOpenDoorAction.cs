using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Mở cửa OrderDoor như người thật:
/// 1. Approach: đi bộ tới trước tay nắm (phía chỗ stack, cách mặt cửa HandleStandOff m).
/// 2. Turn: quay mặt về tay nắm.
/// 3. Reach: hạ súng, vươn tay trái (IK, NPCWeaponHolder.ReachLeftHand) tới tay nắm.
/// 4. Push: door.Request(Open), tay bám tay nắm đẩy cửa tới khi hết tầm tay. Cửa khóa: lắc tay nắm 0.5 s rồi thôi.
///    Cửa quay về phía mình (phía kia bị tường chặn): buông tay, lùi ngay khỏi đường quay của cánh cửa.
/// 5. Return: thu tay về súng, quay lại OrderPos (chỗ stack, ngoài "fatal funnel") rồi Success.
/// Không có NPCWeaponHolder (rig không phải người) thì bỏ bước vươn tay. Busy (người chơi đang nắm cửa) thì chờ,
/// quá MoveTimeout = thất bại. Cửa không mở được (khóa / hết giờ) = ReportDone(false).
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Open Door", story: "[Self] opens the ordered door", category: "Teammate", id: "7dfb9c01683149dc8a75467ad662dbf7")]
public partial class TeammateOpenDoorAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float HandleStandOff = 0.55f; // đứng cách mặt cửa (m)
    private const float FacingTolerance = 35f;
    private const float TurnTime = 0.5f;        // quay quá lâu (vướng) thì vươn tay luôn
    private const float ReachTime = 0.3f;       // tay chưa tới thì vẫn đẩy (tránh treo)
    private const float RattleTime = 0.5f;      // lắc tay nắm cửa khóa
    private const float MaxPushTime = 0.4f;     // tay bám cửa tối đa (đẩy mạnh rồi buông, cửa tự quay tiếp)
    private const float PalmOffset = 0.05f;     // lòng bàn tay đặt trước tay nắm

    private enum Phase { Approach, Turn, Reach, Push, Rattle, Return }

    private Teammate _t;
    private NavMeshAgent _agent;
    private NPCWeaponHolder _holder;
    private DoorController _door;
    private Transform _handle;
    private int _id;
    private Phase _phase;
    private float _side;
    private float _blocked;
    private float _phaseEnd;
    private bool _requested;
    private bool _failed;

    protected override Status OnStart()
    {
        _t = TeammateNodeUtils.Of(Self, GameObject);
        if (_t == null) return Status.Failure;
        _id = _t.OrderId;
        if (_t.NeedsAttention(_id)) return Status.Failure;
        if (_t.IsOrderFinished) return Status.Success;

        _door = _t.OrderDoor;
        if (_door == null || !NPCActionUtils.TryGetAgent(_t.gameObject, out _agent))
        {
            _t.ReportDone(_id, false);
            return Status.Success;
        }
        _holder = _t.GetComponentInChildren<NPCWeaponHolder>();
        NPCActionUtils.SetupLocomotion(_t.gameObject, null);
        TeammateFollowPlayerAction.StopAiming(_t);
        _requested = false;
        _failed = false;
        _blocked = 0f;

        // Phía cửa của đội: theo chỗ stack (OrderPos), trùng mặt cửa thì theo chỗ đang đứng.
        Vector3 local = _door.transform.InverseTransformPoint(_t.OrderPos);
        _side = Mathf.Abs(local.z) > 0.05f ? Mathf.Sign(local.z) : NPCDoorUtils.DoorSide(_door, _t.transform.position);
        _handle = NPCDoorUtils.FindDoorHandle(_door, _side);

        // Bị ngắt (giao chiến) sau khi cửa đã mở: chỉ cần quay về chỗ stack.
        if (SquadController.IsOpen(_door))
        {
            BeginReturn();
            return Status.Running;
        }

        if (TryGetHandleSpot(out Vector3 spot) && Vector3.Distance(Flat(_t.transform.position), Flat(spot)) > 0.25f)
        {
            _phase = Phase.Approach;
            NPCActionUtils.MoveTo(_agent, spot, TeammateNodeUtils.TacticalSpeed(_t), 0.1f);
            _phaseEnd = Time.time + TeammateNodeUtils.MoveTimeout;
        }
        else BeginTurn();
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.NeedsAttention(_id)) return Status.Failure;
        Vector3 handle = NPCDoorUtils.DoorHandlePoint(_door, _handle, _side);

        switch (_phase)
        {
            case Phase.Approach:
                // Người chơi chắn chỗ đứng mà tay đã với tới tay nắm: mở luôn từ đây.
                if (TeammateNodeUtils.BlockedAtDoor(_t, _agent, _door, _side, handle, WantedSpot(handle), ref _blocked))
                {
                    BeginTurn();
                    return Status.Running;
                }
                if (NPCActionUtils.PathFailed(_agent) || Time.time > _phaseEnd)
                {
                    // Không tới sát được: thử mở từ chỗ đang đứng (tay với không tới thì cửa vẫn mở, như bản cũ).
                    Debug.LogWarning($"[{_t.CallSign}] Không tới được tay nắm cửa {_door.name}, mở từ chỗ đang đứng.", _t);
                    BeginTurn();
                    return Status.Running;
                }
                if (NPCActionUtils.HasArrived(_agent)) BeginTurn();
                return Status.Running;

            case Phase.Turn:
                NPCActionUtils.Stop(_agent);
                _t.LookAt(handle);
                if (NPCConditionUtils.HorizontalAngleTo(_t.gameObject, handle) > FacingTolerance && Time.time < _phaseEnd)
                    return Status.Running;
                _phase = Phase.Reach;
                _phaseEnd = Time.time + ReachTime;
                return Status.Running;

            case Phase.Reach:
                NPCActionUtils.Stop(_agent);
                _t.LookAt(handle);
                ReachHandle(handle);
                if (_holder != null && _holder.ReachWeight < 0.95f && Time.time < _phaseEnd) return Status.Running;
                return TryOpen();

            case Phase.Push:
                if (!_requested) return TryOpen(); // đang chờ người chơi buông cửa
                NPCActionUtils.Stop(_agent);
                // Tay bám tay nắm tới khi hết tầm với / hết giờ / cửa dừng.
                bool inReach = _holder == null || _holder.LeftShoulder == null
                    || Vector3.Distance(_holder.LeftShoulder.position, handle) < _holder.LeftArmLength * 0.95f;
                if (SwingsTowardMe())
                {
                    BeginReturn(); // cánh cửa quay vào người: lùi ngay
                    return Status.Running;
                }
                if (inReach && _door.IsMoving && Time.time < _phaseEnd)
                {
                    ReachHandle(handle);
                    return Status.Running;
                }
                BeginReturn();
                return Status.Running;

            case Phase.Rattle:
                NPCActionUtils.Stop(_agent);
                // Lắc nhẹ tay nắm (cửa khóa) rồi thôi.
                float wobble = Mathf.Sin(Time.time * 40f) * 0.02f;
                ReachHandle(handle + _door.transform.right * wobble);
                if (Time.time < _phaseEnd) return Status.Running;
                _failed = true;
                BeginReturn();
                return Status.Running;

            default: // Return
                if (_requested && !_door.IsMoving)
                {
                    _door.Release(_t);
                    _requested = false;
                }
                bool arrived = NPCActionUtils.PathFailed(_agent) || Time.time > _phaseEnd || NPCActionUtils.HasArrived(_agent);
                if (!arrived) return Status.Running;
                if (_requested)
                {
                    if (_door.IsMoving && Time.time <= _phaseEnd) return Status.Running;
                    _door.Release(_t);
                    _requested = false;
                }
                if (_failed || !SquadController.IsOpen(_door)) _t.ReportDone(_id, false);
                return Status.Success;
        }
    }

    protected override void OnEnd()
    {
        if (_holder != null) _holder.ReleaseLeftHand();
        if (_requested && _door != null) _door.Release(_t);
        _requested = false;
    }

    /// <summary>Gửi yêu cầu mở. Accepted: sang Push. Refused (khóa): lắc tay nắm. Busy: chờ tới hết giờ.</summary>
    private Status TryOpen()
    {
        switch (_door.Request(DoorAction.Open, _t, _t.transform.position))
        {
            case DoorRequestResult.Accepted:
                _requested = true;
                _phase = Phase.Push;
                _phaseEnd = Time.time + MaxPushTime;
                return Status.Running;
            case DoorRequestResult.Refused:
                _phase = Phase.Rattle;
                _phaseEnd = Time.time + RattleTime;
                return Status.Running;
            default: // Busy: người chơi / người khác đang giữ cửa: thu tay, chờ
                if (_holder != null) _holder.ReleaseLeftHand();
                if (_phase != Phase.Push)
                {
                    _phase = Phase.Push;
                    _phaseEnd = Time.time + TeammateNodeUtils.MoveTimeout;
                }
                if (Time.time <= _phaseEnd) return Status.Running;
                _failed = true;
                BeginReturn();
                return Status.Running;
        }
    }

    private void BeginTurn()
    {
        NPCActionUtils.Stop(_agent);
        _phase = Phase.Turn;
        _phaseEnd = Time.time + TurnTime;
    }

    private void BeginReturn()
    {
        if (_holder != null) _holder.ReleaseLeftHand();
        _phase = Phase.Return;
        TeammateNodeUtils.MoveTo(_t, _agent, _t.OrderPos, 0.2f);
        _phaseEnd = Time.time + TeammateNodeUtils.MoveTimeout;
    }

    private void ReachHandle(Vector3 handle)
    {
        if (_holder == null) return;
        Vector3 toMe = Flat(_t.transform.position - handle);
        _holder.ReachLeftHand(handle + (toMe.sqrMagnitude > 0.0001f ? toMe.normalized * PalmOffset : Vector3.zero));
    }

    /// <summary>
    /// Cánh cửa đang quay về phía đội (DoorController.LeafSide trùng phía đội). Bình thường cửa được đẩy vào trong
    /// phòng; chỉ xảy ra khi phía trong bị tường chặn.
    /// </summary>
    private bool SwingsTowardMe() => Mathf.Abs(_door.Angle) > 3f && _door.LeafSide == (int)_side;

    /// <summary>Điểm trên NavMesh trước tay nắm, cùng phía với đội.</summary>
    private bool TryGetHandleSpot(out Vector3 spot)
    {
        Vector3 handle = NPCDoorUtils.DoorHandlePoint(_door, _handle, _side);
        bool ok = NavMesh.SamplePosition(WantedSpot(handle), out NavMeshHit hit, 1f, NavMesh.AllAreas);
        spot = ok ? hit.position : _t.transform.position;
        // Người chơi đứng ngay trước tay nắm: chọn chỗ khác mà tay vẫn với tới.
        if (ok) TeammateNodeUtils.FindDoorWorkSpot(_t, _agent, _door, _side, handle, spot, out spot);
        return ok;
    }

    private Vector3 WantedSpot(Vector3 handle)
    {
        Vector3 p = handle + _door.transform.forward * (_side * HandleStandOff);
        p.y = _t.transform.position.y;
        return p;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
