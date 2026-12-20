using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: lệnh Open, Flash and Clear nhanh, không động tác thừa.
/// - Đồng đội đi nhanh chiến thuật khi làm lệnh (nhanh hơn đi bộ 1.4 m/s).
/// - Flash nổ là người đầu tiên vào phòng ngay (không chờ thêm, không slice the pie sau flash).
/// - Trong lúc chờ nổ không quay lưng khỏi cửa rồi quay lại.
/// Tạm tắt mọi nghi phạm / con tin trong scene (phòng trống, đội không bị giao chiến làm chậm).
/// Chạy: Tools/VR SWAT/Tests/Teammate - Fast Entry, hoặc ghi "Teammate.FastEntry" vào Library/NPCTestRequest.txt.
/// </summary>
[InitializeOnLoad]
public static class TeammateFastEntryPlayModeTests
{
    private const string DoorName = "Door_Room_1";

    static TeammateFastEntryPlayModeTests() => T.Register("Teammate.FastEntry", FastEntryTest, 120f);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Fast Entry")]
    private static void RunTest() => T.Run("Teammate.FastEntry");

    private static IEnumerator<float> FastEntryTest()
    {
        SquadController squad = SquadController.GetOrCreate();
        // Scene có thể tắt đồng đội lúc vào màn (chờ bắt đầu nhiệm vụ): bật lại để test.
        if (Teammate.Active.Count(t => t != null) < 2)
        {
            foreach (Teammate t in Object.FindObjectsByType<Teammate>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (!t.gameObject.activeInHierarchy)
                {
                    T.Log($"   ({t.name} đang tắt trong Play Mode: bật lại cả các object cha)");
                    for (Transform p = t.transform; p != null; p = p.parent) if (!p.gameObject.activeSelf) p.gameObject.SetActive(true);
                }
            T.ShowTeammates();
            yield return 1f;
        }
        T.Log($"   Teammate.Active = {Teammate.Active.Count(t => t != null)}");
        Teammate alpha = Teammate.Active.FirstOrDefault(t => t.Slot == 0);
        Teammate bravo = Teammate.Active.FirstOrDefault(t => t != alpha);
        if (!T.Check(alpha != null && bravo != null, "scene có 2 đồng đội")) yield break;
        if (alpha.Slot == bravo.Slot)
        {
            typeof(Teammate).GetField("_slot", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bravo, 1 - alpha.Slot);
            typeof(Teammate).GetField("_callSign", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(bravo, "Bravo");
            Teammate.Active.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        }

        // Phòng trống: tắt tạm mọi nghi phạm / con tin (thoát Play Mode là trở lại).
        int hidden = 0;
        foreach (NPC n in NPC.Active.ToList())
            if (n != null && n.Team == Team.Suspect && !n.TryGetComponent(out Teammate _)) { n.gameObject.SetActive(false); hidden++; }
        foreach (Hostage h in Hostage.Active.ToList()) if (h != null) { h.gameObject.SetActive(false); hidden++; }
        T.Log($"   (tạm tắt {hidden} nghi phạm / con tin)");

        DoorController door = DoorController.All.FirstOrDefault(d => d != null && d.name == DoorName) ?? squad.FindDoorNear(alpha.transform.position, 15f);
        if (!T.Check(door != null, $"có cửa {DoorName} (đủ điểm stack / clear)")) yield break;
        if (door.State == DoorState.Locked) door.Unlock();
        Vector3 issuer = door.stackLeft.position;
        Vector3 doorMid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
        Vector3 roomCenter = (door.clearLeft.position + door.clearRight.position) * 0.5f;
        Vector3 outward = Flatten(doorMid - roomCenter).normalized;

        if (SquadController.IsOpen(door))
        {
            door.Request(DoorAction.Close, alpha, issuer);
            for (float t = 0f; t < 4f && SquadController.IsOpen(door); t += 0.25f) yield return 0.25f;
            door.Release(alpha);
        }
        // Đứng xa chỗ stack ~4 m để đo tốc độ đi tới.
        WarpNear(alpha, door.stackLeft.position + outward * 4f);
        WarpNear(bravo, door.stackRight.position + outward * 4f);
        squad.Issue(SquadCommand.Cover, null, null, null, null, doorMid + Vector3.up * 1.3f);
        yield return 0.5f;

        if (!T.Check(squad.CanIssue(SquadCommand.OpenFlashAndClear, door, issuer, out string why), $"Open, Flash and Clear ra được ({why})")) yield break;
        // Flash có sẵn trong scene (vật phẩm của người chơi) không tính.
        var existing = new HashSet<VRSwat.Grenades.Flashbang>(Object.FindObjectsByType<VRSwat.Grenades.Flashbang>(FindObjectsSortMode.None));
        if (existing.Count > 0) T.Log($"   (scene có sẵn {existing.Count} flash chưa nổ, bỏ qua)");
        float start = Time.time;
        T.Check(squad.Issue(SquadCommand.OpenFlashAndClear, door, null, issuer), "ra lệnh Open, Flash and Clear");

        float maxSpeed = 0f, tOpen = -1f, tFlash = -1f, tBang = -1f, tEntry = -1f;
        bool turnedAway = false;
        NavMeshAgent aa = alpha.GetComponent<NavMeshAgent>(), ba = bravo.GetComponent<NavMeshAgent>();
        for (float t = 0f; t < 60f && squad.IsBusy && tEntry < 0f; t += 0.05f)
        {
            yield return 0.05f;
            if (aa != null) maxSpeed = Mathf.Max(maxSpeed, Flatten(aa.velocity).magnitude);
            if (ba != null) maxSpeed = Mathf.Max(maxSpeed, Flatten(ba.velocity).magnitude);
            if (tOpen < 0f && SquadController.IsOpen(door)) tOpen = Time.time;
            bool live = Object.FindObjectsByType<VRSwat.Grenades.Flashbang>(FindObjectsSortMode.None)
                .Any(f => f != null && !existing.Contains(f) && f.isActiveAndEnabled && Vector3.Distance(f.transform.position, doorMid) < 20f);
            if (tFlash < 0f && live) tFlash = Time.time;
            if (tFlash >= 0f && tBang < 0f && !live) tBang = Time.time;
            if (live)
            {
                // Người KHÔNG ném (đang đứng chờ) có quay lưng khỏi cửa không.
                foreach (Teammate m in new[] { alpha, bravo })
                {
                    if (m.Order != TeammateOrder.HoldAim) continue;
                    if (Vector3.Angle(Flatten(m.transform.forward), Flatten(doorMid - m.transform.position)) > 110f) turnedAway = true;
                }
            }
            if (alpha.Order == TeammateOrder.ClearRoom || bravo.Order == TeammateOrder.ClearRoom) tEntry = Time.time;
        }

        T.Log($"   tốc độ lớn nhất {maxSpeed:0.00} m/s; mở cửa +{tOpen - start:0.00} s, flash ra tay +{tFlash - start:0.00} s, " +
              $"nổ +{tBang - start:0.00} s, vào phòng +{tEntry - start:0.00} s");
        T.Check(maxSpeed > 1.7f, $"đồng đội đi nhanh hơn đi bộ (1.4 m/s): {maxSpeed:0.00} m/s");
        T.Check(tOpen > 0f, "cửa được mở");
        T.Check(tFlash > 0f, "flash được ném vào phòng");
        T.Check(tBang > 0f && tEntry > 0f, "flash nổ rồi đội vào phòng");
        if (tBang > 0f && tEntry > 0f)
            T.Check(tEntry - tBang <= 0.35f, $"nổ là vào ngay: trễ {tEntry - tBang:0.00} s (trước đây ~2 s: chờ 0.5 s + slice the pie 1.5 s)");
        T.Check(!turnedAway, "chờ nổ không quay lưng khỏi cửa rồi quay lại");

        for (float t = 0f; t < 40f && squad.IsBusy; t += 0.25f) yield return 0.25f;
        T.Check(!squad.IsBusy, "lệnh chạy xong (vào phòng, quét góc, về báo)");
    }

    private static void WarpNear(Component c, Vector3 pos)
    {
        if (!NavMesh.SamplePosition(pos, out NavMeshHit hit, 2f, NavMesh.AllAreas)) return;
        if (c.TryGetComponent(out NavMeshAgent a) && a.enabled) a.Warp(hit.position);
        else c.transform.position = hit.position;
    }

    private static Vector3 Flatten(Vector3 v) => new(v.x, 0f, v.z);
}
