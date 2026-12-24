using System;
using UnityEngine;

/// <summary>Các loại câu NPC có thể nói: dân thường (con tin), nghi phạm, đồng đội (xem VoiceRole).</summary>
public enum VoiceLine
{
    /// <summary>Kêu cứu khi chưa thấy ai.</summary>
    Help,
    /// <summary>Hoảng sợ: thấy người chơi, nổ gần, bị hô mà chưa giơ tay.</summary>
    Scared,
    /// <summary>Giơ tay đầu hàng ("Đừng bắn!").</summary>
    Comply,
    /// <summary>Bị còng xong (bình tĩnh lại, cảm ơn).</summary>
    Cuffed,
    /// <summary>Trúng đạn / bị thương.</summary>
    Hurt,
    /// <summary>Chết.</summary>
    Death,

    // ----- Nghi phạm (Suspect). Chỉ thêm vào cuối: giá trị enum đã lưu trong asset. -----
    /// <summary>Phát hiện cảnh sát ("Cops!").</summary>
    Spotted,
    /// <summary>Thách thức khi bị hô mà không chịu ("Get out of here!").</summary>
    Taunt,
    /// <summary>Đe dọa con tin ("Back off or he dies!").</summary>
    Threaten,
    /// <summary>Bỏ chạy ("Run!").</summary>
    Flee,
    /// <summary>Nạp đạn ("Reloading!").</summary>
    Reloading,
    /// <summary>Rút / ném lựu đạn ("Grenade!").</summary>
    GrenadeOut,
    /// <summary>Bị choáng ("Ahh, my eyes!").</summary>
    Stunned,
    /// <summary>Nghe tiếng động, đi xem ("What was that?").</summary>
    Investigate,

    // ----- Đồng đội (Officer) -----
    /// <summary>Nhận lệnh ("Copy." / "On it.").</summary>
    Ack,
    /// <summary>Đang di chuyển ("Moving.").</summary>
    Moving,
    /// <summary>Đã vào vị trí cửa ("Stacked up.").</summary>
    Stacked,
    /// <summary>Cửa khóa ("Door is locked.").</summary>
    DoorLocked,
    /// <summary>Đã mở cửa / phá khóa xong ("Door's open." / "Lock's picked.").</summary>
    DoorOpened,
    /// <summary>Ném flash ("Flashbang out!").</summary>
    FlashOut,
    /// <summary>Phòng an toàn ("Room clear!").</summary>
    RoomClear,
    /// <summary>Phát hiện nghi phạm ("Contact!").</summary>
    Contact,
    /// <summary>Hô hàng ("Police! Drop your weapon!").</summary>
    ShoutCompliance,
    /// <summary>Đang còng ("Restraining.").</summary>
    Restraining,
    /// <summary>Còng xong nghi phạm ("Suspect secured.").</summary>
    SuspectSecured,
    /// <summary>Còng xong con tin ("Civilian secured.").</summary>
    CivilianSecured,
    /// <summary>Soi gương: có nghi phạm ("I see suspects.").</summary>
    MirrorSuspects,
    /// <summary>Soi gương: có dân thường ("Civilians inside.").</summary>
    MirrorCivilians,
    /// <summary>Soi gương: trống ("Looks clear.").</summary>
    MirrorClear,
    /// <summary>Báo cáo tình hình (phụ đề đọc số người).</summary>
    ReportStatus,
    /// <summary>Trúng đạn ("I'm hit!").</summary>
    Hit,
    /// <summary>Đồng đội gục ("Officer down!").</summary>
    ManDown,

    // ----- Dân thường (bổ sung) -----
    /// <summary>Không dùng nữa. Giữ lại để giá trị enum phía sau không bị lệch.</summary>
    Rescued,
    /// <summary>Van xin khi bị hô mà chưa giơ tay ("Please don't shoot!").</summary>
    Pleading,

    // ----- Đồng đội (bổ sung) -----
    /// <summary>Clear phòng xong, trong phòng còn người (nghi phạm / con tin) ("Person detected!").</summary>
    PersonDetected,
    /// <summary>Còng xong, báo người chơi ("Cuffs on!").</summary>
    CuffsOn,

    // ----- Người chơi -----
    OrderFallIn,
    OrderStackUp,
    OrderMoveTo,
    OrderOpenDoor,
    OrderOpenAndClear,
    OrderOpenFlashAndClear,
    OrderBreachAndClear,
    OrderThrowFlash,
    OrderPickLock,
    OrderRestrain,
    /// <summary>Hô hàng khi có nghi phạm cầm súng trong tầm.</summary>
    ShoutArmed,
    PickingLock,
    DeployingCharge,
    /// <summary>Còng xong (đọc quyền).</summary>
    Arrest,

    // ----- Phản ứng theo sự kiện -----
    /// <summary>Nghi phạm đầu hàng.</summary>
    SuspectComplied,
    /// <summary>Nghi phạm chết.</summary>
    SuspectDown,
    /// <summary>(Nghi phạm) đồng bọn gục.</summary>
    AllyDown,
    /// <summary>(Nghi phạm) cảnh sát gục.</summary>
    CopDown,
    /// <summary>(Nghi phạm) cửa bị phá.</summary>
    BreachReaction,
    /// <summary>Đối tượng không chịu cho còng.</summary>
    WontComply,
    /// <summary>Cửa không mở được (không phải do khóa).</summary>
    DoorBlocked,
    /// <summary>Soi gương: từ 2 nghi phạm.</summary>
    MirrorTwoSuspects,
    /// <summary>Soi gương: từ 2 dân thường.</summary>
    MirrorTwoCivilians,
    /// <summary>Soi gương: có cả nghi phạm và dân thường.</summary>
    MirrorMixed,
}

/// <summary>Vai của bộ giọng: quyết định danh sách câu được thêm sẵn.</summary>
public enum VoiceRole
{
    Civilian,
    Suspect,
    Officer,
    Player,
}

/// <summary>
/// Bộ giọng của một vai (Create > VR SWAT > NPC Voice Set): Enemy_Voice, Teammate_Voice, Hostage_Voice, Player_Voice.
/// Chỉ giữ CÁCH NÓI (ưu tiên, cooldown, pitch, loại câu → sự kiện) và danh sách giọng. Câu chữ và clip nằm trong
/// Voice Lines (<see cref="VRSwat.VoiceLines"/>). Giọng chưa có clip cho câu đó thì im lặng.
/// </summary>
[CreateAssetMenu(menuName = "VR SWAT/NPC Voice Set", fileName = "NPCVoiceSet")]
public class NPCVoiceSet : ScriptableObject
{
    [Serializable]
    public class Entry
    {
        [HideInInspector] public string Name; // nhãn trong Inspector (= tên câu), tự cập nhật
        public VoiceLine Line;
        [Tooltip("Sự kiện trong Voice Lines (phần key sau tiền tố, vd. AnnouncedFlee). Để trống sẽ tự điền mặc định.")]
        public string[] Events = Array.Empty<string>();
        [Range(0f, 1f)] public float Volume = 1f;
        [Tooltip("Pitch random trong khoảng này để các lần nói không giống hệt nhau.")]
        public Vector2 Pitch = new(0.96f, 1.04f);
        [Tooltip("Câu ưu tiên cao hơn cắt câu đang nói; thấp hơn thì bị bỏ qua.")]
        public int Priority;
        [Tooltip("Cùng độ ưu tiên thì cắt câu đang nói (vd. Hurt khi trúng nhiều viên liên tiếp).")]
        public bool InterruptSamePriority;
        [Tooltip("Khoảng nghỉ tối thiểu (giây) giữa 2 lần nói câu loại này.")]
        public float Cooldown;
    }

    /// <summary>Một giọng của vai. Tên trùng tên thư mục clip trong Assets/Audios/Voice/&lt;Vai&gt;/.</summary>
    [Serializable]
    public class VoiceProfile
    {
        public string Name;
        [Range(0.8f, 1.2f)] public float BasePitch = 1f;
    }

    [Tooltip("Vai: Civilian (con tin), Suspect (nghi phạm), Officer (đồng đội). Quyết định các câu được thêm sẵn.")]
    [SerializeField] private VoiceRole _role = VoiceRole.Civilian;
    [Tooltip("Bộ câu thoại chung của vai.")]
    [SerializeField] private VRSwat.VoiceLines _lines;
    [Tooltip("Các giọng của vai. Mỗi NPC tự nhận một giọng khi spawn.")]
    [SerializeField] private VoiceProfile[] _voices = Array.Empty<VoiceProfile>();
    [Header("Cách nói từng loại câu")]
    [SerializeField] private Entry[] _entries = DefaultEntries();

    public VoiceRole Role => _role;
    public VRSwat.VoiceLines Lines => _lines;
    public System.Collections.Generic.IReadOnlyList<VoiceProfile> Voices => _voices ?? Array.Empty<VoiceProfile>();

    /// <summary>Tên thư mục vai trong Assets/Audios/Voice (trùng speaker của Voice Lines).</summary>
    public static string RoleFolder(VoiceRole role) => role == VoiceRole.Civilian ? "Hostage" : role.ToString();

    public float BasePitchOf(string voice)
    {
        foreach (VoiceProfile v in Voices)
            if (v != null && v.Name == voice) return v.BasePitch;
        return 1f;
    }

    /// <summary>
    /// Bảng map mặc định: loại câu → sự kiện trong Voice Lines (key = tiền tố_Sự kiện). Được ghi vào asset khi
    /// Events còn trống; lúc chạy chỉ đọc Events của entry.
    /// </summary>
    public static string[] DefaultEvents(VoiceLine line) => line switch
    {
        // Dân thường + nghi phạm
        VoiceLine.Help => new[] { "CalledForHelp" },
        VoiceLine.Scared => new[] { "ReactedScared", "AnnouncedFlee" },
        VoiceLine.Pleading => new[] { "AnnouncedEnemy" },
        VoiceLine.Comply => new[] { "AnnouncedCompliant" },
        VoiceLine.Cuffed => new[] { "AnnouncedRestrained" },
        VoiceLine.Hurt => new[] { "ReactedInjuryNormal", "ReactedInjuryIntense" },
        VoiceLine.Death => new[] { "ReactedDeath" },
        VoiceLine.Spotted => new[] { "AnnouncedSpottedOfficer", "AnnouncedSpottedOfficerSurprised", "AnnouncedSpottedOfficerScared" },
        VoiceLine.Taunt => new[] { "AnnouncedNonCompliant" },
        VoiceLine.Threaten => new[] { "ThreatenedHostage", "TalkedToHostage", "RepliedToHostage" },
        VoiceLine.Flee => new[] { "AnnouncedFlee" },
        VoiceLine.Investigate => new[] { "AnnouncedInvestigate" },
        VoiceLine.Stunned => new[] { "ReactedBang", "ReactedPepper" },
        VoiceLine.Reloading => new[] { "ReportedReloading" },
        VoiceLine.GrenadeOut => new[] { "ReportedGrenade" },
        // Đồng đội
        VoiceLine.Ack => new[] { "ReportedGenericOrderReply", "RepliedTOC" },
        VoiceLine.Moving => new[] { "RepliedMoveTo" },
        VoiceLine.Stacked => new[] { "CompletedFallIn" },
        VoiceLine.DoorLocked => new[] { "ReportedDoorLocked" },
        VoiceLine.DoorOpened => new[] { "ReportedDoorUnlocked", "ReportedDoorOpen" },
        VoiceLine.FlashOut => new[] { "ReportedDeployingFlashbang" },
        VoiceLine.RoomClear => new[] { "AnnouncedClear" },
        VoiceLine.Contact => new[] { "ReportedSuspectSpotted" },
        VoiceLine.ShoutCompliance => new[] { "AnnouncedComply" },
        VoiceLine.Restraining => new[] { "ReportedRestraining" },
        VoiceLine.SuspectSecured => new[] { "ReportedSuspectRestrained" },
        VoiceLine.CivilianSecured => new[] { "ReportedCivilianRestrained", "ReportedCivilianSecured" },
        VoiceLine.CuffsOn => new[] { "ReportedCuffsOn" },
        VoiceLine.PersonDetected => new[] { "ReportedPersonDetected" },
        VoiceLine.MirrorSuspects => new[] { "ReportedMirrorSuspects" },
        VoiceLine.MirrorCivilians => new[] { "ReportedMirrorCivilians" },
        VoiceLine.MirrorClear => new[] { "ReportedThresholdClear" },
        VoiceLine.ReportStatus => new[] { "ReportedStatus" },
        VoiceLine.Hit => new[] { "ReportedHit" },
        VoiceLine.ManDown => new[] { "ReportedOfficerDown" },
        // Phản ứng theo sự kiện
        VoiceLine.SuspectComplied => new[] { "AnnouncedSuspectComplied" },
        VoiceLine.SuspectDown => new[] { "ReportedSuspectDown", "ReportedSuspectNeutralized" },
        VoiceLine.AllyDown => new[] { "ReactedDownSuspect" },
        VoiceLine.CopDown => new[] { "ReactedDownOfficer" },
        VoiceLine.BreachReaction => new[] { "ReactedBreach", "ShotAtBreachedDoor" },
        VoiceLine.WontComply => new[] { "ReportedSuspectWillNotComply" },
        VoiceLine.DoorBlocked => new[] { "ReportedDoorBlocked" },
        VoiceLine.MirrorTwoSuspects => new[] { "ReportedTwoSuspectsSeen" },
        VoiceLine.MirrorTwoCivilians => new[] { "ReportedTwoCiviliansSeen" },
        VoiceLine.MirrorMixed => new[] { "ReportedSuspectsAndCivsSeen" },
        // Người chơi
        VoiceLine.OrderFallIn => new[] { "OrderedFallIn" },
        VoiceLine.OrderStackUp => new[] { "OrderedStackUp" },
        VoiceLine.OrderMoveTo => new[] { "OrderedMoveNClear" },
        VoiceLine.OrderOpenDoor => new[] { "OrderedOpenDoor" },
        VoiceLine.OrderOpenAndClear => new[] { "OrderedBreachNClear" },
        VoiceLine.OrderOpenFlashAndClear => new[] { "OrderedBangNClear" },
        VoiceLine.OrderBreachAndClear => new[] { "OrderedBreachNMakeEntry" },
        VoiceLine.OrderThrowFlash => new[] { "OrderedDeployBang" },
        VoiceLine.OrderPickLock => new[] { "OrderedPickLock" },
        VoiceLine.OrderRestrain => new[] { "OrderedRestrain" },
        VoiceLine.ShoutArmed => new[] { "AnnouncedComplyWithGun" },
        VoiceLine.PickingLock => new[] { "ReportedPickingLock" },
        VoiceLine.DeployingCharge => new[] { "ReportedDeployingC2" },
        VoiceLine.Arrest => new[] { "ArrestedSuspect" },
        _ => Array.Empty<string>(),
    };

    /// <summary>Mọi câu (để xem / test).</summary>
    public System.Collections.Generic.IReadOnlyList<Entry> Entries => _entries ?? Array.Empty<Entry>();

    public Entry Get(VoiceLine line)
    {
        if (_entries == null) return null;
        foreach (Entry e in _entries)
            if (e != null && e.Line == line) return e;
        return null;
    }

    /// <summary>Câu mặc định của dân thường. Ưu tiên: Chết > Bị thương > Đầu hàng / Bị còng > Sợ > Kêu cứu.</summary>
    public static Entry[] DefaultEntries() => DefaultEntries(VoiceRole.Civilian);

    /// <summary>Câu mặc định theo vai (độ ưu tiên, cooldown hợp lý; clip gán sau).</summary>
    public static Entry[] DefaultEntries(VoiceRole role) => role switch
    {
        VoiceRole.Suspect => new[]
        {
            new Entry { Line = VoiceLine.Investigate, Priority = 0, Cooldown = 6f },
            new Entry { Line = VoiceLine.Cuffed, Priority = 2, Cooldown = 1.5f },
            new Entry { Line = VoiceLine.AllyDown, Priority = 1, Cooldown = 8f },
            new Entry { Line = VoiceLine.CopDown, Priority = 1, Cooldown = 8f },
            new Entry { Line = VoiceLine.BreachReaction, Priority = 2, Cooldown = 6f },
            new Entry { Line = VoiceLine.Taunt, Priority = 2, Cooldown = 5f },
            new Entry { Line = VoiceLine.Spotted, Priority = 1, Cooldown = 8f },
            new Entry { Line = VoiceLine.Reloading, Priority = 1, Cooldown = 4f },
            new Entry { Line = VoiceLine.Threaten, Priority = 2, Cooldown = 4f },
            new Entry { Line = VoiceLine.Flee, Priority = 2, Cooldown = 5f },
            new Entry { Line = VoiceLine.GrenadeOut, Priority = 2, Cooldown = 3f },
            new Entry { Line = VoiceLine.Comply, Priority = 2, Cooldown = 1.5f },
            new Entry { Line = VoiceLine.Stunned, Priority = 3, Cooldown = 2f },
            new Entry { Line = VoiceLine.Hurt, Priority = 3, InterruptSamePriority = true, Cooldown = 0.35f, Pitch = new Vector2(0.94f, 1.06f) },
            new Entry { Line = VoiceLine.Death, Priority = 4, Pitch = new Vector2(0.97f, 1.03f) },
        },
        VoiceRole.Officer => new[]
        {
            new Entry { Line = VoiceLine.Moving, Priority = 0, Cooldown = 4f },
            new Entry { Line = VoiceLine.SuspectComplied, Priority = 1, Cooldown = 2f },
            new Entry { Line = VoiceLine.SuspectDown, Priority = 1, Cooldown = 4f },
            new Entry { Line = VoiceLine.WontComply, Priority = 1, Cooldown = 2f },
            new Entry { Line = VoiceLine.DoorBlocked, Priority = 1, Cooldown = 2f },
            new Entry { Line = VoiceLine.MirrorTwoSuspects, Priority = 1, Cooldown = 1f },
            new Entry { Line = VoiceLine.MirrorTwoCivilians, Priority = 1, Cooldown = 1f },
            new Entry { Line = VoiceLine.MirrorMixed, Priority = 1, Cooldown = 1f },
            new Entry { Line = VoiceLine.Ack, Priority = 1, Cooldown = 0.8f },
            new Entry { Line = VoiceLine.Stacked, Priority = 1, Cooldown = 2f },
            new Entry { Line = VoiceLine.DoorLocked, Priority = 1, Cooldown = 2f },
            new Entry { Line = VoiceLine.DoorOpened, Priority = 1, Cooldown = 2f },
            new Entry { Line = VoiceLine.MirrorSuspects, Priority = 1, Cooldown = 1f },
            new Entry { Line = VoiceLine.MirrorCivilians, Priority = 1, Cooldown = 1f },
            new Entry { Line = VoiceLine.MirrorClear, Priority = 1, Cooldown = 1f },
            new Entry { Line = VoiceLine.ReportStatus, Priority = 1, Cooldown = 1f },
            new Entry { Line = VoiceLine.Restraining, Priority = 1, Cooldown = 2f },
            new Entry { Line = VoiceLine.SuspectSecured, Priority = 1, Cooldown = 1f },
            new Entry { Line = VoiceLine.CivilianSecured, Priority = 1, Cooldown = 1f },
            new Entry { Line = VoiceLine.RoomClear, Priority = 2, Cooldown = 2f },
            new Entry { Line = VoiceLine.PersonDetected, Priority = 2, Cooldown = 2f },
            new Entry { Line = VoiceLine.CuffsOn, Priority = 2, Cooldown = 1f },
            new Entry { Line = VoiceLine.Reloading, Priority = 2, Cooldown = 3f },
            new Entry { Line = VoiceLine.FlashOut, Priority = 2, Cooldown = 1f },
            new Entry { Line = VoiceLine.ShoutCompliance, Priority = 2, Cooldown = 1.5f },
            new Entry { Line = VoiceLine.Contact, Priority = 2, Cooldown = 4f },
            new Entry { Line = VoiceLine.Stunned, Priority = 3, Cooldown = 3f },
            new Entry { Line = VoiceLine.Hit, Priority = 3, InterruptSamePriority = true, Cooldown = 2f },
            new Entry { Line = VoiceLine.ManDown, Priority = 3, Cooldown = 3f },
            new Entry { Line = VoiceLine.Death, Priority = 4, Pitch = new Vector2(0.97f, 1.03f) },
        },
        VoiceRole.Player => new[]
        {
            new Entry { Line = VoiceLine.OrderFallIn, Priority = 2 },
            new Entry { Line = VoiceLine.OrderStackUp, Priority = 2 },
            new Entry { Line = VoiceLine.OrderMoveTo, Priority = 2 },
            new Entry { Line = VoiceLine.OrderOpenDoor, Priority = 2 },
            new Entry { Line = VoiceLine.OrderOpenAndClear, Priority = 2 },
            new Entry { Line = VoiceLine.OrderOpenFlashAndClear, Priority = 2 },
            new Entry { Line = VoiceLine.OrderBreachAndClear, Priority = 2 },
            new Entry { Line = VoiceLine.OrderThrowFlash, Priority = 2 },
            new Entry { Line = VoiceLine.OrderPickLock, Priority = 2 },
            new Entry { Line = VoiceLine.OrderRestrain, Priority = 2 },
            // Câu hô dài đúng 1.5 s = cooldown của PlayerShout: pitch cố định để không đổi độ dài, hô lại là phát lại ngay.
            new Entry { Line = VoiceLine.ShoutCompliance, Priority = 2, InterruptSamePriority = true, Cooldown = 1f, Pitch = Vector2.one },
            new Entry { Line = VoiceLine.ShoutArmed, Priority = 2, InterruptSamePriority = true, Cooldown = 1f, Pitch = Vector2.one },
            new Entry { Line = VoiceLine.PickingLock, Priority = 1, Cooldown = 4f },
            new Entry { Line = VoiceLine.DeployingCharge, Priority = 1, Cooldown = 2f },
            new Entry { Line = VoiceLine.Arrest, Priority = 1, Cooldown = 2f },
            new Entry { Line = VoiceLine.CivilianSecured, Priority = 1, Cooldown = 2f },
            new Entry { Line = VoiceLine.Stunned, Priority = 3, Cooldown = 3f },
            new Entry { Line = VoiceLine.Hurt, Priority = 3, Cooldown = 1f },
            new Entry { Line = VoiceLine.Death, Priority = 4 },
        },
        _ => new[]
        {
            new Entry { Line = VoiceLine.Help, Priority = 0, Cooldown = 3f, Volume = 0.9f },
            new Entry { Line = VoiceLine.Scared, Priority = 1, Cooldown = 2.5f },
            new Entry { Line = VoiceLine.Pleading, Priority = 1, Cooldown = 2f },
            new Entry { Line = VoiceLine.Comply, Priority = 2, Cooldown = 1.5f },
            new Entry { Line = VoiceLine.Cuffed, Priority = 2, Cooldown = 1.5f, Volume = 0.85f },
            new Entry { Line = VoiceLine.Hurt, Priority = 3, InterruptSamePriority = true, Cooldown = 0.35f, Pitch = new Vector2(0.94f, 1.06f) },
            new Entry { Line = VoiceLine.Death, Priority = 4, Pitch = new Vector2(0.97f, 1.03f) },
        },
    };

    /// <summary>Đặt vai, Voice Lines, danh sách giọng và nạp lại danh sách câu mặc định (tạo bộ giọng mới / test).</summary>
    public void Setup(VoiceRole role, VRSwat.VoiceLines lines, params string[] voices)
    {
        _role = role;
        _lines = lines;
        _voices = Array.ConvertAll(voices, n => new VoiceProfile { Name = n });
        _entries = DefaultEntries(role);
        OnValidate();
    }

    /// <summary>Thêm các câu mặc định của vai còn thiếu (giữ nguyên câu đã có).</summary>
    public void EnsureDefaultEntries() => OnValidate();

    [ContextMenu("Reset Events To Default")]
    private void ResetEvents()
    {
        foreach (Entry e in _entries)
            if (e != null) e.Events = DefaultEvents(e.Line);
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(this);
#endif
    }

#if UNITY_EDITOR
    [ContextMenu("Sync Voices From Folders")]
    private void SyncVoices()
    {
        string root = $"{VRSwat.VoiceLines.VoiceRoot}/{RoleFolder(_role)}";
        if (!UnityEditor.AssetDatabase.IsValidFolder(root)) return;
        var list = new System.Collections.Generic.List<VoiceProfile>(Voices);
        foreach (string folder in UnityEditor.AssetDatabase.GetSubFolders(root))
        {
            string n = System.IO.Path.GetFileName(folder);
            if (!list.Exists(v => v != null && v.Name == n)) list.Add(new VoiceProfile { Name = n });
        }
        _voices = list.ToArray();
        UnityEditor.EditorUtility.SetDirty(this);
    }
#endif

    private void OnValidate()
    {
        // Bộ giọng thiếu loại câu nào (theo vai) thì thêm vào với giá trị mặc định.
        Entry[] defaults = DefaultEntries(_role);
        if (_entries == null || _entries.Length == 0) _entries = defaults;
        else
            foreach (Entry d in defaults)
            {
                if (Get(d.Line) != null) continue;
                Array.Resize(ref _entries, _entries.Length + 1);
                _entries[^1] = d;
            }
        // Nhãn mỗi phần tử = tên câu, xếp theo thứ tự câu; Events trống thì ghi map mặc định.
        foreach (Entry e in _entries)
        {
            if (e == null) continue;
            e.Name = e.Line.ToString();
            if (e.Events == null || e.Events.Length == 0) e.Events = DefaultEvents(e.Line);
        }
        Array.Sort(_entries, (a, b) => (a == null ? int.MaxValue : (int)a.Line).CompareTo(b == null ? int.MaxValue : (int)b.Line));
    }
}
