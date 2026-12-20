using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Clear phòng (lệnh ClearRoom): chạy tới OrderPos (điểm clearLeft / clearRight), rồi lần lượt chĩa súng vào từng
/// góc phòng phía mình (góc chết sát tường cửa trước, xa dần), cuối cùng nhìn vào giữa phòng (OrderLook).
/// Góc lấy từ TeammateRoomCorners trên cửa, không có thì tự dò bằng NavMesh. Gặp địch thì nhường Engage,
/// xong quay lại quét tiếp từ góc đang dở. Quét xong: Success (ReportDone báo xong và giữ súng vào trong phòng).
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Clear Room", story: "[Self] enters and clears the room corners", category: "Teammate", id: "c3f1a7d25e8b4f0e9a6d2b71c48e5f13")]
public partial class TeammateClearRoomAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float FacingTolerance = 12f;
    private const float MaxTurnTime = 2.5f; // quay mãi không tới (vướng) thì sang góc tiếp

    private Teammate _t;
    private NavMeshAgent _agent;
    private NPCWeaponHolder _holder;
    private int _id;
    private bool _moving;
    private float _deadline;
    private bool _onPoint;
    private float _dwellEnd;
    private float _turnDeadline;

    protected override Status OnStart()
    {
        _t = TeammateNodeUtils.Of(Self, GameObject);
        if (_t == null) return Status.Failure;
        _id = _t.OrderId;
        if (_t.NeedsAttention(_id)) return Status.Failure;
        if (_t.IsOrderFinished) return Status.Success;
        if (!NPCActionUtils.TryGetAgent(_t.gameObject, out _agent))
        {
            _t.ReportDone(_id, false);
            return Status.Success;
        }
        NPCActionUtils.SetupLocomotion(_t.gameObject, null);

        if (_t.ClearOrderId != _id)
        {
            _t.ClearOrderId = _id;
            _t.ClearStep = 0;
            _t.ClearPoints.Clear();
        }

        _holder = _t.GetComponentInChildren<NPCWeaponHolder>();
        _moving = Vector3.Distance(_t.transform.position, _t.OrderPos) > 0.6f;
        if (_moving)
        {
            TeammateNodeUtils.MoveTo(_t, _agent, _t.OrderPos);
            _deadline = Time.time + TeammateNodeUtils.MoveTimeout;
        }
        _onPoint = false;
        _turnDeadline = Time.time + MaxTurnTime;
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.NeedsAttention(_id)) return Status.Failure;

        if (_moving)
        {
            // Xông vào phòng với súng giơ sẵn (tư thế ngắm trên thân trên, chân vẫn đi).
            if (_holder != null && _holder.HasWeapon && !_holder.IsReloading) _holder.KeepAiming();
            bool failed = NPCActionUtils.PathFailed(_agent) || Time.time > _deadline;
            if (failed) Debug.LogWarning($"[{_t.CallSign}] Không tới được điểm clear {_t.OrderPos}, quét góc từ chỗ đang đứng.", _t);
            else if (!NPCActionUtils.HasArrived(_agent)) return Status.Running;
            _moving = false;
            _turnDeadline = Time.time + MaxTurnTime;
        }

        if (_t.ClearPoints.Count == 0)
            TeammateNodeUtils.BuildClearPoints(_t, _t.transform.position, _t.OrderLook, _t.OrderDoor, _t.ClearPoints);
        if (_t.ClearStep >= _t.ClearPoints.Count) return Status.Success;

        Vector3 point = _t.ClearPoints[_t.ClearStep];
        TeammateNodeUtils.HoldAim(_t, _agent, point);

        if (!_onPoint)
        {
            if (NPCConditionUtils.HorizontalAngleTo(_t.gameObject, point) <= FacingTolerance || Time.time > _turnDeadline)
            {
                _onPoint = true;
                _dwellEnd = Time.time + _t.CornerDwell;
            }
        }
        else if (Time.time >= _dwellEnd)
        {
            _t.ClearStep++;
            _onPoint = false;
            _turnDeadline = Time.time + MaxTurnTime;
        }
        return Status.Running;
    }
}
