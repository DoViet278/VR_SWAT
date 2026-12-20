using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>Đứng cách nghi phạm đã đầu hàng 2-3 m, chĩa súng vào nó tới khi bị còng / chết. Có địch khác thì nhường Engage.</summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Guard Suspect", story: "[Self] guards the surrendered suspect", category: "Teammate", id: "9e010454986847578470f9df18890e13")]
public partial class TeammateGuardSuspectAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float RepathInterval = 0.5f;
    private const float BlockedRepositionDelay = 1.2f; // đường bắn bị che lâu chừng này thì đổi chỗ đứng

    private NPCWeaponHolder _holder;
    private float _blockedSince = -1f;

    private Teammate _t;
    private NavMeshAgent _agent;
    private float _nextRepath;
    private bool _moving;

    protected override Status OnStart()
    {
        _t = TeammateNodeUtils.Of(Self, GameObject);
        if (_t == null || !_t.HasGuardTarget) return Status.Failure;
        NPCActionUtils.TryGetAgent(_t.gameObject, out _agent);
        NPCActionUtils.SetupLocomotion(_t.gameObject, null);
        _nextRepath = 0f;
        _moving = false;
        _holder = _t.GetComponentInChildren<NPCWeaponHolder>();
        _blockedSince = -1f;
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.IsDead || _t.HasEnemyTarget) return Status.Failure;
        if (!_t.HasGuardTarget) return Status.Success;

        // Nghi phạm khuất sau tường / đồ vật / người (nòng đang chĩa góc khuất hoặc hạ xuống) lâu: đổi sang chỗ đứng
        // nhìn thẳng được vào nó.
        bool blocked = !_moving && _holder != null && _holder.IsAiming && _holder.IsLineOfFireBlocked;
        if (!blocked) _blockedSince = -1f;
        else if (_blockedSince < 0f) _blockedSince = Time.time;
        if (blocked && _agent != null && Time.time - _blockedSince > BlockedRepositionDelay && Time.time >= _nextRepath)
        {
            _nextRepath = Time.time + 1.5f;
            if (TeammateNodeUtils.FindClearAimSpot(_t, _agent, _t.GuardTarget, _t.GuardDistance, out Vector3 clear))
            {
                NPCActionUtils.MoveTo(_agent, clear, NPCActionUtils.SpeedFor(_t.gameObject, 1f), 0.2f);
                _moving = true;
                _blockedSince = -1f;
            }
        }

        GameObject suspect = _t.GuardTarget;
        Vector3 self = _t.transform.position;
        Vector3 pos = suspect.transform.position;
        Vector3 flat = self - pos;
        flat.y = 0f;
        float dist = flat.magnitude;
        Vector2 range = _t.GuardDistance;

        if (_agent != null && Time.time >= _nextRepath && (dist < range.x || dist > range.y))
        {
            _nextRepath = Time.time + RepathInterval;
            Vector3 dir = dist > 0.01f ? flat / dist : -suspect.transform.forward;
            Vector3 wanted = pos + dir * ((range.x + range.y) * 0.5f);
            if (NavMesh.SamplePosition(wanted, out NavMeshHit hit, 1f, _agent.areaMask))
            {
                NPCActionUtils.MoveTo(_agent, hit.position, NPCActionUtils.SpeedFor(_t.gameObject, 1f), 0.2f);
                _moving = true;
            }
        }

        if (_moving && _agent != null && !NPCActionUtils.HasArrived(_agent))
        {
            _t.LookAt(NPCConditionUtils.CenterOf(suspect));
            return Status.Running;
        }
        _moving = false;
        TeammateNodeUtils.HoldAim(_t, _agent, suspect);
        return Status.Running;
    }

    protected override void OnEnd()
    {
        if (_t != null) _t.ClearLook();
    }
}
