using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>Đi tới waypoint (đi bộ / chạy theo Speed: 1 = đi bộ, 2 = chạy).</summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Hostage Move To WayPoint", story: "[Self] moves to [WayPoint] at [Speed]", category: "Hostage", id: "b8d1f4a7c2e5493b8e6d5c4b3a2f1e05")]
public partial class HostageMoveToWayPointAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;
    [SerializeReference] public BlackboardVariable<GameObject> WayPoint;
    [Tooltip("Độ lớn blend: 1 = đi bộ, 2 = chạy.")]
    [SerializeReference] public BlackboardVariable<float> Speed = new(1f);
    [SerializeReference] public BlackboardVariable<float> StoppingDistance = new(0.3f);

    private Hostage _hostage;
    private NavMeshAgent _agent;
    private GameObject _wayPoint;
    private bool _paused;

    protected override Status OnStart()
    {
        _hostage = HostageNodeUtils.Of(Self, GameObject);
        if (_hostage == null) return Status.Failure;
        _wayPoint = NPCConditionUtils.Resolve(WayPoint, _hostage, h => h.CurrentWayPoint);
        if (_wayPoint == null || !NPCActionUtils.TryGetAgent(_hostage.gameObject, out _agent)) return Status.Failure;

        _paused = false;
        NPCActionUtils.SetupLocomotion(_hostage.gameObject, null);
        float speed = NPCActionUtils.SpeedFor(_hostage.gameObject, Speed.Value);
        return NPCActionUtils.MoveTo(_agent, _wayPoint.transform.position, speed, StoppingDistance.Value)
            ? Status.Running
            : Status.Failure;
    }

    protected override Status OnUpdate()
    {
        if (_wayPoint == null || _hostage == null || _hostage.NeedsAttention || NPCActionUtils.PathFailed(_agent))
            return Status.Failure;
        if (NPCActionUtils.PauseToLook(_hostage.gameObject, _agent, ref _paused)) return Status.Running;
        return NPCActionUtils.HasArrived(_agent) ? Status.Success : Status.Running;
    }

    protected override void OnEnd()
    {
        if (_paused && _hostage != null && NPCActionUtils.TryGetAgent(_hostage.gameObject, out NavMeshAgent agent)) agent.isStopped = false;
        NPCActionUtils.Stop(_agent);
    }
}
