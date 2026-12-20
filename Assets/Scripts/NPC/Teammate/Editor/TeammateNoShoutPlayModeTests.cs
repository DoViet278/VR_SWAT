using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: đồng đội KHÔNG hô đầu hàng (chỉ người chơi hô).
/// - Đặt Alpha đối diện một nghi phạm đứng yên (tắt graph): Alpha chĩa súng nhưng không nói câu hô
///   hàng nào ("Police!...").
/// - Con tin chưa đầu hàng: lệnh Cuff Them không chọn được (đồng đội không tự hô cho con tin giơ tay).
/// Chạy: Tools/VR SWAT/Tests/Teammate - No Shout, hoặc ghi "Teammate.NoShout" vào Library/NPCTestRequest.txt.
/// </summary>
[InitializeOnLoad]
public static class TeammateNoShoutPlayModeTests
{
    static TeammateNoShoutPlayModeTests() => T.Register("Teammate.NoShout", NoShoutTest, 90f);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - No Shout")]
    private static void RunTest() => T.Run("Teammate.NoShout");

    private static IEnumerator<float> NoShoutTest()
    {
        yield return 1f;
        SquadController squad = SquadController.GetOrCreate();
        Teammate alpha = Teammate.Active.FirstOrDefault(t => t != null && !t.IsDead);
        if (!T.Check(alpha != null, "scene có đồng đội")) yield break;
        NPC enemy = NPC.Active.FirstOrDefault(n => n != null && n.Team == Team.Suspect && !n.IsDead && !n.IsSurrendered && !n.TryGetComponent(out Teammate _));
        Hostage hostage = Hostage.Active.FirstOrDefault(h => h != null && !h.IsDead && !h.IsSurrendered && !h.IsRestrained);
        if (!T.Check(enemy != null, "scene có nghi phạm")) yield break;

        // Chỉ giữ Alpha + 1 nghi phạm (+ 1 con tin ở xa) để không ai khác làm nhiễu.
        foreach (Teammate t in Teammate.Active.ToList()) if (t != alpha) t.gameObject.SetActive(false);
        foreach (NPC n in NPC.Active.ToList()) if (n != null && n != enemy && !n.TryGetComponent(out Teammate _)) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.ToList()) if (h != null && h != hostage) h.gameObject.SetActive(false);

        // Nghi phạm đứng yên tại chỗ của nó; Alpha đứng trong cùng phòng, hướng có đường thông xa nhất (2.5-4 m).
        Vector3 spot = enemy.transform.position;
        Freeze(enemy);
        Vector3 best = spot;
        float bestDist = 0f;
        for (int k = 0; k < 16; k++)
        {
            Vector3 d = Quaternion.Euler(0f, k * 22.5f, 0f) * Vector3.forward;
            float dist = NavMesh.Raycast(spot, spot + d * 4f, out NavMeshHit wall, NavMesh.AllAreas) ? wall.distance : 4f;
            if (dist > bestDist) { bestDist = dist; best = spot + d * Mathf.Max(0f, dist - 0.3f); }
        }
        if (!T.Check(bestDist >= 1.5f, $"có chỗ đứng đối diện nghi phạm ({bestDist:0.0} m)")) yield break;
        Warp(alpha, best);
        alpha.LookAt(NPCConditionUtils.CenterOf(enemy.gameObject));
        T.MovePlayerAway(spot, 30f);
        squad.Issue(SquadCommand.Cover, null, null, null, null, spot + Vector3.up * 1.3f);

        var said = new List<string>();
        alpha.OnSay.AddListener(s => said.Add(s));
        bool engaged = false;
        for (float t = 0f; t < 8f; t += 0.1f)
        {
            yield return 0.1f;
            engaged |= alpha.HasEnemyTarget;
        }
        T.Log($"   Alpha nói: {(said.Count == 0 ? "(không câu nào)" : string.Join(" | ", said))}");
        T.Check(engaged, "Alpha thấy và chĩa súng vào nghi phạm (giao chiến)");
        T.Check(!said.Any(s => s.Contains("Police") || s.Contains("Drop your weapon") || s.Contains("Get down")),
            "Alpha không hô đầu hàng (chỉ người chơi hô)");
        T.Log($"   (thông tin) nghi phạm {(enemy.IsDead ? "đã bị bắn (cầm súng = đe dọa)" : "còn sống")}");

        if (hostage == null) T.Log("   (bỏ qua Cuff Them: không có con tin)");
        else
        {
            Vector3 hp = hostage.transform.position;
            T.Check(squad.FindRestrainTarget(hp, 3f) != hostage.gameObject,
                "con tin chưa đầu hàng: Cuff Them không chọn (đồng đội không tự hô cho con tin giơ tay)");
            hostage.Surrender();
            yield return 0.5f;
            T.Check(!hostage.IsSurrendered || squad.FindRestrainTarget(hostage.transform.position, 3f) == hostage.gameObject,
                "con tin đã đầu hàng (người chơi hô): Cuff Them chọn được");
        }
    }

    private static void Warp(Component c, Vector3 pos)
    {
        if (!NavMesh.SamplePosition(pos, out NavMeshHit hit, 2f, NavMesh.AllAreas)) return;
        if (c.TryGetComponent(out NavMeshAgent a) && a.enabled) a.Warp(hit.position);
        else c.transform.position = hit.position;
    }

    private static void Freeze(Component c)
    {
        if (c.TryGetComponent(out BehaviorGraphAgent g)) { g.End(); g.enabled = false; }
        if (c.TryGetComponent(out NavMeshAgent a) && a.enabled && a.isOnNavMesh) { a.ResetPath(); a.isStopped = true; }
        foreach (NPCWeaponHolder w in c.GetComponentsInChildren<NPCWeaponHolder>()) { w.StopAiming(); w.enabled = false; }
    }
}
