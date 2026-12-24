using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Phá khóa OrderDoor (lệnh PickLock): tới trước ổ khóa (phía đang đứng), ngồi phá Teammate.PickLockTime giây
/// (thanh tiến trình UnlockProgressBar nếu có), xong door.Unlock() rồi quay về OrderPos (chỗ stack).
/// Bị ngắt vì giao chiến thì giữ tiến trình, chạy lại thì phá tiếp. Cửa không khóa: chỉ quay về OrderPos.
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Pick Lock", story: "[Self] picks the lock of the ordered door", category: "Teammate", id: "b94bdb5640da40008fa18477158e1361")]
public partial class TeammatePickLockAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float LockStandOff = 0.6f; // đứng cách mặt cửa (m)

    private enum Phase { Approach, Pick, Return }

    private static VRSwat.Doors.UnlockProgressBar s_Bar;

    private Teammate _t;
    private NavMeshAgent _agent;
    private DoorController _door;
    private int _id;
    private Phase _phase;
    private float _deadline;
    private bool _crouched;
    private bool _barShown;
    private NPCWeaponHolder _holder;
    private Transform _handle;
    private float _side;
    private float _blocked;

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
        NPCActionUtils.SetupLocomotion(_t.gameObject, null);
        TeammateFollowPlayerAction.StopAiming(_t);
        _holder = _t.GetComponentInChildren<NPCWeaponHolder>();
        Vector3 local = _door.transform.InverseTransformPoint(_t.OrderPos);
        _side = Mathf.Abs(local.z) > 0.05f ? Mathf.Sign(local.z) : NPCDoorUtils.DoorSide(_door, _t.transform.position);
        _handle = NPCDoorUtils.FindDoorHandle(_door, _side);
        if (_t.PickDoor != _door)
        {
            _t.PickDoor = _door;
            _t.PickProgress = 0f;
        }

        _blocked = 0f;
        if (_door.State != DoorState.Locked) BeginReturn();
        else if (TryGetPickSpot(out Vector3 spot))
        {
            _phase = Phase.Approach;
            NPCActionUtils.MoveTo(_agent, spot, TeammateNodeUtils.TacticalSpeed(_t), 0.1f);
            _deadline = Time.time + TeammateNodeUtils.MoveTimeout;
        }
        else
        {
            Debug.LogWarning($"[{_t.CallSign}] Không tìm được chỗ đứng trên NavMesh trước ổ khóa cửa {_door.name}.", _t);
            _t.ReportDone(_id, false);
            BeginReturn(); // về chỗ stack, không đứng giữa cửa
        }
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.NeedsAttention(_id)) return Status.Failure;

        switch (_phase)
        {
            case Phase.Approach:
                bool here = TeammateNodeUtils.BlockedAtDoor(_t, _agent, _door, _side, LockPos(), WantedSpot, ref _blocked);
                if (!here && (NPCActionUtils.PathFailed(_agent) || Time.time > _deadline))
                {
                    Debug.LogWarning($"[{_t.CallSign}] Không tới được ổ khóa cửa {_door.name}, quay về chỗ stack.", _t);
                    _t.ReportDone(_id, false);
                    BeginReturn();
                    return Status.Running;
                }
                if (!here && !NPCActionUtils.HasArrived(_agent)) return Status.Running;
                NPCActionUtils.Stop(_agent);
                _t.LookAt(LockPos());
                if (_t.Npc != null) _t.Npc.CrouchInPlace();
                _crouched = true;
                if (_t.PickProgress <= 0f) _t.SayPicking();
                _phase = Phase.Pick;
                return Status.Running;

            case Phase.Pick:
                // Người chơi phá / mở khóa trước, hoặc cửa bị phá tung: thôi.
                if (_door.State != DoorState.Locked)
                {
                    StandUp();
                    BeginReturn();
                    return Status.Running;
                }
                NPCActionUtils.Stop(_agent);
                _t.LookAt(LockPos());
                // Tay trái thao tác ở ổ khóa (rung nhẹ như đang xoay dụng cụ).
                if (_holder != null) _holder.ReachLeftHand(LockPos() + _door.transform.right * (Mathf.Sin(Time.time * 9f) * 0.015f));
                _t.PickProgress += Time.deltaTime / Mathf.Max(0.1f, _t.PickLockTime);
                ShowBar(_t.PickProgress);
                if (_t.PickProgress < 1f) return Status.Running;

                _door.Unlock();
                _t.PickProgress = 0f;
                _t.PickDoor = null;
                _t.SayUnlocked();
                StandUp();
                BeginReturn();
                return Status.Running;

            default: // Return
                if (NPCActionUtils.PathFailed(_agent) || Time.time > _deadline || NPCActionUtils.HasArrived(_agent))
                    return Status.Success;
                return Status.Running;
        }
    }

    protected override void OnEnd() => StandUp();

    private void BeginReturn()
    {
        _phase = Phase.Return;
        TeammateNodeUtils.MoveTo(_t, _agent, _t.OrderPos, 0.2f);
        _deadline = Time.time + TeammateNodeUtils.MoveTimeout;
    }

    /// <summary>Điểm trên NavMesh ngay trước ổ khóa, cùng phía cửa với chỗ stack (OrderPos).</summary>
    private bool TryGetPickSpot(out Vector3 spot)
    {
        bool ok = NavMesh.SamplePosition(WantedSpot, out NavMeshHit hit, 1.5f, NavMesh.AllAreas);
        spot = ok ? hit.position : WantedSpot;
        // Người chơi đứng ngay trước ổ khóa: chọn chỗ khác mà tay vẫn với tới.
        if (ok) TeammateNodeUtils.FindDoorWorkSpot(_t, _agent, _door, _side, LockPos(), spot, out spot);
        return ok;
    }

    private Vector3 WantedSpot
    {
        get
        {
            Vector3 p = LockPos() + _door.transform.forward * (_side * LockStandOff);
            p.y = _t.transform.position.y;
            return p;
        }
    }

    /// <summary>
    /// Ổ khóa phía đội: LockPoint nếu đã gán, không thì tay nắm cửa (DoorHandleGrab), không nữa thì ước lượng.
    /// (Trước đây LockPoint trống = gốc cửa dưới sàn, nên đồng đội nhìn xuống đất khi phá khóa.)
    /// </summary>
    private Vector3 LockPos() => _door.LockPoint != _door.transform
        ? _door.LockPoint.position
        : NPCDoorUtils.DoorHandlePoint(_door, _handle, _side);

    private void StandUp()
    {
        if (_holder != null) _holder.ReleaseLeftHand();
        if (_crouched && _t != null && _t.Npc != null) _t.Npc.StandUp();
        _crouched = false;
        if (_barShown && s_Bar != null) s_Bar.Hide();
        _barShown = false;
    }

    private void ShowBar(float progress)
    {
        if (!_t.ShowPickProgress) return;
        if (s_Bar == null) s_Bar = UnityEngine.Object.FindAnyObjectByType<VRSwat.Doors.UnlockProgressBar>();
        if (s_Bar == null) return;
        s_Bar.Show(_door.LockPoint, progress);
        _barShown = true;
    }
}
