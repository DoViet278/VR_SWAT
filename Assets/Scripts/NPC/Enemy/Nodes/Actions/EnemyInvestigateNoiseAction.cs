using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;
using Random = UnityEngine.Random;

/// <summary>
/// Đi xem tiếng động: giật mình quay nhìn về phía tiếng động ReactTime giây, rồi đi bộ cảnh giác tới chỗ nghe thấy, nhìn quanh (quay trái / phải) LookAroundTime giây, rồi đi
/// về chỗ cũ (Home); Enemy có tuyến tuần tra thì đi tiếp tuần tra thay vì về Home. Thấy cảnh sát (IsAlerted) thì Failure để nhánh giao chiến chạy. Nghe tiếng mới hơn thì đổi chỗ.
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Enemy Investigate Noise", story: "[Self] investigates the heard noise", category: "Enemy", id: "5d8a2f7c1b9e4c3d8a6f2e9b7c1d4a85")]
public partial class EnemyInvestigateNoiseAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private enum Phase { React, GoTo, LookAround, Return }

    private const float ReactTime = 0.9f;

    private NPC _npc;
    private EnemyTactics _t;
    private NavMeshAgent _agent;
    private NPCWeaponHolder _holder;
    private Transform _look;
    private Phase _phase;
    private Vector3 _spot;
    private float _noiseTime;
    private float _phaseEnd;
    private float _lookStart;

    protected override Status OnStart()
    {
        _npc = EnemyNodeUtils.NpcOf(Self, GameObject);
        if (_npc == null || !NPCActionUtils.TryGetAgent(_npc.gameObject, out _agent)) return Status.Failure;
        _t = EnemyNodeUtils.TacticsOf(_npc);
        if (!NPCHearing.TryGetNoise(_npc.gameObject, _t.NoiseMemory, out HeardNoise noise)) return Status.Failure;
        _holder = _npc.GetComponentInChildren<NPCWeaponHolder>();
        if (_look == null) _look = new GameObject($"{_npc.name}_InvestigateLook").transform;
        _npc.StandUp();
        _npc.Say(VoiceLine.Investigate); // "What was that?"
        _noiseTime = noise.Time;
        _spot = noise.Position;
        _phase = Phase.React;
        _phaseEnd = Time.time + ReactTime;
        NPCActionUtils.Stop(_agent);
        _look.position = noise.Position;
        NPCActionUtils.SetupLocomotion(_npc.gameObject, _look);
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_npc == null || _npc.IsDead || _npc.IsSurrendered) return Status.Failure;
        if (_npc.IsAlerted) return Status.Failure; // thấy cảnh sát: nhánh giao chiến lo
        if (!_t.MayInvestigate) return Status.Failure; // vừa được giao canh con tin: ở lại
        if (NPCMorale.StateOf(_npc) == MoraleState.Panicked) return Status.Failure; // hoảng: không dám đi xem

        // Tiếng mới hơn (vd. lại có súng nổ): đi tới chỗ mới.
        if (_phase != Phase.React && NPCHearing.TryGetNoise(_npc.gameObject, _t.NoiseMemory, out HeardNoise newer) && newer.Time > _noiseTime + 0.5f)
            BeginGoTo(newer);

        // Đi với súng giơ sẵn (cảnh giác).
        if (_holder != null && _holder.HasWeapon && !_holder.IsReloading) _holder.KeepAiming();

        switch (_phase)
        {
            case Phase.React:
                if (Time.time < _phaseEnd) return Status.Running;
                BeginGoTo(_npc.TryGetComponent(out NPCHearing heard) ? heard.LastNoise : new HeardNoise { Position = _spot, Time = _noiseTime });
                return Status.Running;

            case Phase.GoTo:
                if (NPCActionUtils.PathFailed(_agent) || Time.time > _phaseEnd || NPCActionUtils.HasArrived(_agent))
                {
                    NPCActionUtils.Stop(_agent);
                    _phase = Phase.LookAround;
                    _lookStart = Time.time;
                    _phaseEnd = Time.time + Random.Range(_t.LookAroundTime.x, Mathf.Max(_t.LookAroundTime.x, _t.LookAroundTime.y));
                    NPCActionUtils.SetupLocomotion(_npc.gameObject, _look);
                }
                return Status.Running;

            case Phase.LookAround:
                // Quay nhìn qua lại ±70° quanh hướng tiếng động.
                Vector3 toNoise = EnemyNodeUtils.Flat(_spot - _npc.transform.position);
                if (toNoise.sqrMagnitude < 0.01f) toNoise = _npc.transform.forward;
                float sweep = Mathf.Sin((Time.time - _lookStart) * 1.3f) * 70f;
                _look.position = _npc.transform.position + Quaternion.Euler(0f, sweep, 0f) * toNoise.normalized * 4f + Vector3.up * 1.4f;
                if (Time.time < _phaseEnd) return Status.Running;
                if (_npc.TryGetComponent(out NPCHearing hearing)) hearing.Consume();
                // Có tuyến tuần tra: xem xong thì đi tiếp waypoint dở (nhánh Patrol), không về chỗ đứng ban đầu.
                if (_npc.HasPatrolRoute && !_t.Barricaded) return Status.Success;
                _phase = Phase.Return;
                NPCActionUtils.SetupLocomotion(_npc.gameObject, null);
                NPCActionUtils.MoveTo(_agent, _t.Home, NPCActionUtils.SpeedFor(_npc.gameObject, 1f), 0.3f);
                _phaseEnd = Time.time + _t.InvestigateTimeout;
                return Status.Running;

            default: // Return
                bool done = NPCActionUtils.PathFailed(_agent) || Time.time > _phaseEnd || NPCActionUtils.HasArrived(_agent);
                return done ? Status.Success : Status.Running;
        }
    }

    protected override void OnEnd()
    {
        NPCActionUtils.Stop(_agent);
        if (_npc != null) NPCActionUtils.SetupLocomotion(_npc.gameObject, null);
        if (_holder != null) _holder.StopAiming();
    }

    private void BeginGoTo(HeardNoise noise)
    {
        _noiseTime = noise.Time;
        _spot = NavMesh.SamplePosition(noise.Position, out NavMeshHit hit, 3f, _agent.areaMask) ? hit.position : noise.Position;
        _phase = Phase.GoTo;
        NPCActionUtils.SetupLocomotion(_npc.gameObject, null);
        NPCActionUtils.MoveTo(_agent, _spot, NPCActionUtils.SpeedFor(_npc.gameObject, 1f), 1.2f);
        _phaseEnd = Time.time + _t.InvestigateTimeout;
    }
}
