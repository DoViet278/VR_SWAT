using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "NPC Idle", story: "Idle for [Duration] seconds", category: "NPC", id: "e80fcd84fbc708a7c328e13428b1786d")]
public partial class NPCIdleAction : Action
{
    [SerializeReference] public BlackboardVariable<float> Duration = new(2f);

    private float _endTime;

    protected override Status OnStart()
    {
        if (NPCActionUtils.TryGetAgent(GameObject, out NavMeshAgent agent))
            NPCActionUtils.Stop(agent);
        NPCActionUtils.SetupLocomotion(GameObject, null);
        if (GameObject.TryGetComponent(out NPC npc)) npc.StandUp();

        _endTime = Time.time + Duration.Value;
        return Status.Running;
    }

    // Thấy Player thì thôi đứng chờ (Failure) để graph đánh giá lại từ đầu.
    protected override Status OnUpdate()
    {
        if (NPCActionUtils.HasThreat(GameObject)) return Status.Failure;
        if (GameObject.TryGetComponent(out IPatrolInterrupter i) && i.WantsToInterruptPatrol) return Status.Failure; // nghe tiếng động: đi xem ngay
        return Time.time >= _endTime ? Status.Success : Status.Running;
    }
}
