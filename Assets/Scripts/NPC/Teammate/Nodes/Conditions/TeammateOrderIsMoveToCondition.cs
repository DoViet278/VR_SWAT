using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[Condition(name: "Teammate Order Is Move To", story: "[Self] order is MoveTo", category: "Teammate", id: "137538b8461a4ca29d6e718514a0569b")]
public partial class TeammateOrderIsMoveToCondition : TeammateOrderIsCondition
{
    protected override TeammateOrder Order => TeammateOrder.MoveTo;
}
