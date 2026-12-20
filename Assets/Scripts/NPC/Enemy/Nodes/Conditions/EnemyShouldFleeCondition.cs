using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

/// <summary>
/// Nên bỏ chạy: morale Panicked, đang giao chiến, cảnh sát / người chơi ở trong FleeTriggerDistance, chưa bỏ chạy
/// trong FleeCooldown giây. Chưa có EnemyTactics thì tự thêm (mặc định).
/// </summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Enemy Should Flee", story: "[Self] should flee", category: "Enemy", id: "3b6f0f4e8a2c4d6b9e1f7a5c2d8b4e60")]
public partial class EnemyShouldFleeCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    public override bool IsTrue()
    {
        NPC npc = EnemyNodeUtils.NpcOf(Self, GameObject);
        if (npc == null || npc.IsDead || npc.IsSurrendered || !npc.IsAlerted || npc.Target == null) return false;
        if (NPCMorale.StateOf(npc) != MoraleState.Panicked) return false;
        EnemyTactics t = EnemyNodeUtils.TacticsOf(npc);
        if (!t.CanFlee || t.FleeOnCooldown) return false;
        return Vector3.Distance(npc.transform.position, npc.ThreatPosition) <= t.FleeTriggerDistance;
    }
}
