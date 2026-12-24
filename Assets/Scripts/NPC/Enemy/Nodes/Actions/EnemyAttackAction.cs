using System;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;
using Random = UnityEngine.Random;

/// <summary>
/// Bắn một loạt vào Target rồi trả Success để graph đánh giá lại.
/// - Đang nấp: ngồi chờ tới EnemyCover.ReadyTime, đứng dậy (chờ StandUpTime), bắn random 2-4 phát,
///   ngồi xuống lại và nấp random 3-5 giây rồi mới đứng dậy bắn tiếp (chỉnh ở NPCStats > Cover combat).
/// - Ngoài trống: đứng lại, quay mặt về Target rồi bắn. Bị chắn tầm nhìn thì tiến lại gần (cần NavMesh).
/// Sát thương gửi qua Damage.Apply (DamageInfo: đạn, vùng trúng theo thống kê) tới NPC / con tin / SwatPlayerHealth;
/// object khác nhận SendMessage("TakeDamage", float) như cũ.
/// Có NPCWeaponHolder: bắn bằng súng thật (đạn, chớp lửa, tiếng súng). Hết đạn thì thay đạn ngay
/// (đang nấp thì ngồi xuống thay rồi mới đứng dậy bắn tiếp). Ngồi nấp mà băng còn ít đạn thì thay sớm.
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Enemy Attack", story: "Attack [Target] within [AttackRange]", category: "Enemy", id: "0e21bc41473634158931fd058b5dc48c")]
public partial class EnemyAttackAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Target;
    [Tooltip("Nên nối cùng biến với AttackRange của EnemyCanAttack.")]
    [SerializeReference] public BlackboardVariable<float> AttackRange = new(10f);
    [SerializeReference] public BlackboardVariable<float> Damage = new(10f);
    [SerializeReference] public BlackboardVariable<float> FireInterval = new(0.3f);
    [SerializeReference] public BlackboardVariable<int> ShotsPerBurst = new(5);
    [Tooltip("Xác suất trúng mỗi phát (0-1).")]
    [SerializeReference] public BlackboardVariable<float> Accuracy = new(0.6f);

    private const float AimTolerance = 15f;
    private static readonly int FireHash = Animator.StringToHash("Fire");

    private NavMeshAgent _agent;
    private Animator _animator;
    private NPC _npc;
    private NPCWeaponHolder _holder;
    private EnemyCover _cover;
    private int _shots;
    private int _burst;
    private float _nextFire;
    private bool _fromCover;
    private bool _hidden;
    private float _fireBlockedSince = -1f; // đường bắn (từ súng) bị chắn dù mắt thấy mục tiêu
    private float _repositionUntil;
    private const float StuckTime = 2.5f;   // thấy mục tiêu, đã chĩa súng mà ngần này giây không bắn nổi (nòng vướng tường / đồ)
    private float _tryingSince = -1f;
    private const float GunRoom = 0.9f;  // khoảng trống trước ngực để giơ súng (m)
    private const float TooClose = 2.5f;  // sát hơn ngần này (m) thì đổi chỗ bằng cách lùi / lách, không tiến thêm
    private const float RepositionTime = 3.5f; // gồm cả lúc xoay người tại chỗ trước khi bước
    private const float StepBackRetry = 0.5f;  // đang bị áp sát mà chưa có chỗ lùi: tìm lại sau ngần này giây
    private const float StepBackMargin = 0.2f; // chỗ lùi phải xa hơn MinEngageDistance ngần này (m)
    private static readonly float[] s_StepBackDistances = { 1.5f, 1f, 0.7f };
    private float _nextStepBack;
    private Vector3? _stepAway;
    private bool _facingTarget;
    private const float RepathInterval = 0.25f;
    private const float RepathAnyway = 1.5f; // đích đứng yên thì lâu lâu mới tính lại đường
    private float _nextRepath;
    private float _lastRepath;
    private Vector3 _goal;

    // Vừa ló ra thấy mục tiêu thì đi thêm một nhịp rồi mới đứng lại: dừng ngay ở mép thì xoay người ngắm là lại khuất.
    private const float SeenBeforeStop = 0.35f;
    private const float SeenBeforeStopAgain = 1f; // lần trước dừng xong mất dấu liền
    private bool _approaching;
    private float _seenSince = -1f;
    private float _settledAt = -1f;
    private float _seenNeeded = SeenBeforeStop;
    private float _standAt;

    protected override Status OnStart()
    {
        _npc = NPCConditionUtils.StatsOf(GameObject);
        GameObject target = NPCConditionUtils.ResolveTarget(Target, _npc);
        if (target == null)
            return Status.Failure;

        // Agent là tùy chọn: không có NavMesh thì NPC vẫn đứng bắn tại chỗ.
        NPCActionUtils.TryGetAgent(GameObject, out _agent);
        _animator = GameObject.GetComponentInChildren<Animator>();
        _holder = GameObject.GetComponentInChildren<NPCWeaponHolder>();
        if (_holder != null && !_holder.HasWeapon) _holder = null;
        NPCActionUtils.SetupLocomotion(GameObject, target.transform);
        _facingTarget = true;
        NPCActionUtils.Stop(_agent);
        _shots = 0;
        _nextRepath = 0f;
        _goal = Vector3.positiveInfinity;
        _approaching = false;
        _seenSince = _settledAt = -1f;
        _seenNeeded = SeenBeforeStop;
        _tryingSince = -1f;
        _stepAway = null;
        _nextFire = Time.time + FireInterval.Value;

        _cover = EnemyCover.Of(_npc);
        _fromCover = _cover != null && _cover.IsInCover;
        _hidden = _fromCover;
        _burst = _fromCover ? _cover.RollShots() : ShotsPerBurst.Value;
        if (_fromCover)
        {
            _npc.SetCrouch(true); // đã ngồi thì không đổi gì, anim Crouch không phát lại
            _standAt = Mathf.Max(Time.time, _cover.ReadyTime);
        }
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        GameObject target = NPCConditionUtils.ResolveTarget(Target, _npc);
        if (target == null)
            return Status.Failure;

        // Đang bắn từ chỗ nấp mà chỗ nấp không còn dùng được (Target vòng ra sau...): để graph chọn lại.
        if (_fromCover && !_cover.IsInCover)
            return Status.Success;

        // Target ra ngoài tầm bắn: kết thúc để graph chọn Chase (rời chỗ nấp, đuổi theo).
        if (!TargetInRange(target))
            return Status.Success;

        // Đang thay đạn: chờ anim reload xong (đang nấp thì vẫn ngồi).
        if (_holder != null)
        {
            // Hết sạch đạn (không còn băng dự phòng): thôi bắn để graph chọn ném bom / núp.
            if (_holder.IsOutOfAmmo) return Status.Success;
            if (_holder.IsReloading || _holder.IsThrowing) return Status.Running;
            if (_holder.NeedsReload)
            {
                StartReload(false);
                return Status.Running;
            }
        }

        if (_hidden)
        {
            if (_holder != null) _holder.StopAiming();
            if (Time.time < _standAt) return Status.Running;
            _hidden = false;
            _npc.SetCrouch(false);
            _nextFire = Mathf.Max(_nextFire, Time.time + _cover.StandUpTime);
            return Status.Running;
        }

        // Mắt thấy nhưng đường bắn từ súng bị chắn (thấp hơn mắt: mép bàn / tủ; người đứng giữa: con tin, đồng bọn...)
        // lâu: cũng đi lại gần một lúc để có đường bắn, không đứng chờ / không bắn vào vật chắn.
        bool fireBlocked = _holder != null && _holder.IsAiming && _holder.IsLineOfFireBlocked;
        if (!fireBlocked) _fireBlockedSince = -1f;
        else if (_fireBlockedSince < 0f) _fireBlockedSince = Time.time;
        if (fireBlocked && Time.time - _fireBlockedSince > 0.6f)
        {
            _fireBlockedSince = -1f;
            Reposition(target);
        }
        if (_stepAway.HasValue && NPCConditionUtils.IsWithin(GameObject.transform.position, _stepAway.Value, 0.3f)) _repositionUntil = 0f; // tới chỗ mới
        if (Time.time >= _repositionUntil) _stepAway = null;

        // Mục tiêu sát hơn tầm giơ súng: lùi / lách ra ngay. Hết chỗ lùi thì đứng lại đó, không đi bộ tiếp về phía nó.
        if (!_fromCover && FlatDistance(GameObject.transform.position, BodyOf(target)) < NPCWeaponHolder.MinEngageDistance)
        {
            if (!_stepAway.HasValue && Time.time >= _nextStepBack)
            {
                _stepAway = FindStepAway(target);
                if (_stepAway.HasValue) _repositionUntil = Time.time + RepositionTime;
                _nextStepBack = Time.time + (_stepAway.HasValue ? RepositionTime : StepBackRetry);
            }
            if (!_stepAway.HasValue) _repositionUntil = 0f;
        }

        // Bị chắn: đi bộ lại gần cho tới khi thấy mục tiêu (rời chỗ nấp nếu đang nấp).
        if (!CanStandHere(target) || Time.time < _repositionUntil)
        {
            _tryingSince = -1f; // tới chỗ mới rồi mới tính lại từ đầu là có kẹt không
            // Mất dấu quá lâu (hết AlertMemory): thôi giao chiến, không mò tiếp tới chỗ mục tiêu.
            if (_npc != null && !_npc.IsAlerted) return Status.Failure;
            if (_holder != null) _holder.StopAiming(); // đi bộ thì hạ súng, không giữ tư thế ngắm
            if (!NPCActionUtils.TryGetAgent(GameObject, out _agent)) return Status.Success;
            if (_fromCover) { _npc.StandUp(); _fromCover = false; }
            FaceTarget(null); // đi thì nhìn theo hướng đi: khựng một nhịp chờ đường mà quay về phía địch thì đi giật cục
            // Đang đi hỗ trợ đồng bọn: chạy tới, sắp tới nơi mới đi bộ. Bình thường thì đi bộ cảnh giác.
            bool hurry = _npc != null && EnemyNodeUtils.TacticsOf(_npc).IsSupporting && (_agent.pathPending || !_agent.hasPath || _agent.remainingDistance > 3f);
            float speed = NPCActionUtils.SpeedFor(GameObject, hurry ? 2f : 1f);
            // Tới chỗ thấy mục tiêu lần cuối (không thấy thì không biết nó đã đi đâu). Chỉ tính lại đường khi đích đổi: đường dài
            // tính vài frame mới xong, đặt lại liên tục thì chờ đường mãi không đi được.
            Vector3 goal = _stepAway ?? (_npc != null ? _npc.ThreatPosition : target.transform.position);
            bool needPath = (goal - _goal).sqrMagnitude > 0.25f || !_agent.hasPath || Time.time - _lastRepath > RepathAnyway;
            if (Time.time >= _nextRepath && !_agent.pathPending && needPath)
            {
                _nextRepath = Time.time + RepathInterval;
                _lastRepath = Time.time;
                _goal = goal;
                if (!NPCActionUtils.MoveTo(_agent, goal, speed, 0f)) return Status.Failure;
            }
            _agent.speed = speed;
            return NPCActionUtils.PathFailed(_agent) ? Status.Failure : Status.Running;
        }

        NPCActionUtils.Stop(_agent);
        FaceTarget(target);

        // Đứng yên, thấy mục tiêu: giơ súng ngắm và giữ nguyên giữa các phát bắn,
        // để mỗi phát chỉ có độ giật gốc của anim sFire_M4A1auto (không bị kéo lên/hạ xuống mỗi phát).
        if (_holder != null) _holder.KeepAiming(target);

        // Chờ NPCLocomotion quay mặt về mục tiêu rồi mới bắn.
        if (NPCConditionUtils.HorizontalAngleTo(GameObject, target.transform.position) > AimTolerance || Time.time < _nextFire)
            return Status.Running;

        // Đứng đây mãi không bắn được: nhích lại gần một đoạn cho thoát chỗ vướng (nấp thì thôi, nhô lên lần sau).
        if (_tryingSince < 0f) _tryingSince = Time.time;
        if (!_fromCover && Time.time - _tryingSince > StuckTime)
        {
            _tryingSince = -1f;
            Reposition(target);
            return Status.Running;
        }

        // Súng còn đang giơ lên / nòng chưa chĩa vào mục tiêu: chờ, không bắn phát lệch.
        if (_holder != null && _holder.HasWeapon && !_holder.IsReloading && !_holder.IsAimSettledOn(target)) return Status.Running;

        if (!Fire(target))
            return Status.Running;
        _shots++;
        _tryingSince = -1f;

        // Vừa bắn hết băng: thay đạn ngay, xong mới bắn tiếp phần còn lại của loạt.
        if (_holder != null && _holder.NeedsReload)
            StartReload(false);
        return _shots >= _burst ? Status.Success : Status.Running;
    }

    private void FaceTarget(GameObject target)
    {
        if (_facingTarget == (target != null)) return;
        _facingTarget = target != null;
        NPCActionUtils.SetupLocomotion(GameObject, target != null ? target.transform : null);
    }

    /// <summary>Đứng đây không bắn được: đổi chỗ (đang sát địch thì lùi / lách, còn xa thì tiến lại).</summary>
    private void Reposition(GameObject target)
    {
        _stepAway = FindStepAway(target);
        _repositionUntil = Time.time + (_stepAway.HasValue ? RepositionTime : RepositionTime * 0.5f);
    }

    /// <summary>Thấy mục tiêu từ chỗ này, và nếu đang đi tới thì đã thấy liên tục đủ lâu để đứng lại bắn.</summary>
    private bool CanStandHere(GameObject target)
    {
        if (!NPCConditionUtils.HasLineOfSight(GameObject, target))
        {
            if (_settledAt > 0f) _seenNeeded = Time.time - _settledAt < 2f ? SeenBeforeStopAgain : SeenBeforeStop;
            _approaching = true;
            _seenSince = _settledAt = -1f;
            return false;
        }
        if (_seenSince < 0f) _seenSince = Time.time;
        if (_approaching && Time.time - _seenSince < _seenNeeded) return false;
        _approaching = false;
        if (_settledAt < 0f) _settledAt = Time.time;
        return true;
    }

    private static float FlatDistance(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

    /// <summary>Chỗ thân mục tiêu đang đứng: người chơi VR bước trong phòng thật thì gốc rig đứng yên, lấy theo đầu.</summary>
    private static Vector3 BodyOf(GameObject target) =>
        PlayerRig.Head != null && SwatPlayerHealth.Of(target) != null ? PlayerRig.Head.position : target.transform.position;

    /// <summary>
    /// Đứng quá sát mục tiêu: chỗ lùi / lách sang bên vẫn thấy mục tiêu, đủ xa để giơ súng, không có ai đứng. Ưu tiên lùi xa, chật
    /// thì lùi ngắn hơn. Còn xa mục tiêu hoặc không có chỗ thì null.
    /// </summary>
    private Vector3? FindStepAway(GameObject target)
    {
        Vector3 self = GameObject.transform.position, body = BodyOf(target), away = self - body;
        away.y = 0f;
        if (away.magnitude > TooClose || !NPCActionUtils.TryGetAgent(GameObject, out NavMeshAgent agent)) return null;
        away = away.sqrMagnitude > 0.01f ? away.normalized : -GameObject.transform.forward;
        NPCLocomotion loco = GameObject.GetComponent<NPCLocomotion>();
        foreach (float distance in s_StepBackDistances)
        foreach (float yaw in new[] { 0f, 45f, -45f, 90f, -90f })
        {
            Vector3 p = self + Quaternion.Euler(0f, yaw, 0f) * away * distance;
            if (!NavMesh.SamplePosition(p, out NavMeshHit hit, 0.3f, agent.areaMask) || NavMesh.Raycast(self, hit.position, out _, agent.areaMask)) continue;
            if (FlatDistance(hit.position, body) < NPCWeaponHolder.MinEngageDistance + StepBackMargin) continue;
            if (loco != null && !NPCBodies.IsSpotFree(loco, hit.position)) continue;
            if (!NPCConditionUtils.HasLineOfSight(hit.position + Vector3.up * NPCConditionUtils.EyeHeight, GameObject, target)) continue;
            // Chỗ giơ súng: trước ngực phải trống, không thì tới nơi nòng lại vướng.
            Vector3 chest = hit.position + Vector3.up * 1.35f, aim = NPCConditionUtils.CenterOf(target) - chest;
            if (!Physics.SphereCast(chest, 0.1f, aim, out RaycastHit wall, GunRoom, NPCHitboxes.SolidLayers, QueryTriggerInteraction.Ignore)
                || wall.transform.IsChildOf(GameObject.transform) || wall.transform.IsChildOf(target.transform)) return hit.position;
        }
        return null;
    }

    /// <summary>Đang nấp thì ngồi xuống thay đạn, thay xong đứng dậy (StandUpTime) rồi bắn tiếp.</summary>
    private void StartReload(bool tactical)
    {
        if (_fromCover && _cover.IsInCover)
        {
            _npc.SetCrouch(true);
            _hidden = true;
            _standAt = Time.time;
        }
        _holder.Reload(tactical);
    }

    protected override void OnEnd()
    {
        // Còn ở chỗ nấp: ngồi xuống lại (anim Crouch chạy 1 lần) và nấp random 3-5s trước lần bắn sau.
        // Chưa kịp đứng dậy (_hidden) thì giữ nguyên hẹn giờ cũ.
        // Target đã ra ngoài tầm thì không ngồi xuống nữa: Chase sẽ chạy ra đuổi ngay.
        GameObject target = NPCConditionUtils.ResolveTarget(Target, _npc);
        if (_cover != null && _cover.IsInCover && target != null && TargetInRange(target))
        {
            _npc.SetCrouch(true);
            if (_holder != null) _holder.StopAiming(); // ngồi nấp: hạ súng
            if (!_hidden) _cover.ReadyTime = Time.time + _cover.RollHideTime();
            // Ngồi nấp mà băng còn ít đạn: tranh thủ thay đạn (cất băng cũ, không thả xuống đất).
            if (_holder != null && _holder.WantsTacticalReload) _holder.Reload(true);
        }
        else
        {
            NPCActionUtils.SetupLocomotion(GameObject, null);
            // Target ra ngoài tầm / mất mục tiêu: sắp di chuyển nên hạ súng ngay.
            if (_holder != null && (target == null || !TargetInRange(target))) _holder.StopAiming();
        }
        NPCActionUtils.Stop(_agent);
    }

    private bool TargetInRange(GameObject target)
    {
        float range = NPCConditionUtils.Resolve(AttackRange, _npc, n => n.AttackRange);
        if (_fromCover) range += EnemyCanAttackCondition.CoverRangeMarginFor(_npc);
        return NPCConditionUtils.IsWithin(GameObject.transform.position, target.transform.position, range);
    }

    private bool Fire(GameObject target)
    {
        // Morale thấp: tay run, bắn kém chính xác hơn (NPCMorale.AccuracyScale).
        float accuracy = Accuracy.Value * NPCMorale.AccuracyScaleOf(_npc);
        bool hit = Random.value <= accuracy;

        float damage = NPCConditionUtils.Resolve(Damage, _npc, n => n.Damage);

        // Có súng: anim Fire + chớp lửa + tiếng súng + vỏ đạn + viên đạn thật (NPCBullet) trong cùng một frame.
        // Sát thương do viên đạn gây ra khi trúng thật (có thể bị vật cản chặn). Hết đạn / đang reload thì không bắn.
        if (_holder != null)
        {
            NPCMorale morale = NPCMorale.Of(_npc);
            var payload = new BulletPayload
            {
                Damage = damage,
                Accuracy = accuracy,
                Shooter = GameObject,
                OnHitPerson = victim =>
                {
                    if (morale != null && (SwatPlayerHealth.Of(victim) != null || victim.GetComponentInParent<Teammate>() != null))
                        morale.OnHitPlayer();
                },
            };
            if (!_holder.Fire(target, hit, payload)) return false;
            _nextFire = Time.time + FireInterval.Value;
            return true;
        }
        if (_animator != null) _animator.SetTrigger(FireHash);

        // Không có súng (NPC cũ): trừ máu tức thời như trước.
        _nextFire = Time.time + FireInterval.Value;
        if (hit)
        {
            // Hệ thống sát thương mới: vùng trúng theo thống kê (nhắm thân, đôi khi trúng đầu / tay chân), giáp của người
            // nhận (NPC / người chơi) tính ở bên nhận. Object khác vẫn nhận SendMessage("TakeDamage") như cũ.
            Vector3 muzzle = _holder != null && _holder.Weapon != null && _holder.Weapon.Muzzle != null
                ? _holder.Weapon.Muzzle.position
                : NPCConditionUtils.EyeOf(GameObject);
            global::Damage.Apply(target, DamageInfo.Bullet(damage, muzzle, GameObject).WithZone(DamageModel.RollAimedZone(accuracy)));
            NPCMorale shooterMorale = NPCMorale.Of(_npc);
            if (shooterMorale != null) shooterMorale.OnHitPlayer();
        }
        return true;
    }
}
