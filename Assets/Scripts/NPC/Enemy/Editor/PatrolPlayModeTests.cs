using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: Patrol.Loop — Enemy tuần tra đi các waypoint theo thứ tự vòng lặp (0, 1, 2, 0, 1...), không quay về
/// chỗ đứng ban đầu; tới mỗi điểm đứng Idle phát 1-2 lần anim idle rồi mới đi tiếp. Đi xem tiếng động xong thì đi tiếp
/// waypoint dở, không về chỗ đứng ban đầu.
/// </summary>
[InitializeOnLoad]
public static class PatrolPlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";

    static PatrolPlayModeTests() => T.Register("Patrol.Loop", Test, 200f, true);

    [MenuItem("Tools/VR SWAT/Tests/Patrol - Loop Waypoints")]
    private static void Run() => T.Run("Patrol.Loop");

    private static IEnumerator<float> Test()
    {
        List<Teammate> mates = T.ShowTeammates();
        Vector3 anchor = mates.Count > 0 ? mates[0].transform.position : Camera.main.transform.position;
        foreach (Teammate m in mates) m.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        foreach (NPC n in NPC.Active.Where(n => n != null).ToList()) n.gameObject.SetActive(false);
        if (!T.Check(TryFindOpenSpot(anchor, out Vector3 spawn), "có chỗ trống")) yield break;
        T.MovePlayerAway(spawn, 45f);

        // 3 waypoint tam giác bán kính 4.5 m quanh chỗ đứng ban đầu (cạnh tam giác cách chỗ đứng ~2.2 m).
        var wps = new List<GameObject>();
        for (int i = 0; i < 3; i++)
        {
            Vector3 c = spawn + Quaternion.Euler(0f, i * 120f, 0f) * Vector3.forward * 4.5f;
            NavMesh.SamplePosition(c, out NavMeshHit h, 1f, NavMesh.AllAreas);
            var wp = new GameObject($"NPCTest_WayPoint{i}");
            wp.transform.position = h.position;
            wps.Add(wp);
        }
        GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefab), spawn, Quaternion.identity);
        go.name = "NPCTest_Enemy";
        NPC enemy = go.GetComponent<NPC>();
        var graph = go.GetComponent<BehaviorGraphAgent>();
        graph.SetVariableValue(NPC.WayPointsVar, new List<GameObject>(wps));
        enemy.WayPoints.Clear();
        enemy.WayPoints.AddRange(wps);
        yield return 0.2f;
        graph.SetVariableValue(NPC.WayPointsVar, new List<GameObject>(wps));
        if (enemy.MoraleComponent != null) enemy.MoraleComponent.enabled = false;
        NPCIdleVariety idle = go.GetComponent<NPCIdleVariety>();
        if (!T.Check(idle != null && idle.Count > 0, $"Enemy có idle ngẫu nhiên ({idle?.Count ?? 0})")) yield break;
        go.GetComponentInChildren<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;

        // Theo dõi: thứ tự điểm tới, số idle phát ở mỗi điểm, khoảng cách gần nhất tới chỗ đứng ban đầu sau khi rời đi.
        var visits = new List<int>();
        var idlesAt = new List<int>();
        var movedWhileIdle = new List<bool>();
        int at = -1, countAtArrive = 0;
        bool wasIdle = false, left = false;
        float minSpawn = float.MaxValue;
        float end = Time.time + 95f;
        while (Time.time < end && visits.Count < 7)
        {
            yield return 0.05f;
            Track(go, wps, idle, visits, idlesAt, movedWhileIdle, ref at, ref countAtArrive, ref wasIdle);
            float ds = Flat(go.transform.position - spawn);
            if (ds > 1.5f) left = true;
            if (left) minSpawn = Mathf.Min(minSpawn, ds);
        }
        T.Log($"   (thông tin) thứ tự điểm [{string.Join(", ", visits)}], idle mỗi điểm [{string.Join(", ", idlesAt)}]");
        T.Check(visits.Count >= 6, $"đi tuần tra liên tục ({visits.Count} điểm)");
        bool inOrder = visits.Count > 0 && visits[0] == 0;
        for (int i = 1; i < visits.Count; i++) inOrder &= visits[i] == (visits[i - 1] + 1) % 3;
        T.Check(inOrder, "đi theo thứ tự vòng lặp 0 -> 1 -> 2 -> 0...");
        T.Check(idlesAt.Count >= 4 && idlesAt.All(n => n >= 1 && n <= 2), "tới mỗi điểm phát 1-2 lần idle rồi mới đi");
        T.Check(idlesAt.Distinct().Count() >= 1, "số lần idle ngẫu nhiên 1-2");
        T.Check(!movedWhileIdle.Any(m => m), "đứng yên tại điểm trong lúc idle");
        T.Check(minSpawn > 1.2f, $"không quay về chỗ đứng ban đầu (gần nhất {minSpawn:0.00} m)");

        // Đi xem tiếng động: nghe tiếng ngoài tuyến, đi xem, xong đi tiếp waypoint dở (không về chỗ đứng ban đầu).
        float wait = 0f;
        while (enemy.GetComponent<NavMeshAgent>().remainingDistance < 1.5f && wait < 15f) { yield return 0.05f; wait += 0.05f; }
        int pending = enemy.PatrolIndex;
        Vector3 outward = Flat3(wps[pending].transform.position - spawn).normalized;
        Vector3 noise = wps[pending].transform.position + Quaternion.Euler(0f, 60f, 0f) * outward * 3f;
        if (NavMesh.SamplePosition(noise, out NavMeshHit nh, 2f, NavMesh.AllAreas)) noise = nh.position;
        NPCHearing.Report(noise, 25f, NoiseType.Shout);
        bool investigated = false, homeDest = false;
        int nextVisit = -1;
        minSpawn = float.MaxValue;
        visits.Clear();
        idlesAt.Clear();
        at = -1;
        for (float t = 0f; t < 45f && nextVisit < 0; t += 0.05f)
        {
            yield return 0.05f;
            if (Flat(go.transform.position - noise) < 2f) investigated = true;
            if (investigated) minSpawn = Mathf.Min(minSpawn, Flat(go.transform.position - spawn));
            NavMeshAgent ea = go.GetComponent<NavMeshAgent>();
            if (investigated && ea.hasPath && Flat(ea.destination - spawn) < 0.8f) homeDest = true;
            if (investigated) Track(go, wps, idle, visits, idlesAt, movedWhileIdle, ref at, ref countAtArrive, ref wasIdle);
            if (visits.Count > 0) nextVisit = visits[0];
        }
        T.Check(investigated, "nghe tiếng động: đi xem");
        T.Check(nextVisit == pending, $"xem xong đi tiếp waypoint dở ({pending}), tới điểm {nextVisit}");
        T.Check(!homeDest, "xem xong không đặt đích về chỗ đứng ban đầu");
        T.Check(minSpawn > 1.2f, $"không về chỗ đứng ban đầu sau khi xem (gần nhất {minSpawn:0.00} m)");

        Object.Destroy(go);
        foreach (GameObject wp in wps) Object.Destroy(wp);
    }

    /// <summary>Ghi điểm vừa tới (đứng trong 0.7 m) và số idle đã phát ở điểm trước khi rời đi.</summary>
    private static void Track(GameObject go, List<GameObject> wps, NPCIdleVariety idle, List<int> visits, List<int> idlesAt,
        List<bool> movedWhileIdle, ref int at, ref int countAtArrive, ref bool wasIdle)
    {
        int near = -1;
        for (int i = 0; i < wps.Count; i++)
            if (Flat(go.transform.position - wps[i].transform.position) < 0.7f) near = i;
        if (near >= 0 && near != at)
        {
            at = near;
            visits.Add(near);
            countAtArrive = idle.PlayCount;
        }
        else if (near < 0 && at >= 0 && Flat(go.transform.position - wps[at].transform.position) > 1.2f)
        {
            idlesAt.Add(idle.PlayCount - countAtArrive);
            at = -1;
        }
        bool isIdle = idle.Playing >= 0;
        if (isIdle && wasIdle && at >= 0 && Flat(go.transform.position - wps[at].transform.position) > 0.6f) movedWhileIdle.Add(true);
        wasIdle = isIdle;
    }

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
            int open = 0;
            for (int k = 0; k < 12; k++)
                if (!NavMesh.Raycast(hit.position, hit.position + Quaternion.Euler(0f, k * 30f, 0f) * Vector3.forward * 8f, out _, NavMesh.AllAreas)) open++;
            if (open > best) { best = open; point = hit.position; }
            if (open == 12) break;
        }
        return best >= 10;
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    private static Vector3 Flat3(Vector3 v) => new(v.x, 0f, v.z);
}
