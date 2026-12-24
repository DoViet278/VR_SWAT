using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using VRSwat.Doors;
using VRSwat.Tutorial;

/// <summary>Lệnh người chơi ra cho cả đội (menu lệnh VR, phím test hoặc checkbox test trên Teammate).</summary>
public enum SquadCommand
{
    FallIn,
    StackUp,
    /// <summary>Xông vào: mở cửa (khóa thì phá khóa nếu AutoPickLock, không thì chờ người chơi) -> (flash) -> clear phòng.</summary>
    OpenAndClear,
    /// <summary>Phá khóa + xông vào: luôn phá khóa nếu cửa khóa -> mở -> (flash) -> clear phòng.</summary>
    BreachAndClear,
    /// <summary>Chỉ mở cửa rồi chĩa súng vào phòng (cửa khóa thì báo).</summary>
    OpenDoor,
    /// <summary>Chỉ phá khóa rồi về chỗ stack giữ súng.</summary>
    PickLock,
    /// <summary>Mở cửa (nếu đang đóng, không khóa) rồi ném lựu đạn choáng vào phòng, không vào.</summary>
    ThrowFlash,
    // Chỉ thêm vào cuối.
    /// <summary>Còng người đã đầu hàng gần điểm chỉ (người được chỉ định / gần nhất còng, người kia canh).</summary>
    Restrain,
    /// <summary>Cả đội đi lần lượt tới điểm chỉ.</summary>
    MoveTo,
    /// <summary>Cả đội đứng tại chỗ chĩa súng vào điểm chỉ.</summary>
    Cover,
    /// <summary>Stack up rồi soi gương dưới khe cửa, báo trong phòng có ai (SquadController.LastMirror).</summary>
    Mirror,
    /// <summary>Báo cáo: số nghi phạm còn / đã còng, con tin còn / đã cứu, máu đội.</summary>
    ReportStatus,
    /// <summary>Move Forward: hai đồng đội đi hàng một PHÍA TRƯỚC người chơi (FallIn là Follow Me: hàng một sau lưng).</summary>
    MoveForward,
    /// <summary>Cover Me: người 1 đi trước người chơi, người 2 đi sau (canh hậu).</summary>
    CoverMe,
    /// <summary>
    /// Open Door and Throw Flash: người gần cửa nhất mở cửa (không ném), cửa mở xong người còn lại ném lựu đạn choáng
    /// vào phòng; không xông vào.
    /// </summary>
    OpenAndFlash,
    /// <summary>
    /// Open, Flash and Clear: như OpenAndClear nhưng luôn ném flash trước khi vào (không phụ thuộc FlashFirst). Người đi
    /// trước đứng phía bản lề ném flash, người đi sau đứng phía tay nắm mở cửa rồi vào phòng trước.
    /// </summary>
    OpenFlashAndClear,
}

/// <summary>Đội hình khi đi theo người chơi (lệnh Follow Me / Move Forward / Cover Me).</summary>
public enum SquadFormation
{
    /// <summary>Hàng một sau lưng người chơi.</summary>
    FollowMe,
    /// <summary>Hàng một phía trước người chơi.</summary>
    MoveForward,
    /// <summary>Người 1 phía trước, người 2 phía sau.</summary>
    CoverMe,
}

/// <summary>Một dòng của menu lệnh (SquadController.BuildMenu): lệnh, cửa / điểm nó nhắm tới, ra được ngay không.</summary>
public struct SquadMenuItem
{
    public SquadCommand Command;
    public DoorController Door;
    /// <summary>Cuff Them: người cần còng.</summary>
    public GameObject Target;
    public Vector3? Point;
    public bool Usable;
}

/// <summary>Kết quả lần soi gương dưới cửa gần nhất.</summary>
public struct MirrorReport
{
    public DoorController Door;
    public int Suspects;
    public int Civilians;
    public float Time;
}

/// <summary>
/// Điều phối 2 đồng đội: lo KHI NÀO làm gì. Chia lệnh thành việc đơn lẻ, giao bằng Teammate.GiveOrder và chờ
/// Teammate.ReportDone. Graph của từng đồng đội lo LÀM THẾ NÀO.
///
/// Kịch bản menu VR (BuildMenu): FOLLOW ME / MOVE FORWARD / COVER ME luôn có; gần cửa đóng có OPEN DOOR (người gần cửa
/// nhất mở), OPEN DOOR AND THROW FLASH (người gần cửa nhất mở, người còn lại ném flash khi cửa đã mở), OPEN AND CLEAR
/// (mở rồi vào quét phòng, không flash) và OPEN, FLASH AND CLEAR (mở, ném flash, vào quét phòng); cửa đã mở có THROW FLASH (người KHÔNG mở cửa ném) + CLEAR ROOM; gần con tin / nghi phạm đã đầu hàng có
/// CUFF THEM (người gần nhất còng, xong về báo "Cuffs on!"). Clear xong cả đội về gần người chơi, báo "Room clear!"
/// (phòng không còn ai) hoặc "Person detected!" (còn nghi phạm / con tin).
///
/// - Fall in        : Follow Me: hàng một sau lưng người chơi (việc mặc định khi vào màn). Move Forward: hàng một phía
///                    trước. Cover Me: người 1 trước, người 2 sau (Formation, Teammate.TryGetFollowSlot).
/// - Stack up       : A -> door.stackLeft, B -> door.stackRight, đi lần lượt (MoveOneByOne; lệnh có mở cửa thì đi cùng lúc); tới nơi thì chĩa súng vào
///                    giữa cửa. Tín hiệu SquadStacked.
/// - Lệnh test trên một Teammate: đồng đội đó (Lead) là người mở cửa / phá khóa / ném flash / đi và vào trước.
/// - Open door      : stack up -> A mở cửa -> cả hai chĩa súng vào phòng. Cửa khóa: A tới lắc tay nắm (không tự mở được),
///                    cả đội về với người chơi, A báo "Door is locked." (SquadDoorLocked) để người chơi tự mở.
/// - Pick lock      : stack up -> A tới ổ khóa, ngồi phá khóa, xong về chỗ stack. B yểm trợ (chĩa súng vào cửa).
/// - Throw flash    : stack up -> (A mở cửa) -> B ném lựu đạn choáng vào giữa phòng -> cả hai chĩa súng vào phòng.
/// - Open and clear : stack up -> mở cửa (khóa: phá khóa nếu AutoPickLock, không thì chờ người chơi mở / phá) ->
///                    (B ném flash) -> Entry.
/// - Breach and clear: như Open and clear nhưng luôn phá khóa.
/// - Slicing the pie: chỉ khi không ném flash: trước khi vào, đứng ở chỗ stack quét nhanh súng qua khe cửa (SlicePieTime giây).
/// - Có flash       : người ĐI TRƯỚC đứng phía BẢN LỀ và ném flash, người ĐI SAU đứng phía TAY NẮM và mở cửa (AssignFlashRoles),
///                    không cố định A / B: gán cứng thì hai người phải đổi chỗ, chặn nhau trong hành lang hẹp. Lệnh test
///                    trên một Teammate: đồng đội đó là người đi trước. Bị chặn đường lúc xếp chỗ: đổi vai (StackByRole).
/// - Entry          : người phía tay nắm vào trước, qua khỏi mặt cửa (ít nhất EntryGap) thì người phía bản lề vào. Cánh cửa mở vào phòng: Cross (cắt
///                    chéo); mở ra phía đội: Button-hook (móc vào phía mình). Mỗi người lần lượt chĩa súng vào các góc
///                    phòng phía mình (TeammateRoomCorners hoặc tự dò). Cả hai quét xong và 2 s liền không ai thấy địch
///                    -> SquadRoomClear, đếm người trong phòng, về gần người chơi báo "Room clear!" / "Person detected!".
/// - Flash của đội  : bom rời tay thì cả đội đứng nép chỗ stack chờ nổ (tối đa FlashBangMaxWait giây), nổ là vào ngay;
///                    TurnAwayFromFlash: quay mặt khỏi cửa trong lúc chờ.
/// - Đồng đội KHÔNG hô đầu hàng (chỉ người chơi hô): gặp nghi phạm thì chĩa súng yểm trợ, chỉ bắn khi nó đe dọa.
/// - Restrain       : chỉ người đã đầu hàng. Người chỉ định / gần nhất tới sau lưng, còng 2-3 s; người kia
///                    canh. Xong về gần người chơi báo "Cuffs on!".
///                    AutoRestrain: canh nghi phạm an toàn AutoRestrainDelay giây thì tự còng.
/// - Move to        : đi lần lượt tới điểm chỉ. Cover: đứng tại chỗ chĩa súng vào điểm chỉ.
/// - Mirror         : stack up, quỳ ở chân cửa soi gương dưới khe, báo trong phòng có ai (LastMirror).
/// - Report status  : báo số nghi phạm / con tin còn lại / đã còng, máu đội (LastStatus).
/// - Mỗi bước có timeout (không tính lúc đồng đội đang giao chiến / canh nghi phạm).
/// - NPC địch đầu hàng: giao canh cho đồng đội gần nhất trong 10 m; bị còng / chết thì xóa.
///
/// Menu lệnh VR: VRSwat.Squad.SquadCommandMenuInput trên XR Origin (giữ X / A). API: Issue(cmd, door, flashFirst) và CanIssue(...).
/// Phím test: 1 Stack up, 2 Open and clear, 3 Breach and clear, 4 Fall in, 5 Open door, 6 Pick lock, 7 Throw flash,
/// G bật/tắt flash (cửa = cửa gần người chơi nhất có điểm stack, người chơi đứng đúng phía stack).
/// </summary>
[DisallowMultipleComponent]
public class SquadController : MonoBehaviour
{
    [Header("Đồng đội (trống = tự tìm Teammate trong scene theo Slot)")]
    [Tooltip("A: đi bên trái, người mở cửa / phá khóa.")]
    [SerializeField] private Teammate _alpha;
    [Tooltip("B: đi bên phải, người ném flashbang.")]
    [SerializeField] private Teammate _bravo;

    [Header("Thời gian (giây)")]
    [Tooltip("Mỗi bước di chuyển tối đa ngần này giây.")]
    [SerializeField] private float _stepTimeout = 10f;
    [Tooltip("Stack up: đồng đội di chuyển lần lượt (người sau chờ người trước tới chỗ rồi mới đi). Tắt: đi cùng lúc.")]
    [SerializeField] private bool _moveOneByOne = true;
    // Tên field mới (không FormerlySerializedAs): giá trị cũ lưu trong scene (0.4 / 1.5 / 1.5 / 4 s) không còn đè lên.
    [Tooltip("Người thứ hai vào phòng sau người đầu ít nhất ngần này giây, và chỉ khi người đầu đã qua mặt cửa (không chen nhau trong khung cửa).")]
    [SerializeField] private float _entryGap = 0.2f;
    [Tooltip("Quét góc xong, ngần này giây liền không ai thấy địch thì báo phòng an toàn.")]
    [SerializeField] private float _roomClearQuiet = 2f;

    [Header("Cửa khóa")]
    [Tooltip("Xông vào (Open and clear) gặp cửa khóa: đồng đội tự phá khóa. Tắt: báo cửa khóa và chờ người chơi mở / phá.")]
    [SerializeField] private bool _autoPickLock = true;

    [Header("Canh nghi phạm / còng")]
    [Tooltip("NPC đầu hàng trong bán kính này thì đồng đội gần nhất tới canh.")]
    [SerializeField] private float _guardRadius = 10f;
    [Tooltip("Lệnh Còng: tìm người đã đầu hàng trong khoảng này quanh điểm chỉ (m).")]
    [SerializeField] private float _restrainRange = 12f;
    [Tooltip("Canh một nghi phạm đã đầu hàng an toàn (không còn địch) AutoRestrainDelay giây thì tự còng.")]
    [SerializeField] private bool _autoRestrain;
    [SerializeField] private float _autoRestrainDelay = 5f;

    [Header("Xông vào")]
    [Tooltip("Slicing the pie (chỉ khi KHÔNG ném flash): trước khi vào, ngần này giây quét súng nhanh qua khe cửa. 0 = tắt.")]
    [SerializeField] private float _slicePieTime = 0.5f;
    [Tooltip("Ném flash xong: chờ flash nổ tối đa ngần này giây, nổ là vào phòng NGAY (không chờ thêm).")]
    [SerializeField] private float _flashBangMaxWait = 2.5f;
    [Tooltip("Chờ flash nổ thì quay mặt khỏi cửa (rồi quay lại). Tắt: đứng nép chỗ stack giữ súng vào cửa, nổ là vào.")]
    [SerializeField] private bool _turnAwayFromFlash;

    [Header("Soi gương dưới cửa")]
    [Tooltip("Không có TeammateRoomCorners.roomVolume: đếm người trong khoảng này phía bên kia cửa (m).")]
    [SerializeField] private float _mirrorRange = 8f;

    [Header("Chọn cửa")]
    [Tooltip("Chọn cửa trong khoảng này (m) quanh người chơi (menu lệnh VR, phím test).")]
    [SerializeField] private float _doorRange = 6f;

    [Header("Menu theo ngữ cảnh / báo cáo")]
    [Tooltip("Người chơi cách con tin / nghi phạm đã đầu hàng dưới ngần này (m) thì menu có CUFF THEM.")]
    [SerializeField] private float _cuffMenuRange = 3f;
    [Tooltip("Clear phòng / còng xong: đồng đội về cách người chơi dưới ngần này (m) rồi mới báo cáo.")]
    [SerializeField] private float _reportDistance = 2.5f;

    [Header("Hướng đi của người chơi (đội hình)")]
    [Tooltip("Người chơi đứng yên quay đầu lệch hướng đội hình quá ngần này (độ) thì đội hình mới xoay theo.")]
    [SerializeField] private float _headingDeadZone = 35f;
    [Tooltip("Đội hình xoay theo người chơi tối đa ngần này độ / giây.")]
    [SerializeField] private float _headingTurnSpeed = 150f;

    [Header("Test")]
    [Tooltip("Phím 1 Stack up, 2 Open and clear, 3 Breach and clear, 4 Fall in, 5 Open door, 6 Pick lock, 7 Throw flash, G bật/tắt flash.")]
    [SerializeField] private bool _testKeys = true;
    [Tooltip("+ Flashbang first cho Open / Breach and clear.")]
    [SerializeField] private bool _flashFirst;
    [Tooltip("Đồng đội bất tử (bật cho phòng 8-9 của tutorial).")]
    [SerializeField] private bool _invulnerable;

    [Header("Events")]
    [Tooltip("Một đồng đội chết: thua màn.")]
    public UnityEvent<Teammate> OnTeammateDown;
    public UnityEvent<DoorController> OnStacked;
    public UnityEvent<DoorController> OnDoorLocked;
    public UnityEvent<DoorController> OnDoorUnlocked;
    public UnityEvent<DoorController> OnRoomClear;

    public static SquadController Instance { get; private set; }

    /// <summary>Kết quả soi gương gần nhất (Door null = chưa soi lần nào).</summary>
    public MirrorReport LastMirror { get; private set; }

    /// <summary>Câu báo cáo tình hình gần nhất (lệnh ReportStatus).</summary>
    public string LastStatus { get; private set; }

    public bool AutoRestrain
    {
        get => _autoRestrain;
        set => _autoRestrain = value;
    }

    /// <summary>Lệnh cần chọn cửa (các lệnh khác dùng điểm chỉ hoặc không cần gì).</summary>
    public static bool NeedsDoor(SquadCommand cmd) => cmd switch
    {
        SquadCommand.FallIn or SquadCommand.MoveForward or SquadCommand.CoverMe or SquadCommand.Restrain or SquadCommand.MoveTo
            or SquadCommand.Cover or SquadCommand.ReportStatus => false,
        _ => true,
    };

    /// <summary>Lệnh đi theo người chơi theo đội hình (Follow Me / Move Forward / Cover Me).</summary>
    public static bool IsFollowCommand(SquadCommand cmd) =>
        cmd == SquadCommand.FallIn || cmd == SquadCommand.MoveForward || cmd == SquadCommand.CoverMe;

    /// <summary>Đội hình đi theo người chơi hiện tại (lệnh Follow Me / Move Forward / Cover Me gần nhất).</summary>
    public SquadFormation Formation { get; private set; } = SquadFormation.FollowMe;

    /// <summary>
    /// Hướng đội hình (mặt phẳng ngang, đã chuẩn hoá): người chơi đang đi thì theo hướng đi; đứng yên thì theo hướng
    /// nhìn nhưng chỉ xoay khi lệch quá HeadingDeadZone (nhìn quanh không làm cả đội chạy vòng quanh).
    /// </summary>
    public Vector3 PlayerHeading => _hasHeading ? _heading : FallbackHeading();

    /// <summary>Clear phòng gần nhất: cửa và số người (nghi phạm + con tin còn sống) thấy trong phòng.</summary>
    public DoorController LastClearedDoor { get; private set; }
    public int LastRoomPeople { get; private set; } = -1;

    /// <summary>Đồng đội đã mở cửa (lệnh Open Door) theo từng cửa: Throw Flash giao cho người còn lại.</summary>
    public Teammate OpenedBy(DoorController door) =>
        door != null && _openedBy.TryGetValue(door, out Teammate t) ? Alive(t) : null;

    private readonly Dictionary<DoorController, Teammate> _openedBy = new();
    private Vector3 _heading = Vector3.forward;
    private bool _hasHeading;
    private bool _headingTurning;
    private Vector3 _lastPlayerPos;
    private Vector3 _playerVelocity;

    /// <summary>Lệnh cần một điểm chỉ (tia tay cầm / hướng nhìn).</summary>
    public static bool NeedsPoint(SquadCommand cmd) => cmd == SquadCommand.MoveTo || cmd == SquadCommand.Cover;

    private readonly Dictionary<GameObject, float> _guardSince = new(); // nghi phạm -> lúc bắt đầu được canh
    private Coroutine _routine;
    private Teammate _lead; // người thực hiện lệnh do test chỉ định (null = mặc định: A mở cửa, B ném flash)
    private Teammate _doorman; // lệnh có flash: người đi sau, đứng phía tay nắm, mở cửa, vào trước (null = không phân vai)
    private Teammate _pointman; // lệnh có flash: người đi trước, đứng phía bản lề, ném flash, vào sau (bị chặn lúc xếp chỗ thì hai vai đổi cho nhau)
    private int _runningSerial = -1; // CommandSerial của lệnh đang chạy, -1 = rảnh

    /// <summary>Tăng mỗi lần ra lệnh / hủy lệnh.</summary>
    public int CommandSerial { get; private set; }

    /// <summary>Đang chạy lệnh nào đó.</summary>
    public bool IsBusy => _runningSerial >= 0;

    /// <summary>Lệnh serial còn đang chạy (chưa xong, chưa bị hủy / thay bằng lệnh khác).</summary>
    public bool IsRunning(int serial) => serial >= 0 && serial == _runningSerial;

    /// <summary>Lý do lần Issue gần nhất bị từ chối (null = lần gần nhất ra được lệnh).</summary>
    public string LastRejectReason { get; private set; }

    public bool FlashFirst
    {
        get => _flashFirst;
        set => _flashFirst = value;
    }

    public bool AutoPickLock
    {
        get => _autoPickLock;
        set => _autoPickLock = value;
    }

    public bool Invulnerable
    {
        get => _invulnerable;
        set
        {
            _invulnerable = value;
            foreach (Teammate t in Members()) t.Invulnerable = value;
        }
    }

    public float DoorRange => _doorRange;

    /// <summary>Lệnh đang chạy (null = chưa ra lệnh nào).</summary>
    public SquadCommand? CurrentCommand { get; private set; }
    public DoorController CurrentDoor { get; private set; }

    /// <summary>Đang chờ người chơi mở / phá cửa khóa.</summary>
    public bool WaitingForPlayer { get; private set; }

    /// <summary>Người mở cửa / phá khóa: người được phân vai / chỉ định trong lệnh, không có thì A (A chết thì B).</summary>
    public Teammate Opener => Alive(_doorman) ?? Alive(_lead) ?? Alive(A) ?? Alive(B);

    /// <summary>Người ném flash: người được phân vai / chỉ định trong lệnh, không có thì B (B chết thì A).</summary>
    public Teammate Flasher => Alive(_pointman) ?? LeadFlasher;

    /// <summary>Người sẽ ném flash nếu ra lệnh mới (không tính phân vai của lệnh đang chạy).</summary>
    private Teammate LeadFlasher => Alive(_lead) ?? Alive(B) ?? Alive(A);

    /// <summary>Người được chỉ định làm lệnh hiện tại (test trên một đồng đội), null = phân công mặc định.</summary>
    public Teammate Lead => Alive(_lead);

    /// <summary>Còn ít nhất một đồng đội sống.</summary>
    public bool HasMembers => Opener != null;

    private Teammate A => _alpha != null ? _alpha : FindSlot(0);
    private Teammate B => _bravo != null ? _bravo : FindSlot(1);

    /// <summary>SquadController trong scene; chưa có thì tạo object "Squad".</summary>
    public static SquadController GetOrCreate()
    {
        if (Instance != null) return Instance;
        SquadController squad = FindAnyObjectByType<SquadController>();
        return squad != null ? squad : new GameObject("Squad").AddComponent<SquadController>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) Debug.LogWarning("[Squad] Có nhiều SquadController trong scene.", this);
        Instance = this;
    }

    private void OnEnable()
    {
        NPC.AnySurrendered += OnSuspectSurrendered;
        NPC.AnyRestrained += OnSuspectDone;
        NPC.AnyDied += OnSuspectDone;
        Teammate.Died += OnTeammateDied;
    }

    private void OnDisable()
    {
        NPC.AnySurrendered -= OnSuspectSurrendered;
        NPC.AnyRestrained -= OnSuspectDone;
        NPC.AnyDied -= OnSuspectDone;
        Teammate.Died -= OnTeammateDied;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        if (_invulnerable) Invulnerable = true;
    }

    private void OnValidate()
    {
        if (Application.isPlaying) Invulnerable = _invulnerable;
    }

    private void Update()
    {
        UpdateHeading();
        if (_testKeys) UpdateTestKeys();
        if (_autoRestrain && !IsBusy) UpdateAutoRestrain();
    }

    /// <summary>Cập nhật PlayerHeading: đang đi (> 0.4 m/s) thì xoay về hướng đi, đứng yên thì theo hướng nhìn (có vùng chết).</summary>
    private void UpdateHeading()
    {
        Transform head = PlayerRig.Head;
        if (head == null) return;
        Vector3 pos = Flat(head.position);
        float dt = Time.deltaTime;
        if (!_hasHeading)
        {
            _heading = FallbackHeading();
            _lastPlayerPos = pos;
            _hasHeading = true;
            return;
        }
        if (dt <= 0f) return;
        Vector3 step = pos - _lastPlayerPos;
        _lastPlayerPos = pos;
        // Dịch chuyển tức thời (teleport, test dời rig) không tính là đang đi.
        Vector3 vel = step.magnitude > 2f ? Vector3.zero : step / dt;
        _playerVelocity = Vector3.Lerp(_playerVelocity, vel, Mathf.Clamp01(dt / 0.3f));

        bool walking = _playerVelocity.magnitude > 0.4f;
        Vector3 want = walking ? _playerVelocity.normalized : FallbackHeading();
        float angle = Vector3.Angle(_heading, want);
        if (walking || angle > _headingDeadZone) _headingTurning = true;
        if (!_headingTurning) return;
        _heading = Vector3.RotateTowards(_heading, want, _headingTurnSpeed * Mathf.Deg2Rad * dt, 0f);
        _heading.y = 0f;
        _heading = _heading.sqrMagnitude > 0.0001f ? _heading.normalized : want;
        if (!walking && Vector3.Angle(_heading, want) < 3f) _headingTurning = false;
    }

    private static Vector3 FallbackHeading()
    {
        Transform head = PlayerRig.Head;
        Vector3 f = head != null ? Flat(head.forward) : Vector3.forward;
        return f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.forward;
    }

    /// <summary>AutoRestrain: đồng đội canh nghi phạm đã đầu hàng đủ lâu, không còn địch quanh đó thì tự còng.</summary>
    private void UpdateAutoRestrain()
    {
        foreach (Teammate t in Members())
            if (t.HasEnemyTarget) return; // còn giao chiến: chưa an toàn
        foreach (Teammate t in Members())
        {
            if (!t.HasGuardTarget) continue;
            GameObject suspect = t.GuardTarget;
            if (!_guardSince.TryGetValue(suspect, out float since)) { _guardSince[suspect] = Time.time; continue; }
            if (Time.time - since < _autoRestrainDelay) continue;
            Debug.Log($"[Squad] AutoRestrain: {t.CallSign} canh {suspect.name} an toàn {_autoRestrainDelay:0} s, tự còng.", t);
            Issue(SquadCommand.Restrain, null, null, suspect.transform.position, t, suspect.transform.position);
            return;
        }
    }

    // ---------- API cho menu lệnh ----------

    public bool CanIssue(SquadCommand cmd, DoorController door, Vector3 playerPos) => CanIssue(cmd, door, playerPos, out _);

    public bool CanIssue(SquadCommand cmd, DoorController door, Vector3 playerPos, out string reason) =>
        CanIssue(cmd, door, playerPos, null, out reason);

    /// <summary>
    /// Lệnh có ra được không: còn đồng đội; lệnh theo cửa: cửa có đủ điểm, người chơi đứng đúng phía đặt điểm stack,
    /// trạng thái cửa hợp với lệnh (phá khóa: cửa phải khóa; mở cửa / soi gương: cửa chưa mở...); lệnh theo điểm
    /// (Di chuyển / Yểm trợ): có điểm (đi tới được); Còng: có người đã đầu hàng gần điểm chỉ (point, không có thì
    /// quanh người chơi).
    /// </summary>
    public bool CanIssue(SquadCommand cmd, DoorController door, Vector3 playerPos, Vector3? point, out string reason)
    {
        reason = null;
        if (Opener == null) { reason = "không còn đồng đội nào"; return false; }
        switch (cmd)
        {
            case SquadCommand.FallIn:
            case SquadCommand.MoveForward:
            case SquadCommand.CoverMe:
            case SquadCommand.ReportStatus:
                return true;
            case SquadCommand.Restrain:
                if (FindRestrainTarget(point ?? playerPos) != null) return true;
                reason = "không có ai đầu hàng chờ còng gần đó";
                return false;
            case SquadCommand.MoveTo:
            case SquadCommand.Cover:
                if (point == null) { reason = "chưa chỉ điểm"; return false; }
                if (cmd == SquadCommand.MoveTo && !NavMesh.SamplePosition(point.Value, out _, 1.5f, NavMesh.AllAreas))
                {
                    reason = "điểm chỉ không đi tới được";
                    return false;
                }
                return true;
        }
        if (door == null) { reason = "không có cửa gần"; return false; }
        if (door.stackLeft == null || door.stackRight == null || door.clearLeft == null || door.clearRight == null)
        {
            reason = $"cửa {door.name} chưa đặt đủ stackLeft/Right, clearLeft/Right";
            return false;
        }
        // Điểm stack/clear chỉ đặt một phía: chặn lệnh từ phía kia của cửa.
        if (SideOf(door, playerPos) != SideOf(door, door.stackLeft.position))
        {
            reason = "đứng ở phía kia của cửa";
            return false;
        }

        switch (cmd)
        {
            case SquadCommand.OpenDoor when IsOpen(door):
                reason = "cửa đã mở";
                return false;
            case SquadCommand.PickLock when door.State != DoorState.Locked:
                reason = "cửa không khóa";
                return false;
            case SquadCommand.ThrowFlash when door.State == DoorState.Locked:
                reason = "cửa khóa, phá khóa trước";
                return false;
            case SquadCommand.ThrowFlash when !CanThrowFlash(LeadFlasher):
            case SquadCommand.OpenFlashAndClear when FlasherExcept(null) == null: // ai còn flash thì người đó ném
                reason = "không có lựu đạn choáng";
                return false;
            case SquadCommand.Mirror when IsOpen(door):
                reason = "cửa đang mở, nhìn thẳng vào được";
                return false;
            case SquadCommand.OpenFlashAndClear when IsOpen(door):
                reason = "cửa đã mở, dùng Clear Room";
                return false;
            case SquadCommand.OpenAndFlash when IsOpen(door):
                reason = "cửa đã mở, dùng Throw Flash";
                return false;
            case SquadCommand.OpenAndFlash when door.State == DoorState.Locked:
                reason = "cửa khóa, phá khóa trước";
                return false;
            case SquadCommand.OpenAndFlash when FlasherExcept(Lead ?? Nearest(DoorMid(door))) == null:
                reason = "người không mở cửa hết lựu đạn choáng";
                return false;
        }
        return true;
    }

    /// <summary>Câu người chơi đọc khi ra lệnh (null = lệnh không có câu).</summary>
    private static VoiceLine? OrderLine(SquadCommand cmd) => cmd switch
    {
        SquadCommand.FallIn => VoiceLine.OrderFallIn,
        SquadCommand.StackUp => VoiceLine.OrderStackUp,
        SquadCommand.MoveTo or SquadCommand.MoveForward => VoiceLine.OrderMoveTo,
        SquadCommand.OpenDoor => VoiceLine.OrderOpenDoor,
        SquadCommand.OpenAndClear => VoiceLine.OrderOpenAndClear,
        SquadCommand.OpenFlashAndClear => VoiceLine.OrderOpenFlashAndClear,
        SquadCommand.BreachAndClear => VoiceLine.OrderBreachAndClear,
        SquadCommand.ThrowFlash or SquadCommand.OpenAndFlash => VoiceLine.OrderThrowFlash,
        SquadCommand.PickLock => VoiceLine.OrderPickLock,
        SquadCommand.Restrain => VoiceLine.OrderRestrain,
        _ => null,
    };

    /// <summary>Đồng đội đáp "Copy" sau khi người chơi nói xong (lệnh vẫn thực hiện ngay).</summary>
    private void AckAfterPlayer(Teammate mate, int serial)
    {
        if (!PlayerVoice.IsSpeaking) mate.SayAck();
        else StartCoroutine(AckLater(mate, serial));
    }

    private IEnumerator AckLater(Teammate mate, int serial)
    {
        while (PlayerVoice.IsSpeaking) yield return null;
        if (serial == CommandSerial && mate != null) mate.SayAck();
    }

    /// <summary>
    /// Ra lệnh cho cả đội. flashFirst null = dùng FlashFirst hiện tại. issuerPos null = vị trí đầu người chơi
    /// (dùng để kiểm tra đứng đúng phía cửa). lead: đồng đội làm việc chính (mở cửa, phá khóa, ném flash, đi / vào
    /// phòng trước), null = A mở / phá khóa, B ném flash. point: điểm chỉ cho Di chuyển / Yểm trợ / Còng.
    /// Trả false nếu lệnh không hợp lệ.
    /// </summary>
    public bool Issue(SquadCommand cmd, DoorController door = null, bool? flashFirst = null, Vector3? issuerPos = null,
        Teammate lead = null, Vector3? point = null, bool playerOrder = false)
    {
        Transform head = PlayerRig.Head;
        Vector3 playerPos = issuerPos ?? (head != null ? head.position : transform.position);
        Teammate prevLead = _lead;
        if (!NeedsDoor(cmd)) door = null;
        lead ??= DefaultLead(cmd, door, point ?? playerPos);
        _lead = lead; // đặt trước để CanIssue kiểm tra lựu đạn của đúng người ném
        if (!CanIssue(cmd, door, playerPos, point, out string reason))
        {
            _lead = prevLead;
            LastRejectReason = reason;
            Debug.LogWarning($"[Squad] Không ra được lệnh {cmd}: {reason}.", this);
            return false;
        }

        StopRoutine();
        LastRejectReason = null;
        int serial = ++CommandSerial;
        _runningSerial = serial;
        CurrentCommand = cmd;
        CurrentDoor = door;
        bool flash = cmd == SquadCommand.OpenFlashAndClear || (flashFirst ?? _flashFirst);
        bool clears = cmd is SquadCommand.OpenAndClear or SquadCommand.OpenFlashAndClear or SquadCommand.BreachAndClear;
        _doorman = _pointman = null;
        RolesSwapped = false;
        if (flash && clears) AssignFlashRoles(door);
        Debug.Log($"[Squad] Lệnh {cmd}{(CurrentDoor != null ? $" cửa {door.name}" : "")}{(point.HasValue && NeedsPoint(cmd) ? $" tới {point.Value}" : "")}" +
                  $"{(flash && clears ? " + flashbang" : "")}{(Lead != null ? $", {Lead.CallSign} thực hiện" : "")}" +
                  $"{(_doorman != null ? $" ({_pointman.CallSign} phía bản lề ném flash, {_doorman.CallSign} phía tay nắm mở cửa)" : "")}.", this);
        if (playerOrder && OrderLine(cmd) is VoiceLine order) PlayerVoice.Say(order);
        if (cmd != SquadCommand.ReportStatus) AckAfterPlayer(Lead ?? Opener, serial);

        if (cmd == SquadCommand.FallIn) ObserverManager.InvokeEvent(CONST.CMD_FALL_IN);
        else if (door != null) ObserverManager.InvokeEvent(CONST.CMD_DOOR, door.gameObject);

        IEnumerator body = cmd switch
        {
            SquadCommand.FallIn => FallIn(SquadFormation.FollowMe),
            SquadCommand.MoveForward => FallIn(SquadFormation.MoveForward),
            SquadCommand.CoverMe => FallIn(SquadFormation.CoverMe),
            SquadCommand.OpenAndFlash => OpenAndFlashCmd(door),
            SquadCommand.StackUp => StackUp(door),
            SquadCommand.OpenDoor => OpenOnly(door),
            SquadCommand.PickLock => PickLockOnly(door),
            SquadCommand.ThrowFlash => FlashOnly(door),
            SquadCommand.BreachAndClear => Clear(door, flash, true),
            SquadCommand.Restrain => RestrainCmd(FindRestrainTarget(point ?? playerPos)),
            SquadCommand.MoveTo => MoveToCmd(point.Value),
            SquadCommand.Cover => CoverCmd(point.Value),
            SquadCommand.Mirror => MirrorCmd(door),
            SquadCommand.ReportStatus => ReportStatusCmd(),
            _ => Clear(door, flash, _autoPickLock),
        };
        Coroutine routine = StartCoroutine(Run(serial, cmd, body));
        // Lệnh xong ngay trong frame này (vd. đã đứng đúng chỗ) thì Run đã dọn, không giữ coroutine đã chết.
        if (_runningSerial == serial) _routine = routine;
        return true;
    }

    /// <summary>
    /// Dừng lệnh đang chạy, cả đội đứng tại chỗ chĩa súng về hướng đang canh (dùng khi bỏ tick ô test lệnh).
    /// </summary>
    public void Cancel()
    {
        if (_runningSerial < 0) return;
        StopRoutine();
        CommandSerial++;
        foreach (Teammate t in Members())
        {
            Vector3 look = t.OrderLook != Vector3.zero
                ? t.OrderLook
                : t.transform.position + t.transform.forward * 3f + Vector3.up * 1.3f;
            t.GiveOrder(TeammateOrder.HoldAim, t.transform.position, look, t.OrderDoor);
        }
        Debug.Log($"[Squad] Hủy lệnh {CurrentCommand}: cả đội đứng tại chỗ.", this);
    }

    private void StopRoutine()
    {
        if (_routine != null) StopCoroutine(_routine);
        _routine = null;
        _runningSerial = -1;
        WaitingForPlayer = false;
    }

    /// <summary>Chạy một lệnh tới hết rồi đánh dấu xong (IsRunning(serial) = false).</summary>
    private IEnumerator Run(int serial, SquadCommand cmd, IEnumerator body)
    {
        yield return body;
        if (_runningSerial != serial) yield break;
        _runningSerial = -1;
        _routine = null;
        WaitingForPlayer = false;
        Debug.Log($"[Squad] Xong lệnh {cmd}.", this);
    }

    /// <summary>
    /// Người làm việc chính khi lệnh không chỉ định ai:
    /// - Open Door: đồng đội đứng GẦN CỬA nhất đi mở.
    /// - Throw Flash: đồng đội KHÔNG mở cửa đó (còn flash); không biết ai mở thì mặc định (B).
    /// - Cuff Them: đồng đội gần người cần còng nhất.
    /// </summary>
    private Teammate DefaultLead(SquadCommand cmd, DoorController door, Vector3 point)
    {
        switch (cmd)
        {
            case SquadCommand.OpenDoor when door != null && door.stackLeft != null && door.stackRight != null:
            case SquadCommand.OpenAndFlash when door != null && door.stackLeft != null && door.stackRight != null:
                return Nearest(DoorMid(door));
            case SquadCommand.ThrowFlash when door != null:
            {
                Teammate opener = OpenedBy(door);
                if (opener == null) return null;
                foreach (Teammate m in Members())
                    if (m != opener && CanThrowFlash(m)) return m;
                return null;
            }
            case SquadCommand.Restrain:
            {
                GameObject target = FindRestrainTarget(point);
                return target != null ? Nearest(target.transform.position) : null;
            }
        }
        return null;
    }

    /// <summary>
    /// Phân vai lệnh mở cửa + flash + clear: người đi trước (Lead, không có thì người có đường tới chỗ bản lề ngắn hơn) đứng phía
    /// bản lề ném flash; người đi sau đứng phía tay nắm mở cửa. Hai người đang ở hai bên cửa thì ai ở bên nào đứng bên đó (ai
    /// phía bản lề thì ném), không đi cắt qua nhau. Người đi trước hết flash mà người kia còn thì đổi vai. Chỉ còn một người: không phân vai.
    /// </summary>
    private void AssignFlashRoles(DoorController door)
    {
        Teammate a = Alive(A), b = Alive(B);
        if (a == null || b == null || a == b) return;
        bool leftIsHandle = IsHandleSide(door, door.stackLeft.position);
        Transform handle = leftIsHandle ? door.stackLeft : door.stackRight, hinge = leftIsHandle ? door.stackRight : door.stackLeft;

        // Vị trí dọc tường cửa so với giữa cửa: dương = phía bản lề.
        Vector3 mid = DoorMid(door), axis = Flat(hinge.position - handle.position).normalized;
        float Side(Teammate t) => Flat(t.transform.position - mid).magnitude < 4f ? Vector3.Dot(Flat(t.transform.position - mid), axis) : 0f;
        float sa = Side(a), sb = Side(b);
        Teammate front;
        if (Lead != null) front = Lead;
        else if (sa > 0.3f && sb < -0.3f) front = a;
        else if (sb > 0.3f && sa < -0.3f) front = b;
        else front = PathLength(a.transform.position, hinge.position) <= PathLength(b.transform.position, hinge.position) ? a : b;
        Teammate rear = front == a ? b : a;
        if (!CanThrowFlash(front) && CanThrowFlash(rear)) (front, rear) = (rear, front);
        _pointman = front;
        _doorman = rear;
    }

    /// <summary>Quãng đường đi từ from tới to trên NavMesh (không có đường trọn vẹn: đường chim bay).</summary>
    private static float PathLength(Vector3 from, Vector3 to)
    {
        var path = new NavMeshPath();
        if (!NavMesh.SamplePosition(to, out NavMeshHit hit, 1f, NavMesh.AllAreas)
            || !NavMesh.CalculatePath(from, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
            return Vector3.Distance(from, to);
        float len = 0f;
        for (int i = 1; i < path.corners.Length; i++) len += Vector3.Distance(path.corners[i - 1], path.corners[i]);
        return len;
    }

    /// <summary>
    /// Ai đứng chỗ stackLeft / stackRight: lệnh có phân vai thì người mở cửa phía tay nắm, người ném flash phía bản lề;
    /// không thì A trái, B phải. Chỉ còn 1 người: đứng chỗ stackLeft.
    /// </summary>
    private (Teammate left, Teammate right) StackPair(DoorController door)
    {
        if (Alive(_doorman) != null && Alive(_pointman) != null)
            return IsHandleSide(door, door.stackLeft.position) ? (_doorman, _pointman) : (_pointman, _doorman);
        Teammate a = Alive(A), b = Alive(B);
        return (a ?? b, a != null ? b : null);
    }

    /// <summary>
    /// Đi theo người chơi theo đội hình formation; xong khi mọi người đã tới chỗ đứng của mình (tối đa StepTimeout).
    /// Đồng đội vẫn đi theo (Follow) tới khi có lệnh khác.
    /// </summary>
    private IEnumerator FallIn(SquadFormation formation)
    {
        Formation = formation;
        foreach (Teammate t in Members()) t.GiveOrder(TeammateOrder.Follow);
        float elapsed = 0f;
        while (elapsed < _stepTimeout)
        {
            bool all = true;
            foreach (Teammate t in Members())
                if (t.TryGetFollowSlot(out Vector3 slot) && Vector3.Distance(Flat(t.transform.position), Flat(slot)) > 1f)
                    all = false;
            if (all) yield break;
            elapsed += Time.deltaTime;
            yield return null;
        }
    }

    // ---------- Các lệnh ----------

    /// <param name="together">Lệnh có mở cửa: cả hai đi cùng lúc, không chờ người đi trước (bỏ qua MoveOneByOne).</param>
    private IEnumerator StackUp(DoorController door, bool together = false)
    {
        Vector3 look = DoorAimPoint(door);
        (Teammate left, Teammate right) = StackPair(door);

        if (Alive(_doorman) != null && Alive(_pointman) != null) yield return StackByRole(door, look);
        else if (_moveOneByOne && !together && left != null && right != null)
        {
            // Lần lượt: người được chỉ định (không có thì A) đi trước, tới chỗ thì chĩa súng vào cửa, rồi người sau mới đi.
            bool rightFirst = Lead == right;
            Teammate first = rightFirst ? right : left, second = rightFirst ? left : right;
            Transform firstSpot = rightFirst ? door.stackRight : door.stackLeft;
            Transform secondSpot = rightFirst ? door.stackLeft : door.stackRight;

            int i1 = first.GiveOrder(TeammateOrder.MoveTo, firstSpot.position, look, door);
            second.GiveOrder(TeammateOrder.HoldAim, second.transform.position, look, door); // đứng chờ tới lượt
            yield return WaitDone(first, i1, guardCountsAsDone: true);
            if (Alive(first) != null) first.GiveOrder(TeammateOrder.HoldAim, first.transform.position, look, door);

            if (Alive(second) != null)
            {
                int i2 = second.GiveOrder(TeammateOrder.MoveTo, secondSpot.position, look, door);
                yield return WaitDone(second, i2, guardCountsAsDone: true);
            }
        }
        else
        {
            int ia = left != null ? left.GiveOrder(TeammateOrder.MoveTo, door.stackLeft.position, look, door) : -1;
            int ib = right != null ? right.GiveOrder(TeammateOrder.MoveTo, door.stackRight.position, look, door) : -1;
            yield return WaitDone(left, ia, right, ib, guardCountsAsDone: true);
        }

        HoldAll(look, door);
        ObserverManager.InvokeEvent(CONST.SQUAD_STACKED, door.gameObject);
        OnStacked?.Invoke(door);
        if (Opener != null) Opener.SayStacked();
    }

    /// <summary>
    /// Xếp chỗ khi có phân vai: người đi trước vào chỗ bản lề, đi qua khỏi chỗ tay nắm rồi người đi sau mới đi vào chỗ tay nắm.
    /// Hành lang hẹp / có người chơi đứng trước cửa chỉ lọt một người: đi cùng lúc thì người sau chen lên chắn lối người trước.
    /// Người sau phải vượt qua người trước (tới từ phía bản lề) thì chờ người trước đứng nép vào chỗ xong hẳn. Vẫn bị đồng đội
    /// kia chặn (hành lang không đủ rộng để vượt): đổi vai (SwapFlashRoles), người đang chắn đi tiếp tới chỗ của người bị
    /// chặn, người bị chặn vào chỗ gần mình. Chỉ đổi một lần mỗi lượt xếp chỗ, không đổi qua đổi lại.
    /// </summary>
    private IEnumerator StackByRole(DoorController door, Vector3 look)
    {
        bool leftIsHandle = IsHandleSide(door, door.stackLeft.position);
        Vector3 handle = (leftIsHandle ? door.stackLeft : door.stackRight).position, hinge = (leftIsHandle ? door.stackRight : door.stackLeft).position;
        Vector3 mid = DoorMid(door);
        Teammate first = _pointman, second = _doorman;
        bool swapped = false;
        while (true)
        {
            Vector3 firstSpot = first == _doorman ? handle : hinge, secondSpot = first == _doorman ? hinge : handle;
            Vector3 axis = Flat(firstSpot - secondSpot).normalized;
            float Along(Teammate t) => Vector3.Dot(Flat(t.transform.position - secondSpot), axis);

            int i1 = first.GiveOrder(TeammateOrder.MoveTo, FreeStackSpot(first, second, firstSpot, mid), look, door), i2 = -1;
            second.GiveOrder(TeammateOrder.HoldAim, second.transform.position, look, door); // đứng chờ tới lượt
            bool follows = Along(second) < Along(first);
            float t1 = 0f, t2 = 0f, stuck1 = 0f, stuck2 = 0f;
            Teammate blocked = null;
            while (blocked == null)
            {
                bool firstBusy = Pending(first, i1, ref t1, _stepTimeout, true);
                if (i2 < 0 && Alive(second) != null && (!firstBusy || (follows && Along(first) > PassedSpot)))
                    i2 = second.GiveOrder(TeammateOrder.MoveTo, FreeStackSpot(second, first, secondSpot, mid), look, door);
                bool secondBusy = Pending(second, i2, ref t2, _stepTimeout, true);
                if (!firstBusy && !secondBusy) break;
                if (!swapped)
                {
                    if (firstBusy && StuckBehind(first, second, secondBusy, ref stuck1)) blocked = first;
                    else if (secondBusy && StuckBehind(second, first, firstBusy, ref stuck2)) blocked = second;
                }
                yield return null;
            }
            if (blocked == null || !SwapFlashRoles(blocked))
            {
                if (blocked != null) yield return WaitDone(first, i1, second, i2, guardCountsAsDone: true); // không đổi được: chờ như thường
                yield break;
            }
            swapped = true;
            if (blocked == first) (first, second) = (second, first); // người đang chắn đi trước, nhường lối
        }
    }

    /// <summary>Người đi trước qua khỏi chỗ của người sau ngần này (m, dọc tường) thì người sau đi được.</summary>
    private const float PassedSpot = 0.7f;

    /// <summary>Bị đồng đội đã đứng yên chặn đường ngần này (s) thì đổi vai; đồng đội còn đang đi thì chờ lâu hơn (họ có thể đi qua).</summary>
    private const float SwapWhenStuck = 0.5f, SwapWhenMateMoving = 1.2f;

    /// <summary>t đang đi mà bị mate chặn, không vòng qua được, đủ lâu để đổi vai. stuck: đồng hồ của t, gọi mỗi frame.</summary>
    private static bool StuckBehind(Teammate t, Teammate mate, bool mateMoving, ref float stuck)
    {
        if (!t.TryGetComponent(out NPCLocomotion loco) || !mate.TryGetComponent(out NPCLocomotion other) || !loco.IsBlockedBy(other)) stuck = 0f;
        else if (loco.Blocking != NPCLocomotion.BlockState.Detouring) stuck += Time.deltaTime; // đang đi vòng: giữ nguyên đồng hồ
        return stuck > (mateMoving ? SwapWhenMateMoving : SwapWhenStuck);
    }

    /// <summary>Lần xếp chỗ gần nhất đã phải đổi vai mở cửa / ném flash vì hai người chặn đường nhau.</summary>
    public bool RolesSwapped { get; private set; }

    /// <summary>
    /// Đổi việc mở cửa (tay nắm) và ném flash (bản lề) giữa hai người. false: người sẽ phải ném không còn flash, giữ vai cũ.
    /// </summary>
    private bool SwapFlashRoles(Teammate blocked)
    {
        if (Alive(_doorman) == null || Alive(_pointman) == null || !CanThrowFlash(_doorman)) return false;
        (_doorman, _pointman) = (_pointman, _doorman);
        RolesSwapped = true;
        Debug.Log($"[Squad] {blocked.CallSign} bị đồng đội chặn đường lúc xếp chỗ: đổi vai, {_pointman.CallSign} phía bản lề ném flash, " +
                  $"{_doorman.CallSign} phía tay nắm mở cửa.", this);
        return true;
    }

    /// <summary>
    /// Chỗ stack spot, có người chơi đứng đó thì chỗ trống gần nhất dọc tường cùng bên cửa (không lấn vào trước ô cửa).
    /// mate: đồng đội kia, không tính là đang chiếm chỗ (đang trên đường đi tới chỗ của mình).
    /// </summary>
    private static Vector3 FreeStackSpot(Teammate t, Teammate mate, Vector3 spot, Vector3 mid)
    {
        if (!t.TryGetComponent(out NPCLocomotion loco) || !NavMesh.SamplePosition(spot, out NavMeshHit hit, 1f, NavMesh.AllAreas)) return spot;
        Vector3 home = hit.position;
        loco.SqueezePastPlayer = true; // sắp nhận lệnh đi (GiveOrder cũng bật): xét chỗ trống theo đúng khoảng cách lúc đi
        if (NPCBodies.IsSpotFree(loco, home, mate.gameObject)) return home;
        Vector3 outward = Flat(spot - mid).normalized;
        for (float d = 0.1f; d <= 1.2f; d += 0.1f)
            foreach (float s in new[] { d, -d })
            {
                if (s < -0.2f || !NavMesh.SamplePosition(home + outward * s, out NavMeshHit h, 0.1f, NavMesh.AllAreas)) continue;
                if (NPCBodies.IsSpotFree(loco, h.position, mate.gameObject)) return h.position;
            }
        return home;
    }

    private IEnumerator OpenOnly(DoorController door)
    {
        if (!IsStackedAt(door)) yield return StackUp(door, true);
        Teammate opener = Opener;
        yield return OpenSequence(door, false, false, reportToPlayer: true);
        if (door == null || door.State == DoorState.Locked) yield break; // đã về báo người chơi "Door is locked."
        if (IsOpen(door) && opener != null) _openedBy[door] = opener; // Throw Flash giao cho người còn lại
        HoldAll(IsOpen(door) ? RoomLookPoint(door) : DoorAimPoint(door), door);
    }

    /// <summary>
    /// Open Door and Throw Flash: stack up, người gần cửa nhất (Lead) mở cửa; mở được rồi thì người KHÔNG mở cửa ném flash
    /// vào phòng (đội chỉ còn một người thì người đó ném). Cửa khóa / không mở được: báo như Open Door, không ném.
    /// </summary>
    private IEnumerator OpenAndFlashCmd(DoorController door)
    {
        if (!IsStackedAt(door)) yield return StackUp(door, true);
        Teammate opener = Opener;
        yield return OpenSequence(door, false, false);
        if (door == null || !IsOpen(door))
        {
            HoldAll(DoorAimPoint(door), door);
            yield break;
        }
        if (opener != null) _openedBy[door] = opener;
        Teammate flasher = FlasherExcept(opener);
        if (flasher != null)
        {
            _lead = flasher; // ThrowFlash ném bằng Flasher = Lead
            yield return ThrowFlash(door);
        }
        HoldAll(RoomLookPoint(door), door);
    }

    /// <summary>Người ném flash không phải opener (còn sống, còn flash); đội chỉ còn mình opener thì là opener.</summary>
    private Teammate FlasherExcept(Teammate opener)
    {
        int count = 0;
        foreach (Teammate m in Members())
        {
            count++;
            if (m != opener && CanThrowFlash(m)) return m;
        }
        return count == 1 && CanThrowFlash(opener) ? opener : null;
    }

    private IEnumerator PickLockOnly(DoorController door)
    {
        if (!IsStackedAt(door)) yield return StackUp(door);
        if (door.State == DoorState.Locked) yield return PickLock(door);
        HoldAll(DoorAimPoint(door), door);
    }

    private IEnumerator FlashOnly(DoorController door)
    {
        if (!IsStackedAt(door)) yield return StackUp(door, true);
        yield return OpenSequence(door, false, false);
        if (IsOpen(door)) yield return ThrowFlash(door);
        HoldAll(IsOpen(door) ? RoomLookPoint(door) : DoorAimPoint(door), door);
    }

    private IEnumerator Clear(DoorController door, bool flash, bool pickIfLocked)
    {
        if (!IsStackedAt(door)) yield return StackUp(door, true);
        yield return OpenSequence(door, pickIfLocked, true);
        if (door == null || !IsOpen(door)) yield break;
        // Có flash: nổ là vào ngay (địch còn choáng), không slice the pie. Không flash: quét nhanh qua khe cửa rồi vào.
        _flashThrown = false;
        if (flash) yield return ThrowFlash(door, entering: true);
        if (!_flashThrown) yield return SliceThePie(door);
        yield return Entry(door);
    }

    /// <summary>
    /// Slicing the pie: đứng ở chỗ stack, mỗi người quét súng dần qua khe cửa: bắt đầu từ giữa phòng gần cửa, xoay dần
    /// sang phía đối diện và sâu vào trong (lộ thêm từng "lát" phòng) trước khi vào.
    /// </summary>
    private IEnumerator SliceThePie(DoorController door)
    {
        float sliceTime = _slicePieTime;
        if (sliceTime <= 0f || door == null) yield break;
        HoldAll(DoorAimPoint(door), door);
        Vector3 mid = DoorMid(door), center = RoomCenter(door);
        Vector3 into = Flat(center - mid);
        if (into.sqrMagnitude < 0.01f) yield break;
        into.Normalize();
        Vector3 lateral = Vector3.Cross(Vector3.up, into);
        for (float t = 0f; t < sliceTime; t += Time.deltaTime)
        {
            float k = t / sliceTime;
            foreach (Teammate m in Members())
            {
                if (m.Order != TeammateOrder.HoldAim) continue;
                float side = Vector3.Dot(m.transform.position - mid, lateral) >= 0f ? 1f : -1f;
                Vector3 look = center + into * Mathf.Lerp(0.5f, 3f, k) - lateral * (side * Mathf.Lerp(0.3f, 2.5f, k)) + Vector3.up * 1.3f;
                m.SetOrderLook(look);
            }
            yield return null;
        }
    }

    /// <summary>
    /// Mở cửa: khóa mà pickIfLocked thì A phá khóa trước. Không thì A vẫn tới tay nắm thử mở (cửa khóa: lắc tay nắm,
    /// đồng đội không tự mở được cửa khóa) rồi về chỗ stack. Vẫn không mở được:
    /// - reportToPlayer và cửa khóa: cả đội về với người chơi, A báo "Door is locked." để người chơi tự mở / ra lệnh phá khóa.
    /// - không thì báo tại cửa và (waitForPlayer) chờ người chơi mở / phá cửa, không timeout, ra lệnh khác thì hủy chờ.
    /// </summary>
    private IEnumerator OpenSequence(DoorController door, bool pickIfLocked, bool waitForPlayer, bool reportToPlayer = false)
    {
        if (IsOpen(door)) yield break;
        Vector3 look = DoorAimPoint(door);

        bool picked = pickIfLocked && door.State == DoorState.Locked;
        if (picked) yield return PickLock(door);

        Teammate opener = Opener;
        if (opener != null && !IsOpen(door) && (door.State != DoorState.Locked || !picked))
        {
            int id = opener.GiveOrder(TeammateOrder.OpenDoor, opener.transform.position, look, door);
            // Đi tới tay nắm + mở (khóa: lắc tay nắm) + quay về chỗ stack (+ chờ người chơi buông cửa): cho thêm thời gian.
            yield return WaitDone(opener, id, timeout: _stepTimeout * 2f);
        }
        if (door == null || IsOpen(door)) yield break;

        // Cửa khóa (đã thử tay nắm) hoặc người chơi đang giữ cửa.
        bool locked = door.State == DoorState.Locked;
        if (locked) Debug.Log($"[Squad] {(Opener != null ? Opener.CallSign : "?")} thử cửa {door.name}: khóa.", this);
        ObserverManager.InvokeEvent(CONST.SQUAD_DOOR_LOCKED, door.gameObject);
        OnDoorLocked?.Invoke(door);
        if (locked && reportToPlayer)
        {
            yield return ReturnAndReport(opener, t => t.SayDoorLocked());
            yield break;
        }
        if (Opener != null)
        {
            if (locked) Opener.SayDoorLocked();
            else Opener.Say("Can't open the door!", VoiceLine.DoorBlocked);
        }
        HoldAll(look, door);
        if (!waitForPlayer) yield break;

        WaitingForPlayer = true;
        yield return new WaitUntil(() => door == null || IsOpen(door));
        WaitingForPlayer = false;
    }

    /// <summary>A tới ổ khóa phá khóa rồi về chỗ đang đứng; B chĩa súng vào cửa yểm trợ.</summary>
    private IEnumerator PickLock(DoorController door)
    {
        Teammate picker = Opener;
        if (picker == null) yield break;
        Vector3 look = DoorAimPoint(door);
        foreach (Teammate t in Members())
            if (t != picker) t.GiveOrder(TeammateOrder.HoldAim, t.transform.position, look, door);

        int id = picker.GiveOrder(TeammateOrder.PickLock, picker.transform.position, look, door);
        yield return WaitDone(picker, id, timeout: _stepTimeout * 2f + picker.PickLockTime);
        if (door != null && door.State != DoorState.Locked) OnDoorUnlocked?.Invoke(door);
    }

    /// <param name="entering">Ném để xông vào: bom rời tay là chuyển sang chờ nổ, không chờ người ném lùi hẳn về chỗ stack.</param>
    private IEnumerator ThrowFlash(DoorController door, bool entering = false)
    {
        // Người ném: ưu tiên Flasher, nhưng người đang canh nghi phạm đầu hàng / đang giao chiến không ném được
        // (lệnh bị gác lại và WaitDone không tính giờ khi canh) -> đổi sang đồng đội rảnh tay.
        // Đang chờ mà người ném bị kéo đi canh / giao chiến TRƯỚC khi rút bom (nghi phạm đầu hàng đúng lúc đó):
        // chuyển lệnh cho người còn rảnh, không để cả đội đứng chờ.
        Teammate f = Flasher;
        if (f != null && Distracted(f)) f = FreeFlasher(f) ?? f;
        if (f == null || !CanThrowFlash(f)) yield break;
        Vector3 center = FlashTarget(door);
        // Chỉ theo dõi quả flash đội vừa ném: scene có thể có sẵn flash khác gần cửa (vật phẩm của người chơi) chưa nổ,
        // tính cả nó thì cả đội đứng chờ hết giờ tối đa.
        var existing = new HashSet<VRSwat.Grenades.Flashbang>(FindObjectsByType<VRSwat.Grenades.Flashbang>(FindObjectsSortMode.None));
        VRSwat.Grenades.Flashbang ours = null;
        int id = f.GiveOrder(TeammateOrder.ThrowFlash, center, center, door);
        float elapsed = 0f;
        while (Pending(f, id, ref elapsed, _stepTimeout))
        {
            ours ??= NewFlashbang(existing, center, 20f);
            // Bom đã rời tay: không chờ người ném lùi hẳn về chỗ stack, chuyển sang chờ nổ (người ném vẫn lùi tiếp).
            if (entering && ours != null && !ThrowerBusy(f)) break;
            if (Distracted(f) && !ThrowerBusy(f) && FreeFlasher(f) is Teammate alt)
            {
                Debug.Log($"[Squad] {f.CallSign} đang canh nghi phạm, {alt.CallSign} ném flash thay.", this);
                // Hủy lệnh ném của người cũ (canh xong không ném thêm quả thứ hai).
                f.GiveOrder(TeammateOrder.HoldAim, f.transform.position, DoorAimPoint(door), door);
                f = alt;
                id = f.GiveOrder(TeammateOrder.ThrowFlash, center, center, door);
                elapsed = 0f;
            }
            yield return null;
        }

        ours ??= NewFlashbang(existing, center, 20f);
        _flashThrown = !ReferenceEquals(ours, null); // ném rồi (kể cả đã nổ: Unity coi quả đã Destroy là null)
        if (!_flashThrown) yield break; // không ném được (hết bom / không có đường bay) hoặc đã nổ: khỏi chờ

        // Chờ flash nổ. Mặc định cả đội đứng nép chỗ stack, súng vẫn chĩa vào cửa (tường che, NPCStun có Resistance):
        // nổ là vào ngay, không quay lưng rồi quay lại. TurnAwayFromFlash: quay mặt khỏi cửa trong lúc chờ.
        if (_turnAwayFromFlash)
        {
            Vector3 mid = DoorMid(door);
            foreach (Teammate m in Members())
            {
                if (m.Order == TeammateOrder.ThrowFlash) continue; // người ném đang lùi về
                Vector3 away = Flat(m.transform.position - mid);
                if (away.sqrMagnitude < 0.01f) away = -Flat(RoomCenter(door) - mid);
                m.GiveOrder(TeammateOrder.HoldAim, m.transform.position, m.transform.position + away.normalized * 3f + Vector3.up * 1.3f, door);
            }
        }
        float until = Time.time + _flashBangMaxWait;
        // Nổ: VRGrenade.Explode tắt Flashbang rồi Destroy cả quả.
        yield return new WaitUntil(() => Time.time > until || ours == null || !ours.isActiveAndEnabled);
    }

    /// <summary>Quả flashbang mới (không có trong existing), chưa nổ, trong range quanh point.</summary>
    private static VRSwat.Grenades.Flashbang NewFlashbang(HashSet<VRSwat.Grenades.Flashbang> existing, Vector3 point, float range)
    {
        foreach (VRSwat.Grenades.Flashbang f in FindObjectsByType<VRSwat.Grenades.Flashbang>(FindObjectsSortMode.None))
            if (f != null && !existing.Contains(f) && f.isActiveAndEnabled && Vector3.Distance(f.transform.position, point) <= range) return f;
        return null;
    }

    /// <summary>Lần ThrowFlash gần nhất có quả flash bay vào phòng (Clear: có thì bỏ slice the pie, nổ là vào).</summary>
    private bool _flashThrown;

    private static bool Distracted(Teammate t) => t.HasGuardTarget || t.HasEnemyTarget;

    private static bool ThrowerBusy(Teammate t)
    {
        NPCGrenadeThrower thrower = t.GetComponentInChildren<NPCGrenadeThrower>();
        return thrower != null && thrower.IsBusy;
    }

    /// <summary>Đồng đội khác còn sống, rảnh tay (không canh / không giao chiến) và còn flash.</summary>
    private Teammate FreeFlasher(Teammate except)
    {
        foreach (Teammate m in Members())
            if (m != null && m != except && !m.IsDead && !Distracted(m) && CanThrowFlash(m)) return m;
        return null;
    }


    /// <summary>Người thứ hai chờ người đầu qua cửa tối đa ngần này (s): người đầu kẹp giữa tường và người chơi thì mất hơn 3 s mới lách ra được.</summary>
    private const float EntryWait = 5f;

    /// <summary>Kiểu vào phòng: Cross = mỗi người cắt chéo sang phía đối diện; ButtonHook = mỗi người móc vào phía mình.</summary>
    public enum EntryStyle { Cross, ButtonHook }

    /// <summary>Kiểu vào phòng lần Entry gần nhất (để xem / test).</summary>
    public EntryStyle LastEntryStyle { get; private set; }

    /// <summary>Người vào trước trong lần Entry gần nhất.</summary>
    public Teammate LastEntryFirst { get; private set; }

    /// <summary>
    /// Xông vào theo bản lề cửa (DoorController.HingeLocalPosition / LeafSide, chỉ đọc; xem IsHandleSide):
    /// - Người đứng phía TAY NẮM vào trước (người được chỉ định trong lệnh test không flash thì người đó vào trước; lệnh có
    ///   flash: người mở cửa vào trước, người ném vào sau). Người thứ hai chờ người đầu qua khỏi mặt cửa.
    /// - Cánh cửa mở vào trong phòng (nằm dọc tường phía bản lề, che góc đó): Cross: mỗi người cắt chéo sang phía đối
    ///   diện, người phía tay nắm lo luôn góc sau cánh cửa. Cánh cửa mở ra phía đội: Button-hook: mỗi người móc vào
    ///   phía mình, ôm sát tường.
    /// </summary>
    private IEnumerator Entry(DoorController door)
    {
        Vector3 inside = RoomLookPoint(door);
        Teammate a = Alive(A), b = Alive(B);
        // Ai đang đứng chỗ stack nào.
        Teammate atLeft = a, atRight = b;
        if (a != null && b != null && Dist(a, door.stackRight) + Dist(b, door.stackLeft) < Dist(a, door.stackLeft) + Dist(b, door.stackRight))
            (atLeft, atRight) = (b, a);
        bool leftIsHandle = IsHandleSide(door, door.stackLeft.position);
        Teammate handleSide = leftIsHandle ? atLeft : atRight, hingeSide = leftIsHandle ? atRight : atLeft;
        Teammate first = handleSide ?? hingeSide, second = handleSide != null ? hingeSide : null;
        if (Alive(_doorman) != null && Alive(_pointman) != null) (first, second) = (_doorman, _pointman);
        else if (Lead != null && Lead == second) (first, second) = (second, first);

        int teamSide = SideOf(door, DoorMid(door));
        EntryStyle style = door.LeafSide != 0 && door.LeafSide == teamSide ? EntryStyle.ButtonHook : EntryStyle.Cross;
        LastEntryStyle = style;
        LastEntryFirst = first;
        Transform ClearFor(Teammate t)
        {
            bool onLeft = t == atLeft;
            bool goLeft = style == EntryStyle.ButtonHook ? onLeft : !onLeft;
            bool clearLeftOnLeft = SameLateralSide(door, door.clearLeft.position, door.stackLeft.position);
            return goLeft == clearLeftOnLeft ? door.clearLeft : door.clearRight;
        }
        Debug.Log($"[Squad] Vào phòng {door.name} kiểu {style}: {(first != null ? first.CallSign : "-")} vào trước.", this);

        int ia = first != null ? first.GiveOrder(TeammateOrder.ClearRoom, ClearFor(first).position, inside, door) : -1;
        // Khung cửa chỉ lọt một người: người thứ hai đi ngay khi người đầu qua khỏi mặt cửa (đi cùng lúc thì chen nhau, đứng
        // chặn nhau ở ngưỡng cửa). Người đầu bận (gặp địch / canh nghi phạm) hoặc quá EntryWait thì vào luôn. Người đầu bị choáng
        // bởi flash của đội (đứng sát khe cửa) thì không tính giờ: choáng tự hết, tính cả vào thì người ném vượt lên vào trước.
        for (float t = 0f; t < _entryGap || (t < EntryWait && second != null && first != null && !first.IsDead && !Distracted(first)
                 && SideOf(door, first.transform.position) == teamSide);
             t += first != null && NPCStun.IsStunnedObject(first.gameObject) ? 0f : Time.deltaTime)
            yield return null;
        int ib = second != null ? second.GiveOrder(TeammateOrder.ClearRoom, ClearFor(second).position, inside, door) : -1;
        // Chạy vào + quét từng góc: cho thêm thời gian.
        // Người đang canh nghi phạm đã đầu hàng (trong phòng) coi như xong phần mình: đứng canh, không chờ mãi.
        yield return WaitDone(first, ia, second, ib, _stepTimeout * 2f, guardCountsAsDone: true);

        // 2 s liền không ai thấy địch còn cầm súng chưa đầu hàng thì clear xong (người đã đầu hàng vẫn được canh tiếp).
        float quiet = 0f;
        while (quiet < _roomClearQuiet)
        {
            bool threat = false;
            foreach (Teammate t in Members()) threat |= t.HasEnemyTarget;
            quiet = threat ? 0f : quiet + Time.deltaTime;
            yield return null;
        }

        // Đếm người trong phòng (nghi phạm + con tin còn sống, kể cả đã đầu hàng / đã còng) trước khi rời phòng.
        ScanRoom(door, out int suspects, out int civilians, includeSecured: true);
        LastClearedDoor = door;
        LastRoomPeople = suspects + civilians;
        Debug.Log($"[Squad] Clear {door.name} xong: {suspects} nghi phạm, {civilians} con tin.", this);
        ObserverManager.InvokeEvent(CONST.SQUAD_ROOM_CLEAR, door.gameObject);
        OnRoomClear?.Invoke(door);

        // Về gần người chơi báo cáo: "Room clear!" (không có ai) / "Person detected!" (có nghi phạm / con tin).
        bool empty = LastRoomPeople == 0;
        yield return ReturnAndReport(Opener, t => { if (empty) t.SayRoomClear(); else t.SayPersonDetected(); });
    }

    /// <summary>
    /// Cả đội đi theo người chơi (đội hình hiện tại; người đang canh nghi phạm đã đầu hàng vẫn đứng canh). Người báo cáo
    /// (ưu tiên preferred, bận canh thì người rảnh gần người chơi nhất) đi thẳng tới cạnh người chơi (ReportStandOff m,
    /// chỗ của mình trong hàng một có thể xa hơn ReportDistance), tới cách dưới ReportDistance (tối đa StepTimeout * 2)
    /// thì gọi say rồi về chỗ trong đội hình.
    /// </summary>
    private IEnumerator ReturnAndReport(Teammate preferred, System.Action<Teammate> say)
    {
        foreach (Teammate t in Members()) t.GiveOrder(TeammateOrder.Follow);
        Transform head = PlayerRig.Head;
        Teammate speaker = Alive(preferred);
        if (speaker == null || speaker.HasGuardTarget)
        {
            Teammate free = null;
            float best = float.PositiveInfinity;
            foreach (Teammate t in Members())
            {
                if (t.HasGuardTarget) continue;
                float d = head != null ? Vector3.Distance(Flat(t.transform.position), Flat(head.position)) : 0f;
                if (d < best) { best = d; free = t; }
            }
            speaker = free ?? speaker ?? Opener;
        }
        if (speaker == null) yield break;

        Vector3 lastHead = head != null ? head.position : Vector3.zero;
        bool approaching = head != null && !speaker.HasGuardTarget && GiveReportMove(speaker, head);
        for (float t = 0f; t < _stepTimeout * 2f; t += Time.deltaTime)
        {
            if (speaker.IsDead) yield break;
            if (head == null || speaker.HasGuardTarget
                || Vector3.Distance(Flat(speaker.transform.position), Flat(head.position)) <= _reportDistance) break;
            // Người chơi đi chỗ khác: đổi điểm tới.
            if (approaching && Vector3.Distance(Flat(head.position), Flat(lastHead)) > 1f)
            {
                lastHead = head.position;
                approaching = GiveReportMove(speaker, head);
            }
            yield return null;
        }
        if (head != null) speaker.LookAt(head.position);
        say(speaker);
        if (approaching && !speaker.HasGuardTarget) speaker.GiveOrder(TeammateOrder.Follow);
    }

    private const float ReportStandOff = 1.4f;

    /// <summary>Lệnh cho người báo cáo đi tới cạnh người chơi (phía mình đang đứng), nhìn vào người chơi.</summary>
    private static bool GiveReportMove(Teammate speaker, Transform head)
    {
        Vector3 feet = new(head.position.x, speaker.transform.position.y, head.position.z);
        Vector3 dir = Flat(speaker.transform.position - feet);
        dir = dir.sqrMagnitude > 0.01f ? dir.normalized : -Flat(head.forward).normalized;
        if (!NavMesh.SamplePosition(feet + dir * ReportStandOff, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)) return false;
        speaker.GiveOrder(TeammateOrder.MoveTo, hit.position, head.position);
        return true;
    }

    // ---------- Lệnh mới: Còng / Di chuyển / Yểm trợ / Soi gương / Báo cáo ----------

    /// <summary>
    /// Cuff Them: người được chỉ định (không có thì người gần nhất) còng người đó; người kia canh (nghi phạm) / chĩa
    /// súng yểm trợ.
    /// Chỉ còng người ĐÃ đầu hàng (đồng đội không hô hàng, chỉ người chơi hô).
    /// 1. Tới sau lưng, chĩa súng vào đầu tới khi còng được, hô "Restraining.", còng 2-3 s. Không ra sau lưng được: chĩa súng chờ
    ///    người đó quay lưng lại.
    /// 2. Còng xong: cả đội đi theo người chơi, người còng về gần người chơi báo "Cuffs on!".
    /// </summary>
    private IEnumerator RestrainCmd(GameObject target)
    {
        if (target == null) yield break;
        Teammate cuffer = Lead ?? Nearest(target.transform.position);
        if (cuffer == null) yield break;
        bool suspect = target.TryGetComponent(out NPC _);
        Vector3 chest = NPCConditionUtils.CenterOf(target);

        if (target.TryGetComponent(out Hostage hostage) && !hostage.IsSurrendered)
        {
            // Con tin chưa đầu hàng: đồng đội không hô, chờ người chơi hô.
            cuffer.GiveOrder(TeammateOrder.HoldAim, cuffer.transform.position, chest);
            yield break;
        }

        // Người còng thôi canh (việc canh giao cho người kia nếu rảnh), người kia canh / yểm trợ.
        GameObject handOver = cuffer.GuardTarget;
        if (handOver != null) cuffer.SetGuardTarget(null);
        foreach (Teammate other in Members())
        {
            if (other == cuffer) continue;
            if (suspect && !other.HasGuardTarget) other.SetGuardTarget(target);
            else if (handOver != null && handOver != target && !other.HasGuardTarget) other.SetGuardTarget(handOver);
            other.GiveOrder(TeammateOrder.HoldAim, other.transform.position, chest);
        }

        int id = cuffer.GiveOrder(TeammateOrder.Restrain, target.transform.position, chest, null, target);
        yield return WaitDone(cuffer, id, timeout: _stepTimeout * 3f); // đi vòng ra sau lưng rồi mới còng
        if (Alive(cuffer) == null) yield break;
        if (!IsRestrained(target))
        {
            cuffer.GiveOrder(TeammateOrder.HoldAim, cuffer.transform.position, chest);
            yield break;
        }
        yield return ReturnAndReport(cuffer, t =>
            t.Say("Cuffs on!", suspect ? VoiceLine.SuspectSecured : VoiceLine.CivilianSecured, VoiceLine.CuffsOn));
    }


    private static bool IsRestrained(GameObject target)
    {
        if (target == null) return false;
        return target.TryGetComponent(out NPCAgentBase a) && a.IsRestrained;
    }

    /// <summary>Di chuyển: người đầu (chỉ định / A) đi tới điểm, người sau đi theo lệch sau 1.2 m; tới nơi chĩa súng về phía trước.</summary>
    private IEnumerator MoveToCmd(Vector3 point)
    {
        if (!NavMesh.SamplePosition(point, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)) yield break;
        point = hit.position;
        Teammate first = Lead ?? Alive(A) ?? Alive(B);
        Teammate second = null;
        foreach (Teammate m in Members()) if (m != first) second = m;
        if (first == null) yield break;

        // Hướng tới nơi = hướng đoạn đường CUỐI (đường cong quanh vật cản thì khác hẳn đường thẳng tới đích): tới nơi
        // chĩa súng về phía trước theo hướng đang đi, không phải xoay tại chỗ.
        Vector3 dir = Flat(point - first.transform.position);
        var path = new NavMeshPath();
        if (NavMesh.CalculatePath(first.transform.position, point, NavMesh.AllAreas, path) && path.corners.Length >= 2)
        {
            Vector3 last = Flat(path.corners[^1] - path.corners[^2]);
            if (last.sqrMagnitude > 0.01f) dir = last;
        }
        dir = dir.sqrMagnitude > 0.01f ? dir.normalized : first.transform.forward;
        Vector3 look = point + dir * 4f + Vector3.up * 1.3f;
        Vector3 secondSpot = point - dir * 1.2f + Vector3.Cross(Vector3.up, dir) * (second != null && second.Slot == 1 ? 0.6f : -0.6f);
        if (NavMesh.SamplePosition(secondSpot, out NavMeshHit sh, 1f, NavMesh.AllAreas)) secondSpot = sh.position;
        else secondSpot = point;

        // OrderLook = zero: tới nơi giữ nguyên hướng đang đi (node Report Done chỉ dừng, không xoay). Xoay tại chỗ sang
        // một hướng tính trước (agent cắt góc ở khúc cua nên hướng tới nơi luôn lệch đôi chút) là chân quét trên sàn.
        first.SayMoving();
        int i1 = first.GiveOrder(TeammateOrder.MoveTo, point, Vector3.zero);
        if (second != null) second.GiveOrder(TeammateOrder.HoldAim, second.transform.position, look);
        yield return new WaitForSeconds(0.8f); // đi lần lượt
        int i2 = second != null ? second.GiveOrder(TeammateOrder.MoveTo, secondSpot, Vector3.zero) : -1;
        yield return WaitDone(first, i1, second, i2, _stepTimeout * 2f);
        // Mỗi người chĩa súng thẳng theo hướng mình đang đứng.
        foreach (Teammate m in Members())
            m.GiveOrder(TeammateOrder.HoldAim, m.transform.position, m.transform.position + Flat(m.transform.forward).normalized * 4f + Vector3.up * 1.3f);
    }

    /// <summary>Yểm trợ: cả đội đứng tại chỗ chĩa súng vào điểm chỉ (tới khi có lệnh mới).</summary>
    private IEnumerator CoverCmd(Vector3 point)
    {
        HoldAll(point, null);
        yield break;
    }

    /// <summary>Soi gương: stack up, người soi (chỉ định / A) quỳ ở chân cửa soi gương dưới khe, báo, về chỗ stack.</summary>
    private IEnumerator MirrorCmd(DoorController door)
    {
        if (!IsStackedAt(door)) yield return StackUp(door);
        Teammate m = Opener;
        if (m == null) yield break;
        Vector3 look = DoorAimPoint(door);
        foreach (Teammate t in Members())
            if (t != m) t.GiveOrder(TeammateOrder.HoldAim, t.transform.position, look, door);
        int id = m.GiveOrder(TeammateOrder.Mirror, m.transform.position, look, door);
        yield return WaitDone(m, id, timeout: _stepTimeout * 2f + m.MirrorTime);
        HoldAll(look, door);
    }

    /// <summary>Báo cáo tình hình: nghi phạm còn / đã còng / gục, con tin chưa cứu / đã cứu, máu đội.</summary>
    private IEnumerator ReportStatusCmd()
    {
        int susFree = 0, susCuffed = 0, susDown = 0, civFree = 0, civSafe = 0, civDown = 0;
        foreach (NPC n in FindObjectsByType<NPC>(FindObjectsSortMode.None))
        {
            if (n.Team != Team.Suspect) continue;
            if (n.IsDead) susDown++;
            else if (n.IsRestrained) susCuffed++;
            else susFree++;
        }
        foreach (Hostage h in FindObjectsByType<Hostage>(FindObjectsSortMode.None))
        {
            if (h.IsDead) civDown++;
            else if (h.IsRestrained) civSafe++;
            else civFree++;
        }
        var team = new List<string>();
        foreach (Teammate t in Teammate.Active)
            team.Add(t.IsDead ? $"{t.CallSign} down" : $"{t.CallSign} {t.Npc.Health / Mathf.Max(1f, t.Npc.MaxHealth):P0}");
        LastStatus = $"Status: {susFree} suspect(s) unsecured, {susCuffed} restrained, {susDown} down. " +
                     $"{civFree} civilian(s) unsecured, {civSafe} secured{(civDown > 0 ? $", {civDown} down" : "")}. " +
                     $"Team: {string.Join(", ", team)}.";
        Teammate speaker = Lead ?? Opener;
        if (speaker != null) speaker.Say(LastStatus, VoiceLine.ReportStatus);
        yield break;
    }

    /// <summary>
    /// Người cần còng gần point nhất trong range (mặc định RestrainRange): nghi phạm hoặc con tin ĐÃ ĐẦU HÀNG (đồng đội
    /// không hô hàng, người chơi phải hô trước). Còn sống, chưa còng, không bị ai khác đang còng.
    /// </summary>
    public GameObject FindRestrainTarget(Vector3 point, float range = -1f)
    {
        GameObject best = null;
        float bestDist = range > 0f ? range : _restrainRange;
        foreach (NPC n in NPC.Active)
        {
            if (n == null || n.Team != Team.Suspect || n.IsDead || !n.IsSurrendered || n.IsRestrained) continue;
            if (n.TryGetComponent(out NPCCuffable c) && c.IsAICuffing && !BeingCuffedByUs(n.gameObject)) continue;
            Consider(n.gameObject);
        }
        foreach (Hostage h in Hostage.Active)
        {
            if (h == null || h.IsDead || h.IsRestrained || !h.IsSurrendered) continue;
            if (h.TryGetComponent(out HostageCuffable hc) && hc.IsAICuffing && !BeingCuffedByUs(h.gameObject)) continue;
            Consider(h.gameObject);
        }
        return best;

        void Consider(GameObject go)
        {
            float d = Vector3.Distance(Flat(go.transform.position), Flat(point));
            if (d < bestDist) { bestDist = d; best = go; }
        }
    }

    private bool BeingCuffedByUs(GameObject target)
    {
        foreach (Teammate t in Members()) if (t.Order == TeammateOrder.Restrain && t.OrderTarget == target) return true;
        return false;
    }

    /// <summary>
    /// Đếm người trong phòng phía sau cửa (soi gương): nghi phạm chưa còng, con tin chưa còng. Dùng
    /// TeammateRoomCorners.roomVolume nếu có; không thì người ở phía bên kia cửa trong MirrorRange m có đường NavMesh
    /// từ ngay sau cửa tới (không tính người ở phòng khác sau tường).
    /// </summary>
    public void ScanRoom(DoorController door, out int suspects, out int civilians, bool includeSecured = false)
    {
        suspects = civilians = 0;
        if (door == null) return;
        TeammateRoomCorners room = door.GetComponent<TeammateRoomCorners>();
        bool useVolume = room != null && room.roomVolume != null;
        int teamSide = SideOf(door, DoorMid(door));
        Vector3 mid = DoorMid(door);
        Vector3 beyond = mid + Flat(RoomCenter(door) - mid).normalized * 0.8f; // ngay sau khe cửa, phía phòng
        bool hasBeyond = NavMesh.SamplePosition(beyond, out NavMeshHit bh, 1.5f, NavMesh.AllAreas);
        var path = new NavMeshPath();

        bool InRoom(Vector3 p)
        {
            if (useVolume) return room.Contains(p);
            if (SideOf(door, p) == teamSide || Vector3.Distance(Flat(p), Flat(mid)) > _mirrorRange) return false;
            if (!hasBeyond) return true;
            if (!NavMesh.CalculatePath(bh.position, p, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) return false;
            float len = 0f;
            for (int i = 1; i < path.corners.Length; i++) len += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            return len <= _mirrorRange * 1.5f;
        }

        foreach (NPC n in NPC.Active)
            if (n != null && n.Team == Team.Suspect && !n.IsDead && (includeSecured || !n.IsRestrained) && InRoom(n.transform.position)) suspects++;
        foreach (Hostage h in Hostage.Active)
            if (h != null && !h.IsDead && (includeSecured || !h.IsRestrained) && InRoom(h.transform.position)) civilians++;
    }

    /// <summary>Node Mirror soi xong: đếm, lưu LastMirror, người soi báo.</summary>
    public MirrorReport ReportMirror(Teammate who, DoorController door)
    {
        ScanRoom(door, out int suspects, out int civilians);
        LastMirror = new MirrorReport { Door = door, Suspects = suspects, Civilians = civilians, Time = Time.time };
        if (who != null) who.SayMirror(suspects, civilians);
        Debug.Log($"[Squad] Soi gương {door.name}: {suspects} nghi phạm, {civilians} con tin.", this);
        return LastMirror;
    }

    private void HoldAll(Vector3 look, DoorController door)
    {
        foreach (Teammate t in Members()) t.GiveOrder(TeammateOrder.HoldAim, t.transform.position, look, door);
    }

    /// <summary>
    /// Chờ đồng đội báo xong việc. Mỗi người tối đa timeout (mặc định StepTimeout) giây, không tính lúc đang
    /// giao chiến / canh nghi phạm / chĩa súng chờ người sắp còng quay lưng lại (xong thì đồng đội tự quay lại làm tiếp). Người chết hoặc đã nhận lệnh khác thì thôi chờ.
    /// </summary>
    private IEnumerator WaitDone(Teammate a, int ia, Teammate b = null, int ib = -1, float timeout = -1f, bool guardCountsAsDone = false)
    {
        float limit = timeout > 0f ? timeout : _stepTimeout;
        float ta = 0f, tb = 0f;
        while (Pending(a, ia, ref ta, limit, guardCountsAsDone) | Pending(b, ib, ref tb, limit, guardCountsAsDone)) yield return null;
    }

    private static bool Pending(Teammate t, int id, ref float elapsed, float limit, bool guardCountsAsDone = false)
    {
        if (t == null || t.IsDead || id < 0 || t.OrderId != id || t.IsOrderFinished) return false;
        if (guardCountsAsDone && t.HasGuardTarget) return false;
        if (!t.HasEnemyTarget && !t.HasGuardTarget && !t.IsWaitingToCuff) elapsed += Time.deltaTime;
        if (elapsed <= limit) return true;
        Debug.LogWarning($"[Squad] {t.CallSign} quá {limit:0} s chưa xong việc {t.Order}, đi bước tiếp.", t);
        return false;
    }

    // ---------- Canh nghi phạm ----------

    private void OnSuspectSurrendered(NPC suspect)
    {
        if (suspect == null || suspect.Team != Team.Suspect) return;
        Teammate best = null;
        float bestDist = _guardRadius;
        foreach (Teammate t in Members())
        {
            if (t.HasGuardTarget) continue;
            float d = Vector3.Distance(t.transform.position, suspect.transform.position);
            if (d <= bestDist) { bestDist = d; best = t; }
        }
        if (best == null) return;
        best.SetGuardTarget(suspect.gameObject);
        _guardSince[suspect.gameObject] = Time.time;
        Debug.Log($"[Squad] {best.CallSign} canh {suspect.name}.", best);
    }

    private void OnSuspectDone(NPC suspect)
    {
        if (suspect == null) return;
        _guardSince.Remove(suspect.gameObject);
        foreach (Teammate t in Members())
            if (t.GuardTarget == suspect.gameObject) t.SetGuardTarget(null);
    }

    private void OnTeammateDied(Teammate t)
    {
        Debug.LogWarning($"[Squad] Đồng đội {t.CallSign} đã chết: thua màn.", t);
        foreach (Teammate other in Members())
            if (other != t) other.Say("Officer down!", VoiceLine.ManDown);
        OnTeammateDown?.Invoke(t);
    }

    // ---------- Phím test ----------

    private void UpdateTestKeys()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null) return;

        if (kb.gKey.wasPressedThisFrame)
        {
            _flashFirst = !_flashFirst;
            Debug.Log($"[Squad] Flashbang first: {(_flashFirst ? "BẬT" : "TẮT")}", this);
        }
        if (kb.digit4Key.wasPressedThisFrame) Issue(SquadCommand.FallIn);

        SquadCommand? cmd = kb.digit1Key.wasPressedThisFrame ? SquadCommand.StackUp
            : kb.digit2Key.wasPressedThisFrame ? SquadCommand.OpenAndClear
            : kb.digit3Key.wasPressedThisFrame ? SquadCommand.BreachAndClear
            : kb.digit5Key.wasPressedThisFrame ? SquadCommand.OpenDoor
            : kb.digit6Key.wasPressedThisFrame ? SquadCommand.PickLock
            : kb.digit7Key.wasPressedThisFrame ? SquadCommand.ThrowFlash
            : null;
        if (cmd == null) return;

        DoorController door = FindDoorNearPlayer();
        if (door == null) Debug.LogWarning($"[Squad] Không có cửa nào (đủ điểm stack, đúng phía) trong {_doorRange} m quanh người chơi.", this);
        else Issue(cmd.Value, door);
    }

    /// <summary>Cửa gần người chơi nhất có đủ điểm AI và người chơi đứng đúng phía stack.</summary>
    public DoorController FindDoorNearPlayer()
    {
        Transform head = PlayerRig.Head;
        return head != null ? FindTargetDoor(head.position, head.forward) : null;
    }

    /// <summary>
    /// Cửa người chơi định ra lệnh: trong DoorRange, đủ điểm AI, đứng đúng phía stack; ưu tiên cửa gần và nằm
    /// gần hướng nhìn / hướng trỏ (forward). forward = zero thì chỉ xét khoảng cách.
    /// </summary>
    public DoorController FindTargetDoor(Vector3 origin, Vector3 forward)
    {
        DoorController best = null;
        float bestScore = float.PositiveInfinity;
        Vector3 fwd = Flat(forward);
        bool useAngle = fwd.sqrMagnitude > 0.0001f;
        foreach (DoorController door in DoorController.All)
        {
            if (door == null || !CanIssue(SquadCommand.StackUp, door, origin)) continue;
            Vector3 to = Flat(DoorMid(door) - origin);
            float d = to.magnitude;
            if (d > _doorRange) continue;
            float score = d + (useAngle && d > 0.01f ? Vector3.Angle(fwd, to) / 30f : 0f); // 30° lệch = 1 m xa hơn
            if (score < bestScore) { bestScore = score; best = door; }
        }
        return best;
    }

    /// <summary>
    /// Các dòng của menu lệnh theo ngữ cảnh (menu VR dựng chữ / màu từ danh sách này):
    /// - Luôn có: FOLLOW ME (FallIn), MOVE FORWARD, COVER ME.
    /// - Gần một cửa (aimedDoor nếu đang nhắm và trong DoorRange, không thì cửa gần người chơi nhất, đúng phía stack):
    ///   cửa chưa mở -> OPEN DOOR + OPEN AND FLASH + OPEN AND CLEAR + OPEN, FLASH AND CLEAR; cửa đã mở / đã phá -> THROW FLASH + CLEAR ROOM (OpenAndClear).
    /// - Người chơi cách con tin / nghi phạm đã đầu hàng (chưa còng) dưới CuffMenuRange -> CUFF THEM (Restrain).
    /// Lệnh không ra được ngay (vd. hết flash) thì Usable = false.
    /// </summary>
    public void BuildMenu(Vector3 playerPos, Vector3 playerForward, DoorController aimedDoor, List<SquadMenuItem> items)
    {
        items.Clear();
        foreach (SquadCommand cmd in new[] { SquadCommand.FallIn, SquadCommand.MoveForward, SquadCommand.CoverMe })
            items.Add(new SquadMenuItem { Command = cmd, Usable = CanIssue(cmd, null, playerPos) });

        DoorController door = MenuDoor(playerPos, playerForward, aimedDoor);
        if (door != null)
        {
            if (!IsOpen(door))
            {
                items.Add(new SquadMenuItem { Command = SquadCommand.OpenDoor, Door = door, Usable = CanIssue(SquadCommand.OpenDoor, door, playerPos) });
                Teammate prevLead = _lead;
                _lead = DefaultLead(SquadCommand.OpenAndFlash, door, playerPos); // người sẽ mở cửa (không ném)
                bool canOpenFlash = CanIssue(SquadCommand.OpenAndFlash, door, playerPos);
                _lead = null; // hai lệnh xông vào dùng phân công mặc định (A mở, B ném flash)
                bool canClear = CanIssue(SquadCommand.OpenAndClear, door, playerPos);
                bool canFlashClear = CanIssue(SquadCommand.OpenFlashAndClear, door, playerPos);
                _lead = prevLead;
                items.Add(new SquadMenuItem { Command = SquadCommand.OpenAndFlash, Door = door, Usable = canOpenFlash });
                items.Add(new SquadMenuItem { Command = SquadCommand.OpenAndClear, Door = door, Usable = canClear });
                items.Add(new SquadMenuItem { Command = SquadCommand.OpenFlashAndClear, Door = door, Usable = canFlashClear });
            }
            else
            {
                Teammate prev = _lead;
                _lead = DefaultLead(SquadCommand.ThrowFlash, door, playerPos); // xét lựu đạn của đúng người sẽ ném
                bool canFlash = CanIssue(SquadCommand.ThrowFlash, door, playerPos);
                _lead = prev;
                items.Add(new SquadMenuItem { Command = SquadCommand.ThrowFlash, Door = door, Usable = canFlash });
                items.Add(new SquadMenuItem { Command = SquadCommand.OpenAndClear, Door = door, Usable = CanIssue(SquadCommand.OpenAndClear, door, playerPos) });
            }
        }

        GameObject cuff = FindRestrainTarget(playerPos, _cuffMenuRange);
        if (cuff != null)
            items.Add(new SquadMenuItem { Command = SquadCommand.Restrain, Target = cuff, Point = cuff.transform.position, Usable = true });
    }

    /// <summary>Cửa của menu: cửa đang nhắm (trong DoorRange, đúng phía stack), không thì cửa gần người chơi nhất.</summary>
    private DoorController MenuDoor(Vector3 playerPos, Vector3 playerForward, DoorController aimedDoor)
    {
        if (aimedDoor != null && aimedDoor.stackLeft != null && aimedDoor.stackRight != null
            && Vector3.Distance(Flat(DoorMid(aimedDoor)), Flat(playerPos)) <= _doorRange
            && CanIssue(SquadCommand.StackUp, aimedDoor, playerPos)) return aimedDoor;
        return FindTargetDoor(playerPos, playerForward);
    }

    /// <summary>Cửa gần point nhất (trong range) có đủ điểm stack/clear, không xét phía (dùng cho test).</summary>
    public DoorController FindDoorNear(Vector3 point, float range)
    {
        DoorController best = null;
        float bestDist = range;
        foreach (DoorController door in DoorController.All)
        {
            if (door == null || door.stackLeft == null || door.stackRight == null || door.clearLeft == null || door.clearRight == null) continue;
            float d = Vector3.Distance(Flat(DoorMid(door)), Flat(point));
            if (d < bestDist) { bestDist = d; best = door; }
        }
        return best;
    }

    // ---------- Tiện ích ----------

    private IEnumerable<Teammate> Members()
    {
        Teammate a = Alive(A), b = Alive(B);
        if (a != null) yield return a;
        if (b != null && b != a) yield return b;
    }

    private static Teammate Alive(Teammate t) => t != null && !t.IsDead ? t : null;

    private Teammate Nearest(Vector3 point)
    {
        Teammate best = null;
        float bestDist = float.PositiveInfinity;
        foreach (Teammate t in Members())
        {
            float d = Vector3.Distance(t.transform.position, point);
            if (d < bestDist) { bestDist = d; best = t; }
        }
        return best;
    }

    private static float Dist(Teammate t, Transform spot) =>
        t == null || spot == null ? 0f : Vector3.Distance(Flat(t.transform.position), Flat(spot.position));

    /// <summary>
    /// point (chỗ stack) nằm phía tay nắm cửa theo trục X local của cửa. Bản lề nằm ở một mép khung, nên phía tay nắm =
    /// hướng từ bản lề về giữa ô cửa (giữa 2 điểm stack). Không dùng LeafAxisSign vì đó là chiều quay, không phải phía
    /// của cánh cửa (vd. Door_Room_1: LeafAxisSign +1 nhưng tay nắm ở phía -X). Bản lề trùng giữa ô cửa thì dùng tay nắm
    /// (DoorHandleGrab / LockPoint).
    /// </summary>
    public static bool IsHandleSide(DoorController door, Vector3 point)
    {
        float hingeX = door.HingeLocalPosition.x;
        float centerX = door.transform.InverseTransformPoint(DoorMid(door)).x;
        float toHandle = centerX - hingeX;
        if (Mathf.Abs(toHandle) < 0.1f)
        {
            Transform handle = NPCDoorUtils.FindDoorHandle(door, 1f) ?? NPCDoorUtils.FindDoorHandle(door, -1f);
            toHandle = handle != null ? door.transform.InverseTransformPoint(handle.position).x - hingeX : door.LeafAxisSign;
        }
        float x = door.transform.InverseTransformPoint(point).x;
        return Mathf.Sign(x - centerX) == Mathf.Sign(toHandle);
    }

    /// <summary>a và b cùng nằm một bên trục giữa cửa (theo X local của cửa, so với giữa 2 điểm stack).</summary>
    private static bool SameLateralSide(DoorController door, Vector3 a, Vector3 b)
    {
        float mid = door.transform.InverseTransformPoint(DoorMid(door)).x;
        return Mathf.Sign(door.transform.InverseTransformPoint(a).x - mid) == Mathf.Sign(door.transform.InverseTransformPoint(b).x - mid);
    }

    private static bool CanThrowFlash(Teammate t)
    {
        if (t == null) return false;
        NPCGrenadeThrower thrower = t.GetComponentInChildren<NPCGrenadeThrower>();
        return thrower != null && thrower.FlashbangPrefabAssigned && thrower.Flashbangs != 0;
    }

    private Teammate FindSlot(int slot)
    {
        foreach (Teammate t in Teammate.Active)
            if (t.Slot == slot && t != _alpha && t != _bravo) return t;
        // Hai người cùng Slot: người thứ hai làm B.
        if (slot == 1)
            foreach (Teammate t in Teammate.Active)
                if (t != A) return t;
        return null;
    }

    /// <summary>
    /// Mọi người đã đứng đúng chỗ stack (dưới StackedDistance). Rộng hơn thế thì người đứng gần giữa cửa cũng bị coi là đã
    /// vào chỗ: đứng chắn tay nắm, người mở cửa không tới được.
    /// </summary>
    private bool IsStackedAt(DoorController door)
    {
        (Teammate left, Teammate right) = StackPair(door);
        return (left == null || Dist(left, door.stackLeft) < StackedDistance) && (right == null || Dist(right, door.stackRight) < StackedDistance);
    }

    private const float StackedDistance = 0.6f;

    public static bool IsOpen(DoorController door) => door.State == DoorState.Open || door.State == DoorState.Breached;

    private static int SideOf(DoorController door, Vector3 point) => door.transform.InverseTransformPoint(point).z >= 0f ? 1 : -1;

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    private static Vector3 DoorMid(DoorController door) => (door.stackLeft.position + door.stackRight.position) * 0.5f;

    /// <summary>Giữa 2 điểm clear (trên sàn): nơi ném flash.</summary>
    private static Vector3 RoomCenter(DoorController door) => (door.clearLeft.position + door.clearRight.position) * 0.5f;

    /// <summary>
    /// Điểm ném flashbang: sâu vào giữa phòng chứ không phải điểm clear sát cửa (cách khung cửa ~1 m, ném vào đó
    /// trông như thả bom ngay ngưỡng cửa). Đo chiều sâu phòng theo hướng vào phòng bằng NavMesh.Raycast từ điểm clear
    /// tới tường đối diện, ném tới khoảng giữa phần còn lại (thêm 0.5 - 3.5 m so với điểm clear).
    /// </summary>
    private static Vector3 FlashTarget(DoorController door)
    {
        Vector3 center = RoomCenter(door);
        Vector3 into = Flat(center - DoorMid(door));
        if (into.sqrMagnitude < 0.01f || !NavMesh.SamplePosition(center, out NavMeshHit start, 1f, NavMesh.AllAreas)) return center;
        into.Normalize();
        const float probe = 8f;
        float depth = NavMesh.Raycast(start.position, start.position + into * probe, out NavMeshHit wall, NavMesh.AllAreas)
            ? wall.distance : probe;
        Vector3 target = start.position + into * Mathf.Clamp(depth * 0.5f, 0.5f, 3.5f);
        return NavMesh.SamplePosition(target, out NavMeshHit onMesh, 1f, NavMesh.AllAreas) ? onMesh.position : target;
    }

    /// <summary>Chĩa súng vào giữa cửa (ngang ngực), nhìn từ chỗ stack vào phòng.</summary>
    private static Vector3 DoorAimPoint(DoorController door) => RoomCenter(door) + Vector3.up * 1.3f;

    /// <summary>Điểm sâu trong phòng để chĩa súng sau khi vào.</summary>
    private static Vector3 RoomLookPoint(DoorController door)
    {
        Vector3 center = RoomCenter(door);
        Vector3 dir = Flat(center - DoorMid(door));
        return center + (dir.sqrMagnitude > 0.01f ? dir.normalized * 3f : Vector3.zero) + Vector3.up * 1.3f;
    }
}
