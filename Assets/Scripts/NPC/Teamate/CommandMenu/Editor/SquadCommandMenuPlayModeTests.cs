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
/// Test Play Mode kịch bản menu lệnh đội (SquadCommandMenuInput, giữ phím X như người chơi, nhắm bằng mắt):
/// 1. Menu mặc định chỉ có FOLLOW ME / MOVE FORWARD / COVER ME, và từng đội hình đứng đúng chỗ:
///    Follow Me = hàng một sau lưng (A gần hơn B), Move Forward = hàng một phía trước, Cover Me = A trước, B sau.
/// 2. Gần cửa đóng: có OPEN DOOR + OPEN AND FLASH (không có THROW FLASH / CLEAR ROOM). OPEN AND FLASH
///    FLASH: người gần cửa nhất mở (không ném), người kia ném khi cửa đã mở. OPEN DOOR: người gần cửa nhất đi mở.
/// 3. Cửa đã mở: không còn OPEN DOOR, có THROW FLASH + CLEAR ROOM; THROW FLASH do người KHÔNG mở cửa ném.
/// 4. Luật nổ súng: nghi phạm cầm súng chưa đầu hàng -> được bắn; đã đầu hàng -> không.
/// 5. CLEAR ROOM (trong phòng còn nghi phạm đã đầu hàng + con tin): không bắn người đầu hàng, về gần người chơi
///    báo "Person detected!".
/// 6. CUFF THEM gần nghi phạm đã đầu hàng / gần con tin: người gần nhất còng (lúc ngồi còng bàn chân chạm sàn), về gần
///    người chơi báo "Cuffs on!".
/// 7. CLEAR ROOM khi phòng không còn ai: báo "Room clear!".
/// Chạy: Tools/VR SWAT/Tests/Squad Command Menu, hoặc NPCPlayModeTests.Run("Squad.CommandMenu").
/// Cần scene có XR Origin gắn SquadCommandMenuInput + panel, 2 đồng đội, cửa Door_Room_1 có nghi phạm + con tin bên
/// trong (mặc định Duong's Scene).
/// </summary>
[InitializeOnLoad]
public static class SquadCommandMenuPlayModeTests
{
    private const string DoorName = "Door_Room_1";
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[] DefaultRows = { "FOLLOW ME", "MOVE FORWARD", "COVER ME" };

    static SquadCommandMenuPlayModeTests()
    {
        T.Register("Squad.CommandMenu", MenuTest, 560f);
        T.Register("Squad.OpenAndClearMenu", OpenAndClearTest, 400f);
    }

    [MenuItem("Tools/VR SWAT/Tests/Squad Open And Clear Menu")]
    private static void RunOpenAndClear() => T.Run("Squad.OpenAndClearMenu");

    /// <summary>
    /// Hai dòng xông vào của menu gần cửa chưa mở: OPEN AND CLEAR (không ném flash, kể cả khi FlashFirst đang bật),
    /// OPEN, FLASH AND CLEAR (ném sau khi cửa mở, trước khi vào), và dùng được với cửa khóa. Không cần nghi phạm.
    /// </summary>
    private static IEnumerator<float> OpenAndClearTest()
    {
        SquadCommandMenuInput menu = Object.FindAnyObjectByType<SquadCommandMenuInput>();
        SquadController squad = SquadController.Instance;
        if (!T.Check(menu != null && squad != null, "scene có SquadCommandMenuInput + SquadController")) yield break;
        Teammate alpha = Teammate.Active.FirstOrDefault(t => t.Slot == 0);
        Teammate bravo = Teammate.Active.FirstOrDefault(t => t != alpha);
        Transform cam = Teammate.PlayerHead;
        if (!T.Check(alpha != null && bravo != null && cam != null, "scene có 2 đồng đội + đầu người chơi")) yield break;
        DoorController door = DoorController.All.FirstOrDefault(d => d != null && d.name == DoorName) ?? squad.FindDoorNear(alpha.transform.position, 15f);
        if (!T.Check(door != null, $"có cửa {DoorName}")) yield break;
        squad.Invulnerable = true;

        Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
        Vector3 room = (door.clearLeft.position + door.clearRight.position) * 0.5f;
        Vector3 outward = Flatten(mid - room).normalized;
        Vector3 standAt = mid + outward * 2.5f;
        bool flashFirstBefore = squad.FlashFirst;

        foreach ((string row, SquadCommand command, bool flash, bool locked) in new[]
                 {
                     ("OPEN AND CLEAR", SquadCommand.OpenAndClear, false, false),
                     ("OPEN, FLASH AND CLEAR", SquadCommand.OpenFlashAndClear, true, false),
                     ("OPEN AND CLEAR", SquadCommand.OpenAndClear, false, true),
                 })
        {
            string name = locked ? row + " (cửa khóa)" : row;
            // Đặt đội cạnh người chơi, phía ngoài cửa (trong scene họ xuất phát rất xa, giữa đường có cửa khóa).
            PlacePlayer(cam, standAt, -outward);
            squad.Cancel();
            bool placed = true;
            foreach ((Teammate m, float lateral) in new[] { (alpha, -0.7f), (bravo, 0.7f) })
            {
                Vector3 spot = mid + outward * 2f + Vector3.Cross(Vector3.up, outward) * lateral;
                placed &= NavMesh.SamplePosition(spot, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)
                          && m.GetComponent<NavMeshAgent>().Warp(hit.position);
                m.GiveOrder(TeammateOrder.HoldAim, m.transform.position, mid + Vector3.up * 1.3f);
            }
            if (!T.Check(placed, $"{name}: đặt được đội cạnh cửa")) continue;
            if (SquadController.IsOpen(door))
            {
                door.Request(DoorAction.Close, alpha, door.stackLeft.position);
                for (float t = 0f; t < 4f && SquadController.IsOpen(door); t += 0.25f) yield return 0.25f;
                door.Release(alpha);
            }
            if (locked) door.Lock();
            else if (door.State == DoorState.Locked) door.Unlock();
            squad.FlashFirst = !flash; // dòng menu phải tự quyết có flash hay không
            PlacePlayer(cam, standAt, -outward);
            yield return 2f;

            List<string> labels = Rows(menu, out List<bool> usable);
            T.Log($"   Dòng ({door.State}): {Describe(labels, usable)}");
            int index = labels.IndexOf(row);
            if (!T.Check(!SquadController.IsOpen(door) && index > 0 && usable[index], $"{name}: có trên menu cửa chưa mở, dùng được")) continue;
            T.Check(Select(menu, row) && squad.CurrentCommand == command && squad.CurrentDoor == door,
                $"{name}: ra lệnh {squad.CurrentCommand} ({squad.LastRejectReason})");
            bool threw = false, threwBeforeOpen = false, entered = false, threwAfterEntry = false;
            for (float t = 0f; t < 100f && squad.IsBusy; t += 0.05f)
            {
                yield return 0.05f;
                bool throwing = Throwing(alpha) || Throwing(bravo);
                threw |= throwing;
                threwBeforeOpen |= throwing && !SquadController.IsOpen(door);
                threwAfterEntry |= throwing && entered;
                entered |= alpha.Order == TeammateOrder.ClearRoom || bravo.Order == TeammateOrder.ClearRoom;
            }
            T.Check(!squad.IsBusy && SquadController.IsOpen(door) && entered && squad.LastClearedDoor == door,
                $"{name}: mở cửa, vào phòng, clear xong (cửa {door.State}, vào {entered}, bận {squad.IsBusy})");
            T.Check(threw == flash && !threwBeforeOpen && !threwAfterEntry,
                $"{name}: {(flash ? "ném flash sau khi cửa mở, trước khi vào" : "không ném flash")} (ném {threw}, trước khi mở {threwBeforeOpen}, sau khi vào {threwAfterEntry})");
            yield return 3f;
        }
        squad.FlashFirst = flashFirstBefore;
    }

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
        Hostage hostage = T.FirstHostage();
        if (!T.Check(enemy != null && hostage != null, "scene có nghi phạm + con tin")) yield break;
        Freeze(enemy); // đứng yên, không bắn đội giữa test
        squad.Invulnerable = true;

        var said = new List<(Teammate who, string text, float dist)>();
        Transform cam = Teammate.PlayerHead;
        if (!T.Check(cam != null, "có đầu người chơi")) yield break;
        foreach (Teammate m in new[] { alpha, bravo })
            m.OnSay.AddListener(s => said.Add((m, s, Flat(m.transform.position - cam.position))));
        bool Said(string text, out (Teammate who, string text, float dist) hit, int from = 0)
        {
            hit = said.Skip(from).FirstOrDefault(s => s.text.Contains(text));
            return hit.who != null;
        }

        Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
        Vector3 room = (door.clearLeft.position + door.clearRight.position) * 0.5f;
        Vector3 outward = Flatten(mid - room).normalized;
        Vector3 hinge = door.transform.TransformPoint(door.HingeLocalPosition);
        float side(Vector3 p) => Vector3.Dot(Flatten(p - hinge), outward); // > 0: phía đội stack, < 0: trong phòng

        if (SquadController.IsOpen(door))
        {
            door.Request(DoorAction.Close, alpha, door.stackLeft.position);
            for (float t = 0f; t < 4f && SquadController.IsOpen(door); t += 0.25f) yield return 0.25f;
            door.Release(alpha);
        }
        if (door.State == DoorState.Locked) door.Unlock();

        // ---------- 0. Luật nổ súng (nghi phạm cầm súng, chưa đầu hàng) ----------
        T.Check(!enemy.IsSurrendered && alpha.MayFireAt(enemy) && bravo.MayFireAt(enemy),
            $"Luật bắn: nghi phạm cầm súng chưa đầu hàng -> được bắn ({alpha.AssessThreat(enemy)})");
        // Ẩn tới bước 4: cửa mở ra là đội thấy và bắn nghi phạm cầm súng (đúng luật) thì không còn ai để còng.
        enemy.gameObject.SetActive(false);

        // ---------- 1. Menu mặc định + 3 đội hình (xa cửa, quay lưng lại cửa) ----------
        Vector3 farSpot = FarFromDoors(mid + outward * 7f);
        PlacePlayer(cam, farSpot, OpenestDirection(farSpot)); // nhìn về phía thoáng nhất: đội hình phía trước có chỗ đứng
        yield return 1.5f;
        List<string> labels = Rows(menu, out List<bool> usable);
        T.Log($"   Dòng (xa cửa): {Describe(labels, usable)}");
        T.Check(labels.SequenceEqual(new[] { "THOÁT MENU" }.Concat(DefaultRows)) && usable.All(u => u),
            $"Menu mặc định: chỉ có {string.Join(", ", DefaultRows)}, dùng được");

        foreach ((string row, SquadFormation formation) in new[]
                 { ("FOLLOW ME", SquadFormation.FollowMe), ("MOVE FORWARD", SquadFormation.MoveForward), ("COVER ME", SquadFormation.CoverMe) })
        {
            T.Check(Select(menu, row) && squad.Formation == formation, $"{row}: ra lệnh, đội hình {squad.Formation}");
            // Chờ cả hai vào chỗ (tối đa 20 s) rồi đứng yên một chút.
            for (float t = 0f; t < 20f && !InSlot(alpha) | !InSlot(bravo); t += 0.25f) yield return 0.25f;
            yield return 1f;
            Vector3 feet = cam.position - Vector3.up * 1.5f;
            Vector3 heading = squad.PlayerHeading;
            float dA = Vector3.Dot(Flatten(alpha.transform.position - feet), heading);
            float dB = Vector3.Dot(Flatten(bravo.transform.position - feet), heading);
            string where = $"A {dA:+0.0;-0.0} m, B {dB:+0.0;-0.0} m theo hướng người chơi";
            bool ok = formation switch
            {
                SquadFormation.FollowMe => dA < -0.5f && dB < -0.5f && dB < dA - 0.6f,
                SquadFormation.MoveForward => dA > 0.5f && dB > 0.5f && dA > dB + 0.6f,
                _ => dA > 0.5f && dB < -0.5f,
            };
            T.Check(alpha.Order == TeammateOrder.Follow && bravo.Order == TeammateOrder.Follow && ok, $"{row}: đứng đúng đội hình ({where})");
        }

        // ---------- 2. Gần cửa đóng: OPEN DOOR, người gần cửa nhất mở ----------
        Vector3 standAt = mid + outward * 2.5f;
        PlacePlayer(cam, standAt, -outward);
        yield return 3f;
        labels = Rows(menu, out usable);
        T.Log($"   Dòng (gần cửa đóng): {Describe(labels, usable)}");
        T.Check(labels.Contains("OPEN DOOR") && labels.Contains("OPEN AND FLASH") && labels.Contains("OPEN AND CLEAR")
                && labels.Contains("OPEN, FLASH AND CLEAR") && !labels.Contains("THROW FLASH")
                && !labels.Contains("CLEAR ROOM") && DefaultRows.All(labels.Contains),
            "Menu gần cửa đóng: có OPEN DOOR / AND FLASH / AND CLEAR / FLASH AND CLEAR, chưa có THROW FLASH / CLEAR ROOM");

        // ---------- 2a. OPEN AND FLASH: người gần cửa nhất mở (không ném), người kia ném khi cửa đã mở ----------
        Teammate nearest = Flat(alpha.transform.position - mid) <= Flat(bravo.transform.position - mid) ? alpha : bravo;
        Teammate notNearest = nearest == alpha ? bravo : alpha;
        T.Check(Select(menu, "OPEN AND FLASH") && squad.CurrentCommand == SquadCommand.OpenAndFlash && squad.CurrentDoor == door,
            $"OPEN AND FLASH: ra lệnh ({squad.LastRejectReason})");
        bool openerThrewA = false, otherThrewA = false, threwBeforeOpen = false;
        for (float t = 0f; t < 60f && squad.IsBusy; t += 0.05f)
        {
            yield return 0.05f;
            bool o = Throwing(notNearest), n = Throwing(nearest);
            if ((o || n) && !SquadController.IsOpen(door)) threwBeforeOpen = true;
            otherThrewA |= o;
            openerThrewA |= n;
        }
        T.Check(SquadController.IsOpen(door) && squad.OpenedBy(door) == nearest,
            $"OPEN AND FLASH: {nearest.CallSign} (gần cửa nhất) mở cửa (thực tế {squad.OpenedBy(door)?.CallSign ?? "-"}, {door.State})");
        T.Check(otherThrewA && !openerThrewA, $"OPEN AND FLASH: {notNearest.CallSign} ném flash, {nearest.CallSign} (người mở) không ném");
        T.Check(!threwBeforeOpen, "OPEN AND FLASH: chỉ ném khi cửa đã mở");
        yield return 3f; // flash nổ, hết choáng
        // Đóng cửa lại để thử OPEN DOOR.
        PlacePlayer(cam, standAt, -outward);
        door.Request(DoorAction.Close, alpha, door.stackLeft.position);
        for (float t = 0f; t < 4f && SquadController.IsOpen(door); t += 0.25f) yield return 0.25f;
        door.Release(alpha);
        yield return 1f;

        // ---------- 2b. OPEN DOOR ----------
        nearest = Flat(alpha.transform.position - mid) <= Flat(bravo.transform.position - mid) ? alpha : bravo;
        T.Check(Select(menu, "OPEN DOOR") && squad.CurrentCommand == SquadCommand.OpenDoor && squad.CurrentDoor == door,
            $"OPEN DOOR: ra lệnh ({squad.LastRejectReason})");
        for (float t = 0f; t < 45f && squad.IsBusy; t += 0.25f) yield return 0.25f;
        T.Check(SquadController.IsOpen(door), $"OPEN DOOR: cửa đã mở ({door.State})");
        T.Check(squad.OpenedBy(door) == nearest, $"OPEN DOOR: người gần cửa nhất ({nearest.CallSign}) mở (thực tế: {squad.OpenedBy(door)?.CallSign ?? "-"})");

        // ---------- 3. Cửa đã mở: THROW FLASH do người KHÔNG mở cửa ném ----------
        labels = Rows(menu, out usable);
        T.Log($"   Dòng (cửa mở): {Describe(labels, usable)}");
        T.Check(!labels.Contains("OPEN DOOR") && labels.Contains("THROW FLASH") && labels.Contains("CLEAR ROOM"),
            "Menu cửa mở: ẩn OPEN DOOR, có THROW FLASH + CLEAR ROOM");
        Teammate opener = squad.OpenedBy(door);
        Teammate other = opener == alpha ? bravo : alpha;
        T.Check(Select(menu, "THROW FLASH") && squad.CurrentCommand == SquadCommand.ThrowFlash, $"THROW FLASH: ra lệnh ({squad.LastRejectReason})");
        bool otherThrew = false, openerThrew = false;
        for (float t = 0f; t < 45f && squad.IsBusy; t += 0.05f)
        {
            yield return 0.05f;
            otherThrew |= Throwing(other);
            openerThrew |= Throwing(opener);
        }
        T.Check(otherThrew && !openerThrew, $"THROW FLASH: {other.CallSign} (không mở cửa) ném, {opener?.CallSign} (người mở) không ném");
        yield return 3f; // flash nổ, hết choáng

        // ---------- 4. Nghi phạm trong phòng đầu hàng: không bắn ----------
        enemy.gameObject.SetActive(true);
        enemy.Surrender();
        yield return 1.5f;
        T.Check(enemy.IsSurrendered && !alpha.MayFireAt(enemy) && alpha.EnemyTarget != enemy,
            $"Luật bắn: nghi phạm đã đầu hàng -> không bắn ({alpha.AssessThreat(enemy)})");

        // ---------- 5. CLEAR ROOM: không bắn người đầu hàng, báo "Person detected!" gần người chơi ----------
        PlacePlayer(cam, standAt, -outward);
        yield return 0.3f;
        float enemyHp = enemy.Health;
        int from = said.Count;
        T.Check(Select(menu, "CLEAR ROOM") && squad.CurrentCommand == SquadCommand.OpenAndClear, $"CLEAR ROOM: ra lệnh ({squad.LastRejectReason})");
        bool entered = false;
        for (float t = 0f; t < 90f && squad.IsBusy; t += 0.25f)
        {
            yield return 0.25f;
            entered |= alpha.Order == TeammateOrder.ClearRoom || bravo.Order == TeammateOrder.ClearRoom;
        }
        T.Check(!squad.IsBusy && entered, "CLEAR ROOM: đội lần lượt vào phòng, làm xong");
        T.Check(!enemy.IsDead && enemy.Health >= enemyHp, $"CLEAR ROOM: không bắn nghi phạm đã đầu hàng (máu {enemyHp:0} -> {enemy.Health:0})");
        T.Check(squad.LastClearedDoor == door && squad.LastRoomPeople >= 2, $"CLEAR ROOM: đếm được người trong phòng ({squad.LastRoomPeople})");
        T.Check(Said("Person detected", out var pd, from) && pd.dist <= 3.5f,
            $"CLEAR ROOM: báo \"Person detected!\" gần người chơi ({(pd.who != null ? $"{pd.who.CallSign}, {pd.dist:0.0} m" : "không báo")})");
        T.Check(!said.Skip(from).Any(s => s.text.Contains("Room clear")), "CLEAR ROOM: không báo \"Room clear!\" khi còn người");

        // ---------- 6. CUFF THEM: nghi phạm đã đầu hàng, rồi con tin ----------
        var menuItems = new List<SquadMenuItem>();
        for (int round = 0; round < 3; round++)
        {
            GameObject wanted = !IsRestrained(enemy.gameObject) ? enemy.gameObject : !IsRestrained(hostage.gameObject) ? hostage.gameObject : null;
            if (wanted == null) break;
            string label = wanted == enemy.gameObject ? "nghi phạm" : "con tin";
            Vector3 w0 = wanted.transform.position;
            Vector3 near = NavMesh.SamplePosition(w0 + Flatten(standAt - w0).normalized * 1.8f, out NavMeshHit nh, 1.5f, NavMesh.AllAreas) ? nh.position : w0;
            PlacePlayer(cam, near + Vector3.up * 1.5f, w0 - near);
            yield return 1f;
            labels = Rows(menu, out usable);
            T.Log($"   Dòng (gần {label}): {Describe(labels, usable)}");
            if (!T.Check(labels.Contains("CUFF THEM"), $"Menu gần {label}: có CUFF THEM")) continue;
            // Menu còng người (chưa còng) gần người chơi nhất: lấy đúng đối tượng đó.
            squad.BuildMenu(cam.position, cam.forward, null, menuItems);
            GameObject target = menuItems.First(i => i.Command == SquadCommand.Restrain).Target;
            string what = target.GetComponent<Hostage>() != null ? "con tin" : "nghi phạm";
            Vector3 t0 = target.transform.position;
            Teammate closest = Flat(alpha.transform.position - t0) <= Flat(bravo.transform.position - t0) ? alpha : bravo;
            from = said.Count;
            T.Check(Select(menu, "CUFF THEM") && squad.CurrentCommand == SquadCommand.Restrain, $"CUFF THEM ({what}): ra lệnh ({squad.LastRejectReason})");
            Teammate cuffer = squad.Lead;
            // Lúc ngồi còng: bàn chân người còng phải chạm sàn (không bị đẩy lên lơ lửng).
            float maxFootGap = -1f;
            for (float t = 0f; t < 60f && squad.IsBusy; t += 0.1f)
            {
                yield return 0.1f;
                if (cuffer != null && cuffer.Order == TeammateOrder.Restrain && cuffer.GetComponent<Animator>().GetBool("IsCrouching"))
                    maxFootGap = Mathf.Max(maxFootGap, FootGap(cuffer));
            }
            T.Check(maxFootGap >= 0f && maxFootGap <= 0.08f,
                $"CUFF THEM ({what}): lúc ngồi còng bàn chân chạm sàn (khe hở lớn nhất {(maxFootGap < 0f ? "chưa ngồi" : $"{maxFootGap:0.000} m")}, ≤ 0.08)");
            T.Check(IsRestrained(target), $"CUFF THEM ({what}): đã bị còng");
            T.Check(cuffer == closest, $"CUFF THEM ({what}): người gần nhất ({closest.CallSign}) còng (thực tế {cuffer?.CallSign ?? "-"})");
            T.Check(Said("Cuffs on", out var co, from) && co.who == cuffer && co.dist <= 3.5f,
                $"CUFF THEM ({what}): {cuffer?.CallSign} về báo \"Cuffs on!\" gần người chơi ({(co.who != null ? $"{co.who.CallSign}, {co.dist:0.0} m" : "không báo")})");
        }
        T.Check(IsRestrained(enemy.gameObject) && IsRestrained(hostage.gameObject), "CUFF THEM: nghi phạm và con tin đều đã bị còng");

        // ---------- 7. CLEAR ROOM khi phòng không còn ai: "Room clear!" ----------
        enemy.gameObject.SetActive(false);
        hostage.gameObject.SetActive(false);
        PlacePlayer(cam, standAt, -outward);
        yield return 3f;
        from = said.Count;
        T.Check(Select(menu, "CLEAR ROOM"), $"CLEAR ROOM (phòng trống): ra lệnh ({squad.LastRejectReason})");
        for (float t = 0f; t < 90f && squad.IsBusy; t += 0.25f) yield return 0.25f;
        T.Check(squad.LastRoomPeople == 0, $"CLEAR ROOM (phòng trống): đếm 0 người ({squad.LastRoomPeople})");
        T.Check(Said("Room clear", out var rc, from) && rc.dist <= 3.5f,
            $"CLEAR ROOM (phòng trống): báo \"Room clear!\" gần người chơi ({(rc.who != null ? $"{rc.who.CallSign}, {rc.dist:0.0} m" : "không báo")})");

        // ---------- 8. THOÁT = hủy ----------
        int serial = squad.CommandSerial;
        T.Check(!Select(menu, "THOÁT MENU") && squad.CommandSerial == serial && !SquadCommandMenuInput.IsOpen, "THOÁT: không ra lệnh nào, panel đóng");
    }

    // ---------- Lái menu như người chơi ----------

    /// <summary>Mở menu (giữ phím X), đọc các dòng rồi nhả trên dòng THOÁT.</summary>
    private static List<string> Rows(SquadCommandMenuInput menu, out List<bool> usable)
    {
        Open(menu);
        List<SquadCommandMenuView.Entry> entries = Entries(menu);
        List<string> labels = entries.Select(e => e.Label).ToList();
        usable = entries.Select(e => e.Usable).ToList();
        Release(menu, 0);
        return labels;
    }

    /// <summary>Mở menu, trỏ vào dòng label rồi nhả. Trả true nếu ra được lệnh mới.</summary>
    private static bool Select(SquadCommandMenuInput menu, string label)
    {
        int before = SquadController.Instance.CommandSerial;
        Open(menu);
        List<SquadCommandMenuView.Entry> entries = Entries(menu);
        int index = entries.FindIndex(e => e.Label == label);
        if (index < 0) T.Log($"   (không thấy dòng {label}; có: {string.Join(" | ", entries.Select(e => e.Label))})");
        else if (!entries[index].Usable) T.Log($"   (dòng {label} đang xám)");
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

    private static string Describe(List<string> labels, List<bool> usable) =>
        string.Join(" | ", labels.Select((l, i) => $"{l}{(usable[i] ? "" : " (xám)")}"));

    // ---------- Tiện ích ----------

    /// <summary>Khoảng cách từ điểm thấp nhất của bàn chân (cổ / mũi chân) tới mặt NavMesh dưới chân (m).</summary>
    private static float FootGap(Teammate t)
    {
        Animator a = t.GetComponent<Animator>();
        float lowest = new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes }
            .Select(a.GetBoneTransform).Where(b => b != null).Min(b => b.position.y);
        float ground = NavMesh.SamplePosition(t.transform.position, out NavMeshHit hit, 1f, NavMesh.AllAreas) ? hit.position.y : t.transform.position.y;
        // Đứng / ngồi đúng: điểm thấp nhất (mũi chân) nằm ngang mặt sàn (đo offline: -0.02 .. 0.01 m).
        return Mathf.Max(0f, lowest - ground);
    }

    private static bool Throwing(Teammate t)
    {
        NPCGrenadeThrower thrower = t != null ? t.GetComponentInChildren<NPCGrenadeThrower>() : null;
        return thrower != null && thrower.IsBusy;
    }

    private static bool IsRestrained(GameObject go) =>
        go != null && (go.TryGetComponent(out NPC n) ? n.IsRestrained : go.TryGetComponent(out Hostage h) && h.IsRestrained);

    private static bool InSlot(Teammate t) =>
        t.TryGetFollowSlot(out Vector3 slot) && Flat(t.transform.position - slot) < 0.8f;

    /// <summary>
    /// Điểm trên NavMesh gần wanted, cách mọi cửa có điểm stack trên DoorRange (menu không có lệnh cửa), đi tới được từ
    /// chỗ người chơi mà đường đi không đi qua ô cửa nào (đồng đội không phải mở cửa / kẹt ở cửa khóa).
    /// </summary>
    private static Vector3 FarFromDoors(Vector3 wanted)
    {
        float range = SquadController.Instance.DoorRange + 0.5f;
        Transform cam = Teammate.PlayerHead;
        NavMesh.SamplePosition(cam.position - Vector3.up * 1.5f, out NavMeshHit start, 2f, NavMesh.AllAreas);
        var path = new NavMeshPath();
        for (float r = 0f; r <= 14f; r += 1.5f)
            for (int i = 0; i < 12; i++)
            {
                Vector3 p = wanted + Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward * r;
                if (!NavMesh.SamplePosition(p, out NavMeshHit hit, 1f, NavMesh.AllAreas)) continue;
                if (DoorController.All.Any(d => d != null && d.stackLeft != null && Flat(d.stackLeft.position - hit.position) < range)) continue;
                if (!NavMesh.CalculatePath(start.position, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                if (PathCrossesDoor(path)) continue;
                return hit.position + Vector3.up * 1.5f;
            }
        T.Log("   (không tìm được điểm xa cửa không qua cửa nào, dùng điểm gần đúng)");
        return wanted;
    }

    /// <summary>Hướng (8 hướng) mà NavMesh trước và sau điểm p cùng thoáng nhất (đội hình có cả người trước lẫn sau).</summary>
    private static Vector3 OpenestDirection(Vector3 p)
    {
        if (!NavMesh.SamplePosition(p - Vector3.up * 1.5f, out NavMeshHit start, 2f, NavMesh.AllAreas)) return Vector3.forward;
        float Free(Vector3 d) => NavMesh.Raycast(start.position, start.position + d * 6f, out NavMeshHit h, NavMesh.AllAreas) ? h.distance : 6f;
        Vector3 best = Vector3.forward;
        float bestScore = -1f;
        for (int i = 0; i < 8; i++)
        {
            Vector3 d = Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward;
            float score = Mathf.Min(Free(d), 4f) + Mathf.Min(Free(-d), 4f) * 0.75f;
            if (score > bestScore) { bestScore = score; best = d; }
        }
        return best;
    }

    private static bool PathCrossesDoor(NavMeshPath path)
    {
        foreach (DoorController d in DoorController.All)
        {
            if (d == null) continue;
            for (int i = 1; i < path.corners.Length; i++)
            {
                float a = d.transform.InverseTransformPoint(path.corners[i - 1]).z, b = d.transform.InverseTransformPoint(path.corners[i]).z;
                if (Mathf.Sign(a) == Mathf.Sign(b)) continue;
                Vector3 hit = Vector3.Lerp(path.corners[i - 1], path.corners[i], a / (a - b));
                if (Flat(hit - d.transform.TransformPoint(d.HingeLocalPosition)) < 1.6f) return true;
            }
        }
        return false;
    }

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
        foreach (NPCWeaponHolder w in c.GetComponentsInChildren<NPCWeaponHolder>()) w.StopAiming();
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    private static Vector3 Flatten(Vector3 v) => new(v.x, 0f, v.z);
}
