using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

/// <summary>
/// Khống chế con tin: CanTakeHostage, đang giữ con tin (chưa đến lúc buông) hoặc có con tin trong tầm + đang thấy
/// cảnh sát + morale Aggressive.
/// </summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Enemy Can Threaten Hostage", story: "[Self] can threaten a hostage", category: "Enemy", id: "7c2e9a1d4f6b4a8e8c3d5b7f1e9a2c41")]
public partial class EnemyCanThreatenHostageCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    public override bool IsTrue()
    {
        NPC npc = EnemyNodeUtils.NpcOf(Self, GameObject);
        if (npc == null || npc.IsDead || npc.IsSurrendered) return false;
        EnemyTactics t = EnemyNodeUtils.TacticsOf(npc);
        if (!t.CanTakeHostage) return false;
        if (t.HeldHostage != null)
            return t.HeldHostage.IsHeld && !t.ShouldReleaseHostage && NPCMorale.StateOf(npc) == MoraleState.Aggressive;
        if (!t.CanGrabAgain || !npc.IsAlerted || !npc.CanSeeTarget || NPCMorale.StateOf(npc) != MoraleState.Aggressive) return false;
        NPCWeaponHolder holder = npc.GetComponentInChildren<NPCWeaponHolder>();
        if (holder == null || !holder.HasWeapon) return false;
        return t.FindHostageToGrab() != null;
    }
}
