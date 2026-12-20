using System;
using Unity.Behavior;
using UnityEngine;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>Đã bị còng: đứng yên (anim Cuffed) cho tới hết màn.</summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Hostage Stay Restrained", story: "[Self] stays restrained", category: "Hostage", id: "a6c1e9d3b7f54a28c0e1d2b3a4c5d601")]
public partial class HostageStayRestrainedAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    protected override Status OnStart() => HostageNodeUtils.Of(Self, GameObject) != null ? Status.Running : Status.Failure;

    protected override Status OnUpdate()
    {
        Hostage h = HostageNodeUtils.Of(Self, GameObject);
        return h == null || h.IsDead ? Status.Failure : Status.Running;
    }
}
