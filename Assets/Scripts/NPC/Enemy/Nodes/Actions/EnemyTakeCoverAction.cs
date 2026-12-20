using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Chạy tới phía sau vật che đang thấy (có tag CoverTag, khuất khỏi Target) rồi ngồi xuống.
/// Tới nơi thì trả Success ngay và VẪN NGỒI; graph đánh giá lại:
/// - Target trong tầm bắn -> Attack (đứng dậy bắn rồi ngồi lại).
/// - Target ngoài tầm bắn -> Chase (thôi nấp, chạy ra đuổi).
/// Thời gian nấp / số phát bắn chỉnh trong NPCStats (Cover combat). Tìm và giữ chỗ nấp: EnemyCover.
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Enemy Take Cover", story: "Take cover tagged [CoverTag] within [SearchRadius] from [Target]", category: "Enemy", id: "a2bd2d03a9db8d52c90434937478a164")]
public partial class EnemyTakeCoverAction : Action
{
    [Tooltip("Mối đe dọa cần núp khỏi. Để trống thì dùng Target của NPC.")]
    [SerializeReference] public BlackboardVariable<GameObject> Target;
    [SerializeReference] public BlackboardVariable<string> CoverTag = new("Cover");
    [SerializeReference] public BlackboardVariable<float> SearchRadius = new(10f);
    [Tooltip("Độ lớn blend: 1 = đi bộ, 2 = chạy.")]
    [SerializeReference] public BlackboardVariable<float> Speed = new(2f);
    [Tooltip("Không còn dùng (giữ để không hỏng ô trong graph). Thời gian nấp chỉnh ở NPCStats > Cover combat.")]
    [SerializeReference] public BlackboardVariable<float> HideTime = new(3f);

    private NavMeshAgent _agent;
    private NPC _npc;
    private CoverSpot _spot;

    protected override Status OnStart()
    {
        _npc = NPCConditionUtils.StatsOf(GameObject);
        if (_npc == null || !NPCActionUtils.TryGetAgent(GameObject, out _agent))
            return Status.Failure;

        string coverTag = NPCConditionUtils.Resolve(CoverTag, _npc, n => n.CoverTag);
        float radius = NPCConditionUtils.Resolve(SearchRadius, _npc, n => n.SearchRadius);
        if (!EnemyCover.TryFind(_npc, coverTag, radius, out _spot))
            return Status.Failure;

        _npc.StandUp();
        GameObject threat = NPCConditionUtils.ResolveTarget(Target, _npc);
        NPCActionUtils.SetupLocomotion(GameObject, threat != null ? threat.transform : null);
        float speed = NPCActionUtils.SpeedFor(GameObject, Speed.Value);
        return NPCActionUtils.MoveTo(_agent, _spot.Point, speed, 0.2f) ? Status.Running : Status.Failure;
    }

    protected override Status OnUpdate()
    {
        if (_spot.Cover == null || NPCActionUtils.PathFailed(_agent)) return Status.Failure;
        if (!NPCActionUtils.HasArrived(_agent)) return Status.Running;

        NPCActionUtils.Stop(_agent);
        EnemyCover.Of(_npc).Enter(_spot);
        return Status.Success;
    }

    protected override void OnEnd() => NPCActionUtils.Stop(_agent);
}
