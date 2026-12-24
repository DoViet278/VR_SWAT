using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Ném flashbang vào phòng QUA CỬA (lệnh ThrowFlash, OrderPos = điểm giữa phòng, OrderDoor = cửa):
/// 1. Reposition: chọn chỗ đứng trước cửa (phía đội, lệch về phía mình, càng sát tường càng tốt) mà từ tay tới phòng
///    có đường bay lọt qua ô cửa: NPCGrenadeThrower.TryPlanFlashbang mô phỏng đường bay thấp (dưới khung cửa),
///    không chạm tường / khung / cánh cửa / đồng đội, rơi sâu trong phòng. Chỗ đang đứng ném được thì khỏi đi.
/// 2. Turn: quay mặt theo hướng ném (không phải hướng thẳng tới giữa phòng, có thể xuyên tường).
/// 3. Throw: BeginThrowFlashbangThrough (lúc bom rời tay lập lại kế hoạch từ vị trí tay thật).
/// 4. Return: lùi về chỗ stack ngay (ra khỏi khung cửa trước khi flash nổ) rồi Success.
/// Không tìm được chỗ ném nào: báo thất bại, không ném bừa vào tường. Không có OrderDoor: ném thẳng vào OrderPos như cũ.
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Throw Flash", story: "[Self] throws a flashbang at the ordered point", category: "Teammate", id: "55675269b45142ba87d0538a8c5c2f9e")]
public partial class TeammateThrowFlashAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float FacingTolerance = 10f;
    private const float TurnTime = 0.8f;
    // Lùi khỏi mặt cửa (m). 0.5 = nép sát tường cạnh ô cửa, chỉ dùng khi khoảng trống trước cửa bị người chơi choán hết.
    private static readonly float[] SpotDepths = { 1.0f, 1.4f, 1.8f, 2.3f, 0.5f };
    private static readonly float[] SpotSides = { 0.6f, 0.35f, 0f, -0.35f };   // lệch về phía mình (m)

    private enum Phase { Reposition, Turn, Throw, Return }

    private Teammate _t;
    private NavMeshAgent _agent;
    private NPCGrenadeThrower _thrower;
    private DoorController _door;
    private int _id;
    private Phase _phase;
    private float _phaseEnd;
    private bool _started;
    private Vector3 _doorPoint;
    private Vector3 _into;
    private Vector3 _home;
    private Vector3 _spot;
    private Vector3 _throwDir;
    private bool _retried; // đã thử chỗ ném thứ hai

    protected override Status OnStart()
    {
        _t = TeammateNodeUtils.Of(Self, GameObject);
        if (_t == null) return Status.Failure;
        _id = _t.OrderId;
        if (_t.NeedsAttention(_id)) return Status.Failure;
        if (_t.IsOrderFinished) return Status.Success;

        _thrower = _t.GetComponentInChildren<NPCGrenadeThrower>();
        if (_thrower == null || !NPCActionUtils.TryGetAgent(_t.gameObject, out _agent))
        {
            Debug.LogWarning($"[{_t.CallSign}] Không có NPCGrenadeThrower / NavMeshAgent để ném flashbang.", _t);
            _t.ReportDone(_id, false);
            return Status.Success;
        }
        NPCActionUtils.SetupLocomotion(_t.gameObject, null);
        TeammateFollowPlayerAction.StopAiming(_t);
        _started = false;
        _retried = false;
        _door = _t.OrderDoor;
        _home = HomeSpot();

        if (_door == null)
        {
            // Không biết cửa: ném thẳng từ chỗ đứng (hành vi cũ).
            _spot = _t.transform.position;
            _throwDir = Flat(_t.OrderPos - _spot);
            BeginTurn();
            return Status.Running;
        }

        ComputeDoorFrame();
        if (!FindThrowSpot(out _spot, out _throwDir))
        {
            Debug.LogWarning($"[{_t.CallSign}] Không tìm được chỗ đứng ném flashbang lọt qua cửa {_door.name} " +
                             "(cửa chưa mở hết / bị chắn / NavMesh trước cửa thiếu). Không ném.", _t);
            _t.ReportDone(_id, false);
            return Status.Success;
        }

        if (Vector3.Distance(Flat(_t.transform.position), Flat(_spot)) > 0.2f)
        {
            _phase = Phase.Reposition;
            NPCActionUtils.MoveTo(_agent, _spot, TeammateNodeUtils.TacticalSpeed(_t), 0.1f);
            _phaseEnd = Time.time + TeammateNodeUtils.MoveTimeout;
        }
        else BeginTurn();
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.IsDead) return Status.Failure;

        // Đã rút flash thì ném cho xong rồi mới xử lý việc khác (không rút quả thứ hai).
        if (_phase == Phase.Throw && _started)
        {
            NPCActionUtils.Stop(_agent);
            if (_thrower.IsBusy) return Status.Running;
            BeginReturn();
            return Status.Running;
        }
        if (_t.NeedsAttention(_id))
        {
            // Bom đã bay vào phòng mà bị gọi đi việc khác (thấy / canh nghi phạm) trước khi lùi về: lệnh coi như xong,
            // không để đội đứng chờ mãi (WaitDone không tính giờ khi đang canh nghi phạm).
            if (_started) _t.ReportDone(_id, true);
            return Status.Failure;
        }

        switch (_phase)
        {
            case Phase.Reposition:
                if (NPCActionUtils.PathFailed(_agent) || Time.time > _phaseEnd)
                {
                    // Không tới được chỗ đã chọn: tìm lại từ chỗ đang đứng; vẫn không có đường bay lọt cửa thì
                    // không ném bừa vào tường mà báo thất bại và lùi về chỗ stack.
                    bool found = FindThrowSpot(out _spot, out _throwDir);
                    bool here = Vector3.Distance(Flat(_t.transform.position), Flat(_spot)) <= 0.2f;
                    if (found && !here && !_retried)
                    {
                        // Thử một chỗ khác (một lần).
                        Debug.LogWarning($"[{_t.CallSign}] Không tới được chỗ ném flashbang, thử chỗ khác.", _t);
                        _retried = true;
                        NPCActionUtils.MoveTo(_agent, _spot, TeammateNodeUtils.TacticalSpeed(_t), 0.1f);
                        _phaseEnd = Time.time + TeammateNodeUtils.MoveTimeout * 0.5f;
                        return Status.Running;
                    }
                    if (!found || !here)
                    {
                        Debug.LogWarning($"[{_t.CallSign}] Không có chỗ ném flashbang lọt cửa {_door.name}. Không ném.", _t);
                        _t.ReportDone(_id, false);
                        BeginReturn();
                        return Status.Running;
                    }
                    BeginTurn();
                    return Status.Running;
                }
                if (NPCActionUtils.HasArrived(_agent)) BeginTurn();
                return Status.Running;

            case Phase.Turn:
                NPCActionUtils.Stop(_agent);
                Vector3 look = _t.transform.position + _throwDir * 3f + Vector3.up * 1.4f;
                _t.LookAt(look);
                if (NPCConditionUtils.HorizontalAngleTo(_t.gameObject, look) > FacingTolerance && Time.time < _phaseEnd)
                    return Status.Running;
                _phase = Phase.Throw;
                _phaseEnd = Time.time + TeammateNodeUtils.MoveTimeout;
                return Status.Running;

            case Phase.Throw:
                NPCActionUtils.Stop(_agent);
                if (Time.time > _phaseEnd)
                {
                    Debug.LogWarning($"[{_t.CallSign}] Không ném được flashbang (thiếu Flashbang Prefab, hết flash hoặc tay đang bận).", _t);
                    _t.ReportDone(_id, false);
                    BeginReturn();
                    return Status.Running;
                }
                bool begun = _door != null
                    ? _thrower.BeginThrowFlashbangThrough(_t.OrderPos, _doorPoint, _into)
                    : _thrower.BeginThrowFlashbangAt(_t.OrderPos);
                if (begun)
                {
                    _started = true;
                    _t.SayFlashOut();
                }
                return Status.Running;

            default: // Return
                bool arrived = NPCActionUtils.PathFailed(_agent) || Time.time > _phaseEnd || NPCActionUtils.HasArrived(_agent);
                return arrived ? Status.Success : Status.Running;
        }
    }

    protected override void OnEnd()
    {
        if (_t != null) _t.ClearLook();
    }

    private void BeginTurn()
    {
        NPCActionUtils.Stop(_agent);
        if (_throwDir.sqrMagnitude < 0.0001f) _throwDir = _t.transform.forward;
        _throwDir = _throwDir.normalized;
        _phase = Phase.Turn;
        _phaseEnd = Time.time + TurnTime;
    }

    private void BeginReturn()
    {
        _phase = Phase.Return;
        if (Vector3.Distance(Flat(_t.transform.position), Flat(_home)) > 0.3f)
            TeammateNodeUtils.MoveTo(_t, _agent, _home, 0.2f);
        _phaseEnd = Time.time + TeammateNodeUtils.MoveTimeout;
    }

    /// <summary>Chỗ stack gần nhất (về đó sau khi ném), không có thì chỗ đang đứng.</summary>
    private Vector3 HomeSpot()
    {
        Vector3 self = _t.transform.position;
        if (_door == null || _door.stackLeft == null || _door.stackRight == null) return self;
        Vector3 l = _door.stackLeft.position, r = _door.stackRight.position;
        return Vector3.Distance(self, l) <= Vector3.Distance(self, r) ? l : r;
    }

    /// <summary>Điểm giữa ô cửa (trên mặt cửa) và hướng từ cửa vào phòng (ngược phía đội đứng).</summary>
    private void ComputeDoorFrame()
    {
        Transform d = _door.transform;
        bool stacks = _door.stackLeft != null && _door.stackRight != null;
        Vector3 teamPoint = stacks ? (_door.stackLeft.position + _door.stackRight.position) * 0.5f : _t.transform.position;
        float side = NPCDoorUtils.DoorSide(_door, teamPoint);
        _into = Flat(d.forward * -side).normalized;

        // Hai điểm stack đứng đối xứng 2 bên cửa: chiếu trung điểm của chúng lên mặt cửa = giữa ô cửa.
        Vector3 local = d.InverseTransformPoint(teamPoint);
        local.z = 0f;
        _doorPoint = d.TransformPoint(local);
    }

    /// <summary>
    /// Thử chỗ đang đứng trước, rồi các điểm trước cửa (gần cửa trước, lệch về phía mình trước) đi tới được trên NavMesh,
    /// mỗi điểm hỏi NPCGrenadeThrower có đường bay lọt qua cửa không.
    /// </summary>
    private bool FindThrowSpot(out Vector3 spot, out Vector3 dir)
    {
        Vector3 self = _t.transform.position;
        Vector3 lateral = Vector3.Cross(Vector3.up, _into);
        float mySide = Mathf.Sign(Vector3.Dot(self - _doorPoint, lateral));

        var candidates = new System.Collections.Generic.List<Vector3> { self };
        foreach (float depth in SpotDepths)
            foreach (float s in SpotSides)
                candidates.Add(_doorPoint - _into * depth + lateral * (mySide * s));

        var path = new NavMeshPath();
        NPCLocomotion loco = _t.GetComponent<NPCLocomotion>();
        foreach (Vector3 c in candidates)
        {
            if (!NavMesh.SamplePosition(c, out NavMeshHit hit, 0.4f, _agent.areaMask)) continue;
            // Phải ở phía đội (không lỡ đứng vào trong phòng).
            if (Vector3.Dot(hit.position - _doorPoint, _into) > -0.3f) continue;
            if (c != self && (!NavMesh.CalculatePath(_agent.nextPosition, hit.position, _agent.areaMask, path)
                              || path.status != NavMeshPathStatus.PathComplete)) continue;
            // Chỗ có người đứng (người chơi trước cửa, đồng đội) / phải đi xuyên qua người khác mới tới: bỏ, chọn chỗ khác.
            if (c != self && (!NPCBodies.IsSpotFree(loco, hit.position) || !NPCBodies.PathClear(loco, path.corners))) continue;

            // Tay ném nằm lệch sang bên thân: quay mặt theo hướng bay thì tay cũng dời chỗ. Chỉ nhận hướng quay mặt mà
            // từ vị trí tay ỨNG VỚI hướng đó vẫn có đường bay lọt cửa (trước đây quay theo hướng bay rồi tay lệch ra
            // sau mép tường, lúc bom rời tay không còn đường bay, ném thẳng vào tường).
            Vector3 body = hit.position + Vector3.up * 1.4f;
            Vector3 toTarget = Flat(_t.OrderPos - hit.position);
            if (!TryFacing(hit.position, body, toTarget, out Vector3 planDir)) continue;
            spot = hit.position;
            dir = toTarget;
            for (int k = 0; k < 3 && Vector3.Angle(planDir, dir) > 3f; k++)
            {
                if (!TryFacing(hit.position, body, planDir, out Vector3 next)) break;
                dir = planDir;
                planDir = next;
            }
            return true;
        }
        spot = self;
        dir = Flat(_t.OrderPos - self);
        return false;
    }

    /// <summary>Đứng ở feet quay mặt theo facing: từ tay có đường bay lọt cửa không (planDir = hướng bay của kế hoạch).</summary>
    private bool TryFacing(Vector3 feet, Vector3 body, Vector3 facing, out Vector3 planDir)
    {
        planDir = facing;
        Vector3 hand = _thrower.EstimateReleasePoint(feet, facing);
        if (!_thrower.TryPlanFlashbang(hand, body, _t.OrderPos, _doorPoint, _into, out NPCGrenadeThrower.ThrowPlan plan)) return false;
        planDir = Flat(plan.Velocity);
        return true;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
