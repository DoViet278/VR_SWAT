using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

/// <summary>Súng nổ sát bên / nổ gần: ngồi ôm đầu.</summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Hostage Should Cower", story: "[Self] should cower from gunfire", category: "Hostage", id: "d7b3e9a1c6f2485e9a1b4c8d3e7f2a08")]
public partial class HostageShouldCowerCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    public override bool IsTrue()
    {
        Hostage h = HostageNodeUtils.Of(Self, GameObject);
        return h != null && h.ShouldCower;
    }
}
