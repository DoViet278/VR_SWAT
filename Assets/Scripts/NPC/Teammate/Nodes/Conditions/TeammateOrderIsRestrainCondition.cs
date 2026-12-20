using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

/// <summary>Order Is Restrain.</summary>
[Serializable, GeneratePropertyBag]
[Condition(name: "Teammate Order Is Restrain", story: "[Self] order is Restrain", category: "Teammate", id: "6d2b8f4a1c9e47b3a5e0d7c2f8b1a914")]
public partial class TeammateOrderIsRestrainCondition : TeammateOrderIsCondition
{
    protected override TeammateOrder Order => TeammateOrder.Restrain;
}
