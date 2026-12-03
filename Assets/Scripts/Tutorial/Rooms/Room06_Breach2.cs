using System.Collections;
using UnityEngine;
using VRSwat.Doors;
using VRSwat.Tutorial;
using static CONST;

// Phòng 6: dán C4 (BreachCharge) lên cửa rồi bấm Detonator để phá cửa.
// Chỉ kiểm tra trạng thái bom / cửa (polling), không chờ TutorialSignals nên không kẹt vì thiếu người phát.
// Tên class phải trùng tên file Room06_Breach2.cs (trước là Room06_Breach).
public class Room06_Breach2 : TutorialRoomBase
{
    [SerializeField] DoorController lockedDoor;   // Start Locked, có ChargeMount, cũng là lối ra
    [SerializeField] GameObject chargeGlow;       // viền sáng chỗ để C4 (có thể trống)
    [SerializeField] GameObject lockGlow;         // viền sáng ổ dán C4 trên cửa (có thể trống)
    [SerializeField] GameObject detonatorGlow;    // viền sáng chỗ để kíp nổ (có thể trống)

    [Tooltip("Model explosive 'bóng' đặt đúng vị trí dán trên cửa (chỉ để outline, không collider). Tắt sẵn trong scene.")]
    [SerializeField] GameObject chargeGhost;

    bool outlineSteps;

    // Cửa có outline tới khi cầm explosive; cầm lên thì tắt cửa, hiện outline bóng explosive tại ổ dán; đặt lên thì tắt
    protected override void OnWaitTick()
    {
        if (!outlineSteps || !lockedDoor) return;
        bool placed = ChargeOnDoor() || Breached;
        bool held = !placed && AnyChargeHeldOrPlaced();
        bool doorOn = !placed && !held;
        if (chargeGhost)
        {
            if (held && !chargeGhost.activeSelf) chargeGhost.SetActive(true);
            else if (!held && chargeGhost.activeSelf) chargeGhost.SetActive(false);
            Outline(chargeGhost, held);
        }
        Outline(lockedDoor, doorOn);
    }

    protected override IEnumerator Script()
    {
        outlineSteps = true;
        // Bước 1: dán C4 lên cửa.
        Highlight(chargeGlow ? chargeGlow : lockGlow);
        Say(TutorialLine.R6_PLACE_C4);
        bool shownMount = false;
        yield return WaitFor(() =>
        {
            // Cầm C4 lên rồi thì chuyển viền sáng sang ổ trên cửa.
            if (!shownMount && chargeGlow && lockGlow && AnyChargeHeldOrPlaced())
            {
                shownMount = true;
                Highlight(lockGlow);
            }
            return ChargeOnDoor() || Breached;
        });
        outlineSteps = false;
        Outline(lockedDoor, false);
        if (chargeGhost) { Outline(chargeGhost, false); chargeGhost.SetActive(false); }

        // Bước 2: cầm kíp, bóp cò. Gỡ bom ra lại thì quay về nhắc dán.
        while (!Breached)
        {
            Highlight(detonatorGlow);
            Say(TutorialLine.R6_DETONATE);
            yield return WaitFor(() => Breached || !ChargeOnDoor());

            if (!Breached)
            {
                Highlight(lockGlow);
                Say(TutorialLine.R6_PLACE_C4);
                yield return WaitFor(() => ChargeOnDoor() || Breached);
            }
        }
    }

    bool Breached => lockedDoor.State == DoorState.Breached;

    protected override void OnReset()
    {
        outlineSteps = false;
        if (lockedDoor)
        {
            Outline(lockedDoor, false);
            lockedDoor.ResetDoor();
        }
        if (chargeGhost)
        {
            Outline(chargeGhost, false);
            chargeGhost.SetActive(false);
        }
    }

    bool ChargeOnDoor()
    {
        var all = BreachCharge.All;
        for (int i = 0; i < all.Count; i++)
            if (all[i] && all[i].MountedDoor == lockedDoor) return true;
        return false;
    }

    static bool AnyChargeHeldOrPlaced()
    {
        var all = BreachCharge.All;
        for (int i = 0; i < all.Count; i++)
        {
            if (!all[i]) continue;
            if (all[i].IsPlaced) return true;
            var g = all[i].GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>();
            if (g && g.isSelected) return true;
        }
        return false;
    }
}
