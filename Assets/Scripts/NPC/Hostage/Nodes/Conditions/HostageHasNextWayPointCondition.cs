using System;
using System.Collections.Generic;
using Unity.Behavior;
using UnityEngine;
using Unity.Properties;

[Serializable, GeneratePropertyBag]
[Condition(name: "Hostage Has Next WayPoint", story: "[Self] gets next [CurrentWayPoint] from [WayPoints] at [Index]", category: "Hostage", id: "9d4b2e8f6a1c47e3b0d9c8a7e6f5b405")]
public partial class HostageHasNextWayPointCondition : Condition
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;
    [SerializeReference] public BlackboardVariable<GameObject> CurrentWayPoint;
    [SerializeReference] public BlackboardVariable<List<GameObject>> WayPoints;
    [SerializeReference] public BlackboardVariable<int> Index;

    // Chỉ chuyển waypoint một lần mỗi khi bắt đầu đánh giá (kiểm tra lại mỗi frame không bỏ qua waypoint).
    private GameObject _current;

    public override void OnStart()
    {
        Hostage h = HostageNodeUtils.Of(Self, GameObject);
        List<GameObject> wayPoints = NPCConditionUtils.Resolve(WayPoints, h, x => x.WayPoints);
        _current = null;
        if (wayPoints != null && wayPoints.Count > 0)
        {
            int index = Index != null ? Mathf.Abs(Index.Value) % wayPoints.Count : 0;
            _current = wayPoints[index];
            if (Index != null) Index.Value = (index + 1) % wayPoints.Count;
        }
        if (CurrentWayPoint != null) CurrentWayPoint.Value = _current;
        if (h != null) h.CurrentWayPoint = _current;
    }

    public override bool IsTrue() => _current != null;
}
