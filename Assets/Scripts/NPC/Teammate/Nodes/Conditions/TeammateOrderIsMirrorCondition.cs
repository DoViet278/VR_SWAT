using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

/// <summary>Order Is Mirror.</summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Teammate Order Is Mirror", story: "[Self] order is Mirror", category: "Teammate", id: "b3e7a1d9c4f2486e8b5a2d6c9e1f3a15")]
public partial class TeammateOrderIsMirrorCondition : TeammateOrderIsCondition
{
    protected override TeammateOrder Order => TeammateOrder.Mirror;
}
