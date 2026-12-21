using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>Sợ hãi: đứng lại, co người ôm đầu, quay mặt về phía người chơi tới khi hết sợ.</summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Hostage Cower", story: "[Self] cowers in fear of [Target]", category: "Hostage", id: "e9b2d7a4c1f6483e8d5a0b9c8e7f6a03")]
public partial class HostageCowerAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;
    [SerializeReference] public BlackboardVariable<GameObject> Target;

    private Hostage _hostage;

    protected override Status OnStart()
    {
        _hostage = HostageNodeUtils.Of(Self, GameObject);
        if (_hostage == null || _hostage.IsDead) return Status.Failure;
        if (NPCActionUtils.TryGetAgent(_hostage.gameObject, out NavMeshAgent agent)) NPCActionUtils.Stop(agent);
        NPCActionUtils.SetupLocomotion(_hostage.gameObject, null);
        _hostage.SetScared(true);
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_hostage == null || _hostage.IsDead) return Status.Failure;
        // Bị hô thì thôi run sợ để graph chuyển sang đầu hàng.
        if (_hostage.ComplyOrdered || _hostage.IsSurrendered) return Status.Failure;
        // Bị bắt / súng nổ sát bên / nghe súng (không thấy cảnh sát nữa): nhánh ưu tiên cao hơn lo.
        if (_hostage.IsHeld || _hostage.ShouldCower || _hostage.ShouldFlee) return Status.Failure;
        return _hostage.IsScared ? Status.Running : Status.Success;
    }

    protected override void OnEnd()
    {
        if (_hostage != null) _hostage.SetScared(false);
    }
}
