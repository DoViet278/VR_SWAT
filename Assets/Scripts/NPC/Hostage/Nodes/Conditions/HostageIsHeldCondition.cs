using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

/// <summary>Đang bị nghi phạm khống chế (EnemyTactics / Hostage.SetHeld).</summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Hostage Is Held", story: "[Self] is held by a suspect", category: "Hostage", id: "4c8e1a7d2b9f46e3a5d0c7b1e8f2a906")]
public partial class HostageIsHeldCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    public override bool IsTrue()
    {
        Hostage h = HostageNodeUtils.Of(Self, GameObject);
        return h != null && !h.IsDead && h.IsHeld;
    }
}
