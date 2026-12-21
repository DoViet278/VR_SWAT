using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Súng nổ sát bên / nổ gần: ngồi ôm đầu tại chỗ (không quay về phía ai) tới khi yên CowerQuietTime giây. Cũng dùng
/// để nấp sau khi chạy khỏi tiếng súng (Hostage.IsHiding). Có tiếng súng mới cần chạy thì nhường nhánh Flee.
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Hostage Cower From Gunfire", story: "[Self] cowers from gunfire", category: "Hostage", id: "8f3a6d1c9e2b4a75b8c3d6e9f1a4b712")]
public partial class HostageCowerFromGunfireAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private Hostage _hostage;

    protected override Status OnStart()
    {
        _hostage = HostageNodeUtils.Of(Self, GameObject);
        if (_hostage == null || _hostage.IsDead) return Status.Failure;
        if (NPCActionUtils.TryGetAgent(_hostage.gameObject, out NavMeshAgent agent)) NPCActionUtils.Stop(agent);
        NPCActionUtils.SetupLocomotion(_hostage.gameObject, null);
        _hostage.SetScared(true, false);
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_hostage == null || _hostage.IsDead || _hostage.IsSurrendered || _hostage.ComplyOrdered || _hostage.IsHeld) return Status.Failure;
        if (_hostage.ShouldFlee) return Status.Failure; // đang nấp mà có tiếng súng mới: chạy tiếp
        return _hostage.ShouldCower ? Status.Running : Status.Success;
    }

    protected override void OnEnd()
    {
        if (_hostage != null) _hostage.SetScared(false);
    }
}
