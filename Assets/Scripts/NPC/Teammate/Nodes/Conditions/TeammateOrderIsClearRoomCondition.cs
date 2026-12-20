using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[Condition(name: "Teammate Order Is Clear Room", story: "[Self] order is ClearRoom", category: "Teammate", id: "e8d24b6f0a7c4c91b35f6a2d9c1e7b40")]
public partial class TeammateOrderIsClearRoomCondition : TeammateOrderIsCondition
{
    protected override TeammateOrder Order => TeammateOrder.ClearRoom;
}
