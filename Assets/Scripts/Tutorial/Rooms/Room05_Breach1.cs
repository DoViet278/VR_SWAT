using System.Collections;
using UnityEngine;
using VRSwat.Doors;
using VRSwat.Tutorial;
using static CONST;

// Phòng 5: dùng LockpickKit mở khóa cửa.
// Kit thường do menu cửa sinh ra lúc chạy (giữ Y > Use Lockpick) nên không gán trong Inspector được:
// phòng tìm qua LockpickKit.All, kit nào người chơi đang cầm cũng tính.
// Chỉ chờ trạng thái cửa / kit (polling), không chờ signal từ ObserverManager nên không thể kẹt vì thiếu người phát.
public class Room05_Breach1 : TutorialRoomBase
{
    [SerializeField] DoorController lockedDoor;   // Start Locked, cũng là lối ra (exitDoor để trống hoặc trùng)
    [SerializeField] GameObject kitGlow;          // viền sáng chỗ để kit (có thể trống)
    [SerializeField] GameObject lockGlow;         // viền sáng ổ khóa (có thể trống)

    [Tooltip("Model ổ khóa để outline (trống = dùng DoorController.LockPoint)")]
    [SerializeField] GameObject lockObject;

    bool outlineSteps;

    // Cửa có outline tới khi cầm kit; cầm kit thì chuyển sang ổ khóa; bắt đầu mở khóa thì tắt hết.
    // Thả kit khi chưa mở xong thì quay lại outline cửa.
    protected override void OnWaitTick()
    {
        if (!outlineSteps || !lockedDoor) return;
        GameObject lockGo = lockObject ? lockObject : lockedDoor.LockPoint.gameObject;
        bool picking = AnyKitPicking();
        bool held = AnyKitHeld();
        bool locked = Locked;
        bool doorOn = locked && !held && !picking;
        bool lockOn = locked && held && !picking;
        // Ổ khóa thường là con của cửa: tắt trước, bật sau để layer không bị ghi đè
        if (!doorOn) Outline(lockedDoor, false);
        if (!lockOn) Outline(lockGo, false);
        if (doorOn) Outline(lockedDoor, true);
        if (lockOn) Outline(lockGo, true);
    }

    public override bool GuideDoorOnEnter => true;
    public override bool GuideHideNearDoor => true;

    protected override IEnumerator Script()
    {
        outlineSteps = true;
        if (Locked && !AnyKitHeld())
        {
            Highlight(kitGlow);
            Say(TutorialLine.R5_GRAB_LOCKPICK);
            yield return WaitFor(() => AnyKitHeld() || !Locked);
        }

        Highlight(lockGlow);
        Say(TutorialLine.R5_PICK_LOCK);
        // Kit gọi door.Unlock() khi đầy thanh -> Locked thành Closed.
        // Cửa bị phá bằng đường khác (thuốc nổ...) cũng cho qua để phòng không kẹt.
        yield return WaitFor(() => !Locked);
        outlineSteps = false;
        Outline(lockedDoor, false);
        Outline(lockObject ? lockObject : lockedDoor.LockPoint.gameObject, false);
    }

    bool Locked => lockedDoor.State == DoorState.Locked;

    static bool AnyKitHeld()
    {
        var all = LockpickKit.All;
        for (int i = 0; i < all.Count; i++)
            if (all[i] && all[i].IsHeldByHand) return true;
        return false;
    }

    static bool AnyKitPicking()
    {
        var all = LockpickKit.All;
        for (int i = 0; i < all.Count; i++)
            if (all[i] && all[i].IsPicking) return true;
        return false;
    }
}
