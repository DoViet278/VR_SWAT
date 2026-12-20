using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;

/// <summary>
/// Khống chế con tin: bắt con tin gần nhất (Hostage.SetHeld), đứng sát sau lưng con tin (con tin chắn giữa mình và
/// cảnh sát, lệch sang phải một chút để đầu + súng ló ra), nòng súng kề đầu con tin (ngắm theo xương đầu thật, khoảng
/// đứng tự co giãn theo tầm với của súng để đầu nòng dừng ngay sau đầu), hô "Back off or he dies!" mỗi ThreatenInterval
/// giây. Buông (Success) khi morale tụt dưới Aggressive hoặc bị hô đủ ReleaseAfterShouts lần (graph chọn lại).
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Enemy Threaten Hostage", story: "[Self] takes a hostage", category: "Enemy", id: "6a3e8c1f5b2d4a9e8f1c7b3d6e2a9c57")]
public partial class EnemyThreatenHostageAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float DefaultReach = 0.8f; // tầm với của súng (gốc chân -> đầu nòng, phương ngang) khi chưa đo được
    private const float MuzzleGap = 0.1f; // đầu nòng dừng cách đầu con tin
    private const float SideOffset = 0.2f; // lệch sang phải so với hướng tới cảnh sát
    private const float RepathInterval = 0.25f;
    private const float RepositionDistance = 0.3f; // lệch khỏi chỗ đứng quá ngần này mới đi lại

    private NPC _npc;
    private EnemyTactics _t;
    private NavMeshAgent _agent;
    private NPCWeaponHolder _holder;
    private Transform _look;
    private Hostage _hostage;
    private Transform _hostageHead;
    private float _reach = DefaultReach;
    private float _nextThreat;
    private float _nextRepath;

    protected override Status OnStart()
    {
        _npc = EnemyNodeUtils.NpcOf(Self, GameObject);
        if (_npc == null) return Status.Failure;
        _t = EnemyNodeUtils.TacticsOf(_npc);
        _hostage = _t.HeldHostage != null ? _t.HeldHostage : _t.FindHostageToGrab();
        if (_hostage == null || !_t.GrabHostage(_hostage)) return Status.Failure;
        NPCActionUtils.TryGetAgent(_npc.gameObject, out _agent);
        _holder = _npc.GetComponentInChildren<NPCWeaponHolder>();
        Animator ha = _hostage.GetComponentInChildren<Animator>();
        _hostageHead = ha != null && ha.isHuman ? ha.GetBoneTransform(HumanBodyBones.Head) : null;
        _reach = DefaultReach;
        if (_look == null) _look = new GameObject($"{_npc.name}_HostageLook").transform;
        _npc.StandUp();
        NPCActionUtils.SetupLocomotion(_npc.gameObject, _look);
        _nextThreat = 0f;
        _nextRepath = 0f;
        Debug.Log($"[Enemy] {_npc.name}: khống chế con tin {_hostage.name}.", _npc);
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_npc == null || _npc.IsDead || _npc.IsSurrendered) return Status.Failure;
        if (_hostage == null || !_hostage.IsHeld || _hostage.HeldBy != _npc) return Status.Failure;
        if (_t.ShouldReleaseHostage || NPCMorale.StateOf(_npc) != MoraleState.Aggressive) return Status.Success; // buông

        Vector3 head = _hostageHead != null ? _hostageHead.position : NPCConditionUtils.EyeOf(_hostage.gameObject);
        Transform muzzle = _holder != null && _holder.HasWeapon && _holder.Weapon != null ? _holder.Weapon.Muzzle : null;

        // Tầm với của súng (gốc chân -> đầu nòng, phương ngang) đo lúc đang ngắm: đứng cách đầu con tin đúng tầm với + MuzzleGap
        // thì đầu nòng dừng ngay sau đầu (không xa, không chọc xuyên đầu).
        // Chỉ đo khi đã đứng yên ngắm ổn định (đang đi thì thân quay theo hướng đi, số đo sai).
        bool still = _agent == null || _agent.velocity.sqrMagnitude < 0.01f;
        if (muzzle != null && still && _holder.IsAiming && _holder.AimCorrectionWeight > 0.99f && _holder.AimError < 10f)
        {
            float reach = EnemyNodeUtils.Flat(muzzle.position - _npc.transform.position).magnitude;
            _reach = Mathf.Lerp(_reach, Mathf.Clamp(reach, 0.4f, 1.3f), 0.2f);
        }

        // Đứng sau con tin (con tin chắn giữa mình và cảnh sát), lệch sang phải một chút cho đầu + súng ló ra.
        Vector3 threat = _npc.ThreatPosition;
        Vector3 away = EnemyNodeUtils.Flat(head - threat);
        away = away.sqrMagnitude > 0.01f ? away.normalized : -EnemyNodeUtils.Flat(_hostage.transform.forward).normalized;
        Vector3 right = Vector3.Cross(Vector3.up, -away); // bên phải của mình khi quay mặt về phía cảnh sát
        Vector3 headFeet = new Vector3(head.x, _hostage.transform.position.y, head.z);
        Vector3 behind = headFeet + away * (_reach + MuzzleGap) + right * SideOffset;
        if (_agent != null && Time.time >= _nextRepath)
        {
            _nextRepath = Time.time + RepathInterval;
            // Vùng trễ: lệch quá RepositionDistance mới đi, đi thì tới sát chỗ rồi đứng hẳn. Đứng yên NPCLocomotion mới quay
            // mặt về _look (đầu con tin); cứ nhích liên tục thì thân quay theo hướng đi, súng không chĩa được vào đầu.
            float off = Vector3.Distance(EnemyNodeUtils.Flat(_npc.transform.position), EnemyNodeUtils.Flat(behind));
            bool moving = _agent.hasPath && !_agent.isStopped && _agent.remainingDistance > 0.06f;
            if ((off > RepositionDistance || (moving && off > 0.06f))
                && NavMesh.SamplePosition(behind, out NavMeshHit hit, 0.6f, _agent.areaMask))
                NPCActionUtils.MoveTo(_agent, hit.position, NPCActionUtils.SpeedFor(_npc.gameObject, 0.5f), 0.05f);
            else NPCActionUtils.Stop(_agent);
        }

        _look.position = head;
        if (_holder != null && _holder.HasWeapon && !_holder.IsReloading) _holder.KeepAimingAtHead(head, _hostage.transform); // nòng kề đầu con tin

        if (Time.time >= _nextThreat)
        {
            _nextThreat = Time.time + _t.ThreatenInterval;
            _npc.Say(VoiceLine.Threaten); // "Back off or he dies!"
        }
        return Status.Running;
    }

    protected override void OnEnd()
    {
        if (_t != null) _t.ReleaseHostage();
        NPCActionUtils.Stop(_agent);
        if (_npc != null) NPCActionUtils.SetupLocomotion(_npc.gameObject, null);
        if (_npc != null && _hostage != null) Debug.Log($"[Enemy] {_npc.name}: buông con tin {_hostage.name}.", _npc);
    }
}
