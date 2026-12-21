using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Cố thủ: đứng (hoặc ngồi) tại chỗ, chĩa súng vào cửa cố thủ (EnemyTactics.BarricadeDoor), không tuần tra. Thấy
/// cảnh sát thì Failure để nhánh giao chiến chạy. Nghe tiếng động cũng không bỏ chỗ (chỉ quay về phía cửa).
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Enemy Barricade", story: "[Self] holds the room and covers the door", category: "Enemy", id: "8e1c4b7a2d9f4e6c9b3a5d8e1f7c2b96")]
public partial class EnemyBarricadeAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private NPC _npc;
    private EnemyTactics _t;
    private NavMeshAgent _agent;
    private NPCWeaponHolder _holder;
    private Transform _look;

    protected override Status OnStart()
    {
        _npc = EnemyNodeUtils.NpcOf(Self, GameObject);
        if (_npc == null) return Status.Failure;
        _t = EnemyNodeUtils.TacticsOf(_npc);
        NPCActionUtils.TryGetAgent(_npc.gameObject, out _agent);
        _holder = _npc.GetComponentInChildren<NPCWeaponHolder>();
        if (_look == null) _look = new GameObject($"{_npc.name}_BarricadeLook").transform;
        NPCActionUtils.Stop(_agent);
        if (_t.BarricadeCrouch) _npc.CrouchInPlace();
        NPCActionUtils.SetupLocomotion(_npc.gameObject, _look);
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_npc == null || _npc.IsDead || _npc.IsSurrendered || _npc.IsAlerted || !_t.Barricaded) return Status.Failure;
        DoorController door = _t.BarricadeDoor();
        Vector3 aim = door != null
            ? door.transform.position + Vector3.up * 1.3f
            : _npc.transform.position + _npc.transform.forward * 4f + Vector3.up * 1.3f;
        // Vừa có súng / nổ ở hướng khác: quay nòng sang nhìn một lúc (thân đã quay theo NPCNoiseAttention).
        if (_npc.TryGetComponent(out NPCLocomotion loco) && loco.HasAttention)
            aim = EnemyNodeUtils.Flat(loco.AttentionPoint) + Vector3.up * (_npc.transform.position.y + 1.3f);
        _look.position = aim;
        NPCActionUtils.Stop(_agent);
        if (_holder != null && _holder.HasWeapon && !_holder.IsReloading) _holder.KeepAiming(aim);
        return Status.Running;
    }

    protected override void OnEnd()
    {
        if (_npc == null) return;
        NPCActionUtils.SetupLocomotion(_npc.gameObject, null);
        if (_t != null && _t.BarricadeCrouch && !_npc.IsDead && !_npc.IsSurrendered) _npc.StandUp();
    }
}
