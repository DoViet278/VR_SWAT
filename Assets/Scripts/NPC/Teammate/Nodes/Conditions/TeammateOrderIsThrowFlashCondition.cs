using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[Condition(name: "Teammate Order Is Throw Flash", story: "[Self] order is ThrowFlash", category: "Teammate", id: "2686b46932de45cd9f0a7b4fdcd7bfb7")]
public partial class TeammateOrderIsThrowFlashCondition : TeammateOrderIsCondition
{
    protected override TeammateOrder Order => TeammateOrder.ThrowFlash;
}
