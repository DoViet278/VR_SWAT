using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>Đi theo người chơi: slot sau lưng 1.5 m, A bên trái, B bên phải. Xa hơn RunDistance thì chạy.</summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Follow Player", story: "[Self] follows the player", category: "Teammate", id: "a9cbe1cdcfee4c3eb4384d36fbeea1aa")]
public partial class TeammateFollowPlayerAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float RepathInterval = 0.25f;

    private Teammate _t;
    private NavMeshAgent _agent;
    private int _id;
    private float _nextRepath;
    private Vector3 _slot;
    private bool _aimingAtNoise;

    protected override Status OnStart()
    {
        _t = TeammateNodeUtils.Of(Self, GameObject);
        if (_t == null) return Status.Failure;
        _id = _t.OrderId;
        if (_t.NeedsAttention(_id)) return Status.Failure;
        NPCActionUtils.SetupLocomotion(_t.gameObject, null);
        NPCActionUtils.TryGetAgent(_t.gameObject, out _agent);
        _nextRepath = 0f;
        _aimingAtNoise = false;
        StopAiming(_t);
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.NeedsAttention(_id)) return Status.Failure;
        if (_agent == null && !NPCActionUtils.TryGetAgent(_t.gameObject, out _agent)) return Status.Running;

        if (Time.time >= _nextRepath)
        {
            _nextRepath = Time.time + RepathInterval;
            if (_t.TryGetFollowSlot(out Vector3 slot) && (!_agent.hasPath || Vector3.Distance(slot, _slot) > 0.4f))
            {
                _slot = slot;
                TeammateNodeUtils.MoveTo(_t, _agent, slot, 0.3f, tactical: false);
            }
        }

        // Vừa có súng / nổ / phá cửa: đang đứng thì giơ súng về phía đó, hết chú ý thì hạ xuống.
        bool noise = NPCActionUtils.HasArrived(_agent) && _t.TryGetComponent(out NPCLocomotion loco) && loco.HasAttention;
        if (noise)
        {
            NPCWeaponHolder holder = _t.GetComponentInChildren<NPCWeaponHolder>();
            if (holder != null && holder.HasWeapon && !holder.IsReloading) holder.KeepAiming(TeammateNodeUtils.AttentionOr(_t, default));
        }
        else if (_aimingAtNoise) StopAiming(_t);
        _aimingAtNoise = noise;

        // Tới chỗ: quay mặt theo hướng người chơi đang đi (người đi sau của Cover Me quay ra sau canh hậu).
        Transform head = PlayerRig.Head;
        if (head != null && NPCActionUtils.HasArrived(_agent))
        {
            Vector3 fwd = SquadController.Instance != null ? SquadController.Instance.PlayerHeading : head.forward;
            fwd.y = 0f;
            if (_t.FollowFacesBack) fwd = -fwd;
            _t.LookAt(_t.transform.position + fwd.normalized * 3f + Vector3.up * 1.3f);
        }
        return Status.Running;
    }

    internal static void StopAiming(Teammate t)
    {
        NPCWeaponHolder holder = t.GetComponentInChildren<NPCWeaponHolder>();
        if (holder != null) holder.StopAiming();
    }
}
