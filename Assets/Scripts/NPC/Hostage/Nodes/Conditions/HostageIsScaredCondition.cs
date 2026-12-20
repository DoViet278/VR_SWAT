using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[Condition(name: "Hostage Is Scared", story: "[Self] is scared of [Target]", category: "Hostage", id: "b5d8e2f1a9c64e7d8b3a2c1e0f9d7a03")]
public partial class HostageIsScaredCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;
    [SerializeReference] public BlackboardVariable<GameObject> Target;

    public override bool IsTrue()
    {
        Hostage h = HostageNodeUtils.Of(Self, GameObject);
        return h != null && h.IsScared;
    }
}
