using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>Kêu cứu: đứng lại, quỳ gọi "Help!" (anim + tiếng) trong một khoảng thời gian.</summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Hostage Call For Help", story: "[Self] calls for help", category: "Hostage", id: "f2a5c8e1b4d74f96a3c2e1d0b9a8c704")]
public partial class HostageCallForHelpAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private Hostage _hostage;
    private float _endTime;

    protected override Status OnStart()
    {
        _hostage = HostageNodeUtils.Of(Self, GameObject);
        if (_hostage == null || _hostage.IsDead) return Status.Failure;
        if (NPCActionUtils.TryGetAgent(_hostage.gameObject, out NavMeshAgent agent)) NPCActionUtils.Stop(agent);
        NPCActionUtils.SetupLocomotion(_hostage.gameObject, null);
        _endTime = Time.time + _hostage.CallForHelp();
        return Status.Running;
    }

    // Thấy người chơi / bị hô thì dừng kêu cứu để graph chọn lại.
    protected override Status OnUpdate()
    {
        if (_hostage == null || _hostage.IsDead) return Status.Failure;
        if (_hostage.IsScared || _hostage.ComplyOrdered || _hostage.IsHeld || _hostage.ShouldFlee || _hostage.ShouldCower)
            return Status.Failure;
        return Time.time >= _endTime ? Status.Success : Status.Running;
    }

    protected override void OnEnd()
    {
        if (_hostage != null && Time.time < _endTime) _hostage.StopCallForHelp();
    }
}
