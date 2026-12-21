using System;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

/// <summary>
/// TeammateOrderIs...: so OrderType hiện tại. Mỗi loại lệnh là một Condition riêng (Teammate Order Is Follow, Teammate Order Is Move To...)
/// để khi dựng graph không phải chọn giá trị enum cho từng ô.
/// </summary>
[Serializable]
public abstract class TeammateOrderIsCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    protected abstract TeammateOrder Order { get; }

    public override bool IsTrue()
    {
        Teammate t = TeammateNodeUtils.Of(Self, GameObject);
        return t != null && !t.IsDead && t.Order == Order;
    }
}
