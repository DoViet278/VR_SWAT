using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

/// <summary>Đang thấy (hoặc vừa thấy) một NPC phe Suspect chưa đầu hàng.</summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Teammate Has Enemy Target", story: "[Self] has an enemy target", category: "Teammate", id: "3ba7aec4fcae400496d385e4de263f39")]
public partial class TeammateHasEnemyTargetCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    public override bool IsTrue()
    {
        Teammate t = TeammateNodeUtils.Of(Self, GameObject);
        return t != null && t.HasEnemyTarget;
    }
}
