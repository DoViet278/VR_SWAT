using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: quyền qua cửa của NPC (NPCDoorPassage + lệnh Open Door của đội).
/// 1. Enemy / Hostage, cửa đóng không khóa: đi vào phòng thì dừng trước cửa, tự mở cửa, chỉ bước qua khi cánh cửa đã mở.
/// 2. Enemy / Hostage, cửa khóa: không ai đi xuyên qua, cửa vẫn khóa.
/// 3. Lệnh Open Door cửa khóa: đồng đội tới thử tay nắm (cửa vẫn khóa), về gần người chơi báo "Door is locked.".
/// Chạy: Tools/VR SWAT/Tests/Door - NPC Access, hoặc NPCPlayModeTests.Run("Door.NPCAccess").
/// </summary>
[InitializeOnLoad]
public static class DoorAccessPlayModeTests
{
    private const string DoorName = "Door_Room_1";
    private const float MinCrossAngle = 45f;

    static DoorAccessPlayModeTests() => T.Register("Door.NPCAccess", Test, 200f, true);

    [MenuItem("Tools/VR SWAT/Tests/Door - NPC Access")]
    private static void RunTest() => T.Run("Door.NPCAccess");

    private static IEnumerator<float> Test()
    {
        NPC enemy = T.EnsureSuspect();
        Hostage hostage = T.EnsureHostage();
        DoorController door = DoorController.All.FirstOrDefault(d => d != null && d.name == DoorName);
        if (!T.Check(enemy != null && hostage != null && door != null, $"scene có nghi phạm, con tin, cửa {DoorName}")) yield break;
        T.Check(enemy.GetComponent<NPCDoorPassage>() != null, "Enemy tự có NPCDoorPassage");
        T.Check(hostage.GetComponent<NPCDoorPassage>() != null, "Hostage tự có NPCDoorPassage");

        Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
        Vector3 room = (door.clearLeft.position + door.clearRight.position) * 0.5f;
        Vector3 outward = Flatten(mid - room).normalized;
        Vector3 midLocal = door.transform.InverseTransformPoint(mid);
        midLocal.z = 0f;
        Vector3 doorway = door.transform.TransformPoint(midLocal);
        T.MovePlayerAway(mid, 30f);
        if (!NavMesh.SamplePosition(doorway - outward * 3f, out NavMeshHit inside, 1.5f, NavMesh.AllAreas)) { T.Fail("có điểm NavMesh trong phòng"); yield break; }

        // Tự điều khiển (tắt Behavior Graph), hai người lần lượt; người kia tắt hẳn.
        foreach (Component npc in new Component[] { enemy, hostage })
        {
            string label = npc is NPC ? "Enemy" : "Hostage";
            foreach (Component other in new Component[] { enemy, hostage }) other.gameObject.SetActive(other == npc);
            if (npc.TryGetComponent(out BehaviorGraphAgent g)) g.enabled = false;
            NavMeshAgent agent = npc.GetComponent<NavMeshAgent>();
            // Graph tắt: tự bật lái theo agent như node graph làm (NPC vừa sinh chưa chạy node nào thì DriveFromAgent = false).
            NPCActionUtils.SetupLocomotion(npc.gameObject, null);

            // ---------- 1. Cửa đóng không khóa ----------
            if (door.State == DoorState.Locked) door.Unlock();
            yield return CloseDoor(door);
            T.Check(door.State == DoorState.Closed, $"{label}: cửa đóng lúc bắt đầu ({door.State})");
            Warp(agent, doorway + outward * 2.5f);
            yield return 0.5f;
            NPCDoorPassage pa = npc.GetComponent<NPCDoorPassage>();
            int stops = pa.StopCount;
            float prevZ = LocalZ(door, npc);
            float? crossAngle = null;
            NPCActionUtils.MoveTo(agent, inside.position, NPCActionUtils.SpeedFor(npc.gameObject, 1f), 0.2f);
            for (float t = 0f; t < 20f; t += 0.05f)
            {
                yield return 0.05f;
                float z = LocalZ(door, npc);
                if (crossAngle == null && Mathf.Sign(z) != Mathf.Sign(prevZ) && Flat(npc.transform.position - doorway) < 1.2f)
                    crossAngle = Mathf.Abs(door.Angle);
                prevZ = z;
                if (Flat(npc.transform.position - inside.position) < 0.6f) break;
            }
            if (Flat(npc.transform.position - inside.position) > 1.2f)
                T.Log($"   (chẩn đoán) {label}: agent on={agent.enabled} onMesh={agent.isOnNavMesh} stopped={agent.isStopped} hasPath={agent.hasPath} " +
                      $"status={agent.pathStatus} speed={agent.speed:0.00} vel={agent.velocity.magnitude:0.00} updPos={agent.updatePosition} " +
                      $"loco={(npc.TryGetComponent(out NPCLocomotion lc) ? $"{lc.enabled} {lc.CurrentSpeed:0.00}" : "-")} " +
                      (npc is NPC en ? $"surr={en.IsSurrendered} alerted={en.IsAlerted} dead={en.IsDead} stun={(en.TryGetComponent(out NPCStun st) && st.IsStunned)}" : ""));
            T.Check(pa.StopCount > stops, $"{label}: dừng trước cửa đóng ({pa.StopCount - stops} lần)");
            T.Check(crossAngle.HasValue, $"{label}: đi qua cửa");
            if (crossAngle.HasValue) T.Check(crossAngle.Value >= MinCrossAngle, $"{label}: bước qua khi cánh cửa đã mở ({crossAngle.Value:0}°, cần >= {MinCrossAngle}°)");
            T.Check(SquadController.IsOpen(door), $"{label}: tự mở cửa không khóa ({door.State}, {door.Angle:0}°)");
            T.Check(Flat(npc.transform.position - inside.position) < 1.2f, $"{label}: vào tới trong phòng ({Flat(npc.transform.position - inside.position):0.0} m)");

            // ---------- 2. Cửa khóa ----------
            Warp(agent, doorway + outward * 2.5f);
            yield return 0.5f;
            yield return CloseDoor(door);
            door.Lock();
            T.Check(door.State == DoorState.Locked, $"{label}: cửa khóa ({door.State})");
            yield return 0.3f;
            prevZ = LocalZ(door, npc);
            bool passed = false;
            NPCActionUtils.MoveTo(agent, inside.position, NPCActionUtils.SpeedFor(npc.gameObject, 1f), 0.2f);
            for (float t = 0f; t < 8f; t += 0.1f)
            {
                yield return 0.1f;
                float z = LocalZ(door, npc);
                if (Mathf.Sign(z) != Mathf.Sign(prevZ) && Flat(npc.transform.position - doorway) < 1.2f) passed = true;
                prevZ = z;
            }
            T.Check(!passed, $"{label}: cửa khóa, không đi xuyên qua");
            T.Check(door.State == DoorState.Locked && Mathf.Abs(door.Angle) < 0.5f, $"{label}: không tự mở được cửa khóa ({door.State}, {door.Angle:0}°)");
            NPCActionUtils.Stop(agent);
            door.Unlock();
            npc.gameObject.SetActive(false);
        }

        // ---------- 3. Lệnh Open Door, cửa khóa ----------
        List<Teammate> mates = T.ShowTeammates();
        SquadController squad = SquadController.GetOrCreate();
        if (!T.Check(mates.Count > 0, "có đồng đội")) yield break;
        yield return CloseDoor(door);
        door.Lock();
        // Người chơi đứng ngoài cửa, cách chỗ stack 5 m; đội đứng cạnh người chơi.
        Vector3 playerSpot = mid + outward * 5f;
        MovePlayerTo(playerSpot);
        for (int i = 0; i < mates.Count; i++) Warp(mates[i].GetComponent<NavMeshAgent>(), playerSpot + Vector3.Cross(Vector3.up, outward) * (i == 0 ? 1f : -1f));
        squad.Issue(SquadCommand.FallIn);
        yield return 1f;

        var said = new List<(Teammate who, string line, float distToPlayer)>();
        foreach (Teammate m in mates)
        {
            Teammate who = m;
            m.OnSay.AddListener(s =>
            {
                Transform head = Teammate.PlayerHead;
                said.Add((who, s, head != null ? Flat(who.transform.position - head.position) : -1f));
            });
        }
        bool lockedEvent = false;
        squad.OnDoorLocked.AddListener(d => lockedEvent |= d == door);
        Transform ph = Teammate.PlayerHead;
        if (!T.Check(squad.Issue(SquadCommand.OpenDoor, door, null, ph != null ? ph.position : playerSpot), $"Open Door cửa khóa: ra lệnh được ({squad.LastRejectReason})")) yield break;

        Vector3 handleSide = doorway + outward * 0.6f;
        float nearest = float.PositiveInfinity;
        Teammate prober = squad.Opener;
        T.Log($"   (thông tin) người thử cửa: {(prober != null ? prober.CallSign : "-")}");
        for (float t = 0f; t < 60f; t += 0.1f)
        {
            yield return 0.1f;
            if (prober != null) nearest = Mathf.Min(nearest, Flat(prober.transform.position - handleSide));
            if (said.Any(s => s.line.Contains("Door is locked")) && !squad.IsBusy) break;
        }
        T.Check(nearest < 1.2f, $"{(prober != null ? prober.CallSign : "?")} tới tận cửa thử tay nắm (gần nhất {nearest:0.00} m)");
        T.Check(door.State == DoorState.Locked && Mathf.Abs(door.Angle) < 0.5f, $"Đồng đội không mở được cửa khóa ({door.State})");
        T.Check(lockedEvent, "Squad báo OnDoorLocked");
        var report = said.FirstOrDefault(s => s.line.Contains("Door is locked"));
        T.Check(report.who != null && report.who == prober, $"Có báo \"Door is locked.\" (đã nói: {(said.Count > 0 ? string.Join(" | ", said.Select(s => s.line)) : "-")})");
        if (report.who != null)
            T.Check(report.distToPlayer >= 0f && report.distToPlayer <= 3.2f, $"{report.who.CallSign} báo khi đã về gần người chơi (cách {report.distToPlayer:0.0} m)");
        door.Unlock();
    }

    /// <summary>Đóng cửa (nếu đang mở) và chờ tối đa 4 s.</summary>
    private static float CloseDoor(DoorController door)
    {
        if (SquadController.IsOpen(door) && door.State != DoorState.Breached)
        {
            door.Release(door.Occupant);
            door.Request(DoorAction.Close, door, door.stackLeft.position);
            door.Release(door); // cửa vẫn tự đóng; không giữ Occupant (NPC sau sẽ bị Busy)
            return 2f; // autoSpeed 160°/s: 90° < 1 s
        }
        return 0f;
    }

    private static void MovePlayerTo(Vector3 pos)
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 delta = pos - cam.transform.position;
        delta.y = 0f;
        cam.transform.root.position += delta;
    }

    private static void Warp(NavMeshAgent agent, Vector3 pos)
    {
        if (agent == null || !NavMesh.SamplePosition(pos, out NavMeshHit hit, 2f, NavMesh.AllAreas)) return;
        if (agent.enabled) agent.Warp(hit.position);
        else agent.transform.position = hit.position;
    }

    private static float LocalZ(DoorController door, Component c) => door.transform.InverseTransformPoint(c.transform.position).z;
    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    private static Vector3 Flatten(Vector3 v) => new(v.x, 0f, v.z);
}
