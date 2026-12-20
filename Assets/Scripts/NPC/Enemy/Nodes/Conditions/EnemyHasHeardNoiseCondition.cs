using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

/// <summary>Nghe tiếng động (NPCHearing) trong NoiseMemory giây mà chưa giao chiến: đi xem (người canh con tin thì không).</summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Enemy Has Heard Noise", story: "[Self] heard a noise", category: "Enemy", id: "a41d6e2b9c7f4e3a8b5d1c6e9f2a7b38")]
public partial class EnemyHasHeardNoiseCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    public override bool IsTrue()
    {
        NPC npc = EnemyNodeUtils.NpcOf(Self, GameObject);
        if (npc == null || npc.IsDead || npc.IsSurrendered || npc.IsAlerted) return false;
        if (NPCMorale.StateOf(npc) == MoraleState.Panicked) return false; // hoảng loạn: không đi xem tiếng động
        EnemyTactics t = EnemyNodeUtils.TacticsOf(npc);
        return t.MayInvestigate && NPCHearing.TryGetNoise(npc.gameObject, t.NoiseMemory, out _);
    }
}
