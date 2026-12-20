using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode:
/// MakeWay.NoPush: nghi phạm / con tin đã đầu hàng, đồng đội đi thẳng qua sát người họ -> không bị đẩy trượt.
/// MakeWay.FacePlayer: nghi phạm / con tin đầu hàng luôn quay mặt về người chơi (cả khi ở xa, người chơi đổi chỗ).
/// MakeWay.Yield: đồng đội đang giữ chỗ theo lệnh Move To; người chơi đi thẳng tới -> đồng đội bước sang bên, người chơi
///   qua rồi thì quay về chỗ cũ, lệnh không bị hủy.
/// </summary>
[InitializeOnLoad]
public static class MakeWayPlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";
    private const string HostagePrefab = "Assets/Prefabs/NPC/Hostage.prefab";

    static MakeWayPlayModeTests()
    {
        T.Register("MakeWay.NoPush", NoPush, 120f, true);
        T.Register("MakeWay.FacePlayer", FacePlayer, 90f, true);
        T.Register("MakeWay.Yield", Yield, 120f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/MakeWay - No Push")]
    private static void RunNoPush() => T.Run("MakeWay.NoPush");

    [MenuItem("Tools/VR SWAT/Tests/MakeWay - Face Player")]
    private static void RunFace() => T.Run("MakeWay.FacePlayer");

    [MenuItem("Tools/VR SWAT/Tests/MakeWay - Teammate Yield")]
    private static void RunYield() => T.Run("MakeWay.Yield");

    // ---------- Không bị đẩy ----------

    private static IEnumerator<float> NoPush()
    {
        List<Teammate> mates = T.ShowTeammates();
        if (!T.Check(mates.Count > 0, $"scene có đồng đội ({mates.Count})")) yield break;
        foreach (Teammate m in mates) m.gameObject.SetActive(false);
        if (!T.Check(TryFindOpenSpot(mates[0].transform.position, out Vector3 center), "có chỗ trống")) yield break;
        NPC enemy = Spawn(EnemyPrefab, center)?.GetComponent<NPC>();
        Hostage hostage = Spawn(HostagePrefab, center + Vector3.right * 3f)?.GetComponent<Hostage>();
        if (!T.Check(enemy != null && hostage != null, "sinh nghi phạm + con tin")) yield break;
        T.MovePlayerAway(center, 40f);
        yield return 1.5f;
        enemy.Surrender();
        hostage.Surrender();
        yield return 2.5f;
        foreach (Teammate m in mates) m.gameObject.SetActive(true);
        Teammate a = mates[0];
        a.Invulnerable = true;
        foreach (Teammate m in mates.Skip(1)) m.gameObject.SetActive(false);
        SquadController squad = SquadController.GetOrCreate();

        foreach (Component who in new Component[] { enemy, hostage })
        {
            Vector3 p = who.transform.position;
            Vector3 start0 = p - Vector3.forward * 3f, end0 = p + Vector3.forward * 3f;
            if (!NavMesh.SamplePosition(start0, out NavMeshHit s, 0.6f, NavMesh.AllAreas) || !NavMesh.SamplePosition(end0, out NavMeshHit e, 0.6f, NavMesh.AllAreas))
            {
                start0 = p - Vector3.right * 3f; end0 = p + Vector3.right * 3f;
                if (!NavMesh.SamplePosition(start0, out s, 0.6f, NavMesh.AllAreas) || !NavMesh.SamplePosition(end0, out e, 0.6f, NavMesh.AllAreas))
                { T.Fail($"{who.name}: không có đường đi xuyên qua"); continue; }
            }
            Warp(a, s.position);
            yield return 0.5f;
            Vector3 before = who.transform.position;
            float minDist = float.MaxValue;
            T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, a, e.position), $"{who.name}: ra lệnh đồng đội đi xuyên qua chỗ đứng");
            for (float t = 0f; t < 10f; t += 0.1f)
            {
                yield return 0.1f;
                minDist = Mathf.Min(minDist, Flat(a.transform.position - who.transform.position));
            }
            float moved = Flat(who.transform.position - before);
            T.Log($"   (thông tin) {who.name}: đồng đội đi sát nhất {minDist:0.00} m");
            T.Check(minDist < 1.2f, $"{who.name}: đồng đội đi sát ({minDist:0.00} m)");
            T.Check(moved < 0.03f, $"{who.name}: không bị đẩy trượt (dời {moved:0.000} m)");
        }
    }

    // ---------- Quay mặt về người chơi ----------

    private static IEnumerator<float> FacePlayer()
    {
        T.ShowTeammates().ForEach(m => m.gameObject.SetActive(false));
        Vector3 anchor = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
        if (!T.Check(TryFindOpenSpot(anchor, out Vector3 center), "có chỗ trống")) yield break;
        NPC enemy = Spawn(EnemyPrefab, center)?.GetComponent<NPC>();
        Hostage hostage = Spawn(HostagePrefab, center + Vector3.right * 2.5f)?.GetComponent<Hostage>();
        if (!T.Check(enemy != null && hostage != null, "sinh nghi phạm + con tin")) yield break;
        yield return 1.5f;
        enemy.Surrender();
        hostage.Surrender();
        yield return 2f;

        Vector3 mid = (enemy.transform.position + hostage.transform.position) * 0.5f;
        foreach (float yaw in new[] { 0f, 120f, 240f })
        {
            Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            PlacePlayer(mid + dir * 6f);
            yield return 4f;
            Vector3 head = Camera.main.transform.position;
            foreach (Component who in new Component[] { enemy, hostage })
            {
                float ang = Vector3.Angle(Flat3(who.transform.forward), Flat3(head - who.transform.position));
                T.Check(ang < 25f, $"người chơi ở hướng {yaw:0}° (cách ~6 m): {who.name} quay mặt về người chơi (lệch {ang:0}°)");
            }
        }
    }

    // ---------- Đồng đội tránh đường ----------

    private static IEnumerator<float> Yield()
    {
        List<Teammate> mates = T.ShowTeammates();
        if (!T.Check(mates.Count > 0, "scene có đồng đội")) yield break;
        foreach (NPC n in NPC.Active.Where(n => n != null && n.GetComponent<Teammate>() == null).ToList()) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        Teammate a = mates[0];
        foreach (Teammate m in mates.Skip(1)) m.gameObject.SetActive(false);
        a.Invulnerable = true;
        T.MovePlayerAway(a.transform.position, 30f);
        if (!T.Check(TryFindOpenSpot(a.transform.position, out Vector3 spot), "có chỗ trống")) yield break;
        SquadController squad = SquadController.GetOrCreate();
        T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, a, spot), "ra lệnh Move To");
        for (float t = 0f; t < 25f && (Flat(a.transform.position - spot) > 0.4f || squad.IsBusy); t += 0.2f) yield return 0.2f;
        T.Check(!squad.IsBusy, "lệnh Move To đầu đã xong (đội rảnh: được tránh)");
        yield return 2f;
        var makeWay = a.GetComponent<TeammateMakeWay>();
        if (!T.Check(makeWay != null, "đồng đội có TeammateMakeWay")) yield break;
        { var mso = new SerializedObject(makeWay); mso.FindProperty("_log").boolValue = true; mso.ApplyModifiedProperties(); }
        Vector3 hold = a.transform.position;
        int orderId = a.OrderId;
        int yields0 = makeWay.YieldCount;

        // Người chơi đi thẳng qua chỗ đồng đội đứng (1.4 m/s), từ 5 m trước tới 5 m sau.
        Vector3 dir = Flat3(a.transform.forward).normalized;
        if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward;
        Vector3 from = hold - dir * 5f, to = hold + dir * 5f;
        PlacePlayer(from);
        yield return 0.5f;
        float minDist = float.MaxValue;
        const float speed = 1.4f;
        float nextDiag = 0f;
        float last = Time.time;
        float travelled = 0f, total = Vector3.Distance(from, to);
        while (travelled < total)
        {
            yield return 0f;
            float dt = Time.time - last;
            last = Time.time;
            travelled = Mathf.Min(total, travelled + speed * dt);
            PlacePlayer(Vector3.Lerp(from, to, travelled / total));
            Vector3 head = Camera.main.transform.position;
            minDist = Mathf.Min(minDist, Flat(a.transform.position - head));
            if (Time.time >= nextDiag) { nextDiag = Time.time + 0.3f; var lc = a.GetComponent<NPCLocomotion>(); T.Log($"   (đi qua t={Time.time:0.00}) cách {Flat(a.transform.position - head):0.00} m, né={makeWay.IsYielding}, tốc độ {lc.CurrentSpeed:0.00}, quay={lc.IsTurning}, mặt lệch {Vector3.Angle(Flat3(a.transform.forward), Flat3((lc.YieldPoint ?? a.transform.position) - a.transform.position)):0}°"); }
        }
        T.Check(makeWay.YieldCount > yields0, $"đồng đội bước tránh (số lần tránh {makeWay.YieldCount - yields0})");
        T.Check(minDist > 0.6f, $"người chơi đi qua không vướng đồng đội (gần nhất {minDist:0.00} m)");

        // Người chơi đã qua: quay về chỗ cũ, lệnh vẫn giữ.
        float back = -1f;
        var loco = a.GetComponent<NPCLocomotion>();
        var agentA = a.GetComponent<NavMeshAgent>();
        var animA = a.GetComponent<Animator>();
        for (float t = 0f; t < 10f; t += 0.2f)
        {
            yield return 0.2f;
            if (Mathf.Abs(t % 1f) < 0.1f)
                T.Log($"   (chẩn đoán t={t:0.0}) yielding={makeWay.IsYielding} returning={makeWay.IsReturning} yieldPt={loco.YieldPoint} pos={a.transform.position} hold={hold} " +
                      $"hasPath={agentA.hasPath} speed={loco.CurrentSpeed:0.00} block={loco.Blocking} moving={animA.GetCurrentAnimatorStateInfo(0).shortNameHash == Animator.StringToHash("Locomotion")} order={a.Order}");
            if (!makeWay.IsYielding && Flat(a.transform.position - hold) < 0.35f) { back = t; break; }
        }
        T.Check(back >= 0f, $"người chơi qua rồi: đồng đội về chỗ cũ ({(back >= 0f ? $"sau {back:0.0} s" : $"còn cách {Flat(a.transform.position - hold):0.00} m")})");
        T.Check(a.OrderId == orderId, "lệnh không bị hủy / đổi");

        // Đang làm lệnh Move To mà người chơi đi ngược chiều chặn đầu: KHÔNG tránh (làm xong lệnh mới tránh), vẫn tới đích.
        if (TryFindPoint(hold, 7f, out Vector3 target))
        {
            T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, a, target), "ra lệnh Move To thứ hai (7 m)");
            yield return 1.5f;
            Vector3 heading = Flat3(target - a.transform.position).normalized;
            Vector3 pStart = a.transform.position + heading * 4f;
            PlacePlayer(pStart);
            int y1 = makeWay.YieldCount;
            bool yieldedWhileBusy = false;
            last = Time.time;
            float stopAt = Time.time + 2.5f;
            while (Time.time < stopAt)
            {
                yield return 0f;
                float dt = Time.time - last;
                last = Time.time;
                PlacePlayer(Camera.main.transform.position - heading * (speed * dt), keepHeight: true);
                yieldedWhileBusy |= squad.IsBusy && makeWay.IsYielding;
            }
            T.Check(!yieldedWhileBusy && makeWay.YieldCount == y1, $"đang làm lệnh Move To ({squad.CurrentCommand}): không tránh người chơi");
            PlacePlayer(target + Vector3.right * 20f); // người chơi đi chỗ khác
            float arrived = -1f;
            for (float t = 0f; t < 15f; t += 0.2f)
            {
                yield return 0.2f;
                if (Flat(a.transform.position - target) < 0.5f && !squad.IsBusy) { arrived = t; break; }
            }
            T.Check(arrived >= 0f, $"làm xong lệnh Move To ({(arrived >= 0f ? $"{arrived:0.0} s" : $"còn {Flat(a.transform.position - target):0.00} m, busy {squad.IsBusy}")})");
        }

        // Follow Me: đồng đội đi theo sau người chơi; người chơi quay lại đi thẳng vào đồng đội -> đồng đội tránh.
        T.Check(squad.Issue(SquadCommand.FallIn, null, null, null, a), "ra lệnh Follow Me");
        Vector3 walkDir = Flat3(Camera.main.transform.forward).normalized;
        if (walkDir.sqrMagnitude < 0.01f) walkDir = Vector3.forward;
        PlacePlayer(a.transform.position + walkDir * 3f);
        yield return 4f; // đồng đội vào đội hình sau lưng
        Vector3 toMate = Flat3(a.transform.position - Camera.main.transform.position);
        if (toMate.magnitude > 0.5f)
        {
            Vector3 d = toMate.normalized;
            int y2 = makeWay.YieldCount;
            float nearF = float.MaxValue;
            last = Time.time;
            float end2 = Time.time + Mathf.Min(6f, (toMate.magnitude + 3f) / speed);
            while (Time.time < end2)
            {
                yield return 0f;
                float dt = Time.time - last;
                last = Time.time;
                PlacePlayer(Camera.main.transform.position + d * (speed * dt), keepHeight: true);
                nearF = Mathf.Min(nearF, Flat(a.transform.position - Camera.main.transform.position));
            }
            T.Check(makeWay.YieldCount > y2, $"Follow Me ({squad.CurrentCommand}, busy {squad.IsBusy}): đồng đội tránh người chơi");
            T.Check(nearF > 0.55f, $"Follow Me: người chơi đi qua không vướng (gần nhất {nearF:0.00} m)");
        }
        else T.Log("   (bỏ qua Follow Me: đồng đội đứng ngay chỗ người chơi)");
        squad.Cancel();
        a.GiveOrder(TeammateOrder.HoldAim, a.transform.position, a.transform.position + a.transform.forward * 3f + Vector3.up * 1.3f); // đứng giữ chỗ
        PlacePlayer(a.transform.position + Vector3.right * 15f);
        yield return 2f;

        // Đang né (người chơi đứng sát) mà người chơi ra lệnh mới: bỏ lệnh cũ, làm lệnh mới (không quay về chỗ cũ).
        yield return 1f;
        Vector3 old = a.transform.position;
        PlacePlayer(old + Flat3(a.transform.forward).normalized * 0.6f);
        float wait = 0f;
        while (!makeWay.IsYielding && wait < 3f) { yield return 0.1f; wait += 0.1f; }
        T.Check(makeWay.IsYielding, "người chơi đứng sát: đồng đội né ra");
        yield return 0.5f;
        if (TryFindPoint(old, 6f, out Vector3 target2))
        {
            int before = a.OrderId;
            T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, a, target2), "đang né: người chơi ra lệnh Move To mới");
            yield return 0.3f;
            T.Check(a.OrderId != before && !makeWay.IsReturning, "chuyển sang lệnh mới ngay (không quay về chỗ cũ)");
            float got = -1f;
            for (float t = 0f; t < 15f; t += 0.2f)
            {
                yield return 0.2f;
                if (Flat(a.transform.position - target2) < 0.5f) { got = t; break; }
            }
            T.Check(got >= 0f, $"tới đích lệnh mới ({(got >= 0f ? $"{got:0.0} s" : $"còn {Flat(a.transform.position - target2):0.00} m")})");
            yield return 2f;
            T.Check(Flat(a.transform.position - target2) < 0.5f, "đứng lại ở đích lệnh mới, không quay về chỗ né cũ");
        }
    }

    // ---------- Tiện ích ----------

    /// <summary>Đặt người chơi (camera chính, dời cả rig) đứng tại feet (cao 1.6 m).</summary>
    private static void PlacePlayer(Vector3 feet, bool keepHeight = false)
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 want = keepHeight ? new Vector3(feet.x, cam.transform.position.y, feet.z) : feet + Vector3.up * 1.6f;
        cam.transform.root.position += want - cam.transform.position;
    }

    private static GameObject Spawn(string path, Vector3 near)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null || !NavMesh.SamplePosition(near, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)) return null;
        GameObject go = Object.Instantiate(prefab, hit.position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        go.name = "NPCTest_" + prefab.name;
        return go;
    }

    /// <summary>Điểm NavMesh quanh near (trong 25 m) mà 12 hướng đều thông 6 m.</summary>
    private static bool TryFindOpenSpot(Vector3 near, out Vector3 point)
    {
        int best = -1;
        point = default;
        if (NavMesh.SamplePosition(near, out NavMeshHit h0, 3f, NavMesh.AllAreas)) near = h0.position;
        for (int i = 0; i < 400; i++)
        {
            Vector2 r = Random.insideUnitCircle * 25f;
            if (!NavMesh.SamplePosition(near + new Vector3(r.x, 0f, r.y), out NavMeshHit hit, 1f, NavMesh.AllAreas)) continue;
            if (Mathf.Abs(hit.position.y - near.y) > 1f) continue;
            if (NPC.Active.Any(n => n != null && Vector3.Distance(n.transform.position, hit.position) < 6f)) continue;
            int open = 0;
            for (int k = 0; k < 12; k++)
                if (!NavMesh.Raycast(hit.position, hit.position + Quaternion.Euler(0f, k * 30f, 0f) * Vector3.forward * 6f, out _, NavMesh.AllAreas)) open++;
            if (open > best) { best = open; point = hit.position; }
            if (open == 12) break;
        }
        return best >= 10;
    }

    private static bool TryFindPoint(Vector3 from, float dist, out Vector3 point)
    {
        for (int k = 0; k < 12; k++)
        {
            Vector3 c = from + Quaternion.Euler(0f, k * 30f, 0f) * Vector3.forward * dist;
            if (NavMesh.SamplePosition(c, out NavMeshHit hit, 0.5f, NavMesh.AllAreas) && !NavMesh.Raycast(from, hit.position, out _, NavMesh.AllAreas))
            {
                point = hit.position;
                return true;
            }
        }
        point = default;
        return false;
    }

    private static void Warp(Component c, Vector3 pos)
    {
        NavMeshAgent agent = c.GetComponent<NavMeshAgent>();
        if (agent != null && agent.enabled) agent.Warp(pos);
        else c.transform.position = pos;
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    private static Vector3 Flat3(Vector3 v) => new(v.x, 0f, v.z);
}
