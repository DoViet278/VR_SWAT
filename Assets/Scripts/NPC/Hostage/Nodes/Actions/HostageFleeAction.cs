using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Chạy khỏi tiếng súng / nổ (Hostage.FleeFrom): chạy (blend 2) tới chỗ cách nguồn tiếng ít nhất FleeDistance, ưu tiên
/// chỗ khuất. Thấy cảnh sát / bị hô / súng nổ sát bên / có tiếng mới hơn thì Failure để graph chọn lại.
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Hostage Flee", story: "[Self] runs away from gunfire", category: "Hostage", id: "5b9d2e6a1f8c4b37a2d6e1c9b5f3a811")]
public partial class HostageFleeAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float Timeout = 12f;

    private Hostage _hostage;
    private NavMeshAgent _agent;
    private float _deadline;

    protected override Status OnStart()
    {
        _hostage = HostageNodeUtils.Of(Self, GameObject);
        if (_hostage == null || !_hostage.ShouldFlee || !NPCActionUtils.TryGetAgent(_hostage.gameObject, out _agent))
            return Status.Failure;
        Vector3 from = _hostage.FleeFrom;
        _hostage.MarkFled();
        if (!NPCActionUtils.TryFindFleePoint(_hostage.gameObject, from, _hostage.FleeDistance, true, out Vector3 point))
        {
            Debug.Log($"[Hostage] {_hostage.name}: nghe súng nhưng không có chỗ chạy.", _hostage);
            return Status.Failure; // nhánh sau: sợ / ngồi tại chỗ
        }
        NPCActionUtils.SetupLocomotion(_hostage.gameObject, null);
        NPCActionUtils.MoveTo(_agent, point, NPCActionUtils.SpeedFor(_hostage.gameObject, 2f), 0.3f);
        _deadline = Time.time + Timeout;
        Debug.Log($"[Hostage] {_hostage.name}: chạy khỏi tiếng súng tới {point}.", _hostage);
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_hostage == null || _hostage.IsDead || _hostage.IsSurrendered || _hostage.ComplyOrdered || _hostage.IsHeld) return Status.Failure;
        if (_hostage.IsCloseViolence || _hostage.SeesPolice || _hostage.ShouldFlee) return Status.Failure; // gấp hơn / tiếng mới
        if (NPCActionUtils.PathFailed(_agent) || Time.time > _deadline) return Status.Failure;
        if (!NPCActionUtils.HasArrived(_agent)) return Status.Running;
        _hostage.BeginHiding(); // nấp ở chỗ khuất, không đi tuần tra quay lại
        Debug.Log($"[Hostage] {_hostage.name}: tới chỗ khuất, nấp lại.", _hostage);
        return Status.Success;
    }

    protected override void OnEnd() => NPCActionUtils.Stop(_agent);
}
