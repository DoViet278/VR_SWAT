using System.Collections;
using UnityEngine;
using VRSwat.Tutorial;
using static CONST;

// Phòng 4: ném lựu đạn choáng và lựu đạn nổ vào đúng vòng tròn của nó.
// Thứ tự nào cũng được. Phòng hoàn thành khi CẢ HAI vòng đều đã trúng.
// Ném trượt hoặc ném nhầm vòng thì không tính, cứ lấy quả khác ném lại.
public class Room04_Grenades : TutorialRoomBase
{
    [Header("Vòng mục tiêu")]
    [SerializeField] GrenadeTargetZone flashZone;   // vòng cho lựu đạn choáng (flashbang)
    [SerializeField] GrenadeTargetZone fragZone;    // vòng cho lựu đạn nổ (frag)

    VRGrenade[] grenades = new VRGrenade[0];
    float nextRefresh;
    bool running;

    // Vòng có outline khi người chơi đang cầm đúng loại lựu đạn; thả/đổi loại thì tắt, trúng rồi thì tắt hẳn
    protected override void OnWaitTick()
    {
        if (!running) return;
        if (Time.time >= nextRefresh)
        {
            nextRefresh = Time.time + 0.2f;   // quét nhanh để cầm quả nào là vòng đó sáng ngay
            grenades = FindObjectsByType<VRGrenade>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        }
        bool holdFlash = false, holdFrag = false;
        foreach (var g in grenades)
        {
            if (!g || !g.IsHeld) continue;
            if (g.IsFlashbang) 
                holdFlash = true; else holdFrag = true;
        }
        SetZoneOutline(flashZone, holdFlash, true);   // vòng flashbang nhìn xuyên tường
        SetZoneOutline(fragZone, holdFrag);
    }

    void SetZoneOutline(GrenadeTargetZone zone, bool held, bool xray = false)
    {
        if (!zone || !zone.pendingVisual)
        {
            // Debug.LogWarning($"[Room04] Zone hoặc pendingVisual bị NULL: {zone}");
            return;
        }

        bool show = held && !zone.IsDone;
        // Debug.Log($"[Room04] {zone.name} | pendingVisual={zone.pendingVisual.name} | held={held} | isDone={zone.IsDone} | show={show}");
        zone.pendingVisual.SetActive(show);
        Outline(zone.pendingVisual, show, xray);
    }

    protected override IEnumerator Script()
    {
        flashZone.ResetZone();
        fragZone.ResetZone();
        SetZoneOutline(flashZone, false, true);   // tắt outline có sẵn từ scene, chỉ bật khi người chơi cầm lựu đạn
        SetZoneOutline(fragZone, false);
        running = true;

        OnSignal<Vector3>(FLASHBANG_EXPLODED, pos => TryHit(flashZone, pos, fragZone, TutorialLine.R4_FRAG));
        OnSignal<Vector3>(FRAG_EXPLODED,      pos => TryHit(fragZone,  pos, flashZone, TutorialLine.R4_FLASH));

        Say(TutorialLine.R4_FLASH);
        yield return WaitFor(() => flashZone.IsDone && fragZone.IsDone,
                             () => (flashZone.IsDone ? 1 : 0) + (fragZone.IsDone ? 1 : 0),
                             2, "Ring hits");
        running = false;
        SetZoneOutline(flashZone, false, true);
        SetZoneOutline(fragZone, false);
    }

    void TryHit(GrenadeTargetZone zone, Vector3 blastPos, GrenadeTargetZone other, string otherLine)
    {
        if (zone.IsDone || !zone.Contains(blastPos)) return;

        zone.MarkDone();
        if (other.IsDone) return;               // xong cả 2: WaitFor tự kết thúc

        Narrator.Instance.PlayStepDone();
        Say(otherLine);                          // nhắc quả còn lại (lời nhắc lặp lại cũng dùng câu này)
    }
}
