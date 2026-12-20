using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

/// <summary>Cố thủ: EnemyTactics.Barricaded, chưa giao chiến.</summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Enemy Is Barricaded", story: "[Self] is barricaded", category: "Enemy", id: "e5b3c8d1a7f24b9e9d6a3c1f8e4b7d52")]
public partial class EnemyIsBarricadedCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    public override bool IsTrue()
    {
        NPC npc = EnemyNodeUtils.NpcOf(Self, GameObject);
        return npc != null && !npc.IsDead && !npc.IsSurrendered && !npc.IsAlerted
               && EnemyNodeUtils.TacticsOf(npc).Barricaded;
    }
}
