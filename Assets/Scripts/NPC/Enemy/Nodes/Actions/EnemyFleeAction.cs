using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Bỏ chạy (morale Panicked): hô "Run!", chạy tới chỗ xa cảnh sát (EnemyNodeUtils.TryFindFleePoint). Bị dồn vào
/// góc (không có chỗ chạy) thì Failure ngay (nhánh khác: đánh / nấp; dễ đầu hàng khi bị hô). Tới nơi: Success.
/// Đặt EnemyTactics.LastFleeTime để không chạy liên tục.
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Enemy Flee", story: "[Self] flees from the police", category: "Enemy", id: "2f9b6d3e8c1a4f7b8e2d6c9a3b5f1e74")]
public partial class EnemyFleeAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float Timeout = 10f; // dư ra ngoài thời gian chạy hết quãng đường (mở cửa, quay người, bị chắn)

    private NPC _npc;
    private EnemyTactics _t;
    private NavMeshAgent _agent;
    private NPCWeaponHolder _holder;
    private float _deadline;

    protected override Status OnStart()
    {
        _npc = EnemyNodeUtils.NpcOf(Self, GameObject);
        if (_npc == null || !NPCActionUtils.TryGetAgent(_npc.gameObject, out _agent)) return Status.Failure;
        _t = EnemyNodeUtils.TacticsOf(_npc);
        _t.LastFleeTime = Time.time;
        if (!EnemyNodeUtils.TryFindFleePoint(_npc, _npc.ThreatPosition, _t.FleeDistance, out Vector3 point))
        {
            Debug.Log($"[Enemy] {_npc.name}: hoảng nhưng bị dồn vào góc, không chạy được.", _npc);
            return Status.Failure;
        }
        _holder = _npc.GetComponentInChildren<NPCWeaponHolder>();
        if (_holder != null) _holder.StopAiming();
        _npc.StandUp();
        _npc.Say(VoiceLine.Flee); // "Run!"
        NPCActionUtils.SetupLocomotion(_npc.gameObject, null);
        NPCActionUtils.MoveTo(_agent, point, NPCActionUtils.SpeedFor(_npc.gameObject, 2f), 0.3f);
        // Đích xa thì chờ lâu hơn: hết giờ giữa đường là bỏ cuộc rồi đi ngược về chỗ cảnh sát.
        _deadline = Time.time + Timeout + PathLength(point) / Mathf.Max(0.5f, _agent.speed);
        Debug.Log($"[Enemy] {_npc.name}: bỏ chạy tới {point}.", _npc);
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_npc == null || _npc.IsDead || _npc.IsSurrendered) return Status.Failure;
        if (NPCActionUtils.PathFailed(_agent) || Time.time > _deadline) return Status.Failure;
        if (!NPCActionUtils.HasArrived(_agent)) return Status.Running;
        _t.OnFleeArrived(_npc.transform.position); // cố thủ ở chỗ mới, không quay về
        Debug.Log($"[Enemy] {_npc.name}: chạy tới nơi, cố thủ tại {_npc.transform.position}.", _npc);
        return Status.Success;
    }

    protected override void OnEnd() => NPCActionUtils.Stop(_agent);

    /// <summary>Độ dài đường đi (NavMesh) tới point; không tính được thì lấy đường chim bay.</summary>
    private float PathLength(Vector3 point)
    {
        var path = new NavMeshPath();
        if (!NavMesh.CalculatePath(_npc.transform.position, point, _agent.areaMask, path) || path.corners.Length < 2)
            return Vector3.Distance(_npc.transform.position, point);
        float length = 0f;
        for (int i = 1; i < path.corners.Length; i++) length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
        return length;
    }
}
