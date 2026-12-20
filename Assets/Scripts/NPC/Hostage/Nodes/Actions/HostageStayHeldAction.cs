using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Bị nghi phạm khống chế: đứng yên, co người ôm đầu (Hostage tự van xin "Please don't shoot!" định kỳ). Được buông:
/// Success để graph chọn lại (thường là chạy khỏi kẻ giữ hoặc sợ / chờ hô).
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Hostage Stay Held", story: "[Self] is held at gunpoint", category: "Hostage", id: "1e7c4a9f3b6d42c8a0e5d9b2c7f4a610")]
public partial class HostageStayHeldAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private Hostage _hostage;

    protected override Status OnStart()
    {
        _hostage = HostageNodeUtils.Of(Self, GameObject);
        if (_hostage == null || _hostage.IsDead || !_hostage.IsHeld) return Status.Failure;
        if (NPCActionUtils.TryGetAgent(_hostage.gameObject, out NavMeshAgent agent)) NPCActionUtils.Stop(agent);
        NPCActionUtils.SetupLocomotion(_hostage.gameObject, null);
        _hostage.SetScared(true);
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_hostage == null || _hostage.IsDead) return Status.Failure;
        return _hostage.IsHeld ? Status.Running : Status.Success;
    }

    protected override void OnEnd()
    {
        if (_hostage != null) _hostage.SetScared(false);
    }
}
