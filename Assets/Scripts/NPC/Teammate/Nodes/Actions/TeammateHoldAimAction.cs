using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>Đứng tại chỗ, chĩa súng về OrderLook (giữa cửa, trong phòng...) cho tới khi có lệnh mới.</summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Hold Aim", story: "[Self] holds and aims at the ordered point", category: "Teammate", id: "22567b418f914f8c85803d475a5806ee")]
public partial class TeammateHoldAimAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private Teammate _t;
    private NavMeshAgent _agent;
    private int _id;
    private bool _returning;
    private const float LeftPostDistance = 1.5f; // lệch quá ngần này (m) mới quay về (né đường, bước ngang thì thôi)

    protected override Status OnStart()
    {
        _t = TeammateNodeUtils.Of(Self, GameObject);
        if (_t == null) return Status.Failure;
        _id = _t.OrderId;
        if (_t.NeedsAttention(_id)) return Status.Failure;
        NPCActionUtils.TryGetAgent(_t.gameObject, out _agent);
        _returning = false;
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.NeedsAttention(_id)) return Status.Failure;
        if (ReturnToPost()) return Status.Running;
        TeammateNodeUtils.HoldAim(_t, _agent, TeammateNodeUtils.AimHeight(_t.OrderLook, _t.transform.position));
        return Status.Running;
    }

    /// <summary>Vừa chạy đi hỗ trợ / né đạn rồi lệch xa chỗ được giao: quay về chỗ đó rồi mới đứng canh tiếp.</summary>
    private bool ReturnToPost()
    {
        if (_agent == null || _t.OrderPos == default) return false;
        if (_returning)
        {
            _returning = !NPCActionUtils.HasArrived(_agent) && !NPCActionUtils.PathFailed(_agent);
            return _returning;
        }
        if (Vector3.Distance(_t.transform.position, _t.OrderPos) < LeftPostDistance) return false;
        _returning = true;
        _t.ClearLook();
        TeammateFollowPlayerAction.StopAiming(_t);
        TeammateNodeUtils.MoveTo(_t, _agent, _t.OrderPos, 0.2f);
        return true;
    }
}
