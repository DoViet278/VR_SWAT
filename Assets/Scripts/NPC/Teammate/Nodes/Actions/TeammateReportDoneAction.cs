using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>Báo Squad đã xong lệnh rồi đứng giữ chỗ, chĩa súng về OrderLook cho tới khi có lệnh mới.</summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Report Done", story: "[Self] reports the order done and holds", category: "Teammate", id: "9b091f3d07d44be4a495f883ca670c99")]
public partial class TeammateReportDoneAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private Teammate _t;
    private NavMeshAgent _agent;
    private int _id;

    protected override Status OnStart()
    {
        _t = TeammateNodeUtils.Of(Self, GameObject);
        if (_t == null) return Status.Failure;
        _id = _t.OrderId;
        if (_t.NeedsAttention(_id)) return Status.Failure;
        NPCActionUtils.TryGetAgent(_t.gameObject, out _agent);
        if (!_t.IsOrderFinished) _t.ReportDone(_id, true);
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.NeedsAttention(_id)) return Status.Failure;
        if (_t.OrderLook != Vector3.zero) TeammateNodeUtils.HoldAim(_t, _agent, TeammateNodeUtils.AimHeight(_t.OrderLook, _t.transform.position));
        else
        {
            // Không có hướng nhìn: đứng nguyên hướng đang đứng (bỏ điểm nhìn cũ, không xoay tại chỗ).
            NPCActionUtils.Stop(_agent);
            _t.ClearLook();
        }
        return Status.Running;
    }
}
