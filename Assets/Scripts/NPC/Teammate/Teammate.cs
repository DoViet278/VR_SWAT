using System;
using System.Collections.Generic;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;
using VRSwat.Doors;
using Random = UnityEngine.Random;

/// <summary>Việc đơn lẻ SquadController giao cho một đồng đội (biến OrderType trên Blackboard).</summary>
[BlackboardEnum]
public enum TeammateOrder
{
    Follow,
    MoveTo,
    HoldAim,
    OpenDoor,
    /// <summary>Phá khóa cửa OrderDoor (tới ổ khóa, ngồi phá, xong quay về OrderPos).</summary>
    PickLock,
    ThrowFlash,
    /// <summary>Vào OrderPos (điểm clear) rồi lần lượt chĩa súng vào từng góc phòng.</summary>
    ClearRoom,
    // Chỉ thêm vào cuối (giá trị enum đã lưu trên Blackboard).
    /// <summary>Tới sau lưng OrderTarget (nghi phạm / con tin đã đầu hàng) và còng.</summary>
    Restrain,
    /// <summary>Quỳ ở chân cửa OrderDoor, soi gương dưới khe cửa, báo trong phòng có ai, về OrderPos.</summary>
    Mirror,
}

/// <summary>Mức đe dọa của một nghi phạm (đồng đội chỉ bắn khi đạt Teammate.FireAtThreat).</summary>
public enum ThreatLevel
{
    /// <summary>Chết / đầu hàng / bị còng.</summary>
    None,
    /// <summary>Không có vũ khí.</summary>
    Low,
    /// <summary>Có súng nhưng không chĩa vào ai.</summary>
    Medium,
    /// <summary>Đang chĩa súng vào cảnh sát / người chơi, vừa nổ súng hoặc đang ném bom.</summary>
    High,
}

/// <summary>
/// Đồng đội AI (phe Police). Gắn cùng NPC, NPCLocomotion, NPCWeaponHolder, NPCGrenadeThrower và TeammateGraph.
///
/// - SquadController quyết định KHI NÀO làm gì và gọi GiveOrder(): ghi Order* (cả lên Blackboard), tăng OrderId.
/// - TeammateGraph quyết định LÀM THẾ NÀO: node đang chạy thấy OrderId đổi thì thoát trong vòng 1 frame,
///   làm xong việc thì gọi ReportDone(id, thành công?) để Squad đi bước tiếp.
/// - Giao chiến (theo luật SWAT 4): hô trước, chỉ bắn khi nghi phạm không đầu hàng VÀ có mức đe dọa >= FireAtThreat
///   (mặc định Medium: CẦM VŨ KHÍ mà chưa đầu hàng; không vũ khí thì chỉ chĩa súng, hô lại). Đầu hàng thì không bắn.
///   Không bắn qua người chơi / đồng đội.
/// - Clear phòng: đứng ở điểm clear, lần lượt chĩa súng vào các góc (TeammateRoomCorners trên cửa, không có thì tự dò).
/// - Phá khóa: tới ổ khóa, ngồi phá PickLockTime giây, xong quay về chỗ đứng.
/// - Test trong Inspector (Play mode): tick ô "Test lệnh" để ra lệnh cho cả đội qua SquadController. Ô giữ tick tới khi
///   làm xong mới tự bỏ; bỏ tick giữa chừng = hủy lệnh. Đồng đội được tick là người thực hiện (mở cửa, phá khóa,
///   ném flash), người kia yểm trợ.
/// - Canh nghi phạm: Squad giao GuardTarget khi một NPC đầu hàng, xóa khi bị còng / chết.
/// - Máu / giáp / sát thương mỗi viên: chỉ lấy từ NPCStats gán trên component NPC (Teammate_NPCStats). Trúng đầu x3, tay
///   chân x0.6, nổ: giáp chặn một nửa. Invulnerable = bất tử.
///   Đồng đội chết là thua màn (SquadController.OnTeammateDown).
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NPC))]
public class Teammate : MonoBehaviour, INPCRole
{
    public const string OrderTypeVar = "OrderType";
    public const string OrderPosVar = "OrderPos";
    public const string OrderLookVar = "OrderLook";
    public const string OrderDoorVar = "OrderDoor";
    public const string OrderIdVar = "OrderId";
    public const string GuardTargetVar = "GuardTarget";
    public const string OrderTargetVar = "OrderTarget";

    [Header("Đội")]
    [Tooltip("0 = A (đi bên trái, người mở cửa). 1 = B (bên phải, người ném flashbang).")]
    [SerializeField, Range(0, 1)] private int _slot;
    [SerializeField] private string _callSign = "Alpha";

    [Header("Stats (ScriptableObject)")]
    [Tooltip("Bộ thông số dùng chung (Assets/Scriptable Objects/NPC). Gán thì lúc vào màn chép mọi thông số từ đây " +
             "(nguồn chính). Trống: dùng giá trị Inspector bên dưới như cũ. Slot, CallSign, đi theo lúc vào màn, bất tử, " +
             "giọng nói và ô test là riêng từng người, không nằm trong Stats.")]
    [SerializeField] private TeammateStats _stats;

    [Header("Sống sót (máu tối đa / giáp / sát thương: Stats trên component NPC)")]
    [Tooltip("Bất tử (bật cho phòng 8-9 của tutorial).")]
    [SerializeField] private bool _invulnerable;
    [Tooltip("Máu dưới tỉ lệ này: lùi về sau lưng người chơi thay vì đứng bắn.")]
    [SerializeField, Range(0f, 1f)] private float _lowHealthRatio = 0.25f;

    [Header("Đi theo người chơi (đội hình: SquadController.Formation)")]
    [Tooltip("Bật: vào màn là đi theo người chơi (Follow Me). Tắt: đứng tại chỗ, chỉ đi cùng khi người chơi ra lệnh " +
             "Follow Me / Move Forward / Cover Me trong menu.")]
    [SerializeField] private bool _followPlayerOnStart = true;
    [Tooltip("Người đứng sát người chơi cách người chơi ngần này (m), sau lưng (Follow Me / Cover Me) hoặc phía trước (Move Forward).")]
    [SerializeField] private float _followDistance = 1.5f;
    [Tooltip("Hai đồng đội đi hàng một cách nhau ngần này (m).")]
    [SerializeField] private float _fileSpacing = 1.3f;
    [Tooltip("Cover Me: người đi trước cách người chơi ngần này (m).")]
    [SerializeField] private float _pointDistance = 1.8f;
    [Tooltip("Xa chỗ đứng hơn mức này thì chạy.")]
    [SerializeField] private float _runDistance = 5f;
    [Tooltip("Tốc độ đi khi làm lệnh (stack, mở cửa, ném flash, vào phòng...): 1 = đi bộ, 2 = chạy. " +
             "Lớn hơn 1 = đi nhanh chiến thuật (súng giơ sẵn).")]
    [SerializeField, Range(1f, 2f)] private float _tacticalMoveBlend = 1.6f;

    [Header("Giao chiến")]
    [Tooltip("Đồng đội không hô hàng (chỉ người chơi hô). Bắt đầu chĩa súng vào nghi phạm đe dọa, chờ ngần này giây " +
             "(phản xạ) rồi mới bắn nếu nó chưa đầu hàng.")]
    [SerializeField] private float _shoutWait = 0.5f;
    [Tooltip("Số viên mỗi loạt (gồm cả 2 đầu).")]
    [SerializeField] private Vector2Int _burst = new(2, 3);
    [SerializeField] private float _fireInterval = 0.12f;
    [Tooltip("Nghỉ giữa 2 loạt (giây).")]
    [SerializeField] private Vector2 _burstPause = new(0.4f, 0.8f);
    [SerializeField, Range(0f, 1f)] private float _accuracy = 0.85f;
    [Tooltip("Bán kính 'ống' kiểm tra đường đạn (m): người chơi / đồng đội trong ống thì không bắn.")]
    [SerializeField] private float _safetyRadius = 0.3f;
    [Tooltip("Đường đạn bị chắn bởi người chơi / đồng đội: bước ngang ngần này mét.")]
    [SerializeField] private float _sideStep = 1f;

    [Header("Luật nổ súng")]
    [Tooltip("Chỉ bắn nghi phạm chưa đầu hàng có mức đe dọa >= mức này. Medium = cầm vũ khí (mặc định). " +
             "High = chỉ khi đang chĩa súng vào cảnh sát / vừa nổ súng / đang ném bom.")]
    [SerializeField] private ThreatLevel _fireAtThreat = ThreatLevel.Medium;
    [Tooltip("Nghi phạm nổ súng trong ngần này giây trước thì vẫn coi là đe dọa cao.")]
    [SerializeField] private float _recentFireMemory = 3f;

    [Header("Clear phòng")]
    [Tooltip("Chĩa súng vào mỗi góc ngần này giây (sau khi đã quay tới).")]
    [SerializeField] private float _cornerDwell = 0.6f;
    [Tooltip("Tối đa bao nhiêu góc mỗi người (ngoài điểm cuối nhìn vào giữa phòng).")]
    [SerializeField, Range(1, 5)] private int _maxCorners = 3;

    [Header("Phá khóa")]
    [Tooltip("Ngồi phá khóa ngần này giây thì cửa hết khóa.")]
    [SerializeField] private float _pickLockTime = 5f;
    [Tooltip("Hiện thanh tiến trình (UnlockProgressBar trong scene) khi phá khóa.")]
    [SerializeField] private bool _showPickProgress = true;

    [Header("Canh nghi phạm")]
    [Tooltip("Đứng cách nghi phạm đã đầu hàng trong khoảng này (m).")]
    [SerializeField] private Vector2 _guardDistance = new(2f, 3f);

    [Header("Còng / soi gương")]
    [Tooltip("Còng một người mất ngần này giây (random trong khoảng).")]
    [SerializeField] private Vector2 _restrainTime = new(2f, 3f);
    [Tooltip("Soi gương dưới khe cửa ngần này giây rồi báo.")]
    [SerializeField] private float _mirrorTime = 2f;

    [Header("Choáng")]
    [Tooltip("Giảm cường độ choáng của flashbang (0 = như dân thường, 1 = miễn nhiễm).")]
    [SerializeField, Range(0f, 1f)] private float _flashResistance = 0.6f;

    [Header("Giọng nói: CharacterVoice (giọng theo callsign), câu và clip trong Voice Officer")]
    [SerializeField] private CharacterVoice _npcVoice;
    [SerializeField] private float _hitVoiceCooldown = 3f;

    [Header("Test lệnh (Play mode: tick để ra lệnh, đồng đội NÀY thực hiện; làm xong ô mới tự bỏ tick, bỏ tick = hủy)")]
    [Tooltip("Cửa dùng cho lệnh test. Trống = cửa gần đồng đội này nhất (đủ điểm stack).")]
    [SerializeField] private DoorController _testDoor;
    [SerializeField] private bool _testFollow;
    [SerializeField] private bool _testStackUp;
    [SerializeField] private bool _testOpenDoor;
    [SerializeField] private bool _testPickLock;
    [SerializeField] private bool _testThrowFlash;
    [Tooltip("Xông vào: (phá khóa nếu khóa) -> mở cửa -> vào phòng, clear từng góc.")]
    [SerializeField] private bool _testClear;
    [Tooltip("Như Xông vào nhưng ném lựu đạn choáng trước khi vào.")]
    [SerializeField] private bool _testFlashClear;
    [Tooltip("Điểm cho Move To / Cover / Restrain. Trống = 4 m trước mặt đồng đội này (Restrain: người đầu hàng gần nhất).")]
    [SerializeField] private Transform _testPoint;
    [Tooltip("Còng người đã đầu hàng gần Test Point nhất (đồng đội này còng, người kia canh).")]
    [SerializeField] private bool _testRestrain;
    [Tooltip("Cả đội đi tới Test Point.")]
    [SerializeField] private bool _testMoveTo;
    [Tooltip("Cả đội đứng tại chỗ chĩa súng vào Test Point.")]
    [SerializeField] private bool _testCover;
    [Tooltip("Soi gương dưới cửa Test Door, báo trong phòng có ai.")]
    [SerializeField] private bool _testMirror;
    [Tooltip("Báo cáo tình hình (số nghi phạm / con tin, máu đội).")]
    [SerializeField] private bool _testReport;
    [Tooltip("Trạng thái lệnh test (chỉ để xem).")]
    [SerializeField] private string _testStatus;

    [Header("Events")]
    public UnityEvent<string> OnSay;
    public UnityEvent OnDied;

    /// <summary>Mọi đồng đội đang bật trong scene.</summary>
    public static readonly List<Teammate> Active = new();

    /// <summary>(đồng đội, OrderId, thành công?) khi graph báo xong một việc.</summary>
    public static event Action<Teammate, int, bool> OrderFinished;

    /// <summary>Một đồng đội vừa chết (thua màn).</summary>
    public static event Action<Teammate> Died;

    private NPC _npc;
    private NPCLocomotion _locomotion;
    private BehaviorGraphAgent _agent;
    private Transform _lookPoint;
    private int _finishedId = -1;
    private bool _lastSucceeded;
    private readonly Dictionary<NPC, float> _shouted = new(); // nghi phạm -> lúc bắt đầu chĩa súng (MarkEngaged)
    private float _nextHitVoice;
    private TestCmd _activeTest = TestCmd.None; // ô test đang chạy
    private int _activeSerial = -1;             // SquadController.CommandSerial của lệnh test đó

    public NPC Npc => _npc;
    public int Slot => _slot;
    public string CallSign => _callSign;
    public bool IsDead => _npc == null || _npc.IsDead;
    public bool IsLowHealth => _npc != null && _npc.Health < _npc.MaxHealth * _lowHealthRatio;

    public float ShoutWait => _shoutWait;
    public Vector2Int Burst => _burst;
    public float FireInterval => _fireInterval;
    public Vector2 BurstPause => _burstPause;
    public float Accuracy => _accuracy;
    /// <summary>Sát thương mỗi viên (NPCStats trên component NPC).</summary>
    public float Damage => _npc != null ? _npc.Damage : 0f;
    public float SideStep => _sideStep;
    public Vector2 GuardDistance => _guardDistance;
    public float RunDistance => _runDistance;
    /// <summary>Blend tốc độ khi làm lệnh (1 = đi bộ, 2 = chạy), xem NPCLocomotion.SpeedForBlend.</summary>
    public float TacticalMoveBlend => _tacticalMoveBlend;
    public ThreatLevel FireAtThreat => _fireAtThreat;
    public float CornerDwell => _cornerDwell;
    public int MaxCorners => _maxCorners;
    public float PickLockTime => _pickLockTime;
    public bool ShowPickProgress => _showPickProgress;
    public float MirrorTime => _mirrorTime;

    /// <summary>
    /// Đang chĩa súng vào đầu người sắp còng, chờ họ quay lưng lại (không ra sau lưng được). Chờ bao lâu cũng được:
    /// SquadController không tính vào thời gian làm lệnh.
    /// </summary>
    public bool IsWaitingToCuff { get; set; }

    /// <summary>Thời gian còng một người (random trong RestrainTime).</summary>
    public float RollRestrainTime() => Random.Range(_restrainTime.x, Mathf.Max(_restrainTime.x, _restrainTime.y));

    // ---------- Tiến độ việc (giữ qua lúc bị ngắt vì giao chiến, node chạy lại thì làm tiếp) ----------

    /// <summary>Các điểm (góc phòng) cần chĩa súng của lệnh ClearRoom ClearOrderId.</summary>
    public readonly List<Vector3> ClearPoints = new();
    /// <summary>Lệnh ClearRoom mà ClearPoints / ClearStep thuộc về (-1 = chưa tính).</summary>
    public int ClearOrderId { get; set; } = -1;
    /// <summary>Đã chĩa xong bao nhiêu điểm trong ClearPoints.</summary>
    public int ClearStep { get; set; }

    /// <summary>Cửa đang phá khóa dở và tiến trình 0..1 (đổi cửa thì làm lại từ đầu).</summary>
    public DoorController PickDoor { get; set; }
    public float PickProgress { get; set; }

    public bool Invulnerable
    {
        get => _invulnerable;
        set
        {
            _invulnerable = value;
            ApplyInvulnerable();
        }
    }

    // ---------- Lệnh ----------

    public TeammateOrder Order { get; private set; } = TeammateOrder.Follow;
    public Vector3 OrderPos { get; private set; }
    public Vector3 OrderLook { get; private set; }
    public DoorController OrderDoor { get; private set; }

    /// <summary>Người cần còng (lệnh Restrain): nghi phạm / con tin đã đầu hàng.</summary>
    public GameObject OrderTarget { get; private set; }

    /// <summary>Tăng mỗi lệnh mới. Node đang chạy thấy đổi thì thoát.</summary>
    public int OrderId { get; private set; }

    /// <summary>Graph đã báo xong lệnh hiện tại (thành công hay không).</summary>
    public bool IsOrderFinished => _finishedId == OrderId;

    /// <summary>Kết quả lần ReportDone của lệnh hiện tại.</summary>
    public bool OrderSucceeded => IsOrderFinished && _lastSucceeded;

    /// <summary>Nghi phạm đã đầu hàng cần canh (Squad giao).</summary>
    public GameObject GuardTarget { get; private set; }

    /// <summary>Giao việc mới. Trả OrderId của việc đó.</summary>
    public int GiveOrder(TeammateOrder order, Vector3 pos = default, Vector3 look = default, DoorController door = null,
        GameObject target = null)
    {
        Order = order;
        OrderPos = pos;
        OrderLook = look;
        OrderDoor = door;
        OrderTarget = target;
        OrderId++;
        // Đang đi làm lệnh: được lách sát qua người chơi đứng giữa hành lang. Đi theo / đứng giữ chỗ thì giữ khoảng cách bình thường.
        if (_locomotion != null) _locomotion.SqueezePastPlayer = order != TeammateOrder.Follow && order != TeammateOrder.HoldAim;
        Set(OrderTypeVar, order);
        Set(OrderPosVar, pos);
        Set(OrderLookVar, look);
        Set(OrderDoorVar, door != null ? door.gameObject : null);
        Set(OrderTargetVar, target);
        Set(OrderIdVar, OrderId);
        return OrderId;
    }

    /// <summary>Đổi hướng chĩa súng của lệnh hiện tại (HoldAim...) mà không tạo lệnh mới (slicing the pie, quay tránh flash).</summary>
    public void SetOrderLook(Vector3 look)
    {
        OrderLook = look;
        Set(OrderLookVar, look);
    }

    /// <summary>Graph làm xong việc id. Bỏ qua nếu đã có lệnh mới hoặc đã báo rồi.</summary>
    public void ReportDone(int id, bool success)
    {
        if (id != OrderId || _finishedId == id) return;
        _finishedId = id;
        _lastSucceeded = success;
        OrderFinished?.Invoke(this, id, success);
    }

    public void SetGuardTarget(GameObject suspect)
    {
        GuardTarget = suspect;
        Set(GuardTargetVar, suspect);
    }

    // ---------- Trạng thái cho Condition ----------

    /// <summary>Nghi phạm mà NPC đang nhắm (phe Suspect, còn sống, chưa đầu hàng), không có thì null.</summary>
    public NPC EnemyTarget
    {
        get
        {
            if (_npc == null || _npc.Target == null || !_npc.Target.TryGetComponent(out NPC enemy)) return null;
            return enemy.IsDead || enemy.IsSurrendered || enemy.Team == _npc.Team ? null : enemy;
        }
    }

    /// <summary>Đang thấy (hoặc vừa thấy trong AlertMemory giây) một nghi phạm chưa đầu hàng.</summary>
    public bool HasEnemyTarget => !IsDead && EnemyTarget != null && (_npc.CanSeeTarget || _npc.IsAlerted);

    // ---------- Hỗ trợ đấu súng (SquadSupport gọi) ----------

    private const float SupportMemory = 1.5f; // SquadSupport gọi lại mỗi 0.25 s chừng nào còn đụng địch
    private float _supportUntil = float.NegativeInfinity;
    private float _nextSupportVoice;

    /// <summary>Không dở việc: đang đi theo, đã xong lệnh, hoặc đứng canh mà đội không đang làm lệnh nào.</summary>
    private bool IsFree =>
        Order == TeammateOrder.Follow || IsOrderFinished
        || (Order == TeammateOrder.HoldAim && !(SquadController.Instance != null && SquadController.Instance.IsBusy));

    /// <summary>Chạy tới hỗ trợ được: rảnh, không canh nghi phạm, không yếu máu / choáng, chưa tự nhìn thấy địch.</summary>
    public bool MaySupport => !IsDead && IsFree && !IsLowHealth && !HasGuardTarget && !NPCStun.IsStunnedObject(gameObject)
                              && !(HasEnemyTarget && _npc.CanSeeTarget);

    /// <summary>
    /// Đội đang bị bắn: bỏ việc đang làm (lệnh, canh nghi phạm) để bắn trả. Yếu máu thì chỉ bắn trả tại chỗ (canRun = false).
    /// </summary>
    public bool MayReturnFire(out bool canRun)
    {
        canRun = !IsLowHealth;
        return !IsDead && !NPCStun.IsStunnedObject(gameObject);
    }

    /// <summary>
    /// suspect đang nổ súng vào mình / người chơi / đồng đội: ưu tiên cao nhất, nhắm nó ngay dù đang dở lệnh. Lệnh cũ giữ nguyên,
    /// xong trận thì graph làm tiếp.
    /// </summary>
    public void ReturnFire(NPC suspect)
    {
        if (suspect == null || !_npc.JoinFight(suspect.gameObject, true)) return;
        _supportUntil = Time.time + SupportMemory;
    }

    /// <summary>Đang chạy tới hỗ trợ bắn EnemyTarget (TeammateEngageAction tìm chỗ có đường bắn).</summary>
    public bool IsSupporting => HasEnemyTarget && Time.time < _supportUntil;

    /// <summary>Được gọi tới hỗ trợ bắn suspect.</summary>
    public void Support(NPC suspect)
    {
        if (suspect == null || !_npc.JoinFight(suspect.gameObject)) return;
        _supportUntil = Time.time + SupportMemory;
        if (Time.time < _nextSupportVoice) return;
        _nextSupportVoice = Time.time + 10f;
        Say($"Moving to support ({suspect.name}).", VoiceLine.Moving);
    }

    /// <summary>
    /// Đứng ở spot có chắn đường bắn của người chơi / đồng đội khác tới target không (chạy tới hỗ trợ thì đừng đứng trước nòng).
    /// </summary>
    public bool BlocksOthersFire(Vector3 spot, Vector3 target)
    {
        const float clearance = 0.7f;
        Vector3 body = spot + Vector3.up * 1.2f;
        Transform head = PlayerRig.Head;
        if (head != null && Blocks(head.position, target, body, clearance)) return true;
        foreach (Teammate other in Active)
            if (other != this && !other.IsDead && Blocks(NPCConditionUtils.EyeOf(other.gameObject), target, body, clearance)) return true;
        return false;
    }

    public bool HasGuardTarget
    {
        get
        {
            if (IsDead || GuardTarget == null) return false;
            return GuardTarget.TryGetComponent(out NPC suspect) && !suspect.IsDead && !suspect.IsRestrained;
        }
    }

    /// <summary>Có việc gấp hơn việc theo lệnh (lệnh mới, địch, canh nghi phạm): node làm việc tự thoát.</summary>
    public bool NeedsAttention(int orderId) => IsDead || orderId != OrderId || HasEnemyTarget || HasGuardTarget;

    // ---------- Mức đe dọa ----------

    /// <summary>
    /// Đánh giá nghi phạm: High khi đang chĩa súng vào người nó thấy (mục tiêu của nghi phạm luôn là cảnh sát / người chơi),
    /// vừa nổ súng trong RecentFireMemory giây hoặc đang rút / ném bom. Có súng mà không chĩa: Medium. Không súng: Low.
    /// </summary>
    public ThreatLevel AssessThreat(NPC suspect)
    {
        if (suspect == null || suspect.IsDead || suspect.IsSurrendered || suspect.IsRestrained) return ThreatLevel.None;
        if (suspect.Team == (_npc != null ? _npc.Team : Team.Police)) return ThreatLevel.None;

        NPCGrenadeThrower thrower = suspect.GetComponentInChildren<NPCGrenadeThrower>();
        if (thrower != null && thrower.IsBusy) return ThreatLevel.High;

        NPCWeaponHolder holder = suspect.GetComponentInChildren<NPCWeaponHolder>();
        if (holder == null || !holder.HasWeapon) return ThreatLevel.Low;
        if (FiredRecently(holder)) return ThreatLevel.High;
        if (holder.IsAiming && suspect.Target != null && suspect.CanSeeTarget) return ThreatLevel.High;
        return ThreatLevel.Medium;
    }

    /// <summary>Đủ đe dọa để nổ súng theo luật (AssessThreat >= FireAtThreat).</summary>
    public bool MayFireAt(NPC suspect) => AssessThreat(suspect) >= _fireAtThreat;

    /// <summary>Nghi phạm vừa nổ súng: bắn trả ngay, không chờ hô xong.</summary>
    public bool IsUnderFireFrom(NPC suspect)
    {
        if (suspect == null) return false;
        NPCWeaponHolder holder = suspect.GetComponentInChildren<NPCWeaponHolder>();
        return holder != null && FiredRecently(holder);
    }

    private bool FiredRecently(NPCWeaponHolder holder) => Time.time - holder.LastFireTime <= _recentFireMemory;

    // ---------- Vòng đời ----------

    /// <summary>Bộ thông số dùng chung đang gán (null = dùng giá trị Inspector).</summary>
    public TeammateStats Stats => _stats;

    /// <summary>Chép thông số từ Stats vào đồng đội lúc vào màn. Chỉ đọc asset (mọi đồng đội dùng chung).</summary>
    private void ApplyStats()
    {
        if (_stats == null) return;
        _lowHealthRatio = _stats.LowHealthRatio;
        _followDistance = _stats.FollowDistance;
        _fileSpacing = _stats.FileSpacing;
        _pointDistance = _stats.PointDistance;
        _runDistance = _stats.RunDistance;
        _shoutWait = _stats.ShoutWait;
        _burst = _stats.Burst;
        _fireInterval = _stats.FireInterval;
        _burstPause = _stats.BurstPause;
        _accuracy = _stats.Accuracy;
        _safetyRadius = _stats.SafetyRadius;
        _sideStep = _stats.SideStep;
        _fireAtThreat = _stats.FireAtThreat;
        _recentFireMemory = _stats.RecentFireMemory;
        _cornerDwell = _stats.CornerDwell;
        _maxCorners = _stats.MaxCorners;
        _pickLockTime = _stats.PickLockTime;
        _showPickProgress = _stats.ShowPickProgress;
        _guardDistance = _stats.GuardDistance;
        _restrainTime = _stats.RestrainTime;
        _mirrorTime = _stats.MirrorTime;
        _flashResistance = _stats.FlashResistance;
        _hitVoiceCooldown = _stats.HitVoiceCooldown;
    }

    private void Awake()
    {
        ApplyStats();
        _npc = GetComponent<NPC>();
        _locomotion = GetComponent<NPCLocomotion>();
        if (_locomotion != null)
        {
            _locomotion.UseStepTurn = false; // giữ cách xoay mượt khi ngắm súng
            _locomotion.UseFootPin = false;
        }
        _agent = GetComponent<BehaviorGraphAgent>();
        if (_npcVoice == null) _npcVoice = GetComponent<CharacterVoice>();
        if (_npcVoice != null) _npcVoice.Voice = _callSign; // Alpha / Bravo: chung câu, khác giọng
        _lookPoint = new GameObject($"{name}_LookPoint").transform;
        ApplyInvulnerable();
        // Được huấn luyện: flash (kể cả của chính đội) chỉ làm choáng nhẹ.
        NPCStun.For(gameObject).Resistance = _flashResistance;
        // Gặp cửa đóng trên đường đi thì dừng lại mở cửa, không đi xuyên cánh cửa.
        if (!TryGetComponent(out TeammateDoorPassage _)) gameObject.AddComponent<TeammateDoorPassage>();
        SquadSupport.Ensure(); // một người đụng địch thì người rảnh chạy tới hỗ trợ
        // Người chơi đi tới thì bước sang bên tránh đường (kể cả đang làm lệnh).
        if (_locomotion != null && !TryGetComponent(out TeammateMakeWay _)) gameObject.AddComponent<TeammateMakeWay>();
    }

    private void OnEnable()
    {
        Active.Add(this);
        Active.Sort((a, b) => a._slot.CompareTo(b._slot));
        _npc.OnDamaged.AddListener(OnDamaged);
        _npc.OnDied.AddListener(OnNpcDied);
    }

    private void OnDisable()
    {
        Active.Remove(this);
        _npc.OnDamaged.RemoveListener(OnDamaged);
        _npc.OnDied.RemoveListener(OnNpcDied);
    }

    /// <summary>Vào màn đi theo người chơi ngay (Follow Me) hay đứng tại chỗ chờ lệnh.</summary>
    public bool FollowPlayerOnStart
    {
        get => _followPlayerOnStart;
        set => _followPlayerOnStart = value;
    }

    private void Start()
    {
        if (_followPlayerOnStart)
        {
            GiveOrder(TeammateOrder.Follow); // vào màn là đi theo người chơi (Follow Me)
            return;
        }
        // Đứng tại chỗ chĩa súng về phía trước, chờ người chơi ra lệnh Follow Me / Move Forward / Cover Me.
        Vector3 look = transform.position + transform.forward * 3f + Vector3.up * 1.3f;
        GiveOrder(TeammateOrder.HoldAim, transform.position, look);
    }

    private void OnDestroy()
    {
        if (_lookPoint != null) Destroy(_lookPoint.gameObject);
    }

    private void OnValidate()
    {
        if (Application.isPlaying && _npc != null) ApplyInvulnerable();
    }

    private void Update()
    {
        if (GuardTarget != null && !HasGuardTarget) SetGuardTarget(null);
        UpdateInspectorTests();
    }

    // ---------- Test lệnh trong Inspector ----------

    private enum TestCmd { None, Follow, StackUp, OpenDoor, PickLock, ThrowFlash, Clear, FlashClear, Restrain, MoveTo, Cover, Mirror, Report }

    private static readonly TestCmd[] TestOrder =
    {
        TestCmd.Follow, TestCmd.StackUp, TestCmd.OpenDoor, TestCmd.PickLock, TestCmd.ThrowFlash, TestCmd.Clear, TestCmd.FlashClear,
        TestCmd.Restrain, TestCmd.MoveTo, TestCmd.Cover, TestCmd.Mirror, TestCmd.Report,
    };

    /// <summary>
    /// Ô test đang tick = lệnh đang chạy: giữ tick tới khi đội làm xong mới tự bỏ. Bỏ tick giữa chừng = hủy lệnh
    /// (cả đội đứng tại chỗ). Tick ô khác khi đang chạy = thay lệnh. Lệnh bị lệnh khác (menu, phím, đồng đội kia)
    /// thay thì ô cũng tự bỏ tick. Trạng thái hiện ở ô "Test Status".
    /// </summary>
    private void UpdateInspectorTests()
    {
        SquadController squad = SquadController.Instance;

        // 1. Theo dõi lệnh test đang chạy.
        if (_activeTest != TestCmd.None)
        {
            bool running = squad != null && squad.IsRunning(_activeSerial);
            if (!GetTest(_activeTest))
            {
                if (running) squad.Cancel();
                _testStatus = $"Đã hủy {_activeTest}";
                Debug.Log($"[{_callSign}] Test {_activeTest}: bỏ tick, hủy lệnh.", this);
                _activeTest = TestCmd.None;
            }
            else if (!running)
            {
                bool replaced = squad == null || squad.CommandSerial != _activeSerial;
                _testStatus = replaced ? $"{_activeTest}: bị lệnh khác thay" : $"Xong {_activeTest}";
                Debug.Log($"[{_callSign}] Test {_activeTest}: {(replaced ? "bị lệnh khác thay" : "xong")}, bỏ tick.", this);
                SetTest(_activeTest, false);
                _activeTest = TestCmd.None;
            }
            else
            {
                _testStatus = squad.WaitingForPlayer
                    ? $"Đang chạy {_activeTest}: chờ người chơi mở / phá cửa (bỏ tick để hủy)"
                    : $"Đang chạy {_activeTest}... (bỏ tick để hủy)";
            }
        }

        // 2. Ô mới được tick (khác ô đang chạy).
        TestCmd next = TestCmd.None;
        foreach (TestCmd c in TestOrder)
            if (c != _activeTest && GetTest(c)) { next = c; break; }
        if (next == TestCmd.None) return;

        // Chỉ giữ tick ô mới (lệnh mới thay lệnh cũ).
        foreach (TestCmd c in TestOrder) SetTest(c, c == next);
        _activeTest = TestCmd.None;
        if (!StartTest(next, out string error))
        {
            SetTest(next, false);
            _testStatus = $"{next}: không ra được lệnh ({error})";
            return;
        }
        _activeTest = next;
        _activeSerial = SquadController.Instance.CommandSerial;
        _testStatus = $"Đang chạy {next}... (bỏ tick để hủy)";
    }

    private bool StartTest(TestCmd test, out string error)
    {
        error = null;
        SquadController squad = SquadController.GetOrCreate();
        SquadCommand cmd = test switch
        {
            TestCmd.Follow => SquadCommand.FallIn,
            TestCmd.StackUp => SquadCommand.StackUp,
            TestCmd.OpenDoor => SquadCommand.OpenDoor,
            TestCmd.PickLock => SquadCommand.PickLock,
            TestCmd.ThrowFlash => SquadCommand.ThrowFlash,
            TestCmd.Restrain => SquadCommand.Restrain,
            TestCmd.MoveTo => SquadCommand.MoveTo,
            TestCmd.Cover => SquadCommand.Cover,
            TestCmd.Mirror => SquadCommand.Mirror,
            TestCmd.Report => SquadCommand.ReportStatus,
            _ => SquadCommand.OpenAndClear,
        };

        // Lệnh không cần cửa: Đi theo, Báo cáo, Còng / Di chuyển / Yểm trợ (theo Test Point).
        if (!SquadController.NeedsDoor(cmd))
        {
            Vector3 point = TestPoint();
            Vector3? issuer = cmd == SquadCommand.Restrain ? point : null;
            if (cmd == SquadCommand.Cover) point += Vector3.up * 1.3f;
            if (squad.Issue(cmd, null, null, issuer, this, point)) return true;
            error = squad.LastRejectReason;
            return false;
        }

        DoorController door = _testDoor != null ? _testDoor : squad.FindDoorNear(transform.position, 15f);
        if (door == null)
        {
            error = "không có cửa nào đủ điểm stack/clear trong 15 m, gán Test Door";
            Debug.LogWarning($"[{_callSign}] Test lệnh {cmd}: {error}.", this);
            return false;
        }
        // Test: bỏ qua kiểm tra người chơi đứng đúng phía cửa (coi như ra lệnh từ chỗ stack).
        // Đồng đội đang được test là người thực hiện (mở cửa, phá khóa, ném flash, đi / vào phòng trước).
        Vector3? from = door.stackLeft != null ? door.stackLeft.position : null;
        if (squad.Issue(cmd, door, test == TestCmd.FlashClear, from, this)) return true;
        error = squad.LastRejectReason;
        return false;
    }

    /// <summary>Test Point, không có thì 4 m trước mặt (trên NavMesh).</summary>
    private Vector3 TestPoint()
    {
        if (_testPoint != null) return _testPoint.position;
        Vector3 p = transform.position + transform.forward * 4f;
        return NavMesh.SamplePosition(p, out NavMeshHit hit, 2f, NavMesh.AllAreas) ? hit.position : transform.position;
    }

    private bool GetTest(TestCmd c) => c switch
    {
        TestCmd.Restrain => _testRestrain,
        TestCmd.MoveTo => _testMoveTo,
        TestCmd.Cover => _testCover,
        TestCmd.Mirror => _testMirror,
        TestCmd.Report => _testReport,
        TestCmd.Follow => _testFollow,
        TestCmd.StackUp => _testStackUp,
        TestCmd.OpenDoor => _testOpenDoor,
        TestCmd.PickLock => _testPickLock,
        TestCmd.ThrowFlash => _testThrowFlash,
        TestCmd.Clear => _testClear,
        TestCmd.FlashClear => _testFlashClear,
        _ => false,
    };

    private void SetTest(TestCmd c, bool value)
    {
        switch (c)
        {
            case TestCmd.Follow: _testFollow = value; break;
            case TestCmd.StackUp: _testStackUp = value; break;
            case TestCmd.OpenDoor: _testOpenDoor = value; break;
            case TestCmd.PickLock: _testPickLock = value; break;
            case TestCmd.ThrowFlash: _testThrowFlash = value; break;
            case TestCmd.Clear: _testClear = value; break;
            case TestCmd.FlashClear: _testFlashClear = value; break;
            case TestCmd.Restrain: _testRestrain = value; break;
            case TestCmd.MoveTo: _testMoveTo = value; break;
            case TestCmd.Cover: _testCover = value; break;
            case TestCmd.Mirror: _testMirror = value; break;
            case TestCmd.Report: _testReport = value; break;
        }
    }

    private void ApplyInvulnerable()
    {
        if (_npc != null) _npc.Invulnerable = _invulnerable;
    }

    private void OnDamaged(float amount)
    {
        if (IsDead || Time.time < _nextHitVoice) return;
        _nextHitVoice = Time.time + _hitVoiceCooldown;
        Say("I'm hit!", VoiceLine.Hit);
    }

    private void OnNpcDied()
    {
        ClearLook();
        OnDied?.Invoke();
        Died?.Invoke(this);
    }

    // ---------- Nhìn / người chơi ----------

    /// <summary>Đứng yên thì quay mặt về point (NPCLocomotion.LookTarget).</summary>
    public void LookAt(Vector3 point)
    {
        _lookPoint.position = point;
        if (_locomotion != null) _locomotion.LookTarget = _lookPoint;
    }

    public void ClearLook()
    {
        if (_locomotion != null) _locomotion.LookTarget = null;
    }

    /// <summary>
    /// Chỗ đứng theo đội hình hiện tại của đội (SquadController.Formation), hướng = PlayerHeading (hướng người chơi
    /// đang đi / nhìn, đã làm mượt nên quay đầu nhìn quanh không làm cả đội chạy vòng):
    /// - Follow Me    : hàng một SAU lưng người chơi: người 1 (A) cách FollowDistance, người 2 (B) sau người 1 FileSpacing.
    /// - Move Forward : hàng một PHÍA TRƯỚC người chơi: người 2 cách FollowDistance, người 1 dẫn đầu xa hơn FileSpacing.
    /// - Cover Me     : người 1 đi trước PointDistance, người 2 đi sau FollowDistance (quay mặt ra sau canh hậu).
    /// Vướng tường thì dừng trước chỗ vướng; sát tường quá thì xoay dần sang 2 bên tìm chỗ trống. Đã kẹp vào NavMesh.
    /// Chỉ còn một người thì người đó đứng ở vị trí gần người chơi nhất của đội hình.
    /// </summary>
    public bool TryGetFollowSlot(out Vector3 slot)
    {
        slot = transform.position;
        Transform head = PlayerRig.Head;
        if (head == null || !NavMesh.SamplePosition(head.position - Vector3.up * 1.2f, out NavMeshHit feetHit, 2f, NavMesh.AllAreas))
            return false;
        Vector3 feet = feetHit.position;
        SquadController squad = SquadController.Instance;
        SquadFormation formation = squad != null ? squad.Formation : SquadFormation.FollowMe;
        Vector3 fwd = squad != null ? squad.PlayerHeading : FlatDir(head.forward);

        int rank = FormationRank(out int count);
        InSingleFile = formation == SquadFormation.FollowMe;
        FollowFacesBack = formation == SquadFormation.CoverMe && rank == 1;
        Vector3 wanted;
        switch (formation)
        {
            case SquadFormation.MoveForward:
            {
                Vector3 near = Toward(feet, fwd, _followDistance);
                wanted = rank == 0 && count > 1 ? Toward(near, fwd, _fileSpacing) : near;
                break;
            }
            case SquadFormation.CoverMe:
                wanted = rank == 0 ? Toward(feet, fwd, _pointDistance) : Toward(feet, -fwd, _followDistance);
                break;
            default:
            {
                Vector3 first = Toward(feet, -fwd, _followDistance);
                wanted = rank == 0 ? first : Toward(first, -fwd, _fileSpacing);
                break;
            }
        }
        slot = NavMesh.SamplePosition(wanted, out NavMeshHit hit, 0.5f, NavMesh.AllAreas) ? hit.position : feet;
        return true;
    }

    /// <summary>Đội hình gần nhất có phải hàng một sau lưng người chơi (Follow Me).</summary>
    public bool InSingleFile { get; private set; }

    /// <summary>Đứng vào chỗ đội hình rồi thì quay mặt ra SAU lưng người chơi (người đi sau của Cover Me canh hậu).</summary>
    public bool FollowFacesBack { get; private set; }

    /// <summary>Thứ tự trong đội hình: 0 = người 1 (Slot nhỏ nhất còn sống), 1 = người 2. count = số người còn sống.</summary>
    private int FormationRank(out int count)
    {
        int rank = 0;
        count = 0;
        foreach (Teammate t in Active)
        {
            if (t == null || t.IsDead) continue;
            count++;
            if (t != this && (t._slot < _slot || (t._slot == _slot && Active.IndexOf(t) < Active.IndexOf(this)))) rank++;
        }
        return Mathf.Min(rank, 1);
    }

    /// <summary>
    /// Điểm cách from distance m theo dir, đi được trên NavMesh. Vướng tường sớm (chưa được nửa đường) thì thử lệch
    /// 35° / 70° sang 2 bên, lấy hướng đi được xa nhất.
    /// </summary>
    private static Vector3 Toward(Vector3 from, Vector3 dir, float distance)
    {
        Vector3 best = ReachableToward(from, from + dir * distance);
        float bestDist = Vector3.Distance(from, best);
        if (bestDist >= distance * 0.5f) return best;
        foreach (float angle in new[] { 35f, -35f, 70f, -70f })
        {
            Vector3 d = Quaternion.Euler(0f, angle, 0f) * dir;
            Vector3 p = ReachableToward(from, from + d * distance);
            float dist = Vector3.Distance(from, p);
            if (dist > bestDist + 0.05f) { best = p; bestDist = dist; }
        }
        return best;
    }

    private static Vector3 FlatDir(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward;
    }

    /// <summary>Điểm sau lưng người chơi distance m, lệch ngang side m (dương = bên phải người chơi).</summary>
    public bool TryGetBehindPlayer(float distance, float side, out Vector3 point)
    {
        point = transform.position;
        Transform head = PlayerRig.Head;
        if (head == null) return false;
        Vector3 fwd = head.forward;
        fwd.y = 0f;
        fwd = fwd.sqrMagnitude > 0.001f ? fwd.normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        // Chân người chơi trên NavMesh (đầu cao ~1.6 m nên dò rộng theo chiều dọc).
        Vector3 basePos = head.position - Vector3.up * 1.2f;
        if (!NavMesh.SamplePosition(basePos, out NavMeshHit feet, 2f, NavMesh.AllAreas)) return false;
        Vector3 wanted = ReachableToward(feet.position, feet.position - fwd * distance + right * side);
        // Sát tường sau lưng: đứng ngang bên cạnh người chơi.
        if (Vector3.Distance(wanted, feet.position) < 0.7f && Mathf.Abs(side) > 0.01f)
            wanted = ReachableToward(feet.position, feet.position + right * (Mathf.Sign(side) * Mathf.Max(1f, Mathf.Abs(side) * 1.5f)));
        point = NavMesh.SamplePosition(wanted, out NavMeshHit hit, 0.5f, NavMesh.AllAreas) ? hit.position : feet.position;
        return true;
    }

    /// <summary>Đi thẳng từ from tới to trên NavMesh; vướng tường / mép thì dừng trước chỗ vướng 0.3 m.</summary>
    private static Vector3 ReachableToward(Vector3 from, Vector3 to)
    {
        if (!NavMesh.Raycast(from, to, out NavMeshHit block, NavMesh.AllAreas)) return to;
        Vector3 back = from - block.position;
        return back.magnitude > 0.35f ? block.position + back.normalized * 0.3f : from;
    }

    // ---------- Giao chiến: không hô hàng ----------
    // Chỉ NGƯỜI CHƠI hô đầu hàng. Đồng đội không hô, không ra lệnh tuân thủ (Compliance) cho nghi phạm / con tin:
    // thấy nghi phạm thì chĩa súng yểm trợ, chỉ bắn khi nó đe dọa (MayFireAt) sau ShoutWait giây phản xạ.

    /// <summary>Ghi lúc bắt đầu chĩa súng vào nghi phạm này (lần đầu). Không hô, không phát tiếng.</summary>
    public void MarkEngaged(NPC suspect)
    {
        if (suspect != null && !_shouted.ContainsKey(suspect)) _shouted[suspect] = Time.time;
    }

    /// <summary>Lúc bắt đầu chĩa súng vào nghi phạm này (MarkEngaged lần đầu); chưa thì false.</summary>
    public bool TryGetEngageTime(NPC suspect, out float time)
    {
        time = 0f;
        return suspect != null && _shouted.TryGetValue(suspect, out time);
    }

    // ---------- An toàn đường đạn ----------

    /// <summary>
    /// Người chơi hoặc đồng đội khác nằm trong "ống" bán kính SafetyRadius từ from tới to thì không bắn.
    /// Dùng vị trí thân (không cần collider) nên đúng cả khi rig VR không có collider thân.
    /// blockerPos: vị trí người chắn để bước ngang tránh ra.
    /// </summary>
    public bool IsLineOfFireClear(Vector3 from, Vector3 to, out Vector3 blockerPos)
    {
        blockerPos = default;
        const float bodyRadius = 0.25f;
        float limit = _safetyRadius + bodyRadius;

        Transform head = PlayerRig.Head;
        if (head != null)
        {
            foreach (Vector3 p in new[] { head.position, head.position - Vector3.up * 0.6f, head.position - Vector3.up * 1.1f })
                if (Blocks(from, to, p, limit)) { blockerPos = p; return false; }
        }
        foreach (Teammate other in Active)
        {
            if (other == this || other.IsDead) continue;
            Vector3 c = NPCConditionUtils.CenterOf(other.gameObject);
            foreach (Vector3 p in new[] { c, c + Vector3.up * 0.5f })
                if (Blocks(from, to, p, limit)) { blockerPos = p; return false; }
        }
        return true;
    }

    private static bool Blocks(Vector3 a, Vector3 b, Vector3 p, float limit)
    {
        Vector3 ab = b - a;
        float len2 = ab.sqrMagnitude;
        if (len2 < 1e-6f) return false;
        float t = Vector3.Dot(p - a, ab) / len2;
        if (t <= 0f || t >= 1f) return false; // sau lưng người bắn / sau mục tiêu
        return Vector3.Distance(p, a + ab * t) <= limit;
    }

    // ---------- Giọng nói ----------

    /// <summary>
    /// Nói câu voiceLine bằng giọng của đồng đội (clip trong Voice Officer, chưa có clip thì im). text chỉ để log và
    /// phát qua OnSay.
    /// </summary>
    public void Say(string text, VoiceLine voiceLine, VoiceLine? fallback = null)
    {
        Debug.Log($"[{_callSign}] {text}", this);
        OnSay?.Invoke(text);
        if (_npcVoice != null && !_npcVoice.Play(voiceLine) && fallback is VoiceLine other) _npcVoice.Play(other);
    }

    // ---------- INPCRole (NPC hỏi qua interface, không biết Teammate) ----------

    /// <summary>Rảnh tay (không địch, không canh nghi phạm) và đang đi theo / đã làm xong lệnh.</summary>
    bool INPCRole.MayAttendNoise => !HasEnemyTarget && !HasGuardTarget && IsFree;

    bool INPCRole.IsRelaxed => !HasEnemyTarget && !HasGuardTarget;

    /// <summary>Đứng canh chỗ (HoldAim: lệnh xong / chờ lệnh) mà không có địch / không canh ai.</summary>
    bool INPCRole.MayLowerGun => Order == TeammateOrder.HoldAim && !HasEnemyTarget && !HasGuardTarget;

    void INPCRole.Speak(VoiceLine line) => Say(line.ToString(), line);

    // ---------- Câu nói sẵn ----------

    public void SayDoorLocked() => Say("Door is locked.", VoiceLine.DoorLocked);
    public void SayRoomClear() => Say("Room clear!", VoiceLine.RoomClear);
    public void SayAck() => Say("Copy.", VoiceLine.Ack);
    public void SayPicking() => Say("Picking the lock, cover me.", VoiceLine.Moving);
    public void SayUnlocked() => Say("Lock's picked.", VoiceLine.DoorOpened);
    public void SayFlashOut() => Say("Flashbang out!", VoiceLine.FlashOut);
    public void SayContact() => Say("Contact!", VoiceLine.Contact);
    public void SayStacked() => Say("Stacked up.", VoiceLine.Stacked);
    public void SayMoving() => Say("Moving.", VoiceLine.Moving);
    public void SayRestraining() => Say("Restraining.", VoiceLine.Restraining);
    public void SayPersonDetected() => Say("Person detected!", VoiceLine.PersonDetected);
    public void SayCuffsOn() => Say("Cuffs on!", VoiceLine.CuffsOn);

    /// <summary>Báo kết quả soi gương dưới cửa.</summary>
    public void SayMirror(int suspects, int civilians)
    {
        if (suspects > 0 && civilians > 0)
            Say($"I see suspects. {suspects} suspect(s), {civilians} civilian(s).", VoiceLine.MirrorMixed, VoiceLine.MirrorSuspects);
        else if (suspects > 0)
            Say($"I see suspects. {suspects} suspect(s).", suspects > 1 ? VoiceLine.MirrorTwoSuspects : VoiceLine.MirrorSuspects,
                VoiceLine.MirrorSuspects);
        else if (civilians > 0)
            Say($"Civilians inside. {civilians} civilian(s).", civilians > 1 ? VoiceLine.MirrorTwoCivilians : VoiceLine.MirrorCivilians,
                VoiceLine.MirrorCivilians);
        else Say("Looks clear.", VoiceLine.MirrorClear);
    }

    private void Set<T>(string variable, T value)
    {
        if (_agent != null) _agent.SetVariableValue(variable, value);
    }
}
