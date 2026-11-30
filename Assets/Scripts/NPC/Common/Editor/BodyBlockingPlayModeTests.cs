using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: NPC không đẩy / đi xuyên người khác khi đường bị chặn (NPCLocomotion + NPCBodies).
/// A. Người chơi đứng giữa đường đồng đội đi tới: đồng đội đi vòng, không bao giờ lấn vào người chơi, người chơi không bị
///    xê dịch, vẫn tới đích.
/// B. Con tin đứng yên giữa đường: đồng đội đi vòng, không lấn vào con tin, tới đích.
/// C. Người chơi đứng chặn khung cửa (hết đường): đồng đội đứng chờ (idle), không đẩy, không lọt qua; người chơi tránh ra
///    thì đi tiếp tới đích.
/// Chạy: Tools/VR SWAT/Tests/NPC - Body Blocking, hoặc NPCPlayModeTests.Run("NPC.BodyBlocking").
/// </summary>
[InitializeOnLoad]
public static class BodyBlockingPlayModeTests
{
    private const string DoorName = "Door_Room_1";
    /// <summary>Hai thân không được gần hơn ngần này (m): bán kính NPC 0.3 + người chơi 0.25, chừa 0.05 sai số đo.</summary>
    private const float MinGapPlayer = 0.5f;
    private const float MinGapNpc = 0.55f;

    static BodyBlockingPlayModeTests() => T.Register("NPC.BodyBlocking", Test, 240f);

    [MenuItem("Tools/VR SWAT/Tests/NPC - Body Blocking")]
    private static void RunTest() => T.Run("NPC.BodyBlocking");

    private static IEnumerator<float> Test()
    {
        SquadController squad = SquadController.GetOrCreate();
        Teammate lead = Teammate.Active.FirstOrDefault(t => t.Slot == 0);
        Teammate other = Teammate.Active.FirstOrDefault(t => t != lead);
        Hostage hostage = T.FirstHostage();
        Transform cam = Teammate.PlayerHead;
        DoorController door = DoorController.All.FirstOrDefault(d => d != null && d.name == DoorName);
        if (!T.Check(lead != null && hostage != null && cam != null && door != null, "scene có đồng đội, con tin, người chơi, cửa Door_Room_1")) yield break;
        squad.Invulnerable = true;
        foreach (NPC n in NPC.Active.Where(n => n != null && n.Team == Team.Suspect).ToList()) n.gameObject.SetActive(false);
        if (other != null) other.gameObject.SetActive(false); // chỉ một người đi, người kia không chen vào
        Freeze(hostage);
        NPCLocomotion loco = lead.GetComponent<NPCLocomotion>();

        // Chỗ trống: đường thẳng 6 m không vướng tường, xa cửa.
        if (!T.Check(TryFindLane(lead.transform.position, 6f, out Vector3 start, out Vector3 end), "tìm được đoạn đường thẳng 6 m trống")) yield break;

        // ---------- A. Người chơi đứng giữa đường ----------
        Warp(lead, start);
        Warp(hostage, start + (start - end).normalized * 8f); // con tin ra xa
        Vector3 midA = (start + end) * 0.5f;
        PlacePlayer(cam, midA + Vector3.up * 1.5f, start - end);
        yield return 1f;
        Vector3 playerBefore = cam.root.position;
        T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, lead, end), "A: ra lệnh Move To qua chỗ người chơi đứng");
        float minA = float.MaxValue;
        bool detouredA = false;
        for (float t = 0f; t < 25f && squad.IsBusy; t += 0.05f)
        {
            yield return 0.05f;
            minA = Mathf.Min(minA, Flat(lead.transform.position - cam.position));
            detouredA |= loco.Blocking == NPCLocomotion.BlockState.Detouring;
        }
        T.Check(minA >= MinGapPlayer, $"A: không lấn vào người chơi (gần nhất {minA:0.00} m, ≥ {MinGapPlayer})");
        T.Check(Flat(cam.root.position - playerBefore) < 0.05f, $"A: người chơi không bị đẩy ({Flat(cam.root.position - playerBefore):0.000} m)");
        T.Check(Flat(lead.transform.position - end) < 1f, $"A: vẫn tới đích ({Flat(lead.transform.position - end):0.00} m){(detouredA ? ", có đi vòng" : "")}");

        // ---------- B. Con tin đứng yên giữa đường ----------
        PlacePlayer(cam, end + (end - start).normalized * 6f + Vector3.up * 1.5f, start - end); // người chơi ra xa
        Warp(lead, start);
        Warp(hostage, midA);
        yield return 1f;
        T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, lead, end), "B: ra lệnh Move To qua chỗ con tin đứng");
        float minB = float.MaxValue;
        for (float t = 0f; t < 25f && squad.IsBusy; t += 0.05f)
        {
            yield return 0.05f;
            minB = Mathf.Min(minB, Flat(lead.transform.position - hostage.transform.position));
        }
        T.Check(minB >= MinGapNpc, $"B: không lấn vào con tin (gần nhất {minB:0.00} m, ≥ {MinGapNpc})");
        T.Check(Flat(lead.transform.position - end) < 1f, $"B: vẫn tới đích ({Flat(lead.transform.position - end):0.00} m)");
        hostage.gameObject.SetActive(false); // C chỉ có người chơi chặn đường

        // ---------- C. Người chơi chặn khung cửa: hết đường -> đứng chờ, tránh ra thì đi tiếp ----------
        Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
        Vector3 room = (door.clearLeft.position + door.clearRight.position) * 0.5f;
        Vector3 into = Flatten(room - mid).normalized;
        if (!SquadController.IsOpen(door))
        {
            door.Request(DoorAction.Open, lead, mid);
            for (float t = 0f; t < 4f && !SquadController.IsOpen(door); t += 0.25f) yield return 0.25f;
            door.Release(lead);
        }
        Vector3 local = door.transform.InverseTransformPoint(mid);
        local.z = 0f;
        Vector3 doorway = door.transform.TransformPoint(local);
        if (!NavMesh.SamplePosition(room + into * 1.5f, out NavMeshHit inRoom, 1.5f, NavMesh.AllAreas)) { T.Fail("C: có điểm trong phòng"); yield break; }
        Warp(lead, mid - into * 2.5f);
        PlacePlayer(cam, doorway + Vector3.up * 1.5f, -into);
        yield return 1f;
        float side(Vector3 p) => Vector3.Dot(Flatten(p - doorway), into); // > 0: đã qua cửa vào phòng
        playerBefore = cam.root.position;
        T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, lead, inRoom.position), "C: ra lệnh Move To vào phòng qua khung cửa người chơi đang chặn");
        float minC = float.MaxValue;
        bool passed = false;
        float stillTime = 0f;
        var states = new HashSet<NPCLocomotion.BlockState>();
        for (float t = 0f; t < 8f; t += 0.05f)
        {
            yield return 0.05f;
            minC = Mathf.Min(minC, Flat(lead.transform.position - cam.position));
            passed |= side(lead.transform.position) > 0.3f;
            states.Add(loco.Blocking);
            // Đứng yên trước cửa (gần người chơi): hoặc agent tự tránh dừng lại, hoặc bị chặn -> NoRoute.
            if (loco.Velocity.magnitude < 0.1f && Flat(lead.transform.position - cam.position) < 2.5f) stillTime += 0.05f;
        }
        T.Check(minC >= MinGapPlayer, $"C: không lấn vào người chơi đứng ở cửa (gần nhất {minC:0.00} m)");
        T.Check(!passed, "C: không lọt qua cửa khi người chơi đang chặn");
        T.Check(Flat(cam.root.position - playerBefore) < 0.05f, $"C: người chơi không bị đẩy ({Flat(cam.root.position - playerBefore):0.000} m)");
        T.Check(stillTime >= 1f, $"C: hết đường thì đứng chờ trước cửa ({stillTime:0.0} s đứng yên; trạng thái gặp: {string.Join(", ", states)})");
        // Người chơi tránh ra rồi ra lệnh lại (lệnh cũ chờ tối đa 10 s rồi bỏ, đồng đội đứng idle): đi tiếp vào phòng.
        PlacePlayer(cam, mid - into * 1f + Vector3.Cross(Vector3.up, into) * 2.5f + Vector3.up * 1.5f, into);
        yield return 0.5f;
        squad.Issue(SquadCommand.MoveTo, null, null, null, lead, inRoom.position);
        for (float t = 0f; t < 25f && squad.IsBusy; t += 0.25f) yield return 0.25f;
        T.Check(Flat(lead.transform.position - inRoom.position) < 1f, $"C: người chơi tránh ra thì đi tiếp vào phòng ({Flat(lead.transform.position - inRoom.position):0.00} m)");

        if (other != null) other.gameObject.SetActive(true);
    }

    // ---------- Tiện ích ----------

    /// <summary>Đoạn thẳng dài length, trống 1.2 m mỗi bên (NavMesh.Raycast không vướng), gần from, xa cửa.</summary>
    private static bool TryFindLane(Vector3 from, float length, out Vector3 start, out Vector3 end)
    {
        start = end = from;
        for (float r = 0f; r <= 12f; r += 2f)
        for (int i = 0; i < 12; i++)
        {
            Vector3 c = from + Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward * r;
            if (!NavMesh.SamplePosition(c, out NavMeshHit s, 1f, NavMesh.AllAreas)) continue;
            for (int k = 0; k < 8; k++)
            {
                Vector3 dir = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
                Vector3 right = Vector3.Cross(Vector3.up, dir);
                Vector3 a = s.position, b = s.position + dir * length;
                if (NavMesh.Raycast(a, b, out _, NavMesh.AllAreas)) continue;
                if (NavMesh.Raycast(a + right * 1.2f, b + right * 1.2f, out _, NavMesh.AllAreas)) continue;
                if (NavMesh.Raycast(a - right * 1.2f, b - right * 1.2f, out _, NavMesh.AllAreas)) continue;
                if (!NavMesh.SamplePosition(b, out NavMeshHit e, 0.3f, NavMesh.AllAreas)) continue;
                if (DoorController.All.Any(d => d != null && (Flat(d.transform.position - a) < 3f || Flat(d.transform.position - e.position) < 3f))) continue;
                start = a;
                end = e.position;
                return true;
            }
        }
        return false;
    }

    private static void Warp(Component c, Vector3 pos)
    {
        if (!NavMesh.SamplePosition(pos, out NavMeshHit hit, 2f, NavMesh.AllAreas)) return;
        if (c.TryGetComponent(out NavMeshAgent a) && a.enabled) a.Warp(hit.position);
        else c.transform.position = hit.position;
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
        if (c.TryGetComponent(out NavMeshAgent a) && a.enabled && a.isOnNavMesh) a.ResetPath();
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    private static Vector3 Flatten(Vector3 v) => new(v.x, 0f, v.z);
}
