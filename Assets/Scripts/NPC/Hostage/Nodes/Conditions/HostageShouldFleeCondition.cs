using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

/// <summary>Nghe súng / nổ (không quá gần) mà chưa thấy cảnh sát: bỏ chạy.</summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Hostage Should Flee", story: "[Self] should flee from gunfire", category: "Hostage", id: "9a2f6c3e8d1b47a5b6e9c2d4f1a8e307")]
public partial class HostageShouldFleeCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    public override bool IsTrue()
    {
        Hostage h = HostageNodeUtils.Of(Self, GameObject);
        return h != null && h.ShouldFlee;
    }
}
