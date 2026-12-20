using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[Condition(name: "Hostage Should Surrender", story: "[Self] is ordered to surrender", category: "Hostage", id: "7c2e9b4a1d6f43b8a5e0c3d2b1f9e802")]
public partial class HostageShouldSurrenderCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    public override bool IsTrue()
    {
        Hostage h = HostageNodeUtils.Of(Self, GameObject);
        return h != null && !h.IsDead && (h.IsSurrendered || h.ComplyOrdered);
    }
}
