using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[Condition(name: "Teammate Order Is Follow", story: "[Self] order is Follow", category: "Teammate", id: "636170106e2e415c8855fbfd90abb078")]
public partial class TeammateOrderIsFollowCondition : TeammateOrderIsCondition
{
    protected override TeammateOrder Order => TeammateOrder.Follow;
}
