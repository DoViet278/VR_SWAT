using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[Condition(name: "Teammate Order Is Pick Lock", story: "[Self] order is PickLock", category: "Teammate", id: "5b131508683c420394cf519bf4fa8019")]
public partial class TeammateOrderIsPickLockCondition : TeammateOrderIsCondition
{
    protected override TeammateOrder Order => TeammateOrder.PickLock;
}
