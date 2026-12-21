using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[Condition(name: "Hostage Should Call For Help", story: "[Self] should call for help", category: "Hostage", id: "e1a7c3b9d5f2486a9c8e7b6d5a4f3c04")]
public partial class HostageShouldCallForHelpCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    public override bool IsTrue()
    {
        Hostage h = HostageNodeUtils.Of(Self, GameObject);
        return h != null && h.ShouldCallForHelp;
    }
}
