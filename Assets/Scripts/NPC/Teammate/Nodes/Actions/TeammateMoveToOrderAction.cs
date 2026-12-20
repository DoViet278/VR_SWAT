using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>Đi tới OrderPos (chạy nếu xa), timeout 10 s. Tới nơi: Success (ReportDone báo xong và đứng nhìn OrderLook).</summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Move To Order", story: "[Self] moves to the ordered position", category: "Teammate", id: "ae1e6e50cf1c4fc1b6a72c761c41d7f0")]
public partial class TeammateMoveToOrderAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float TacticalDistance = 3f; // còn cách chỗ ngần này (m) thì giơ súng

    private Teammate _t;
    private NavMeshAgent _agent;
    private NPCWeaponHolder _holder;
    private int _id;
    private float _deadline;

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
        _holder = _t.GetComponentInChildren<NPCWeaponHolder>();
        NPCActionUtils.SetupLocomotion(_t.gameObject, null);
        TeammateFollowPlayerAction.StopAiming(_t);
        TeammateNodeUtils.MoveTo(_t, _agent, _t.OrderPos);
        _deadline = Time.time + TeammateNodeUtils.MoveTimeout;
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.NeedsAttention(_id)) return Status.Failure;
        if (NPCActionUtils.PathFailed(_agent) || Time.time > _deadline)
        {
            Debug.LogWarning($"[{_t.CallSign}] Không tới được {_t.OrderPos} ({(Time.time > _deadline ? "quá 10 s" : "không có đường")}).", _t);
            _t.ReportDone(_id, false);
            return Status.Success;
        }
        if (!NPCActionUtils.HasArrived(_agent))
        {
            // Gần tới chỗ (đi bộ, gần cửa): giơ súng sẵn sàng; xa thì hạ súng để chạy.
            if (_holder != null && _holder.HasWeapon && !_holder.IsReloading
                && Vector3.Distance(_t.transform.position, _t.OrderPos) < TacticalDistance)
                _holder.KeepAiming();
            return Status.Running;
        }

        // Đường chỉ tới được một phần (vd. NavMesh không nối qua cửa): dừng ở chỗ gần nhất và báo thất bại.
        if (_agent.pathStatus == NavMeshPathStatus.PathPartial
            && Vector3.Distance(_t.transform.position, _t.OrderPos) > _agent.stoppingDistance + 0.5f)
        {
            Debug.LogWarning($"[{_t.CallSign}] Chỉ đi được tới gần {_t.OrderPos} (đường bị chặn). " +
                             "Nếu là cửa: bake NavMesh khi cửa mở hoặc cho cánh cửa Not Walkable / bỏ khỏi NavMesh.", _t);
            _t.ReportDone(_id, false);
        }
        return Status.Success;
    }
}
