using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>Đứng chờ. Dừng sớm khi có việc gấp hơn (sợ, bị hô, tới lúc kêu cứu).</summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Hostage Idle", story: "[Self] waits for [Duration] seconds", category: "Hostage", id: "d4f7b1e9a3c64d82b5f0e9d8c7b6a506")]
public partial class HostageIdleAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;
    [SerializeReference] public BlackboardVariable<float> Duration = new(2f);

    private Hostage _hostage;
    private float _endTime;

    protected override Status OnStart()
    {
        _hostage = HostageNodeUtils.Of(Self, GameObject);
        if (_hostage == null) return Status.Failure;
        if (NPCActionUtils.TryGetAgent(_hostage.gameObject, out NavMeshAgent agent)) NPCActionUtils.Stop(agent);
        NPCActionUtils.SetupLocomotion(_hostage.gameObject, null);
        _endTime = Time.time + Duration.Value;
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_hostage == null || _hostage.NeedsAttention) return Status.Failure;
        return Time.time >= _endTime ? Status.Success : Status.Running;
    }
}
