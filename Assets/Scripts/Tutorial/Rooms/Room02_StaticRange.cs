using System.Collections;
using UnityEngine;
using VRSwat.Tutorial;
using static CONST;

// Phòng 2: mỗi khẩu súng có 1 LightTarget riêng, bắn đủ phát (mặc định 3) để sáng hết đèn. Thứ tự nào cũng được.
// Bia do script điều khiển: vào scene thì tắt hết (Disarm). Phòng 2 bắt đầu thì Arm cả 3 bia,
// mỗi bia chỉ đếm phát bắn từ đúng khẩu súng của nó. Xong cả 3 bia thì mở cửa.
// Lời dẫn: đang cầm khẩu nào chưa xong thì bảo bắn khẩu đó, không cầm thì bảo cầm khẩu chưa xong đầu tiên.
public class Room02_StaticRange : TutorialRoomBase
{
    [System.Serializable]
    public class Gun
    {
        public WeaponType kind;
        public GameObject gun;
        public LightTarget target; 
        [System.NonSerialized] public global::Gun component;   // cache, tránh GetComponent mỗi frame
    }
    [SerializeField] Gun[] guns;

    void Start()
    {
        foreach (var g in guns)
        {
            if (g.target == null)
                Debug.LogError($"[Room02] {g.kind}: chưa gán LightTarget", this);
            if (g.gun == null)
                Debug.LogError($"[Room02] {g.kind}: chưa gán súng", this);
            if (g.gun) g.component = g.gun.GetComponentInChildren<global::Gun>(true);
            if (g.target != null && !IsComplete)
            {
                g.target.ResetTarget();
                g.target.Disarm();   // chưa tới lượt thì bia không nhận đạn
            }
        }
    }

    protected override IEnumerator Script()
    {
        foreach (var g in guns)
        {
            if (g.target == null) continue;
            g.target.ResetTarget();
            g.target.Arm(g.kind);   // bia chỉ nhận đạn từ đúng loại súng của nó (khẩu nào cùng loại cũng được)
        }

        outlineGuns = true;
        // Outline chỉ cập nhật khi súng được cầm/thả, không quét mỗi frame
        OnSignal<global::Gun>(WEAPON_GRABBED, _ => RefreshGunOutlines());
        OnSignal<global::Gun>(WEAPON_RELEASED, _ => RefreshGunOutlines());
        RefreshGunOutlines();
        while (!AllDone())
        {
            Gun held = HeldUnfinished();
            if (held == null)
            {
                Say(TutorialLine.R2_SHOOT3);
                yield return WaitFor(() => HeldUnfinished() != null || AllDone(), TotalHits, TotalRequired(), "Lights");
                continue;
            }

            Say(TutorialLine.R2_SHOOT3);
            yield return WaitFor(() => held.target.IsCompleted || !IsHeldByHand(held),
                                 TotalHits, TotalRequired(), "Lights");
        }

        foreach (var g in guns)
            if (g.target != null) g.target.Disarm();   // đèn giữ xanh, bia không nhận thêm
        outlineGuns = false;
        foreach (var g in guns) Outline(g.gun, false);
    }

    bool outlineGuns;

    protected override bool OutlineExitDoor => true;

    // Súng có outline khi chưa ai cầm và bia của nó chưa xong; cầm lên thì tắt, thả ra giữa chừng thì bật lại
    void RefreshGunOutlines()
    {
        if (!outlineGuns) return;
        foreach (var g in guns)
            if (g.gun) Outline(g.gun, g.target != null && !g.target.IsCompleted && !IsHeldByHand(g));
    }

    // Bia vừa xong thì súng đó hết outline
    protected override void OnWaitTick()
    {
        if (outlineGuns && lastDone != DoneCount()) { lastDone = DoneCount(); RefreshGunOutlines(); }
    }

    int lastDone = -1;

    int DoneCount()
    {
        int n = 0;
        foreach (var g in guns) if (g.target != null && g.target.IsCompleted) n++;
        return n;
    }

    bool AllDone() => FirstUnfinished() == null;

    Gun FirstUnfinished()
    {
        foreach (var g in guns)
            if (g.target != null && !g.target.IsCompleted) return g;
        return null;
    }

    // Khẩu đang cầm trên tay mà bia của nó chưa xong
    Gun HeldUnfinished()
    {
        foreach (var g in guns)
            if (g.target != null && !g.target.IsCompleted && IsHeldByHand(g)) return g;
        return null;
    }

    int TotalHits()
    {
        int n = 0;
        foreach (var g in guns)
            if (g.target != null) n += Mathf.Min(g.target.Hits, g.target.HitsRequired);
        return n;
    }

    int TotalRequired()
    {
        int n = 0;
        foreach (var g in guns)
            if (g.target != null) n += g.target.HitsRequired;
        return n;
    }

    // Đang nằm trong tay người chơi (Gun tự theo dõi qua selectEntered/Exited, không tính socket)
    static bool IsHeldByHand(Gun g) => g.component && g.component.IsHeldByHand;
}
