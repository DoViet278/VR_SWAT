using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Soi gương dưới cửa (lệnh Mirror, OrderDoor = cửa, OrderPos = chỗ stack):
/// 1. Approach: đi bộ tới chân cửa (giữa ô cửa, phía đội, cách mặt cửa ~0.55 m).
/// 2. Peek: quỳ xuống, hạ súng, tay trái (IK) đưa gương xuống khe dưới cửa, giữ Teammate.MirrorTime giây.
/// 3. Báo (SquadController.ReportMirror): "I see suspects." / "Civilians inside." / "Looks clear.", lưu LastMirror.
/// 4. Return: về chỗ stack.
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Mirror Under Door", story: "[Self] mirrors under the ordered door", category: "Teammate", id: "f7c1b5e3a9d24c68b0e4a2f6d8c3b517")]
public partial class TeammateMirrorUnderDoorAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float StandOff = 0.55f;

    private enum Phase { Approach, Peek, Return }

    private Teammate _t;
    private NavMeshAgent _agent;
    private NPCWeaponHolder _holder;
    private DoorController _door;
    private int _id;
    private Phase _phase;
    private float _phaseEnd;
    private Vector3 _doorPoint;
    private float _side;
    private bool _crouched;

    protected override Status OnStart()
    {
        _t = TeammateNodeUtils.Of(Self, GameObject);
        if (_t == null) return Status.Failure;
        _id = _t.OrderId;
        if (_t.NeedsAttention(_id)) return Status.Failure;
        if (_t.IsOrderFinished) return Status.Success;

        _door = _t.OrderDoor;
        if (_door == null || !NPCActionUtils.TryGetAgent(_t.gameObject, out _agent))
        {
            _t.ReportDone(_id, false);
            return Status.Success;
        }
        _holder = _t.GetComponentInChildren<NPCWeaponHolder>();
        NPCActionUtils.SetupLocomotion(_t.gameObject, null);
        TeammateFollowPlayerAction.StopAiming(_t);
        _crouched = false;

        // Giữa ô cửa (chiếu trung điểm 2 chỗ stack lên mặt cửa) và phía đội.
        Transform d = _door.transform;
        Vector3 team = _door.stackLeft != null && _door.stackRight != null
            ? (_door.stackLeft.position + _door.stackRight.position) * 0.5f
            : _t.OrderPos;
        _side = NPCDoorUtils.DoorSide(_door, team);
        Vector3 local = d.InverseTransformPoint(team);
        local.z = 0f;
        _doorPoint = d.TransformPoint(local);

        Vector3 wanted = _doorPoint + d.forward * (_side * StandOff);
        Vector3 spot = NavMesh.SamplePosition(wanted, out NavMeshHit hit, 1f, _agent.areaMask) ? hit.position : _t.transform.position;
        _phase = Phase.Approach;
        NPCActionUtils.MoveTo(_agent, spot, TeammateNodeUtils.TacticalSpeed(_t), 0.1f);
        _phaseEnd = Time.time + TeammateNodeUtils.MoveTimeout;
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.NeedsAttention(_id)) return Status.Failure;

        switch (_phase)
        {
            case Phase.Approach:
                bool timedOut = NPCActionUtils.PathFailed(_agent) || Time.time > _phaseEnd;
                if (!timedOut && !NPCActionUtils.HasArrived(_agent)) return Status.Running;
                if (timedOut) Debug.LogWarning($"[{_t.CallSign}] Không tới sát chân cửa {_door.name}, soi từ chỗ đang đứng.", _t);
                NPCActionUtils.Stop(_agent);
                if (_t.Npc != null)
                {
                    _t.Npc.CrouchInPlace();
                    _crouched = true;
                }
                _phase = Phase.Peek;
                _phaseEnd = Time.time + Mathf.Max(0.5f, _t.MirrorTime);
                return Status.Running;

            case Phase.Peek:
                NPCActionUtils.Stop(_agent);
                // Gương sát sàn, lùa vào khe dưới cửa.
                Vector3 gap = new Vector3(_doorPoint.x, _t.transform.position.y + 0.06f, _doorPoint.z) + _door.transform.forward * (_side * 0.08f);
                _t.LookAt(gap);
                if (_holder != null) _holder.ReachLeftHand(gap);
                if (Time.time < _phaseEnd) return Status.Running;
                SquadController squad = SquadController.Instance != null ? SquadController.Instance : SquadController.GetOrCreate();
                squad.ReportMirror(_t, _door);
                StandUp();
                _phase = Phase.Return;
                TeammateNodeUtils.MoveTo(_t, _agent, _t.OrderPos, 0.2f);
                _phaseEnd = Time.time + TeammateNodeUtils.MoveTimeout;
                return Status.Running;

            default: // Return
                bool arrived = NPCActionUtils.PathFailed(_agent) || Time.time > _phaseEnd || NPCActionUtils.HasArrived(_agent);
                return arrived ? Status.Success : Status.Running;
        }
    }

    protected override void OnEnd() => StandUp();

    private void StandUp()
    {
        if (_holder != null) _holder.ReleaseLeftHand();
        if (_crouched && _t != null && _t.Npc != null) _t.Npc.StandUp();
        _crouched = false;
    }
}
