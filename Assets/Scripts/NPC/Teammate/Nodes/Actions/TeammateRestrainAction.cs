using System;
using System.Collections.Generic;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Còng (lệnh Restrain, OrderTarget = nghi phạm / con tin đã đầu hàng). Suốt từ lúc tới gần tới lúc cúi xuống còng, súng chĩa vào
/// ĐẦU người đó:
/// 1. Approach: tới sau lưng người đó, dừng cách một tầm súng (AimDistance); đang đứng phía trước thì vòng qua bên hông trước
///    (Flank), không đi xuyên qua người đó. Từ lúc nhận lệnh tới khi còng xong người đó quỳ yên: không xoay theo người chơi,
///    không lết tránh đường (CuffableBase.IsHeldForAICuff).
/// 2. Hold: đứng chĩa súng vào đầu cho tới khi còng được (người đó đã quỳ yên, quay lưng về phía mình, nòng đã vào đầu).
///    CHỈ còng từ sau lưng (từ trước / bên hông thì model đồng đội xuyên vào người bị còng). Không có chỗ sau lưng (tường, chỗ
///    chật): đứng sát ở hướng khác, vẫn chĩa súng vào đầu, nhờ người đó bước gối quay lưng lại (CuffableBase.TurnBackToAICuffer)
///    và chờ tới khi họ quay xong, bao lâu cũng chờ (Teammate.IsWaitingToCuff); có lối ra sau lưng thì đi vòng ra.
/// 3. StepIn: còng được rồi: hạ súng, bước sát vào sau lưng.
/// 4. Cuff (TeammateCuffingMotion): ngồi xuống, đeo súng ra lưng, tay phải ra sau thắt lưng lấy còng, hai tay đưa còng
///    vào cổ tay; hô "Restraining.", còng Teammate.RestrainTime giây (NPCCuffable / HostageCuffable.TickAICuff).
/// 5. Secure: giữ tay trên cổ tay tới khi còng đã khoá trên tay người đó rồi mới thu tay, lấy súng, đứng dậy (SquadController đưa người còng về gần người chơi báo "Cuffs on!").
/// Người đó chết / đứng dậy / đã bị người chơi còng trước: thôi (đã còng thì coi như xong).
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Restrain", story: "[Self] restrains the ordered target", category: "Teammate", id: "e4a9c2f7b1d84e6a9c3b5f1d7a2e8c16")]
public partial class TeammateRestrainAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float BehindDistance = 0.75f;
    private const float AimDistance = 1.45f;   // đứng chĩa súng vào đầu: súng trường với tới ~1.15 m, nòng còn cách đầu chừng một gang tay
    private const float MaxDetour = 3f;        // đường tới chỗ đứng dài hơn đường thẳng tối đa ngần này (vòng ra sau lưng), hơn nữa là đi qua phòng khác
    private const float TooCloseToAim = 1.15f; // đầu người đó gần hơn ngần này thì nòng xuyên qua đầu: hạ súng
    private const float CloseEnough = 1.9f;    // đứng được trong tầm này thì chĩa súng chờ được
    private const float ReachDistance = 0.85f; // đủ gần để với tới cổ tay thì dừng sớm
    private const float FlankDistance = 1.5f;  // vòng ra sau đủ rộng để vẫn giơ súng được

    private const float SpotSnap = 0.2f;      // chỗ đứng lệch quá ngần này so với chỗ muốn (tường, mép NavMesh) thì bỏ
    private const float HoldTime = 0.8f;      // chĩa súng vào đầu ít nhất ngần này (s) rồi mới cúi xuống còng
    private const float RetryBehind = 2f;     // đang chờ quay lưng: cứ ngần này (s) lại xem đã có lối ra sau lưng chưa
    private const float BehindDot = -0.75f;   // coi là đang ở sau lưng (lệch dưới ~40°)
    private const float TurnedDot = -0.9f;    // đã quay lưng đủ (đồng đội lệch sau lưng dưới ~25°)

    private enum Phase { Flank, Approach, Hold, StepIn, Cuff, Secure }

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
    private Transform _head;
    private float _aimedAt;    // nòng bắt đầu nằm trên đầu từ lúc này (< 0 = chưa)
    private float _nextBehindCheck;
    private bool _askedToTurn;
    private float _deadlineToAim, _giveUpFacing;
    private int _retries;
    private float _moveStartedAt;

    private const float StuckAfter = 2f;

    // Chỗ đã đứng thử mà hỏng (đồ đạc chắn nòng súng, không bước vào còng được): không chọn lại.
    private const float BadSpotRadius = 0.45f, BlockedAngle = 12f, BlockedTime = 1.2f;
    private const int MaxBadSpots = 4;
    private readonly List<Vector3> _badSpots = new();
    private NPCWeaponWallAvoid _wallAvoid;
    private float _clearSince; // lần cuối nòng không bị vật gì chắn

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
        _wallAvoid = _t.GetComponentInChildren<NPCWeaponWallAvoid>();
        _badSpots.Clear();
        _motion = TeammateCuffingMotion.Of(_holder);
        _phase = Phase.Approach;
        _cuffing = false;
        _crouched = false;
        _retries = 0;
        _head = _target.TryGetComponent(out Animator body) && body.isHuman ? body.GetBoneTransform(HumanBodyBones.Head) : null;

        HoldTargetStill();
        float gap = Flat(_t.transform.position - HeadPoint()).magnitude;
        if (IsBehind() && gap >= TooCloseToAim && gap <= AimDistance + 0.25f) StartHold();
        else TakePosition();
        return Status.Running;
    }

    /// <summary>Ra sau lưng: đang ở phía trước thì vòng qua bên hông trước. Không có lối ra sau: đi thẳng tới, chĩa súng chờ.</summary>
    private void TakePosition()
    {
        if (IsInFront() && CanGoBehind() && TryFlankSpot(out Vector3 flank))
        {
            _phase = Phase.Flank;
            MoveWithDeadline(flank);
        }
        else StartApproach();
    }

    /// <summary>Đi tới chỗ sau lưng. Xa (vd. vừa về báo cáo với người chơi) thì thời gian chờ tính thêm theo quãng đường.</summary>
    private void StartApproach()
    {
        // Không có lối ra sau lưng mà đang đứng ở chỗ chĩa súng được rồi: ở yên đó chờ quay lưng, không đi tìm chỗ khác.
        if (!CanGoBehind() && CanAimFromHere()) { StartHold(); return; }
        _phase = Phase.Approach;
        MoveWithDeadline(BehindSpot(), 0.05f);
    }

    /// <summary>Tới chỗ rồi: đứng chĩa súng vào đầu, chờ tới khi còng được.</summary>
    private void StartHold()
    {
        NPCActionUtils.Stop(_agent);
        _phase = Phase.Hold;
        _aimedAt = -1f;
        _askedToTurn = false;
        _nextBehindCheck = Time.time + RetryBehind;
        _deadlineToAim = Time.time + 1.5f; // đã quay mặt tới mà nòng không chĩa hẳn vào đầu được (vướng tường) thì cũng không chờ mãi
        _giveUpFacing = Time.time + 6f;
        _clearSince = Time.time;
    }

    /// <summary>Chỗ đang đứng không dùng được: ghi nhớ rồi đi chỗ khác. Không còn chỗ nào chĩa súng được thì ở lại (false).</summary>
    private bool LeaveBadSpot()
    {
        if (_badSpots.Count >= MaxBadSpots) return false;
        _badSpots.Add(_t.transform.position);
        if (!CanGoBehind() && !CanAimFromSomewhere()) return false;
        TakePosition();
        return true;
    }

    private bool IsBadSpot(Vector3 p)
    {
        foreach (Vector3 bad in _badSpots)
            if (Flat(p - bad).magnitude < BadSpotRadius) return true;
        return false;
    }

    /// <summary>Đứng yên mà súng cứ phải hạ vì vướng đồ đạc / tường.</summary>
    private bool IsGunBlocked()
    {
        if (_wallAvoid == null || _wallAvoid.LowerAngle < BlockedAngle) _clearSince = Time.time;
        return Time.time - _clearSince > BlockedTime;
    }

    private Status Hold()
    {
        NPCActionUtils.Stop(_agent);
        HoldTargetStill();
        AimAtHead();
        _t.LookAt(HeadPoint());
        if (IsGunBlocked() && !_cuff.IsTurningForAICuff)
        {
            _clearSince = Time.time;
            if (LeaveBadSpot()) return Status.Running;
        }

        if (!IsBehind() || (_askedToTurn && FrontDot() > TurnedDot))
        {
            // Không ra sau lưng được: giữ nguyên súng trên đầu, chờ người đó quay lưng lại.
            if (!_askedToTurn) Debug.Log($"[{_t.CallSign}] Không ra sau lưng {_target.name} được: chĩa súng vào đầu, chờ quay lưng lại.", _t);
            _askedToTurn = true;
            _t.IsWaitingToCuff = true;
            _aimedAt = -1f;
            _cuff.TurnBackToAICuffer(_t.transform.position);
            if (Time.time >= _nextBehindCheck)
            {
                _nextBehindCheck = Time.time + RetryBehind;
                // Người chắn chỗ đã đi: vòng ra sau. Đang kẹt sát quá không giơ súng được: ra chỗ khác.
                if (!_cuff.IsTurningForAICuff && (CanGoBehind() || (!CanAimFromHere() && CanAimFromSomewhere()))) TakePosition();
            }
            return Status.Running;
        }
        _t.IsWaitingToCuff = false;

        // Chưa quay mặt tới (vừa đi vòng tới nơi, còn đang xoay người) thì chưa tính giờ.
        bool facing = NPCConditionUtils.HorizontalAngleTo(_t.gameObject, HeadPoint()) < 25f;
        if (!facing && Time.time < _giveUpFacing) _deadlineToAim = Time.time + 1.5f;
        bool onHead = facing && (_holder == null || !_holder.HasWeapon || (_holder.IsAiming && _holder.AimCorrectionWeight > 0.95f && _holder.AimError < 10f));
        if (!onHead && _aimedAt < 0f && Time.time < _deadlineToAim) return Status.Running;
        if (_aimedAt < 0f) _aimedAt = Time.time;
        bool ready = Time.time - _aimedAt >= HoldTime && _cuff.IsSettledForCuff && !_cuff.IsTurningForAICuff;
        if (!ready) return Status.Running;
        if (IsWithinReach()) BeginCuff();
        else StartStepIn();
        return Status.Running;
    }

    /// <summary>Còng được rồi: hạ súng, bước thẳng vào sát sau lưng.</summary>
    private void StartStepIn()
    {
        if (_holder != null) _holder.StopAiming();
        Vector3 from = Flat(_t.transform.position - _target.transform.position).normalized;
        Vector3 wanted = _target.transform.position + from * BehindDistance;
        _phase = Phase.StepIn;
        MoveWithDeadline(NavMesh.SamplePosition(wanted, out NavMeshHit near, 0.3f, _agent.areaMask) ? near.position : _target.transform.position - Flat(_target.transform.forward).normalized * BehindDistance, 0.02f);
    }

    private Vector3 HeadPoint() => _head != null ? _head.position : NPCConditionUtils.EyeOf(_target);

    private void AimAtHead()
    {
        if (_holder == null || !_holder.HasWeapon || _holder.IsReloading) return;
        // Đứng sát (chỗ chật) / đi sát ngang qua: giơ súng là nòng xuyên qua đầu.
        if (Flat(_t.transform.position - HeadPoint()).magnitude < (_holder.IsAiming ? TooCloseToAim - 0.05f : TooCloseToAim)) _holder.StopAiming(); // có trễ: không giơ lên hạ xuống ở ngay ngưỡng
        else _holder.KeepAimingAtHead(HeadPoint(), _target.transform);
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

    private float Distance() => Flat(_t.transform.position - _target.transform.position).magnitude;

    private bool IsClose() => Distance() <= CloseEnough;

    private bool IsWithinReach() => Distance() <= ReachDistance;

    private float FrontDot() => Vector3.Dot(Flat(_t.transform.position - _target.transform.position).normalized, _target.transform.forward);

    /// <summary>Tới đích của lệnh đi vừa đặt (vừa đặt xong thì remainingDistance còn là của đường cũ).</summary>
    private bool Arrived() => Time.time > _moveStartedAt + 0.3f && NPCActionUtils.HasArrived(_agent);

    private bool IsBehind() => FrontDot() < BehindDot;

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
        foreach ((float distance, float back) in new[] { (FlankDistance, 0.5f), (FlankDistance, 0f), (1f, 0.5f), (1f, 0f), (0.8f, 0f) })
        {
            Vector3 wanted = tr.position + Flat(tr.right).normalized * (s * distance) - Flat(tr.forward).normalized * back;
            if (NavMesh.SamplePosition(wanted, out NavMeshHit hit, 0.4f, _agent.areaMask)
                && NavMesh.CalculatePath(_t.transform.position, hit.position, _agent.areaMask, path)
                && path.status == NavMeshPathStatus.PathComplete
                && LengthOf(path) <= Flat(hit.position - _t.transform.position).magnitude + MaxDetour && CanStepIn(hit.position, tr.position) // không vòng qua phòng khác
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
                AimAtHead(); // vừa vòng ra sau vừa chĩa súng
                if (NPCActionUtils.PathFailed(_agent) || Time.time > _deadline || IsStuck()
                    || NPCActionUtils.HasArrived(_agent)) StartApproach();
                return Status.Running;

            case Phase.Approach:
                HoldTargetStill();
                AimAtHead();
                bool failed = NPCActionUtils.PathFailed(_agent) || Time.time > _deadline || (IsStuck() && IsClose());
                if (!failed && !Arrived()) return Status.Running;
                if (IsClose()) { StartHold(); return Status.Running; }
                if (Time.time <= _deadline && ++_retries <= 2) { StartApproach(); return Status.Running; } // tới nơi mà còn xa: tìm chỗ lại
                Debug.LogWarning($"[{_t.CallSign}] Không tới được chỗ còng {_target.name}.", _t);
                _t.ReportDone(_id, false);
                return Status.Success;

            case Phase.Hold:
                return Hold();

            case Phase.StepIn:
                HoldTargetStill();
                if (!IsBehind()) StartHold(); // người đó xoay / mình bị đẩy lệch: lại chĩa súng chờ
                else if (IsWithinReach() && Distance() < BehindDistance + 0.05f) BeginCuff();
                else if (Arrived() || NPCActionUtils.PathFailed(_agent) || Time.time > _deadline || IsStuck())
                {
                    if (Distance() <= ReachDistance + 0.1f) BeginCuff();
                    else if (!LeaveBadSpot()) StartHold(); // bị chắn, không vào sát được: ra chỗ khác, không có thì lại chĩa súng chờ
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
        if (_t != null) { _t.IsWaitingToCuff = false; _t.ClearLook(); }
    }

    private void BeginCuff()
    {
        _t.IsWaitingToCuff = false;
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
        if (_crouched && _t != null && _t.Npc != null) _t.Npc.StandUp();
        _crouched = false;
    }

    // Đủ xa để nòng không xuyên qua đầu / chỗ quá chật, chỉ còn đứng sát được (lúc đó phải hạ súng).
    private static readonly float[] s_AimDistances = { AimDistance, 1.35f };
    private static readonly float[] s_TightDistances = { 0.95f, BehindDistance };

    /// <summary>
    /// Chỗ đứng chĩa súng vào đầu: sau lưng người cần còng. Không ra sau được: bên hông, chéo trước, trước mặt, rồi chờ người đó
    /// quay lưng lại (Phase.Hold). Chỉ khi quanh đó không chỗ nào đủ một tầm súng mới đứng sát.
    /// </summary>
    private Vector3 BehindSpot()
    {
        Transform tr = _target.transform;
        Vector3 f = Flat(tr.forward).normalized, r = Flat(tr.right).normalized;
        Vector3[] behind = { -f, -f + r, -f - r }, other = OtherSides();
        foreach (float[] distances in new[] { s_AimDistances, s_TightDistances })
        foreach (bool strict in new[] { true, false })
        foreach (Vector3[] dirs in new[] { behind, other })
            if (TryReachableSpot(dirs, distances, strict, out Vector3 spot)) return spot;
        return tr.position - f * BehindDistance;
    }

    /// <summary>Có lối ra sau lưng (đủ một tầm súng, không ai chắn): đi thẳng, hoặc từ phía trước thì vòng qua bên hông.</summary>
    private bool CanGoBehind()
    {
        Vector3 f = Flat(_target.transform.forward).normalized, r = Flat(_target.transform.right).normalized;
        Vector3[] behind = { -f, -f + r, -f - r };
        return TryReachableSpot(behind, s_AimDistances, true, out _)
               || (IsInFront() && TryFlankSpot(out Vector3 flank) && TryReachableSpot(behind, s_AimDistances, true, out _, flank));
    }

    private bool CanAimFromSomewhere() => TryReachableSpot(OtherSides(), s_AimDistances, true, out _);

    /// <summary>Các hướng không phải sau lưng, gần phía mình đang đứng nhất trước: đi thẳng tới, không lượn sát quanh người đó.</summary>
    private Vector3[] OtherSides()
    {
        Vector3 here = Flat(_t.transform.position - _target.transform.position).normalized;
        var dirs = new Vector3[12];
        for (int i = 0; i < dirs.Length; i++) dirs[i] = Quaternion.Euler(0f, (i + 1) / 2 * (i % 2 == 0 ? 30f : -30f), 0f) * here;
        return dirs;
    }

    /// <summary>Đứng ngay đây chĩa súng vào đầu được: cách đầu đúng tầm súng, không gì chắn giữa.</summary>
    private bool CanAimFromHere()
    {
        float gap = Flat(_t.transform.position - HeadPoint()).magnitude;
        return gap >= TooCloseToAim + 0.1f && gap <= AimDistance + 0.3f && !IsBadSpot(_t.transform.position)
               && CanStepIn(_t.transform.position, _target.transform.position)
               && NPCConditionUtils.ClearPath(_t.transform.position + Vector3.up * 1.4f, HeadPoint(), _target.transform);
    }

    /// <summary>Chỗ trên NavMesh theo một trong các hướng quanh người đó, đi tới được. strict: không ai đứng đó, đường tới không xuyên qua ai.</summary>
    private bool TryReachableSpot(Vector3[] dirs, float[] distances, bool strict, out Vector3 spot, Vector3? startFrom = null)
    {
        Vector3 from = startFrom ?? _t.transform.position;
        Vector3 center = _target.transform.position;
        // Đứng sát thì chính chỗ đó chạm thân người bị còng; đứng xa thì đường đi phải vòng tránh cả họ.
        bool aiming = distances == s_AimDistances;
        GameObject mayTouch = aiming ? null : _target;
        NPCLocomotion loco = _t.GetComponent<NPCLocomotion>();
        var path = new NavMeshPath();
        foreach (float distance in distances)
        foreach (Vector3 dir in dirs)
        {
            Vector3 wanted = center + dir.normalized * distance;
            if (!NavMesh.SamplePosition(wanted, out NavMeshHit hit, 0.5f, _agent.areaMask)) continue;
            // Tường / mép NavMesh đẩy ra xa chỗ muốn thì không còn ở đúng hướng đó nữa.
            if (Flat(hit.position - wanted).magnitude > SpotSnap) continue;
            if (aiming && Flat(hit.position - center).magnitude < TooCloseToAim + 0.12f) continue; // bị đẩy vào gần: không giơ súng được
            // Cách một bức tường / cánh cửa thì không chĩa súng, cũng không bước thẳng vào được.
            if (IsBadSpot(hit.position) || !CanStepIn(hit.position, center)) continue;
            if (!NPCConditionUtils.ClearPath(hit.position + Vector3.up * 1.4f, HeadPoint(), _target.transform)) continue;
            if (!NavMesh.CalculatePath(from, hit.position, _agent.areaMask, path)
                || path.status != NavMeshPathStatus.PathComplete) continue;
            if (LengthOf(path) > Flat(hit.position - from).magnitude + MaxDetour) continue; // phải vòng qua phòng khác
            if (Clearance(path, center) < Mathf.Min(distance, Flat(from - center).magnitude) * 0.65f) continue; // đi xuyên qua chính người đó: kẹt sát vào họ
            if (strict && (!NPCBodies.IsSpotFree(loco, hit.position, mayTouch) || !NPCBodies.PathClear(loco, path.corners, mayTouch))) continue;
            spot = hit.position;
            return true;
        }
        spot = default;
        return false;
    }

    /// <summary>Từ spot bước thẳng vào sát người đó được. Người quỳ sát tường: chính chỗ họ có khi nằm ngoài NavMesh, nên chừa ra một đoạn.</summary>
    private bool CanStepIn(Vector3 spot, Vector3 center) =>
        !NavMesh.Raycast(spot, center, out NavMeshHit wall, _agent.areaMask) || wall.distance >= Flat(spot - center).magnitude - 0.45f;

    /// <summary>Đường đi tới sát p nhất bao nhiêu (m, mặt phẳng ngang).</summary>
    private static float Clearance(NavMeshPath path, Vector3 p)
    {
        Vector3[] c = path.corners;
        float best = float.MaxValue;
        for (int i = 1; i < c.Length; i++)
        {
            Vector3 ab = Flat(c[i] - c[i - 1]), ap = Flat(p - c[i - 1]);
            float t = ab.sqrMagnitude > 1e-4f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude) : 0f;
            best = Mathf.Min(best, (ap - ab * t).magnitude);
        }
        return best;
    }

    private static float LengthOf(NavMeshPath path)
    {
        Vector3[] c = path.corners;
        float length = 0f;
        for (int i = 1; i < c.Length; i++) length += Vector3.Distance(c[i - 1], c[i]);
        return length;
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
