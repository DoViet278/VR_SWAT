using System.Collections;
using UnityEngine;
using VRSwat.Tutorial;
using static CONST;

// Phòng 2: mỗi khẩu súng có 1 LightTarget riêng, bắn đủ phát (mặc định 3) để sáng hết đèn. Thứ tự nào cũng được.
// Bia do script điều khiển: vào scene thì tắt hết (Disarm). Phòng 2 bắt đầu thì Arm cả 3 bia,
// mỗi bia chỉ đếm phát bắn từ đúng khẩu súng của nó. Xong cả 3 bia thì mở cửa.
// Lời dẫn: câu hướng dẫn chỉ đọc một lần lúc bắt đầu, cầm/thả súng không đọc lại (chỉ nhắc lại sau remindAfter giây).
// Súng đang cầm hết đạn lần đầu thì đọc cách nạp đạn: một lần cho súng dùng băng, một lần cho shotgun.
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
        Say(TutorialLine.R2_SHOOT3);
        while (!AllDone())
        {
            int before = DoneCount();   // mỗi bia xong thì phát tiếng "ting" một lần
            yield return WaitFor(() => DoneCount() > before, TotalHits, TotalRequired(), "Lights");
        }

        foreach (var g in guns)
            if (g.target != null) g.target.Disarm();   // đèn giữ xanh, bia không nhận thêm
        outlineGuns = false;
        foreach (var g in guns) Outline(g.gun, false);
    }

    bool outlineGuns;
    

    // Súng có outline khi chưa ai cầm và bia của nó chưa xong; cầm lên thì tắt, thả ra giữa chừng thì bật lại
    void RefreshGunOutlines()
    {
        if (!outlineGuns) return;
        foreach (var g in guns)
            if (g.gun) Outline(g.gun, g.target != null && !g.target.IsCompleted && !IsHeldByHand(g));
    }

    protected override void OnWaitTick()
    {
        SayReloadOnFirstEmpty();
        // Bia vừa xong thì súng đó hết outline
        if (outlineGuns && lastDone != DoneCount()) { lastDone = DoneCount(); RefreshGunOutlines(); }
    }

    bool saidReloadMag, saidReloadShotgun;

    void SayReloadOnFirstEmpty()
    {
        if (saidReloadMag && saidReloadShotgun) return;
        var active = GunAmmoManager.ActiveGuns;
        for (int i = 0; i < active.Count; i++)
        {
            var ammo = active[i];
            // Đang rút băng ra (không có băng) thì chưa tính là hết đạn
            if (!ammo.HasMagazine || ammo.TotalAmmo > 0 || !ammo.IsHeldByHand) continue;

            var gun = ammo.GetComponentInParent<global::Gun>();
            if (!gun) continue;
            bool shotgun = gun.Type == WeaponType.Shotgun;
            if (shotgun ? saidReloadShotgun : saidReloadMag) continue;
            if (shotgun) saidReloadShotgun = true;
            else saidReloadMag = true;

            // Gọi thẳng Narrator, không qua Say(): câu nhắc lại định kỳ vẫn là R2_SHOOT3, không lặp câu nạp đạn
            Narrator.Instance.Say(shotgun ? TutorialLine.R2_RELOAD_SHOTGUN : TutorialLine.R2_RELOAD_MAG, board);
            return;
        }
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
