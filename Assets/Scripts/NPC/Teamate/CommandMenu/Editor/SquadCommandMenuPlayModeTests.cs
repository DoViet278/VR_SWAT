using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using VRSwat.Squad;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode menu lệnh đội (SquadCommandMenuInput, nút X/A): mở menu đúng như lúc giữ phím X trên bàn phím
/// (nhắm bằng mắt), chọn từng dòng rồi nhả, và kiểm tra đội làm đúng hành vi:
/// FALL IN -> đi theo, MOVE TO -> đi tới điểm chỉ, STACK UP -> vào 2 điểm stack, OPEN DOOR -> mở cửa, không vào,
/// THROW FLASH -> ném flash, không vào, CLEAR (cửa đã mở) -> xông vào, báo phòng an toàn.
/// Danh sách dòng: cửa khóa thì THROW FLASH xám; cửa đóng có OPEN DOOR + OPEN AND CLEAR; cửa mở chỉ còn CLEAR.
/// Chạy: Tools/VR SWAT/Tests/Squad Command Menu, hoặc NPCPlayModeTests.Run("Squad.CommandMenu").
/// Cần scene có XR Origin gắn SquadCommandMenuInput + panel, 2 đồng đội, cửa Door_Room_1 (mặc định Duong's Scene).
/// </summary>
[InitializeOnLoad]
public static class SquadCommandMenuPlayModeTests
{
    private const string DoorName = "Door_Room_1";
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static SquadCommandMenuPlayModeTests() => T.Register("Squad.CommandMenu", MenuTest, 300f);

    [MenuItem("Tools/VR SWAT/Tests/Squad Command Menu")]
    private static void RunMenu() => T.Run("Squad.CommandMenu");

    private static IEnumerator<float> MenuTest()
    {
        SquadCommandMenuInput menu = Object.FindAnyObjectByType<SquadCommandMenuInput>();
        SquadController squad = SquadController.Instance;
        if (!T.Check(menu != null && squad != null, "scene có SquadCommandMenuInput + SquadController")) yield break;
        Teammate alpha = Teammate.Active.FirstOrDefault(t => t.Slot == 0);
        Teammate bravo = Teammate.Active.FirstOrDefault(t => t != alpha);
        if (!T.Check(alpha != null && bravo != null, "scene có 2 đồng đội")) yield break;
        DoorController door = DoorController.All.FirstOrDefault(d => d != null && d.name == DoorName) ?? squad.FindDoorNear(alpha.transform.position, 15f);
        if (!T.Check(door != null, $"có cửa {DoorName}")) yield break;
        NPC enemy = T.FirstSuspect();
        if (enemy != null) Freeze(enemy); // không để nghi phạm bắn chết đội giữa test

        // Người chơi đứng phía stack, cách cửa 2.5 m, nhìn thẳng vào cửa.
        Transform cam = Teammate.PlayerHead;
        if (!T.Check(cam != null, "có đầu người chơi")) yield break;
        Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
        Vector3 outward = Flatten(mid - (door.clearLeft.position + door.clearRight.position) * 0.5f).normalized;
        Vector3 hinge = door.transform.TransformPoint(door.HingeLocalPosition); // nằm trong khung cửa
        float side(Vector3 p) => Vector3.Dot(Flatten(p - hinge), outward);    // > 0: phía đội stack, < 0: trong phòng
        Vector3 standAt = mid + outward * 2.5f;
        PlacePlayer(cam, standAt, -outward);
        yield return 0.5f;

        if (SquadController.IsOpen(door))
        {
            door.Request(DoorAction.Close, alpha, door.stackLeft.position);
            for (float t = 0f; t < 4f && SquadController.IsOpen(door); t += 0.25f) yield return 0.25f;
            door.Release(alpha);
        }

        // ---------- 0. Danh sách dòng (cửa đóng) ----------
        door.Unlock();
        door.Lock();
        List<string> labels = Rows(menu, out List<bool> usable, out DoorController aimed, out _);
        T.Log($"   Dòng (cửa khóa): {Describe(labels, usable)}, nhắm cửa {(aimed != null ? aimed.name : "-")}");
        T.Check(aimed == door, $"Menu: nhắm trúng cửa {door.name}");
        string[] closedRows = { "FALL IN", "MOVE TO", "STACK UP", "THROW FLASH", "OPEN DOOR", "OPEN AND CLEAR" };
        T.Check(closedRows.All(labels.Contains) && !labels.Contains("CLEAR"),
            $"Menu cửa đóng: có {string.Join(", ", closedRows)}, không có CLEAR");
        int flashRow = labels.IndexOf("THROW FLASH");
        T.Check(flashRow >= 0 && !usable[flashRow], "Menu: cửa khóa -> THROW FLASH xám");
        door.Unlock();
        labels = Rows(menu, out usable, out _, out _);
        T.Check(labels.All(l => usable[labels.IndexOf(l)]), $"Menu: cửa đóng không khóa -> mọi dòng dùng được ({string.Join(", ", labels.Where((l, i) => !usable[i]))})");

        // ---------- 1. FALL IN ----------
        T.Check(Select(menu, "FALL IN", out _) && squad.CurrentCommand == SquadCommand.FallIn, "FALL IN: ra lệnh FallIn");
        yield return 0.5f;
        T.Check(alpha.Order == TeammateOrder.Follow && bravo.Order == TeammateOrder.Follow, $"FALL IN: cả đội đi theo ({alpha.Order} / {bravo.Order})");
        for (float t = 0f; t < 15f && squad.IsBusy; t += 0.25f) yield return 0.25f;

        // ---------- 2. MOVE TO (quay lưng lại cửa, chỉ ra phía sau) ----------
        PlacePlayer(cam, standAt, outward);
        yield return 0.2f;
        labels = Rows(menu, out usable, out aimed, out _);
        T.Log($"   Dòng (không nhắm cửa): {Describe(labels, usable)}, nhắm cửa {(aimed != null ? aimed.name : "-")}");
        int openRow = labels.IndexOf("OPEN DOOR");
        T.Check(aimed == null && openRow >= 0 && usable[openRow], "Menu không nhắm cửa: vẫn có OPEN DOOR (cửa gần nhất), dùng được");
        bool moved = Select(menu, "MOVE TO", out Vector3? point);
        T.Check(moved && squad.CurrentCommand == SquadCommand.MoveTo && point.HasValue,
            $"MOVE TO: ra lệnh MoveTo tới {(point.HasValue ? point.Value.ToString() : "-")} ({squad.LastRejectReason})");
        if (moved && point.HasValue)
        {
            for (float t = 0f; t < 30f && squad.IsBusy; t += 0.25f) yield return 0.25f;
            float mA = Flat(alpha.transform.position - point.Value), mB = Flat(bravo.transform.position - point.Value);
            T.Check(!squad.IsBusy && mA < 1.2f, $"MOVE TO: A tới điểm chỉ ({mA:0.00} m)");
            T.Check(mB < 2.5f, $"MOVE TO: B theo sau ({mB:0.00} m)");
        }

        // ---------- 3. STACK UP ----------
        PlacePlayer(cam, standAt, -outward);
        yield return 0.2f;
        T.Check(Select(menu, "STACK UP", out _) && squad.CurrentCommand == SquadCommand.StackUp && squad.CurrentDoor == door, "STACK UP: ra lệnh StackUp cửa đúng");
        for (float t = 0f; t < 40f && squad.IsBusy; t += 0.25f) yield return 0.25f;
        float dA = Flat(alpha.transform.position - door.stackLeft.position), dB = Flat(bravo.transform.position - door.stackRight.position);
        T.Check(!squad.IsBusy && dA < 0.8f && dB < 0.8f, $"STACK UP: A ở stackLeft ({dA:0.00} m), B ở stackRight ({dB:0.00} m)");

        // ---------- 4. OPEN DOOR ----------
        PlacePlayer(cam, standAt, -outward);
        yield return 0.2f;
        T.Check(Select(menu, "OPEN DOOR", out _) && squad.CurrentCommand == SquadCommand.OpenDoor && squad.CurrentDoor == door,
            $"OPEN DOOR: ra lệnh OpenDoor ({squad.LastRejectReason})");
        bool entered = false;
        for (float t = 0f; t < 40f && squad.IsBusy; t += 0.1f)
        {
            yield return 0.1f;
            entered |= alpha.Order == TeammateOrder.ClearRoom || bravo.Order == TeammateOrder.ClearRoom;
        }
        T.Check(!squad.IsBusy, "OPEN DOOR: làm xong");
        T.Check(SquadController.IsOpen(door), $"OPEN DOOR: cửa đã mở ({door.State})");
        T.Check(!entered && side(bravo.transform.position) > 0f, "OPEN DOOR: đội không xông vào");
        T.Check(alpha.Order == TeammateOrder.HoldAim && bravo.Order == TeammateOrder.HoldAim, $"OPEN DOOR: cả đội chĩa súng vào phòng ({alpha.Order} / {bravo.Order})");

        // ---------- 5. Danh sách dòng (cửa mở) ----------
        PlacePlayer(cam, standAt, -outward);
        yield return 0.2f;
        labels = Rows(menu, out usable, out aimed, out _);
        T.Log($"   Dòng (cửa mở): {Describe(labels, usable)}, nhắm cửa {(aimed != null ? aimed.name : "-")}");
        T.Check(aimed == door, "Menu cửa mở: vẫn nhắm trúng cửa (tia lọt qua khung cửa)");
        openRow = labels.IndexOf("OPEN DOOR");
        T.Check(labels.Contains("CLEAR") && !labels.Contains("OPEN AND CLEAR") && openRow >= 0 && !usable[openRow],
            "Menu cửa mở: có CLEAR, OPEN DOOR xám, không còn OPEN AND CLEAR");

        // ---------- 6. THROW FLASH (cửa đã mở: ném luôn) ----------
        // Chỉ tính flashbang MỚI xuất hiện (trong scene có sẵn flash nhặt được, đồng đội có flash đeo hông).
        var oldFlashes = Object.FindObjectsByType<VRSwat.Grenades.Flashbang>(FindObjectsSortMode.None).ToList();
        T.Check(Select(menu, "THROW FLASH", out _) && squad.CurrentCommand == SquadCommand.ThrowFlash && squad.CurrentDoor == door,
            $"THROW FLASH: ra lệnh ThrowFlash ({squad.LastRejectReason})");
        VRSwat.Grenades.Flashbang thrown = null;
        Vector3 releasePos = Vector3.zero, lastPos = Vector3.zero;
        float peakSpeed = 0f, deepest = float.MaxValue;
        bool flying = false;
        entered = false;
        for (float t = 0f; t < 45f && (squad.IsBusy || (thrown != null && thrown.isActiveAndEnabled)); t += 0.02f)
        {
            yield return 0.02f;
            entered |= alpha.Order == TeammateOrder.ClearRoom || bravo.Order == TeammateOrder.ClearRoom;
            if (thrown == null)
                thrown = Object.FindObjectsByType<VRSwat.Grenades.Flashbang>(FindObjectsSortMode.None)
                    .FirstOrDefault(f => f != null && !oldFlashes.Contains(f));
            if (thrown == null || !thrown.isActiveAndEnabled) continue;
            Rigidbody rb = thrown.GetComponent<Rigidbody>();
            if (rb == null || rb.isKinematic) continue; // còn trong tay
            if (!flying) { flying = true; releasePos = thrown.transform.position; }
            lastPos = thrown.transform.position;
            peakSpeed = Mathf.Max(peakSpeed, rb.linearVelocity.magnitude);
            deepest = Mathf.Min(deepest, side(lastPos));
        }
        bool sawFlash = flying;
        if (flying)
            T.Log($"   Flash: rời tay {releasePos.ToString("F2")} (side {side(releasePos):0.00}), tốc độ max {peakSpeed:0.0} m/s, " +
                  $"vào sâu nhất {-deepest:0.00} m, nằm lại {lastPos.ToString("F2")} (side {side(lastPos):0.00})");
        T.Check(!squad.IsBusy, "THROW FLASH: làm xong");
        T.Check(sawFlash, "THROW FLASH: có lựu đạn choáng được ném ra");
        T.Check(flying && side(lastPos) < -1.5f, $"THROW FLASH: flash nằm lại trong phòng, sâu >= 1.5 m ({(flying ? -side(lastPos) : 0f):0.00} m)");
        T.Check(!entered, "THROW FLASH: đội không xông vào");
        yield return 3f; // chờ flash nổ, hết choáng

        // Flash làm nghi phạm trong phòng đầu hàng thì đồng đội đứng canh, và lệnh của đội chờ (không timeout) tới khi
        // còng xong: người chơi phải ra lệnh Còng trước, như lúc chơi thật.
        if (alpha.HasGuardTarget || bravo.HasGuardTarget)
        {
            GameObject suspect = alpha.HasGuardTarget ? alpha.GuardTarget : bravo.GuardTarget;
            T.Log($"   {suspect.name} đã đầu hàng sau flash, còng trước khi xông vào");
            squad.Issue(SquadCommand.Restrain, null, null, suspect.transform.position, null, suspect.transform.position);
            T.Log($"   Còng: lệnh {squad.CurrentCommand} ({squad.LastRejectReason}), nghi phạm ở {suspect.transform.position.ToString("F2")} (side {side(suspect.transform.position):0.00})");
            for (float t = 0f; t < 40f && squad.IsBusy; t += 0.25f)
            {
                if (Mathf.Repeat(t, 4f) < 0.01f)
                    T.Log($"   t={t:0} {alpha.CallSign} {alpha.Order} {alpha.transform.position.ToString("F1")} guard={alpha.HasGuardTarget} | " +
                          $"{bravo.CallSign} {bravo.Order} {bravo.transform.position.ToString("F1")} guard={bravo.HasGuardTarget}");
                yield return 0.25f;
            }
            T.Check(!alpha.HasGuardTarget && !bravo.HasGuardTarget, "Sau flash: còng xong nghi phạm đầu hàng");
        }

        // ---------- 7. CLEAR (cửa đã mở) ----------
        PlacePlayer(cam, standAt, -outward);
        yield return 0.2f;
        var said = new List<string>();
        alpha.OnSay.AddListener(s => said.Add(s));
        bravo.OnSay.AddListener(s => said.Add(s));
        T.Check(Select(menu, "CLEAR", out _) && squad.CurrentCommand == SquadCommand.OpenAndClear && squad.CurrentDoor == door,
            $"CLEAR: ra lệnh xông vào ({squad.LastRejectReason})");
        bool cleared = false;
        for (float t = 0f; t < 80f && squad.IsBusy; t += 0.25f)
        {
            yield return 0.25f;
            cleared |= alpha.Order == TeammateOrder.ClearRoom || bravo.Order == TeammateOrder.ClearRoom;
        }
        T.Check(!squad.IsBusy, "CLEAR: làm xong");
        T.Check(cleared, "CLEAR: đội xông vào phòng");
        T.Check(side(alpha.transform.position) < 0 && side(bravo.transform.position) < 0, "CLEAR: cả đội đã ở trong phòng");
        T.Check(said.Any(s => s.Contains("Room clear")), "CLEAR: báo \"Room clear!\"");

        // ---------- 8. THOÁT = hủy ----------
        int serial = squad.CommandSerial;
        T.Check(!Select(menu, "THOÁT MENU", out _) && squad.CommandSerial == serial && !SquadCommandMenuInput.IsOpen, "THOÁT: không ra lệnh nào, panel đóng");
    }

    // ---------- Lái menu như người chơi ----------

    /// <summary>Mở menu (giữ phím X), đọc các dòng rồi nhả trên dòng THOÁT.</summary>
    private static List<string> Rows(SquadCommandMenuInput menu, out List<bool> usable, out DoorController aimed, out Vector3? point)
    {
        Open(menu);
        List<SquadCommandMenuView.Entry> entries = Entries(menu);
        aimed = (DoorController)typeof(SquadCommandMenuInput).GetField("openDoor", Private).GetValue(menu);
        point = (Vector3?)typeof(SquadCommandMenuInput).GetField("openPoint", Private).GetValue(menu);
        List<string> labels = entries.Select(e => e.Label).ToList();
        usable = entries.Select(e => e.Usable).ToList();
        Release(menu, 0);
        return labels;
    }

    /// <summary>Mở menu, trỏ vào dòng label rồi nhả. Trả true nếu ra được lệnh mới. point: điểm chỉ lúc mở menu.</summary>
    private static bool Select(SquadCommandMenuInput menu, string label, out Vector3? point)
    {
        int before = SquadController.Instance.CommandSerial;
        Open(menu);
        point = (Vector3?)typeof(SquadCommandMenuInput).GetField("openPoint", Private).GetValue(menu);
        List<SquadCommandMenuView.Entry> entries = Entries(menu);
        int index = entries.FindIndex(e => e.Label == label);
        if (index < 0) T.Log($"   (không thấy dòng {label}; có: {string.Join(" | ", entries.Select(e => e.Label))})");
        else if (!entries[index].Usable) T.Log($"   (dòng {label} đang xám)");
        if (index < 0) LogAim(menu);
        Release(menu, Mathf.Max(0, index));
        return SquadController.Instance.CommandSerial != before;
    }

    private static List<SquadCommandMenuView.Entry> Entries(SquadCommandMenuInput menu) =>
        (List<SquadCommandMenuView.Entry>)typeof(SquadCommandMenuInput).GetField("entries", Private).GetValue(menu);

    // Mở và nhả trong cùng một lần gọi: giữa hai frame không có Update nào của menu chen vào.
    private static void Open(SquadCommandMenuInput menu) =>
        typeof(SquadCommandMenuInput).GetMethod("OpenMenu", Private).Invoke(menu, new object[] { null, false, true });

    private static void Release(SquadCommandMenuInput menu, int row)
    {
        SquadCommandMenuView view = (SquadCommandMenuView)typeof(SquadCommandMenuInput).GetField("view", Private).GetValue(menu);
        view.SetHighlight(row);
        typeof(SquadCommandMenuInput).GetMethod("Commit", Private).Invoke(menu, null);
    }

    /// <summary>Chẩn đoán: tia nhắm bằng mắt của menu trúng gì, lệch bao nhiêu so với cửa.</summary>
    private static void LogAim(SquadCommandMenuInput menu)
    {
        Transform h = (Transform)typeof(SquadCommandMenuInput).GetProperty("Head", Private).GetValue(menu);
        if (h == null) { T.Log("   (aim) không có Head"); return; }
        var ray = new Ray(h.position, h.forward);
        string hit = Physics.Raycast(ray, out RaycastHit rh, 8f, ~0, QueryTriggerInteraction.Ignore)
            ? $"{rh.collider.name} ({rh.collider.transform.root.name}) {rh.distance:0.00} m, cầm/gài " +
              $"{rh.collider.GetComponentInParent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>()?.isSelected}"
            : "không trúng gì";
        DoorController d = DoorController.All.FirstOrDefault(x => x != null && x.name == DoorName);
        string toDoor = d != null
            ? $"lệch {Vector3.Angle(ray.direction, (d.stackLeft.position + d.stackRight.position) * 0.5f + Vector3.up * 1.2f - ray.origin):0}°, cách {Vector3.Distance(ray.origin, d.stackLeft.position):0.0} m"
            : "-";
        T.Log($"   (aim) Head {h.name} {h.position} fwd {h.forward}, cam.main {(Camera.main != null ? Camera.main.name : "-")}, trúng {hit}, cửa {toDoor}");
        MethodInfo ignored = typeof(SquadCommandMenuInput).GetMethod("IgnoredByAim", Private);
        foreach (RaycastHit x in Physics.RaycastAll(ray, 8f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
            T.Log($"      {x.distance:0.00} m {x.collider.name} (root {x.collider.transform.root.name}, layer {LayerMask.LayerToName(x.collider.gameObject.layer)}) " +
                  $"bỏ qua={ignored.Invoke(menu, new object[] { x.collider })} cửa={x.collider.GetComponentInParent<DoorController>()?.name}");
    }

    private static string Describe(List<string> labels, List<bool> usable) =>
        string.Join(" | ", labels.Select((l, i) => $"{l}{(usable[i] ? "" : " (xám)")}"));

    // ---------- Tiện ích ----------

    private static void PlacePlayer(Transform cam, Vector3 pos, Vector3 look)
    {
        Transform rig = cam.root;
        rig.RotateAround(cam.position, Vector3.up, Vector3.SignedAngle(Flatten(cam.forward), Flatten(look), Vector3.up));
        Vector3 delta = pos - cam.position;
        delta.y = 0f;
        rig.position += delta;
    }

    private static void Freeze(Component c)
    {
        if (c.TryGetComponent(out BehaviorGraphAgent g)) { g.End(); g.enabled = false; }
        if (c.TryGetComponent(out NavMeshAgent a) && a.enabled && a.isOnNavMesh) { a.ResetPath(); a.isStopped = true; }
        foreach (NPCWeaponHolder w in c.GetComponentsInChildren<NPCWeaponHolder>()) { w.StopAiming(); w.enabled = false; }
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    private static Vector3 Flatten(Vector3 v) => new(v.x, 0f, v.z);
}
