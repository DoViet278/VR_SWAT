using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;
using Random = UnityEngine.Random;

/// <summary>
/// Tuần tra: đi tới waypoint hiện tại, tới nơi thì tăng NPC.PatrolIndex (điểm kế tiếp, vòng lặp) rồi đứng Idle phát
/// IdleCount (ngẫu nhiên 1-2) lần anim idle ngẫu nhiên (NPCIdleVariety) mới Success để graph đi tiếp điểm sau.
/// Không có anim idle (controller thiếu IdleFidget) thì đứng chờ FallbackWait giây. Thấy cảnh sát thì Failure.
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "NPC Move To WayPoint", story: "Move to [WayPoint] at [Speed]", category: "NPC", id: "d95a6b8db68d81a68563ed362bf772a5")]
public partial class NPCMoveToWayPointAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> WayPoint;
    [Tooltip("Độ lớn blend: 1 = đi bộ, 2 = chạy.")]
    [SerializeReference] public BlackboardVariable<float> Speed = new(1f);
    [SerializeReference] public BlackboardVariable<float> StoppingDistance = new(0.3f);

    /// <summary>Số lần phát anim idle khi tới mỗi waypoint (ngẫu nhiên trong đoạn, gồm cả hai đầu).</summary>
    public static Vector2Int IdleCount = new(1, 2);
    /// <summary>Đứng chờ khi không có anim idle (giây).</summary>
    public static Vector2 FallbackWait = new(2f, 4f);
    /// <summary>Tối đa đứng idle ở một waypoint (giây), phòng anim idle không phát được.</summary>
    public const float MaxIdleTime = 20f;

    private NavMeshAgent _agent;
    private GameObject _wayPoint;
    private NPC _npc;
    private NPCIdleVariety _idle;
    private bool _idling;
    private bool _paused;
    private int _idleTarget;
    private int _idleStartCount;
    private float _idleEnd;
    private float _fallbackEnd;

    protected override Status OnStart()
    {
        _npc = NPCConditionUtils.StatsOf(GameObject);
        _wayPoint = NPCConditionUtils.Resolve(WayPoint, _npc, n => n.CurrentWayPoint);
        if (_wayPoint == null || !NPCActionUtils.TryGetAgent(GameObject, out _agent))
            return Status.Failure;
        _idle = _npc != null ? _npc.GetComponent<NPCIdleVariety>() : GameObject.GetComponent<NPCIdleVariety>();
        _idling = false;
        _paused = false;

        // Tuần tra không nấp: nếu còn đang ngồi núp (vừa mất dấu Target) thì đứng dậy.
        if (_npc != null) _npc.StandUp();

        NPCActionUtils.SetupLocomotion(GameObject, null);
        float speed = NPCActionUtils.SpeedFor(GameObject, Speed.Value);
        return NPCActionUtils.MoveTo(_agent, _wayPoint.transform.position, speed, StoppingDistance.Value)
            ? Status.Running
            : Status.Failure;
    }

    protected override Status OnUpdate()
    {
        // Thấy Player thì bỏ tuần tra để graph chuyển sang Chase/Attack.
        if (_wayPoint == null || NPCActionUtils.HasThreat(GameObject)) return Status.Failure;
        // Nghe tiếng động mới (đi xem được): dừng để graph chạy nhánh Investigate (graph không dùng Abort). Chưa tới nơi
        // thì giữ PatrolIndex, xem xong đi tiếp đúng điểm dở.
        if (_npc != null && _npc.TryGetComponent(out IPatrolInterrupter i) && i.WantsToInterruptPatrol) return Status.Failure;
        if (_idling) return UpdateIdle();
        if (NPCActionUtils.PauseToLook(GameObject, _agent, ref _paused)) return Status.Running;
        if (NPCActionUtils.PathFailed(_agent))
        {
            Advance(); // điểm không tới được: bỏ qua, đi điểm sau (không kẹt mãi)
            return Status.Failure;
        }
        if (!NPCActionUtils.HasArrived(_agent)) return Status.Running;

        // Tới nơi: điểm kế tiếp, đứng idle.
        Advance();
        NPCActionUtils.Stop(_agent);
        _idling = true;
        _idleTarget = Random.Range(Mathf.Max(1, IdleCount.x), Mathf.Max(1, IdleCount.y) + 1);
        _idleStartCount = _idle != null ? _idle.PlayCount : 0;
        _idleEnd = Time.time + MaxIdleTime;
        _fallbackEnd = Time.time + Random.Range(FallbackWait.x, FallbackWait.y);
        return Status.Running;
    }

    private Status UpdateIdle()
    {
        if (_idle == null || _idle.Count == 0 || !_idle.Enabled)
            return Time.time >= _fallbackEnd ? Status.Success : Status.Running;

        int played = _idle.PlayCount - _idleStartCount;
        if (_idle.Playing >= 0) return Status.Running;                          // đang phát: chờ hết clip
        if (played >= _idleTarget || Time.time >= _idleEnd) return Status.Success; // phát đủ (đã về Locomotion)
        _idle.PlayNow();                                                         // chưa rảnh (đang phanh / quay) thì thử lại frame sau
        return Status.Running;
    }

    private void Advance()
    {
        if (_npc != null && _npc.WayPoints.Count > 0) _npc.PatrolIndex = (_npc.PatrolIndex + 1) % _npc.WayPoints.Count;
    }

    protected override void OnEnd()
    {
        if (_paused && NPCActionUtils.TryGetAgent(GameObject, out NavMeshAgent agent)) agent.isStopped = false;
        NPCActionUtils.Stop(_agent);
        _idling = false;
    }
}
