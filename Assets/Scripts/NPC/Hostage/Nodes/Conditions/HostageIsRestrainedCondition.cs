using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[Condition(name: "Hostage Is Restrained", story: "[Self] is restrained", category: "Hostage", id: "3f9a1c7e5b2d48e6a1c0d9e8f7b6a501")]
public partial class HostageIsRestrainedCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    public override bool IsTrue()
    {
        Hostage h = HostageNodeUtils.Of(Self, GameObject);
        return h != null && !h.IsDead && h.IsRestrained;
    }
}
