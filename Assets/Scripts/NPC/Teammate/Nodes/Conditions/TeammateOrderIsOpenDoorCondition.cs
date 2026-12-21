using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[Condition(name: "Teammate Order Is Open Door", story: "[Self] order is OpenDoor", category: "Teammate", id: "0df1e09afb9c4888a94575a8b92038fe")]
public partial class TeammateOrderIsOpenDoorCondition : TeammateOrderIsCondition
{
    protected override TeammateOrder Order => TeammateOrder.OpenDoor;
}
