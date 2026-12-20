using System;
using System.Collections.Generic;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using Action = Unity.Behavior.Action;
using Unity.Properties;
using Random = UnityEngine.Random;

/// <summary>
/// Giao chiến: dừng, quay mặt, chĩa súng (đồng đội KHÔNG hô đầu hàng, chỉ người chơi hô). Chờ ShoutWait giây phản xạ,
/// vẫn chưa đầu hàng VÀ mức đe dọa đủ cao (Teammate.MayFireAt: đang chĩa súng vào cảnh sát / vừa nổ súng / ném bom)
/// thì bắn loạt 2-3 viên. Chưa đủ đe dọa: chỉ chĩa súng, không bắn. Nghi phạm đang nổ súng: bắn trả không chờ. Trước mỗi viên kiểm tra đường đạn: người chơi / đồng đội chắn thì
/// bỏ viên đó và bước ngang 1 m. Được gọi tới hỗ trợ (Teammate.IsSupporting) mà chưa thấy địch: chạy tới chỗ gần nhất có đường
/// bắn, không đứng trước nòng người khác. Máu thấp: lùi về sau lưng người chơi. Hết địch / địch đầu hàng: Success.
/// </summary>
[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Teammate Engage", story: "[Self] engages the enemy target", category: "Teammate", id: "663ec615284a436b8118762d47b65c1a")]
public partial class TeammateEngageAction : Action
{
    [SerializeReference] public BlackboardVariable<GameObject> Self;

    private const float AimTolerance = 15f;

    private Teammate _t;
    private NPC _npc;
    private NavMeshAgent _agent;
    private NPCWeaponHolder _holder;
    private NPC _enemy;
    private int _shotsLeft;
    private float _nextShot;
    private float _nextBurst;
    private float _sideStepUntil;
    private const float StuckTime = 2f;   // được bắn mà ngần này giây không bắn nổi (nòng vướng tường / đồ) thì đổi chỗ
    private float _tryingSince = -1f;

    // Chạy tới hỗ trợ.
    private static readonly Vector2 SupportRange = new(3.5f, 8f); // đứng cách địch trong khoảng này (m)
    private const float SupportAimDistance = 4f;                  // còn cách chỗ đứng ngần này (m) thì giơ súng
    private Vector3 _spotFor;   // vị trí địch lúc tìm chỗ
    private Vector3 _spot;
    private bool _hasSpot;
    private readonly List<Vector3> _badSpots = new(); // đã tới mà vẫn không thấy địch
    private float _nextSpotSearch;
    private float _arrivedAt;
    // Vừa ló ra thấy địch thì đi thêm một nhịp rồi mới đứng lại; dừng xong mất dấu liền thì lần sau đi hẳn tới chỗ đã chọn.
    private const float SeenBeforeStop = 0.35f;
    private float _seenSince = -1f;
    private float _settledAt = -1f;
    private bool _goAllTheWay;
    // Đồng đội phía sau bị mình chắn hết lối.
    private float _blockingSince = -1f;
    private float _nextMakeWay;

    protected override Status OnStart()
    {
        _t = TeammateNodeUtils.Of(Self, GameObject);
        if (_t == null || !_t.HasEnemyTarget) return Status.Failure;
        _npc = _t.Npc;
        _holder = _t.GetComponentInChildren<NPCWeaponHolder>();
        NPCActionUtils.TryGetAgent(_t.gameObject, out _agent);
        NPCActionUtils.SetupLocomotion(_t.gameObject, null);
        _enemy = null;
        _sideStepUntil = 0f;
        _tryingSince = -1f;
        _hasSpot = false;
        _badSpots.Clear();
        _nextSpotSearch = 0f;
        _arrivedAt = -1f;
        _seenSince = _settledAt = _blockingSince = -1f;
        _goAllTheWay = false;
        return Status.Running;
    }

    protected override Status OnUpdate()
    {
        if (_t == null || _t.IsDead) return Status.Failure;
        NPC enemy = _t.EnemyTarget;
        if (enemy == null || !_t.HasEnemyTarget) return Status.Success;
        if (enemy != _enemy)
        {
            if (_enemy == null && _npc.CanSeeTarget) _t.SayContact(); // phát hiện nghi phạm: "Contact!"
            _enemy = enemy;
            _shotsLeft = 0;
            _nextBurst = 0f;
        }

        bool canSee = _npc.CanSeeTarget;
        Vector3 aim = canSee ? NPCConditionUtils.CenterOf(enemy.gameObject) : _npc.ThreatPosition + Vector3.up * 1.2f;
        if (canSee) enemy.NotifyAttackedBy(_t.gameObject); // đang chĩa súng vào nó: địch ưu tiên nhắm lại mình

        // Máu thấp: lùi về sau lưng người chơi, không đứng bắn.
        if (_t.IsLowHealth && _agent != null
            && _t.TryGetBehindPlayer(2f, _t.Slot == 0 ? -0.8f : 0.8f, out Vector3 safe)
            && Vector3.Distance(_t.transform.position, safe) > 0.8f)
        {
            if (_holder != null) _holder.StopAiming();
            _t.ClearLook();
            TeammateNodeUtils.MoveTo(_t, _agent, safe, 0.3f);
            return Status.Running;
        }

        // Đang bước ngang tránh người chơi / đồng đội.
        if (Time.time < _sideStepUntil && _agent != null && !NPCActionUtils.HasArrived(_agent)) return Status.Running;

        // Chạy tới hỗ trợ, vừa tới khung cửa đã thấy địch: bước hẳn qua cửa rồi mới đứng bắn, không chắn lối người sau.
        if (!canSee) _seenSince = -1f;
        else if (_seenSince < 0f) _seenSince = Time.time;
        if (canSee && _hasSpot && _t.IsSupporting && _agent != null && !NPCActionUtils.HasArrived(_agent)
            && (_goAllTheWay || Time.time - _seenSince < SeenBeforeStop
                || NPCDoorUtils.InDoorway(_t.transform.position, TeammateNodeUtils.DoorClearance))) return Status.Running;
        if (canSee)
        {
            _hasSpot = _goAllTheWay = false; // thấy rồi: lần sau mất dấu thì tìm chỗ mới
            if (_settledAt < 0f) _settledAt = Time.time;
            if (MakeWay(enemy)) return Status.Running;
        }
        else
        {
            if (_settledAt > 0f && Time.time - _settledAt < 2f) _goAllTheWay = true;
            _settledAt = -1f;
        }
        if (!canSee && _t.IsSupporting && _agent != null && MoveToSupport(enemy)) return Status.Running;

        NPCActionUtils.Stop(_agent);
        _t.LookAt(_holder != null ? _holder.LookPointFor(aim) : aim); // đường bắn bị che: quay về góc khuất nòng đang chĩa
        if (_holder != null && _holder.HasWeapon)
        {
            // Thấy địch: nòng bám theo ngực nó; mất dấu: chĩa về chỗ thấy lần cuối.
            if (canSee) _holder.KeepAiming(enemy.gameObject);
            else _holder.KeepAiming(aim);
        }
        if (!canSee) _tryingSince = -1f;
        if (!canSee) return Status.Running; // mất dấu: chĩa súng về chỗ thấy lần cuối, không bắn mù

        // Đồng đội KHÔNG hô đầu hàng (chỉ người chơi hô): chĩa súng yểm trợ, ghi lúc bắt đầu chĩa để tính phản xạ.
        bool underFire = _t.IsUnderFireFrom(enemy);
        _t.MarkEngaged(enemy);
        _t.TryGetEngageTime(enemy, out float engagedAt);
        if (enemy.IsSurrendered) return Status.Success;

        // Luật nổ súng: nghi phạm chưa đủ đe dọa (không súng / không chĩa súng vào ai) thì chỉ chĩa súng, chờ người chơi hô.
        if (!_t.MayFireAt(enemy))
        {
            _shotsLeft = 0;
            return Status.Running;
        }
        // Đe dọa: chờ ShoutWait giây phản xạ rồi bắn (đang bị nó bắn: bắn trả ngay).
        if (!underFire && Time.time < engagedAt + _t.ShoutWait) return Status.Running;
        if (NPCConditionUtils.HorizontalAngleTo(_t.gameObject, aim) > AimTolerance) return Status.Running;

        // Thấy địch, được phép bắn mà mãi không bắn được từ chỗ này: đổi sang chỗ khác có đường bắn.
        if (_tryingSince < 0f || (_holder != null && _holder.IsReloading)) _tryingSince = Time.time;
        if (Time.time - _tryingSince > StuckTime && Relocate(enemy)) return Status.Running;

        if (_holder != null)
        {
            if (!_holder.HasWeapon || _holder.IsReloading || _holder.IsThrowing) return Status.Running;
            if (!_holder.IsAimSettledOn(enemy.gameObject)) return Status.Running; // súng chưa giơ hẳn / nòng chưa vào người: chưa bắn
            if (_holder.NeedsReload)
            {
                _holder.Reload();
                return Status.Running;
            }
        }

        if (_shotsLeft <= 0)
        {
            if (Time.time < _nextBurst) return Status.Running;
            _shotsLeft = Random.Range(Mathf.Max(1, _t.Burst.x), Mathf.Max(_t.Burst.x, _t.Burst.y) + 1);
        }
        if (Time.time < _nextShot) return Status.Running;

        Vector3 muzzle = _holder != null && _holder.Weapon != null && _holder.Weapon.Muzzle != null
            ? _holder.Weapon.Muzzle.position
            : NPCConditionUtils.EyeOf(_t.gameObject);
        if (!_t.IsLineOfFireClear(muzzle, aim, out Vector3 blocker))
        {
            SideStep(aim, blocker);
            _nextShot = Time.time + 0.2f;
            return Status.Running;
        }

        bool hit = Random.value <= _t.Accuracy;
        // Có súng: viên đạn thật (NPCBullet) gây sát thương khi trúng. Không súng: trừ máu tức thời như trước.
        if (_holder != null)
        {
            var payload = new BulletPayload { Damage = _t.Damage, Accuracy = _t.Accuracy, Shooter = _t.gameObject };
            if (!_holder.Fire(enemy.gameObject, hit, payload)) return Status.Running;
        }
        else if (hit) Damage.Apply(enemy.gameObject, DamageInfo.Bullet(_t.Damage, muzzle, _t.gameObject).WithZone(DamageModel.RollAimedZone(_t.Accuracy)));

        _tryingSince = Time.time;
        _nextShot = Time.time + _t.FireInterval;
        if (--_shotsLeft <= 0) _nextBurst = Time.time + Random.Range(_t.BurstPause.x, Mathf.Max(_t.BurstPause.x, _t.BurstPause.y));
        return Status.Running;
    }

    /// <summary>Đang đứng bắn mà chắn hết lối của đồng đội phía sau: dời sang chỗ khác vẫn bắn được, ngoài đường đi của người đó.</summary>
    private bool MakeWay(NPC enemy)
    {
        Teammate stuck = null;
        if (_agent != null && _t.TryGetComponent(out NPCLocomotion mine))
            foreach (Teammate other in Teammate.Active)
                if (other != _t && !other.IsDead && other.TryGetComponent(out NPCLocomotion loco) && loco.IsBlockedBy(mine)) { stuck = other; break; }
        if (stuck == null) { _blockingSince = -1f; return false; }
        if (_blockingSince < 0f) _blockingSince = Time.time;
        if (Time.time - _blockingSince < 0.5f || Time.time < _nextMakeWay) return false;
        _nextMakeWay = Time.time + 2f;
        _badSpots.Clear();
        AddPathOf(stuck);
        return Relocate(enemy);
    }

    /// <summary>Không đứng lên đường đi của đồng đội: cứ 0.6 m trên đường là một chỗ cấm.</summary>
    private void AddPathOf(Teammate other)
    {
        if (!NPCActionUtils.TryGetAgent(other.gameObject, out NavMeshAgent agent) || !agent.hasPath) return;
        Vector3[] corners = agent.path.corners;
        for (int i = 1; i < corners.Length; i++)
        {
            float length = Vector3.Distance(corners[i - 1], corners[i]);
            for (float d = 0f; d <= length; d += 0.6f) _badSpots.Add(Vector3.MoveTowards(corners[i - 1], corners[i], d));
        }
    }

    /// <summary>Đi tới chỗ khác gần đây thấy được địch (bỏ qua chỗ đang đứng). false nếu không có chỗ nào.</summary>
    private bool Relocate(NPC enemy)
    {
        _tryingSince = Time.time;
        if (_agent == null) return false;
        _badSpots.Add(_t.transform.position);
        if (!TeammateNodeUtils.FindClearAimSpot(_t, _agent, enemy.gameObject, SupportRange, out Vector3 spot, true, _badSpots)) return false;
        _t.ClearLook();
        TeammateNodeUtils.MoveTo(_t, _agent, spot, 0.15f);
        _sideStepUntil = Time.time + 4f; // nhánh "đang bước ngang" chờ tới nơi
        return true;
    }

    /// <summary>
    /// Chạy tới chỗ gần nhất nhìn thấy / bắn được enemy. Trả false khi đã tới nơi (node đứng lại, chĩa súng về phía địch);
    /// tới rồi mà 1 giây vẫn chưa thấy, hoặc địch đã đi chỗ khác, thì tìm chỗ khác.
    /// </summary>
    private bool MoveToSupport(NPC enemy)
    {
        Vector3 at = enemy.transform.position;
        bool moved = _hasSpot && Vector3.Distance(at, _spotFor) > 1.5f;
        // Tới rồi mà không thấy, hoặc có người đứng chắn lối không qua được: tìm chỗ khác.
        bool useless = _hasSpot && ((_arrivedAt > 0f && Time.time - _arrivedAt > 1f)
                                    || (_t.TryGetComponent(out NPCLocomotion loco) && loco.Blocking == NPCLocomotion.BlockState.NoRoute));
        if ((!_hasSpot || moved || useless) && Time.time >= _nextSpotSearch)
        {
            _nextSpotSearch = Time.time + 0.6f;
            if (moved) _badSpots.Clear();
            if (useless) _badSpots.Add(_spot);
            bool clear = TeammateNodeUtils.FindClearAimSpot(_t, _agent, enemy.gameObject, SupportRange, out _spot, true, _badSpots);
            // Không có chỗ nào thoáng (phòng chật, cửa đóng): tiến thẳng về phía địch, thấy là dừng lại bắn.
            if (!clear) _spot = at;
            NPCActionUtils.MoveTo(_agent, _spot, NPCActionUtils.SpeedFor(_t.gameObject, 2f), clear ? 0.2f : 2.5f);
            _hasSpot = true;
            _spotFor = at;
            _arrivedAt = -1f;
            return true;
        }
        if (!_hasSpot) return false;
        if (NPCActionUtils.PathFailed(_agent))
        {
            _hasSpot = false;
            return false;
        }
        if (_arrivedAt > 0f || NPCActionUtils.HasArrived(_agent))
        {
            if (_arrivedAt < 0f) _arrivedAt = Time.time;
            return false;
        }
        _t.ClearLook();
        if (_holder != null && _holder.HasWeapon && !_holder.IsReloading)
        {
            if (_agent.pathPending || _agent.remainingDistance > SupportAimDistance) _holder.StopAiming(); // chạy thì hạ súng
            else _holder.KeepAiming();
        }
        return true;
    }

    /// <summary>Bước ngang (vuông góc hướng bắn) về phía xa người chắn.</summary>
    private void SideStep(Vector3 aim, Vector3 blocker)
    {
        if (_agent == null) return;
        Vector3 self = _t.transform.position;
        Vector3 toAim = aim - self;
        toAim.y = 0f;
        Vector3 side = Vector3.Cross(Vector3.up, toAim.normalized);
        if (Vector3.Dot(blocker - self, side) > 0f) side = -side;
        foreach (Vector3 dir in new[] { side, -side })
        {
            if (!NavMesh.SamplePosition(self + dir * _t.SideStep, out NavMeshHit hit, 0.5f, _agent.areaMask)) continue;
            TeammateNodeUtils.MoveTo(_t, _agent, hit.position, 0.1f);
            _sideStepUntil = Time.time + 1.2f;
            return;
        }
    }

    protected override void OnEnd()
    {
        if (_t != null) _t.ClearLook();
    }
}
