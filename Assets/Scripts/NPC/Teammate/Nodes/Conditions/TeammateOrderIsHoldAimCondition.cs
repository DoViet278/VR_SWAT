using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[Condition(name: "Teammate Order Is Hold Aim", story: "[Self] order is HoldAim", category: "Teammate", id: "d6c5fc199ec44cf886ba488fc559156c")]
public partial class TeammateOrderIsHoldAimCondition : TeammateOrderIsCondition
{
    protected override TeammateOrder Order => TeammateOrder.HoldAim;
}
