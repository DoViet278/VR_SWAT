using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

/// <summary>Squad giao canh một nghi phạm đã đầu hàng, chưa bị còng.</summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Teammate Has Guard Target", story: "[Self] has a suspect to guard", category: "Teammate", id: "4cac418350194cae822b414d7cdd4624")]
public partial class TeammateHasGuardTargetCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    public override bool IsTrue()
    {
        Teammate t = TeammateNodeUtils.Of(Self, GameObject);
        return t != null && t.HasGuardTarget;
    }
}
