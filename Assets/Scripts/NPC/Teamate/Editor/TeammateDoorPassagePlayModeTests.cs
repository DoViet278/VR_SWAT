using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: đồng đội không đi xuyên cửa đóng (TeammateDoorPassage).
/// 1. Cửa đóng, ra lệnh Move To vào trong phòng: lúc mỗi người bước qua mặt cửa thì cánh cửa phải đã mở (>= 45°),
///    Alpha có dừng trước cửa, cả đội vào tới nơi.
/// 2. Cửa khóa, Move To vào phòng: không ai bước qua mặt cửa, có báo "Door's locked." (nếu đường còn đi qua cửa).
/// Chạy: Tools/VR SWAT/Tests/Teammate - Door Passage, hoặc NPCPlayModeTests.Run("Teammate.DoorPassage").
/// </summary>
[InitializeOnLoad]
public static class TeammateDoorPassagePlayModeTests
{
    private const string DoorName = "Door_Room_1";
    private const float MinCrossAngle = 45f;

    static TeammateDoorPassagePlayModeTests() => T.Register("Teammate.DoorPassage", Test, 150f);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Door Passage")]
    private static void RunTest() => T.Run("Teammate.DoorPassage");

    private static IEnumerator<float> Test()
    {
        SquadController squad = SquadController.GetOrCreate();
        Teammate alpha = Teammate.Active.FirstOrDefault(t => t.Slot == 0);
        Teammate bravo = Teammate.Active.FirstOrDefault(t => t != alpha);
        if (!T.Check(alpha != null && bravo != null, "scene có 2 đồng đội")) yield break;
        DoorController door = DoorController.All.FirstOrDefault(d => d != null && d.name == DoorName) ?? squad.FindDoorNear(alpha.transform.position, 15f);
        if (!T.Check(door != null, $"có cửa {DoorName} (đủ điểm stack / clear)")) yield break;
        T.Check(alpha.GetComponent<TeammateDoorPassage>() != null, "Teammate tự có TeammateDoorPassage");

        // Cô lập: tắt hẳn nghi phạm / con tin (đồng đội thấy nghi phạm sẽ bỏ lệnh để canh), người chơi ra xa.
        foreach (NPC n in NPC.Active.Where(n => n != null && n.GetComponent<Teammate>() == null).ToList()) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.Where(h => h != null).ToList()) h.gameObject.SetActive(false);
        Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
        Vector3 room = (door.clearLeft.position + door.clearRight.position) * 0.5f;
        Vector3 outward = Flatten(mid - room).normalized;
        // Tâm ô cửa trên mặt cửa (giữa 2 chỗ stack chiếu lên z = 0 của cửa): bước qua mặt cửa gần đây = đi qua ô cửa.
        Vector3 midLocal = door.transform.InverseTransformPoint(mid);
        midLocal.z = 0f;
        Vector3 doorway = door.transform.TransformPoint(midLocal);
        T.MovePlayerAway(mid, 30f);

        // ---------- 1. Cửa đóng ----------
        if (door.State == DoorState.Locked) door.Unlock();
        if (StartClose(door, alpha)) { for (float w = 0f; w < 4f && SquadController.IsOpen(door); w += 0.25f) yield return 0.25f; door.Release(alpha); }
        T.Check(door.State == DoorState.Closed, $"Cửa đóng lúc bắt đầu ({door.State})");
        PlaceOutside(squad, alpha, bravo, door, outward);
        yield return 1f;

        // Đích sâu trong phòng (cách mặt cửa >= 2.5 m) để cả người đi sau (dừng lùi 1.2 m) cũng phải qua cửa.
        if (!NavMesh.SamplePosition(doorway - outward * 3f, out NavMeshHit target, 1.5f, NavMesh.AllAreas)
            && !NavMesh.SamplePosition(room, out target, 2f, NavMesh.AllAreas)) { T.Fail("có điểm NavMesh trong phòng"); yield break; }
        T.Log($"   đích {target.position}, z cửa {door.transform.InverseTransformPoint(target.position).z:0.00}");
        TeammateDoorPassage pa = alpha.GetComponent<TeammateDoorPassage>();
        int stopsBefore = pa.StopCount;
        T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, alpha, target.position), "Move To vào phòng: ra lệnh được");

        var mates = new[] { alpha, bravo };
        var prevZ = mates.ToDictionary(m => m, m => LocalZ(door, m));
        float roomZ = door.transform.InverseTransformPoint(room).z;
        foreach (Teammate m in mates)
            T.Check(Mathf.Sign(prevZ[m]) != Mathf.Sign(roomZ), $"{m.CallSign} bắt đầu ở ngoài phòng (z cửa {prevZ[m]:0.00}, phòng {roomZ:0.00})");
        var crossAngle = new Dictionary<Teammate, float>();
        float maxWaitAngle = 0f;
        for (float t = 0f; t < 30f && (squad.IsBusy || crossAngle.Count < 2); t += 0.05f)
        {
            yield return 0.05f;
            if (pa.WaitingDoor == door) maxWaitAngle = Mathf.Max(maxWaitAngle, Mathf.Abs(door.Angle));
            foreach (Teammate m in mates)
            {
                float z = LocalZ(door, m);
                if (!crossAngle.ContainsKey(m) && Mathf.Sign(z) != Mathf.Sign(prevZ[m]) && Flat(m.transform.position - doorway) < 1.2f)
                    crossAngle[m] = Mathf.Abs(door.Angle);
                prevZ[m] = z;
            }
            if (!squad.IsBusy && t > 12f) break;
        }
        T.Check(pa.StopCount > stopsBefore, $"{alpha.CallSign} (dẫn đầu) dừng trước cửa đóng ({pa.StopCount - stopsBefore} lần)");
        foreach (Teammate m in mates)
        {
            bool crossed = crossAngle.TryGetValue(m, out float a);
            T.Check(crossed, $"{m.CallSign} đi qua cửa");
            if (crossed) T.Check(a >= MinCrossAngle, $"{m.CallSign} qua cửa khi cánh cửa đã mở ({a:0}°, cần >= {MinCrossAngle}°)");
        }
        T.Check(Flat(alpha.transform.position - target.position) < 1.2f, $"{alpha.CallSign} tới điểm trong phòng ({Flat(alpha.transform.position - target.position):0.0} m)");
        T.Check(Flat(bravo.transform.position - target.position) < 2.5f, $"{bravo.CallSign} theo vào phòng ({Flat(bravo.transform.position - target.position):0.0} m)");
        foreach (Teammate m in mates) T.Log($"   {m.CallSign} cuối: z cửa {LocalZ(door, m):0.00}, cách tâm ô cửa {Flat(m.transform.position - doorway):0.00} m");
        T.Check(SquadController.IsOpen(door), $"Cửa đã được đồng đội mở ({door.State}, {door.Angle:0}°)");

        // ---------- 2. Cửa khóa ----------
        PlaceOutside(squad, alpha, bravo, door, outward);
        yield return 1f;
        if (StartClose(door, alpha)) { for (float w = 0f; w < 4f && SquadController.IsOpen(door); w += 0.25f) yield return 0.25f; door.Release(alpha); }
        var said = new List<string>();
        foreach (Teammate m in mates) m.OnSay.AddListener(s => said.Add(s));
        door.Lock();
        T.Check(door.State == DoorState.Locked, $"Cửa khóa ({door.State})");
        yield return 0.3f;
        squad.Issue(SquadCommand.MoveTo, null, null, null, alpha, target.position);
        foreach (Teammate m in mates) prevZ[m] = LocalZ(door, m);
        bool passedLocked = false;
        for (float t = 0f; t < 12f; t += 0.1f)
        {
            yield return 0.1f;
            foreach (Teammate m in mates)
            {
                float z = LocalZ(door, m);
                if (Mathf.Sign(z) != Mathf.Sign(prevZ[m]) && Flat(m.transform.position - doorway) < 1.2f) passedLocked = true;
                prevZ[m] = z;
            }
        }
        T.Check(!passedLocked, "Cửa khóa: không ai đi xuyên qua");
        T.Log($"   (thông tin) đội nói khi gặp cửa khóa: {(said.Count > 0 ? string.Join(" | ", said) : "-")}");
        door.Unlock();
    }

    private static bool StartClose(DoorController door, Teammate who)
    {
        if (!SquadController.IsOpen(door) || door.State == DoorState.Breached) return false;
        door.Request(DoorAction.Close, who, door.stackLeft.position);
        return true;
    }

    private static void PlaceOutside(SquadController squad, Teammate alpha, Teammate bravo, DoorController door, Vector3 outward)
    {
        WarpNear(alpha, door.stackLeft.position + outward * 2.5f);
        WarpNear(bravo, door.stackRight.position + outward * 2.5f);
        Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
        squad.Issue(SquadCommand.Cover, null, null, null, null, mid + Vector3.up * 1.3f);
    }

    private static float LocalZ(DoorController door, Component c) => door.transform.InverseTransformPoint(c.transform.position).z;

    private static void WarpNear(Component c, Vector3 pos)
    {
        if (!NavMesh.SamplePosition(pos, out NavMeshHit hit, 2f, NavMesh.AllAreas)) return;
        if (c.TryGetComponent(out NavMeshAgent a) && a.enabled) a.Warp(hit.position);
        else c.transform.position = hit.position;
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    private static Vector3 Flatten(Vector3 v) => new(v.x, 0f, v.z);
}
