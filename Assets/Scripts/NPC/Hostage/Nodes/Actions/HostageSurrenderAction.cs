using System;
using Unity.Behavior;
using UnityEngine;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>Giơ tay đầu hàng (quỳ, tay giơ cao) và chờ người chơi còng tay.</summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Hostage Surrender", story: "[Self] raises hands and waits to be cuffed", category: "Hostage", id: "c3e8a1f6d2b947c5a9e0b1c2d3e4f702")]
public partial class HostageSurrenderAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    protected override Status OnStart()
    {
        Hostage h = HostageNodeUtils.Of(Self, GameObject);
        if (h == null || h.IsDead) return Status.Failure;
        SurrenderIfReady(h);
        return Status.Running;
    }

    // Còng xong thì Success để graph chuyển sang nhánh Restrained.
    protected override Status OnUpdate()
    {
        Hostage h = HostageNodeUtils.Of(Self, GameObject);
        if (h == null || h.IsDead) return Status.Failure;
        SurrenderIfReady(h);
        return h.IsRestrained ? Status.Success : Status.Running;
    }

    // Vừa bị hô (IsComplying): Hostage tự quỳ khi hết 0-1 giây chờ.
    private static void SurrenderIfReady(Hostage h)
    {
        if (!h.IsSurrendered && !h.IsComplying) h.Surrender();
    }
}
