using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using Action = Unity.Behavior.Action;
using Unity.Properties;

// Lệnh SWAT 4 thêm cho đồng đội: Restrain (còng), Mirror (soi gương dưới cửa).
// Cùng quy ước với TeammateActions.cs: OrderId đổi / có địch / có nghi phạm cần canh thì Failure ngay; việc thất bại
// thì ReportDone(id, false) rồi Success (node ReportDone phía sau chỉ đứng giữ chỗ).

/// <summary>Order Is Restrain.</summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Order Is Restrain", story: "[Self] order is Restrain", category: "Teammate", id: "6d2b8f4a1c9e47b3a5e0d7c2f8b1a914")]
public partial class OrderIsRestrainCondition : TeammateOrderIsCondition
{
    protected override TeammateOrder Order => TeammateOrder.Restrain;
}

/// <summary>Order Is Mirror.</summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Order Is Mirror", story: "[Self] order is Mirror", category: "Teammate", id: "b3e7a1d9c4f2486e8b5a2d6c9e1f3a15")]
public partial class OrderIsMirrorCondition : TeammateOrderIsCondition
{
    protected override TeammateOrder Order => TeammateOrder.Mirror;
}

/// <summary>
/// Còng (lệnh Restrain, OrderTarget = nghi phạm / con tin đã đầu hàng):
/// 1. Approach: đi bộ tới sau lưng người đó (cách ~0.75 m); đang đứng phía trước thì vòng qua bên hông trước (Flank),
///    không đi xuyên qua người đó. Từ lúc nhận lệnh tới khi còng xong người đó quỳ yên: không xoay theo người chơi,
///    không lết tránh đường (CuffableBase.IsHeldForAICuff).
///    CHỈ còng từ sau lưng (từ trước / bên hông thì model đồng đội xuyên vào người bị còng). Không có chỗ sau lưng
///    (tường, chỗ chật, kẹt bên cạnh): đứng sát ở hướng khác rồi nhờ người đó bước gối quay lưng lại (Turn,
///    CuffableBase.TurnBackToAICuffer); quay xong mà còn xa thì bước lại sát sau lưng.
///    Người đó chắp hai tay ra sau lưng khi đồng đội bắt đầu còng.
/// 2. Cuff (TeammateCuffingMotion): ngồi xuống, đeo súng ra lưng, tay phải ra sau thắt lưng lấy còng, hai tay đưa còng
///    vào cổ tay; hô "Restraining.", còng Teammate.RestrainTime giây (NPCCuffable / HostageCuffable.TickAICuff).
/// 3. Secure: giữ tay trên cổ tay tới khi còng đã khoá trên tay người đó rồi mới thu tay, lấy súng, đứng dậy (SquadController đưa người còng về gần người chơi báo "Cuffs on!").
/// Người đó chết / đứng dậy / đã bị người chơi còng trước: thôi (đã còng thì coi như xong).
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Restrain", story: "[Self] restrains the ordered target", category: "Teammate", id: "e4a9c2f7b1d84e6a9c3b5f1d7a2e8c16")]
public partial class TeammateRestrainAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float BehindDistance = 0.75f;
    private const float CloseEnough = 1.1f;
    private const float ReachDistance = 0.85f; // đủ gần để với tới cổ tay thì dừng sớm
    private const float FlankDistance = 1f;

    private const float SpotSnap = 0.2f;      // chỗ đứng lệch quá ngần này so với chỗ muốn (tường, mép NavMesh) thì bỏ
    private const float TurnTimeout = 8f;     // chờ người bị còng quay lưng lại tối đa (s)
    private const float TurnedDot = -0.9f;    // đã quay lưng đủ (đồng đội lệch sau lưng dưới ~25°)
    private const int MaxTurns = 2;

    private enum Phase { Flank, Approach, Turn, Cuff, Secure }

    private Teammate _t;
    private NavMeshAgent _agent;
    private NPCWeaponHolder _holder;
    private GameObject _target;
    private CuffableBase _cuff; // NPCCuffable hoặc HostageCuffable
    private int _id;
    private Phase _phase;
    private float _deadline;
    private float _duration;
    private bool _crouched;
    private bool _cuffing;
    private TeammateCuffingMotion _motion;
    private Vector3 _progressPos;
    private float _progressCheckAt;
    private int _turns;
    private int _retries;
    private float _moveStartedAt;

    private const float StuckAfter = 2f;

    protected override Status OnStart()
    {
        _t = TeammateNodeUtils.Of(Self, GameObject);
        if (_t == null) return Status.Failure;
        _id = _t.OrderId;
        if (_t.NeedsAttention(_id)) return Status.Failure;
        if (_t.IsOrderFinished) return Status.Success;

        _target = _t.OrderTarget;
        _cuff = _target != null ? _target.GetComponent<CuffableBase>() : null;
        if (IsRestrained()) return Status.Success;
        if (!IsCuffable() || !NPCActionUtils.TryGetAgent(_t.gameObject, out _agent))
        {
            Debug.LogWarning($"[{_t.CallSign}] Không còng được {(_target != null ? _target.name : "(trống)")}: chưa đầu hàng / không có NavMeshAgent.", _t);
            _t.ReportDone(_id, false);
            return Status.Success;
        }
        _holder = _t.GetComponentInChildren<NPCWeaponHolder>();
        NPCActionUtils.SetupLocomotion(_t.gameObject, null);
        _motion = TeammateCuffingMotion.Of(_holder);
        _phase = Phase.Approach;
        _cuffing = false;
        _crouched = false;
        _turns = 0;
        _retries = 0;

        HoldTargetStill();
        if (IsWithinReach() && IsBehind()) BeginCuff();
        else if (!IsInFront() || !TryFlankSpot(out Vector3 flank)) StartApproach();
        else
        {
            _phase = Phase.Flank;
            MoveWithDeadline(flank);
        }
        return Status.Running;
    }

    /// <summary>Đi tới chỗ sau lưng. Xa (vd. vừa về báo cáo với người chơi) thì thời gian chờ tính thêm theo quãng đường.</summary>
    private void StartApproach()
    {
        _phase = Phase.Approach;
        MoveWithDeadline(BehindSpot(), 0.02f); // tới sát đúng chỗ: dừng sớm thì với không tới cổ tay
    }

    /// <summary>Đứng cạnh (không ra sau được): chờ người bị còng quay lưng về phía mình.</summary>
    private void StartTurn()
    {
        if (++_turns > MaxTurns)
        {
            // Đã nhờ quay mấy lần mà vẫn không ra được sau lưng: còng tại chỗ nếu đã ở phía sau, không thì thôi.
            if (IsBehind()) { BeginCuff(); return; }
            Debug.LogWarning($"[{_t.CallSign}] Không ra được sau lưng {_target.name}, không còng.", _t);
            _t.ReportDone(_id, false);
            _phase = Phase.Secure; // Secure không còn motion: đứng dậy và kết thúc
            return;
        }
        NPCActionUtils.Stop(_agent);
        _phase = Phase.Turn;
        _deadline = Time.time + TurnTimeout;
    }

    private void MoveWithDeadline(Vector3 spot, float stoppingDistance = 0.15f)
    {
        TeammateNodeUtils.MoveTo(_t, _agent, spot, stoppingDistance);
        _moveStartedAt = Time.time;
        _progressPos = _t.transform.position;
        _progressCheckAt = Time.time + StuckAfter;
        float speed = Mathf.Max(0.5f, NPCActionUtils.SpeedFor(_t.gameObject, 1f));
        _deadline = Time.time + TeammateNodeUtils.MoveTimeout + Vector3.Distance(_t.transform.position, spot) / speed;
    }

    /// <summary>Gần như không nhích được suốt StuckAfter giây (bị người / vật chắn).</summary>
    private bool IsStuck()
    {
        if (Time.time < _progressCheckAt) return false;
        bool stuck = Flat(_t.transform.position - _progressPos).magnitude < 0.2f;
        _progressPos = _t.transform.position;
        _progressCheckAt = Time.time + StuckAfter;
        return stuck;
    }

    private bool IsClose() => Flat(_t.transform.position - _target.transform.position).magnitude <= CloseEnough;

    private bool IsWithinReach() => Flat(_t.transform.position - _target.transform.position).magnitude <= ReachDistance;

    private float FrontDot() => Vector3.Dot(Flat(_t.transform.position - _target.transform.position).normalized, _target.transform.forward);

    private bool IsBehind() => FrontDot() < -0.5f;

    private bool IsInFront() => FrontDot() > 0f;

    /// <summary>
    /// Điểm bên hông (ưu tiên bên đang đứng) để vòng từ phía trước ra sau lưng: đường tới đó không được lướt qua ai
    /// (kể cả người bị còng). Không bên nào thông thì đi thẳng tới chỗ sau lưng.
    /// </summary>
    private bool TryFlankSpot(out Vector3 spot)
    {
        Transform tr = _target.transform;
        float side = Vector3.Dot(_t.transform.position - tr.position, tr.right) >= 0f ? 1f : -1f;
        var path = new NavMeshPath();
        NPCLocomotion loco = _t.GetComponent<NPCLocomotion>();
        foreach (float s in new[] { side, -side })
        foreach ((float distance, float back) in new[] { (FlankDistance, 0.5f), (FlankDistance, 0f), (0.8f, 0f) })
        {
            Vector3 wanted = tr.position + Flat(tr.right).normalized * (s * distance) - Flat(tr.forward).normalized * back;
            if (NavMesh.SamplePosition(wanted, out NavMeshHit hit, 0.4f, _agent.areaMask)
                && NavMesh.CalculatePath(_t.transform.position, hit.position, _agent.areaMask, path)
                && path.status == NavMeshPathStatus.PathComplete
                && NPCBodies.IsSpotFree(loco, hit.position) && NPCBodies.PathClear(loco, path.corners))
            {
                spot = hit.position;
                return true;
            }
        }
        spot = default;
        return false;
    }

    private void HoldTargetStill()
    {
        if (_cuff != null) _cuff.HoldStillForAICuff();
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.NeedsAttention(_id)) return Status.Failure;
        if (_phase == Phase.Secure) return Secure();
        if (IsRestrained())
        {
            StandUp();
            return Status.Success; // người chơi còng trước, hoặc vừa còng xong
        }
        if (!IsCuffable())
        {
            Debug.LogWarning($"[{_t.CallSign}] {_target?.name} không còn chờ còng, thôi.", _t);
            _t.ReportDone(_id, false);
            return Status.Success;
        }

        switch (_phase)
        {
            case Phase.Flank:
                HoldTargetStill();
                // Giơ súng chĩa vào người đó trong lúc tiến lại.
                if (_holder != null && _holder.HasWeapon && !_holder.IsReloading) _holder.KeepAiming(_target);
                if (NPCActionUtils.PathFailed(_agent) || Time.time > _deadline || IsStuck()
                    || NPCActionUtils.HasArrived(_agent)) StartApproach();
                return Status.Running;

            case Phase.Approach:
                HoldTargetStill();
                if (_holder != null && _holder.HasWeapon && !_holder.IsReloading) _holder.KeepAiming(_target);
                bool failed = NPCActionUtils.PathFailed(_agent) || Time.time > _deadline || (IsStuck() && IsClose());
                bool arrived = Time.time > _moveStartedAt + 0.3f && NPCActionUtils.HasArrived(_agent); // vừa đặt đích: remainingDistance còn cũ
                if (!failed && !arrived && !(IsWithinReach() && FrontDot() < TurnedDot)) return Status.Running;
                if (!IsClose())
                {
                    if (Time.time <= _deadline && ++_retries <= 2) { StartApproach(); return Status.Running; } // tới nơi mà còn xa: tìm chỗ lại
                    Debug.LogWarning($"[{_t.CallSign}] Không tới được chỗ còng {_target.name}.", _t);
                    _t.ReportDone(_id, false);
                    return Status.Success;
                }
                // Chỉ còng từ sau lưng (còng từ trước / bên hông thì người đồng đội xuyên vào người bị còng). Không ra
                // sau được (chỗ chật, kẹt bên cạnh): đứng đó, nhờ người bị còng bước gối quay lưng lại.
                if (IsBehind()) BeginCuff();
                else StartTurn();
                return Status.Running;

            case Phase.Turn:
                NPCActionUtils.Stop(_agent);
                if (_holder != null && _holder.HasWeapon && !_holder.IsReloading) _holder.KeepAiming(_target);
                _cuff.TurnBackToAICuffer(_t.transform.position);
                bool turned = FrontDot() < TurnedDot && !_cuff.IsTurningForAICuff;
                if (!turned && Time.time < _deadline) return Status.Running;
                if (!IsBehind())
                {
                    Debug.LogWarning($"[{_t.CallSign}] {_target.name} không quay lưng lại được, không còng từ phía trước.", _t);
                    _t.ReportDone(_id, false);
                    return Status.Success;
                }
                if (IsWithinReach()) BeginCuff();
                else
                {
                    // Đã quay lưng nhưng còn hơi xa: bước thẳng lại sát sau lưng (đúng hướng đang đứng).
                    Vector3 wanted = _target.transform.position
                                     + Flat(_t.transform.position - _target.transform.position).normalized * BehindDistance;
                    _phase = Phase.Approach;
                    MoveWithDeadline(NavMesh.SamplePosition(wanted, out NavMeshHit near, 0.3f, _agent.areaMask) ? near.position : BehindSpot(), 0.02f);
                }
                return Status.Running;

            default: // Cuff
                KeepKneeling();
                bool done = _cuff != null && _cuff.TickAICuff(_t, Time.deltaTime, _duration);
                if (!done) return Status.Running;
                _cuffing = false;
                _phase = Phase.Secure;
                return Status.Running;
        }
    }

    /// <summary>Còng đã khoá: ở nguyên tư thế tới khi còng hiện trên cổ tay, thu tay xong mới đứng dậy.</summary>
    private Status Secure()
    {
        // Không báo ở đây: SquadController cho người còng về gần người chơi rồi mới báo "Cuffs on!".
        if (_motion != null && _motion.IsActive)
        {
            KeepKneeling();
            HoldTargetStill();
            if (_cuff == null || !_cuff.IsCuffSettling) _motion.Release();
            return Status.Running;
        }
        StandUp();
        return Status.Success;
    }

    private void KeepKneeling()
    {
        NPCActionUtils.Stop(_agent);
        Transform point = CuffPoint();
        if (point != null) _t.LookAt(point.position);
        if (_t.Npc != null) _t.Npc.CrouchInPlace(); // gọi lại: hết báo động giữa chừng NPC tự đứng dậy
    }

    protected override void OnEnd()
    {
        if (_cuffing)
        {
            if (_cuff != null) _cuff.CancelAICuff(_t);
            _cuffing = false;
        }
        StandUp();
    }

    private void BeginCuff()
    {
        NPCActionUtils.Stop(_agent);
        TeammateFollowPlayerAction.StopAiming(_t);
        bool ok = _cuff != null && _cuff.BeginAICuff(_t);
        if (!ok) return;
        _cuffing = true;
        _phase = Phase.Cuff;
        _duration = Mathf.Max(_t.RollRestrainTime(), TeammateCuffingMotion.ApplyTime);
        if (_motion != null) _motion.Begin(_cuff);
        if (_t.Npc != null)
        {
            _t.Npc.CrouchInPlace(); // ngồi xuống ngang tầm người đang quỳ
            _crouched = true;
        }
        _t.SayRestraining();
    }

    private void StandUp()
    {
        if (_motion != null) _motion.Abort(); // bị cắt ngang (có địch, đổi lệnh): trả súng ngay
        if (_crouched && _t != null && _t.Npc != null) _t.Npc.LeaveCover();
        _crouched = false;
    }

    /// <summary>Sau lưng người cần còng (trên NavMesh); không có chỗ thì đứng cạnh.</summary>
    private Vector3 BehindSpot()
    {
        // Ưu tiên chỗ không có ai đứng (người chơi, đồng đội) và đường tới không phải đi xuyên qua ai; không có thì lấy
        // chỗ hợp lệ đầu tiên như cũ.
        Transform tr = _target.transform;
        NPCLocomotion loco = _t.GetComponent<NPCLocomotion>();
        var path = new NavMeshPath();
        Vector3 f = Flat(tr.forward).normalized, r = Flat(tr.right).normalized;
        // 1. Sau lưng (thẳng sau, chéo sau). 2. Không ra sau được: chỗ sát người đó ở hướng khác (bên hông, chéo trước,
        //    trước mặt), tới đó rồi nhờ người đó quay lưng lại (Phase.Turn). Chỗ phải sát đúng khoảng cách còng (tường /
        //    mép NavMesh đẩy ra xa thì với không tới cổ tay).
        Vector3[] behind = { -f, -f + r, -f - r };
        Vector3[] other = { r, -r, f + r, f - r, f };
        if (TryReachableSpot(tr, behind, loco, path, true, out Vector3 spot)) return spot;
        if (TryReachableSpot(tr, behind, loco, path, false, out spot)) return spot;
        if (TryReachableSpot(tr, other, loco, path, true, out spot)) return spot;
        if (TryReachableSpot(tr, other, loco, path, false, out spot)) return spot;
        return tr.position - f * BehindDistance;
    }

    /// <summary>Chỗ cách người đó BehindDistance theo một trong các hướng, trên NavMesh, đi tới được.</summary>
    private bool TryReachableSpot(Transform tr, Vector3[] dirs, NPCLocomotion loco, NavMeshPath path, bool strict, out Vector3 spot)
    {
        foreach (Vector3 dir in dirs)
        {
            Vector3 wanted = tr.position + dir.normalized * BehindDistance;
            if (!NavMesh.SamplePosition(wanted, out NavMeshHit hit, 0.5f, _agent.areaMask)) continue;
            if (Flat(hit.position - wanted).magnitude > SpotSnap) continue;
            if (!NavMesh.CalculatePath(_t.transform.position, hit.position, _agent.areaMask, path)
                || path.status != NavMeshPathStatus.PathComplete) continue;
            // Lần đầu: chỗ không ai đứng, đường tới không xuyên qua ai. Lần sau: chỉ cần tới được.
            if (strict && (!NPCBodies.IsSpotFree(loco, hit.position, _target) || !NPCBodies.PathClear(loco, path.corners, _target))) continue;
            spot = hit.position;
            return true;
        }
        spot = default;
        return false;
    }

    private Transform CuffPoint() => _cuff != null ? _cuff.CuffPoint : null;

    private bool IsCuffable() => _cuff != null && _cuff.IsCuffable;

    private bool IsRestrained()
    {
        if (_target == null) return false;
        return _target.TryGetComponent(out NPCAgentBase a) && a.IsRestrained;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}

/// <summary>
/// Soi gương dưới cửa (lệnh Mirror, OrderDoor = cửa, OrderPos = chỗ stack):
/// 1. Approach: đi bộ tới chân cửa (giữa ô cửa, phía đội, cách mặt cửa ~0.55 m).
/// 2. Peek: quỳ xuống, hạ súng, tay trái (IK) đưa gương xuống khe dưới cửa, giữ Teammate.MirrorTime giây.
/// 3. Báo (SquadController.ReportMirror): "I see suspects." / "Civilians inside." / "Looks clear.", lưu LastMirror.
/// 4. Return: về chỗ stack.
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Mirror Under Door", story: "[Self] mirrors under the ordered door", category: "Teammate", id: "f7c1b5e3a9d24c68b0e4a2f6d8c3b517")]
public partial class TeammateMirrorAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float StandOff = 0.55f;

    private enum Phase { Approach, Peek, Return }

    private Teammate _t;
    private NavMeshAgent _agent;
    private NPCWeaponHolder _holder;
    private DoorController _door;
    private int _id;
    private Phase _phase;
    private float _phaseEnd;
    private Vector3 _doorPoint;
    private float _side;
    private bool _crouched;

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
        _crouched = false;

        // Giữa ô cửa (chiếu trung điểm 2 chỗ stack lên mặt cửa) và phía đội.
        Transform d = _door.transform;
        Vector3 team = _door.stackLeft != null && _door.stackRight != null
            ? (_door.stackLeft.position + _door.stackRight.position) * 0.5f
            : _t.OrderPos;
        _side = TeammateNodeUtils.DoorSide(_door, team);
        Vector3 local = d.InverseTransformPoint(team);
        local.z = 0f;
        _doorPoint = d.TransformPoint(local);

        Vector3 wanted = _doorPoint + d.forward * (_side * StandOff);
        Vector3 spot = NavMesh.SamplePosition(wanted, out NavMeshHit hit, 1f, _agent.areaMask) ? hit.position : _t.transform.position;
        _phase = Phase.Approach;
        NPCActionUtils.MoveTo(_agent, spot, TeammateNodeUtils.TacticalSpeed(_t), 0.1f);
        _phaseEnd = Time.time + TeammateNodeUtils.MoveTimeout;
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.NeedsAttention(_id)) return Status.Failure;

        switch (_phase)
        {
            case Phase.Approach:
                bool timedOut = NPCActionUtils.PathFailed(_agent) || Time.time > _phaseEnd;
                if (!timedOut && !NPCActionUtils.HasArrived(_agent)) return Status.Running;
                if (timedOut) Debug.LogWarning($"[{_t.CallSign}] Không tới sát chân cửa {_door.name}, soi từ chỗ đang đứng.", _t);
                NPCActionUtils.Stop(_agent);
                if (_t.Npc != null)
                {
                    _t.Npc.CrouchInPlace();
                    _crouched = true;
                }
                _phase = Phase.Peek;
                _phaseEnd = Time.time + Mathf.Max(0.5f, _t.MirrorTime);
                return Status.Running;

            case Phase.Peek:
                NPCActionUtils.Stop(_agent);
                // Gương sát sàn, lùa vào khe dưới cửa.
                Vector3 gap = new Vector3(_doorPoint.x, _t.transform.position.y + 0.06f, _doorPoint.z) + _door.transform.forward * (_side * 0.08f);
                _t.LookAt(gap);
                if (_holder != null) _holder.ReachLeftHand(gap);
                if (Time.time < _phaseEnd) return Status.Running;
                SquadController squad = SquadController.Instance != null ? SquadController.Instance : SquadController.GetOrCreate();
                squad.ReportMirror(_t, _door);
                StandUp();
                _phase = Phase.Return;
                TeammateNodeUtils.MoveTo(_t, _agent, _t.OrderPos, 0.2f);
                _phaseEnd = Time.time + TeammateNodeUtils.MoveTimeout;
                return Status.Running;

            default: // Return
                bool arrived = NPCActionUtils.PathFailed(_agent) || Time.time > _phaseEnd || NPCActionUtils.HasArrived(_agent);
                return arrived ? Status.Success : Status.Running;
        }
    }

    protected override void OnEnd() => StandUp();

    private void StandUp()
    {
        if (_holder != null) _holder.ReleaseLeftHand();
        if (_crouched && _t != null && _t.Npc != null) _t.Npc.LeaveCover();
        _crouched = false;
    }
}
