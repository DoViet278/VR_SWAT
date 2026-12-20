using System.Collections;
using UnityEngine;
using VRSwat.Doors;

/// <summary>
/// Chiến thuật kiểu SWAT 4 của nghi phạm (gắn cùng NPC phe Suspect). Graph Enemy đọc component này qua các node:
/// - Investigate : nghe tiếng động (NPCHearing) mà chưa thấy ai -> đi bộ tới xem, nhìn quanh, rồi về chỗ cũ.
/// - Barricade   : cố thủ: không tuần tra, đứng chĩa súng vào cửa gần nhất (hoặc BarricadeDoor) chờ cảnh sát.
/// - Flee        : morale Panicked + cảnh sát ở gần -> chạy tới chỗ xa cảnh sát, hô "Run!". Mỗi FleeCooldown giây
///                 tối đa một lần (bị dồn vào góc thì thôi, quay lại đánh / đầu hàng). Chạy tới nơi thì cố thủ ở
///                 chỗ mới (HoldAfterFlee), không tuần tra / đi xem tiếng động quay về chỗ cảnh sát.
/// - Take hostage: (tắt mặc định) có con tin trong HostageGrabDistance + thấy cảnh sát + morale Aggressive ->
///                 khống chế con tin, chĩa súng vào con tin, hô "Back off or he dies!". Morale tụt dưới Aggressive
///                 hoặc bị hô ReleaseAfterShouts lần thì buông.
/// - Guard hostage: người đứng gần con tin nhất lúc vào màn là người canh: không bỏ đi xem tiếng động / hỗ trợ đồng bọn.
/// - Support     : đồng bọn ở gần bị cảnh sát bắn -> chạy tới bắn cùng (trừ người canh con tin, người cố thủ, người hoảng loạn).
/// Không có component này: Investigate và Flee dùng thông số mặc định, Barricade / Take hostage tắt.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NPC))]
public class EnemyTactics : MonoBehaviour, IPatrolInterrupter
{
    [Header("Nghe tiếng động -> đi xem")]
    [SerializeField] private bool _investigate = true;
    [Tooltip("Chỉ đi xem tiếng động nghe trong ngần này giây trở lại.")]
    [SerializeField] private float _noiseMemory = 8f;
    [Tooltip("Tới chỗ nghe thấy thì nhìn quanh ngần này giây (random trong khoảng).")]
    [SerializeField] private Vector2 _lookAroundTime = new(3f, 5f);
    [Tooltip("Quá ngần này giây chưa tới chỗ thì thôi.")]
    [SerializeField] private float _investigateTimeout = 15f;

    [Header("Cố thủ (Barricade)")]
    [SerializeField] private bool _barricaded;
    [Tooltip("Cửa canh. Trống = cửa gần nhất trong BarricadeDoorRange.")]
    [SerializeField] private DoorController _barricadeDoor;
    [SerializeField] private float _barricadeDoorRange = 12f;
    [Tooltip("Ngồi cố thủ (sau vật che) thay vì đứng.")]
    [SerializeField] private bool _barricadeCrouch;

    [Header("Bỏ chạy (morale Panicked)")]
    [SerializeField] private bool _canFlee = true;
    [Tooltip("Cảnh sát / người chơi trong khoảng này thì mới chạy.")]
    [SerializeField] private float _fleeTriggerDistance = 10f;
    [Tooltip("Chạy tới điểm cách vị trí cảnh sát ít nhất ngần này mét.")]
    [SerializeField] private float _fleeDistance = 12f;
    [SerializeField] private float _fleeCooldown = 15f;
    [Tooltip("Chạy tới nơi thì cố thủ ở chỗ mới (Barricade, chỗ mới thành Home) thay vì tuần tra / đi xem tiếng động quay về chỗ cảnh sát.")]
    [SerializeField] private bool _holdAfterFlee = true;

    [Header("Khống chế con tin")]
    [SerializeField] private bool _canTakeHostage;
    [SerializeField] private float _hostageGrabDistance = 3f;
    [Tooltip("Bị hô ngần này lần trong lúc giữ con tin thì buông.")]
    [SerializeField, Min(1)] private int _releaseAfterShouts = 2;
    [Tooltip("Hô đe dọa lại sau mỗi ngần này giây.")]
    [SerializeField] private float _threatenInterval = 4f;
    [Tooltip("Buông con tin rồi thì ngần này giây sau mới được bắt lại.")]
    [SerializeField] private float _regrabCooldown = 30f;

    public enum GuardMode
    {
        /// <summary>Nghi phạm đứng gần con tin nhất lúc vào màn (trong GuardRadius) thì canh người đó.</summary>
        Auto,
        /// <summary>Luôn canh con tin gần nhất cùng tầng, bất kể khoảng cách.</summary>
        Always,
        /// <summary>Không canh ai.</summary>
        Never,
    }

    [Header("Canh giữ con tin")]
    [Tooltip("Người canh con tin không bỏ đi xem tiếng động, không chạy đi hỗ trợ đồng bọn; chỉ quay nhìn và tự vệ.")]
    [SerializeField] private GuardMode _guardHostage = GuardMode.Auto;
    [SerializeField] private float _guardRadius = 4f;

    [Header("Hỗ trợ đồng bọn bị bắn")]
    [SerializeField] private bool _canSupport = true;
    [Tooltip("Đồng bọn bị bắn trong khoảng này (m) và đi tới được thì chạy tới bắn cùng.")]
    [SerializeField] private float _supportRadius = 15f;
    [Tooltip("Phản xạ ngần này giây rồi mới chạy (random trong khoảng).")]
    [SerializeField] private Vector2 _supportDelay = new(0.3f, 0.9f);

    private NPC _npc;
    private float _lastRelease = float.NegativeInfinity;

    /// <summary>Đang tuần tra mà nghe tiếng động cần đi xem (hoảng loạn thì không dám).</summary>
    public bool WantsToInterruptPatrol => MayInvestigate && NPCMorale.StateOf(_npc) != MoraleState.Panicked
                                          && NPCHearing.TryGetNoise(gameObject, _noiseMemory, out _);

    /// <summary>Được bỏ chỗ đi xem tiếng động (người canh con tin thì không).</summary>
    public bool MayInvestigate => _investigate && !IsGuardingHostage;

    public GuardMode GuardHostage
    {
        get => _guardHostage;
        set
        {
            _guardHostage = value;
            FindHostageToGuard();
        }
    }

    /// <summary>Con tin được giao canh (null = không canh ai).</summary>
    public Hostage GuardedHostage { get; private set; }

    /// <summary>
    /// Đang khống chế con tin, hoặc đang canh một con tin còn sống, chưa được cứu (giơ tay / bị còng). Con tin hoảng quá chạy chỗ khác
    /// thì người canh vẫn giữ vị trí, không thành người rảnh.
    /// </summary>
    public bool IsGuardingHostage =>
        HeldHostage != null
        || (GuardedHostage != null && GuardedHostage.isActiveAndEnabled && !GuardedHostage.IsDead && !GuardedHostage.IsSurrendered);

    /// <summary>Lần gần nhất nhận lời chạy đi hỗ trợ đồng bọn (test / debug).</summary>
    public float LastSupportTime { get; private set; } = float.NegativeInfinity;

    /// <summary>Đang chạy đi hỗ trợ đồng bọn mà chưa thấy địch.</summary>
    public bool IsSupporting => Time.time - LastSupportTime < 8f && !_npc.CanSeeTarget;

    public float NoiseMemory => _noiseMemory;
    public Vector2 LookAroundTime => _lookAroundTime;
    public float InvestigateTimeout => _investigateTimeout;

    public bool Barricaded
    {
        get => _barricaded;
        set => _barricaded = value;
    }
    public bool BarricadeCrouch => _barricadeCrouch;

    public bool CanFlee
    {
        get => _canFlee;
        set => _canFlee = value;
    }
    public float FleeTriggerDistance => _fleeTriggerDistance;
    public float FleeDistance => _fleeDistance;

    public bool CanTakeHostage
    {
        get => _canTakeHostage;
        set => _canTakeHostage = value;
    }
    public float HostageGrabDistance => _hostageGrabDistance;
    public float ThreatenInterval => _threatenInterval;

    /// <summary>Vị trí lúc bắt đầu màn (đi xem tiếng động xong thì về đây).</summary>
    public Vector3 Home { get; private set; }

    /// <summary>Lần bỏ chạy gần nhất (kể cả lần bị dồn vào góc không chạy được).</summary>
    public float LastFleeTime { get; set; } = float.NegativeInfinity;
    public bool FleeOnCooldown => Time.time - LastFleeTime < _fleeCooldown;

    /// <summary>EnemyFleeAction báo đã chạy tới nơi: cố thủ ở chỗ mới (nếu HoldAfterFlee), quên tiếng động cũ.</summary>
    public void OnFleeArrived(Vector3 point)
    {
        LastFleeTime = Time.time;
        if (!_holdAfterFlee) return;
        Home = point;
        _barricaded = true;
        _barricadeDoor = null; // canh cửa gần chỗ mới
        if (TryGetComponent(out NPCHearing hearing)) hearing.Consume();
    }

    /// <summary>Con tin đang bị khống chế (null = không).</summary>
    public Hostage HeldHostage { get; private set; }

    /// <summary>Số lần bị hô kể từ lúc bắt con tin.</summary>
    public int ShoutsWhileHolding { get; private set; }
    public bool ShouldReleaseHostage => ShoutsWhileHolding >= _releaseAfterShouts;

    private void Awake()
    {
        _npc = GetComponent<NPC>();
        Home = transform.position;
    }

    private void Start() => FindHostageToGuard();

    private void OnEnable() => NPC.AnyDamaged += OnAnyDamaged;

    private void OnDisable()
    {
        NPC.AnyDamaged -= OnAnyDamaged;
        _supporting = null; // coroutine đã bị Unity dừng
        ReleaseHostage();
    }

    // ---------- Canh con tin ----------

    /// <summary>
    /// Chọn con tin để canh theo GuardHostage. Auto: mỗi con tin một người canh, là nghi phạm gần nó nhất (cùng tầng).
    /// </summary>
    private void FindHostageToGuard()
    {
        GuardedHostage = null;
        if (_guardHostage == GuardMode.Never) return;
        float best = _guardHostage == GuardMode.Always ? float.MaxValue : _guardRadius;
        foreach (Hostage h in Hostage.Active)
        {
            if (h == null || h.IsDead || h.IsSurrendered) continue;
            float d = DistanceTo(h);
            if (d >= best) continue;
            if (_guardHostage == GuardMode.Auto && SomeoneCloser(h, d)) continue;
            best = d;
            GuardedHostage = h;
        }
    }

    private bool SomeoneCloser(Hostage h, float mine)
    {
        foreach (NPC other in NPC.Active)
        {
            if (other == null || other == _npc || other.Team != Team.Suspect || other.IsDead || other.IsSurrendered) continue;
            if (!other.TryGetComponent(out EnemyTactics t) || t._guardHostage == GuardMode.Never) continue;
            if (t.DistanceTo(h) < mine) return true;
        }
        return false;
    }

    private float DistanceTo(Hostage h)
    {
        Vector3 d = h.transform.position - transform.position;
        return Mathf.Abs(d.y) > 1.5f ? float.MaxValue : d.magnitude; // khác tầng
    }

    // ---------- Hỗ trợ đồng bọn ----------

    private Coroutine _supporting;

    /// <summary>Rảnh để chạy đi hỗ trợ: không canh con tin, không cố thủ, không hoảng loạn, chưa tự thấy địch.</summary>
    public bool MaySupport => _canSupport && !_barricaded && !IsGuardingHostage && !_npc.IsDead && !_npc.IsSurrendered && !_npc.CanSeeTarget
                              && NPCMorale.StateOf(_npc) != MoraleState.Panicked;

    /// <summary>Đồng bọn vừa bị cảnh sát bắn: đủ gần (đi tới được) thì chạy tới bắn kẻ đó.</summary>
    private void OnAnyDamaged(NPC victim, float amount, DamageInfo info)
    {
        if (victim == null || victim == _npc || victim.Team != _npc.Team || !NPCTags.IsOfficer(info.Source)) return;
        if (_supporting != null || !MaySupport) return;
        Vector3 at = victim.transform.position;
        if (Vector3.Distance(at, transform.position) > _supportRadius || !NPCActionUtils.CanWalkTo(gameObject, at, _supportRadius * 1.5f)) return;
        _supporting = StartCoroutine(SupportAfter(Random.Range(_supportDelay.x, Mathf.Max(_supportDelay.x, _supportDelay.y)), info.Source, victim.name));
    }

    private IEnumerator SupportAfter(float delay, GameObject attacker, string victim)
    {
        yield return new WaitForSeconds(delay);
        _supporting = null;
        if (!MaySupport || !_npc.JoinFight(attacker)) yield break;
        if (Time.time - LastSupportTime > 5f) Debug.Log($"[Enemy] {_npc.name}: {victim} bị bắn, chạy tới hỗ trợ.", _npc);
        LastSupportTime = Time.time;
    }

    /// <summary>Cửa cố thủ: BarricadeDoor nếu đã gán, không thì cửa gần nhất trong BarricadeDoorRange.</summary>
    public DoorController BarricadeDoor()
    {
        if (_barricadeDoor != null) return _barricadeDoor;
        DoorController best = null;
        float bestDist = _barricadeDoorRange;
        foreach (DoorController door in DoorController.All)
        {
            if (door == null) continue;
            float d = Vector3.Distance(door.transform.position, transform.position);
            if (d < bestDist) { bestDist = d; best = door; }
        }
        return best;
    }

    /// <summary>Con tin gần nhất có thể bắt (còn sống, chưa giơ tay / bị còng / bị người khác giữ).</summary>
    public Hostage FindHostageToGrab()
    {
        Hostage best = null;
        float bestDist = _hostageGrabDistance;
        foreach (Hostage h in Hostage.Active)
        {
            if (h == null || h.IsDead || h.IsSurrendered || h.IsRestrained || (h.IsHeld && h.HeldBy != _npc)) continue;
            float d = Vector3.Distance(h.transform.position, transform.position);
            if (d <= bestDist) { bestDist = d; best = h; }
        }
        return best;
    }

    public bool GrabHostage(Hostage hostage)
    {
        if (hostage == null || HeldHostage == hostage) return hostage != null;
        ReleaseHostage();
        if (!hostage.SetHeld(true, _npc)) return false;
        HeldHostage = hostage;
        ShoutsWhileHolding = 0;
        return true;
    }

    public void ReleaseHostage()
    {
        if (HeldHostage != null)
        {
            HeldHostage.SetHeld(false, _npc);
            _lastRelease = Time.time;
        }
        HeldHostage = null;
        ShoutsWhileHolding = 0;
    }

    /// <summary>Vừa buông con tin trong RegrabCooldown giây thì chưa được bắt lại.</summary>
    public bool CanGrabAgain => Time.time - _lastRelease >= _regrabCooldown;

    /// <summary>NPCMorale báo bị hô hàng (đếm khi đang giữ con tin).</summary>
    public void NotifyComplianceOrder()
    {
        if (HeldHostage != null) ShoutsWhileHolding++;
    }
}
