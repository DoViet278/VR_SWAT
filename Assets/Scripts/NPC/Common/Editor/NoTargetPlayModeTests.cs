using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: hết mục tiêu thì quay về việc thường.
/// NoTarget.EnemyPatrol: Enemy đang tuần tra thấy đồng đội -> giao chiến; đồng đội chết (người chơi ở xa, không thấy)
///   -> Enemy hết giao chiến ngay, không nhắm xác, đứng dậy khỏi chỗ nấp và đi tuần tra tiếp. Có SwatPlayerHealth thì thử
///   thêm: Enemy thấy người chơi, người chơi chết -> về tuần tra.
/// NoTarget.TeammateResume: đồng đội đang đi theo lệnh Move To gặp nghi phạm -> giao chiến; nghi phạm chết / đi khuất
///   -> đồng đội làm tiếp lệnh Move To tới đích (lệnh không bị bỏ, đội báo xong).
/// </summary>
[InitializeOnLoad]
public static class NoTargetPlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";

    static NoTargetPlayModeTests()
    {
        T.Register("NoTarget.EnemyPatrol", EnemyPatrol, 150f, true);
        T.Register("NoTarget.TeammateResume", TeammateResume, 150f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/No Target - Enemy Patrol")]
    private static void RunEnemy() => T.Run("NoTarget.EnemyPatrol");

    [MenuItem("Tools/VR SWAT/Tests/No Target - Teammate Resume")]
    private static void RunMate() => T.Run("NoTarget.TeammateResume");

    // ---------- Enemy ----------

    private static IEnumerator<float> EnemyPatrol()
    {
        List<Teammate> mates = T.ShowTeammates();
        if (!T.Check(mates.Count > 0, "scene có đồng đội")) yield break;
        foreach (Teammate m in mates) m.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        if (!T.Check(TryFindOpenSpot(mates[0].transform.position, out Vector3 center), "có chỗ trống")) yield break;
        T.MovePlayerAway(center, 45f);

        // 2 waypoint cách nhau 6 m.
        var wps = new List<GameObject>();
        foreach (Vector3 off in new[] { Vector3.right * 3f, Vector3.left * 3f })
        {
            NavMesh.SamplePosition(center + off, out NavMeshHit h, 1f, NavMesh.AllAreas);
            var wp = new GameObject("NPCTest_WayPoint");
            wp.transform.position = h.position;
            wps.Add(wp);
        }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefab);
        GameObject go = Object.Instantiate(prefab, wps[0].transform.position, Quaternion.identity);
        go.name = "NPCTest_Enemy";
        NPC enemy = go.GetComponent<NPC>();
        var graph = go.GetComponent<BehaviorGraphAgent>();
        graph.SetVariableValue(NPC.WayPointsVar, new List<GameObject>(wps));
        enemy.WayPoints.Clear();
        enemy.WayPoints.AddRange(wps);
        yield return 0.2f;
        graph.SetVariableValue(NPC.WayPointsVar, new List<GameObject>(wps));
        if (NPCMorale.Of(enemy) != null) NPCMorale.Of(enemy).enabled = false; // không đầu hàng
        enemy.SetMaxHealth(100000f);
        yield return 1f;

        float travelled = 0f;
        Vector3 prev = go.transform.position;
        for (float t = 0f; t < 8f; t += 0.2f) { yield return 0.2f; travelled += Flat(go.transform.position - prev); prev = go.transform.position; }
        T.Check(travelled > 2f, $"lúc đầu: Enemy đi tuần tra ({travelled:0.0} m trong 8 s)");

        // Đồng đội A đứng trước mặt Enemy, trong tầm nhìn.
        Teammate a = mates[0];
        a.gameObject.SetActive(true);
        a.Invulnerable = true;
        if (a.TryGetComponent(out BehaviorGraphAgent ag)) ag.enabled = false; // đứng yên làm bia
        Vector3 spot = go.transform.position + go.transform.forward * 6f;
        if (NavMesh.SamplePosition(spot, out NavMeshHit sh, 1.5f, NavMesh.AllAreas)) spot = sh.position;
        Warp(a, spot);
        float alertAt = -1f;
        for (float t = 0f; t < 6f; t += 0.1f)
        {
            yield return 0.1f;
            // A bắn Enemy (sát thương nhỏ): Enemy biết A tấn công mình, quay lại giao chiến.
            if (Mathf.Abs(t % 1f) < 0.05f) enemy.ApplyDamage(DamageInfo.Bullet(1f, NPCConditionUtils.EyeOf(a.gameObject), a.gameObject));
            if (enemy.IsAlerted && enemy.Target == a.gameObject) { alertAt = t; break; }
        }
        if (!T.Check(alertAt >= 0f, $"Enemy thấy đồng đội -> giao chiến ({(alertAt >= 0f ? $"{alertAt:0.0} s" : $"Target {(enemy.Target != null ? enemy.Target.name : "null")}, alerted {enemy.IsAlerted}")})")) yield break;
        yield return 2f;

        // Đồng đội chết hết.
        a.Invulnerable = false;
        a.Npc.ApplyDamage(DamageInfo.Bullet(100000f, NPCConditionUtils.EyeOf(go), go));
        foreach (Teammate m in mates) if (!m.IsDead) m.gameObject.SetActive(false);
        float calm = -1f;
        bool reAlerted = false;
        for (float t = 0f; t < 3f; t += 0.1f)
        {
            yield return 0.1f;
            if (!enemy.IsAlerted && calm < 0f) calm = t;
            if (calm >= 0f && enemy.IsAlerted) reAlerted = true;
        }
        T.Check(calm >= 0f && calm < 1f, $"đồng đội chết hết: Enemy thôi giao chiến ngay ({(calm >= 0f ? $"{calm:0.0} s" : "vẫn alerted")})");
        T.Check(!reAlerted && !enemy.CanSeeTarget, "không nhìn thấy / nhắm lại xác");
        travelled = 0f;
        prev = go.transform.position;
        float lastShot = enemy.GetComponentInChildren<NPCWeaponHolder>()?.LastFireTime ?? 0f;
        for (float t = 0f; t < 10f; t += 0.2f) { yield return 0.2f; travelled += Flat(go.transform.position - prev); prev = go.transform.position; }
        T.Check(travelled > 2f, $"về hành vi mặc định: đi tuần tra ({travelled:0.0} m trong 10 s)");
        T.Check(!enemy.IsCrouching && !EnemyCover.Of(enemy).IsInCover, "đứng dậy, không ngồi nấp");
        T.Check((enemy.GetComponentInChildren<NPCWeaponHolder>()?.LastFireTime ?? 0f) <= lastShot, "không bắn nữa");

        // Người chơi chết (chỉ khi scene có SwatPlayerHealth).
        SwatPlayerHealth ph = SwatPlayerHealth.Instance;
        if (ph == null) { T.Log("   (bỏ qua phần người chơi chết: scene không có SwatPlayerHealth)"); yield break; }
        var pso = new SerializedObject(ph);
        SerializedProperty reload = pso.FindProperty("_reloadSceneOnDeath");
        if (reload != null) { reload.boolValue = false; pso.ApplyModifiedProperties(); }
        Camera cam = Camera.main;
        Vector3 eye = go.transform.position + go.transform.forward * 5f + Vector3.up * 1.6f;
        cam.transform.root.position += eye - cam.transform.position;
        float seen = -1f;
        for (float t = 0f; t < 6f; t += 0.1f) { yield return 0.1f; if (enemy.IsAlerted) { seen = t; break; } }
        T.Check(seen >= 0f, $"Enemy thấy người chơi -> giao chiến ({seen:0.0} s)");
        ph.ApplyDamage(new DamageInfo { Amount = 100000f, Type = DamageType.Bullet, Zone = HitZone.Head, ZoneKnown = true });
        T.Check(ph.IsDead, "người chơi chết");
        calm = -1f;
        for (float t = 0f; t < 3f; t += 0.1f) { yield return 0.1f; if (!enemy.IsAlerted) { calm = t; break; } }
        T.Check(calm >= 0f, $"người chơi chết: Enemy thôi giao chiến ({calm:0.0} s)");
        travelled = 0f;
        prev = go.transform.position;
        for (float t = 0f; t < 10f; t += 0.2f) { yield return 0.2f; travelled += Flat(go.transform.position - prev); prev = go.transform.position; }
        T.Check(travelled > 2f, $"người chơi chết: đi tuần tra tiếp ({travelled:0.0} m trong 10 s)");
    }

    // ---------- Teammate ----------

    private static IEnumerator<float> TeammateResume()
    {
        List<Teammate> mates = T.ShowTeammates();
        if (!T.Check(mates.Count > 0, "scene có đồng đội")) yield break;
        Teammate a = mates[0];
        foreach (Teammate m in mates.Skip(1)) m.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        a.Invulnerable = true;
        T.MovePlayerAway(a.transform.position, 40f);
        if (!T.Check(TryFindOpenSpot(a.transform.position, out Vector3 start), "có chỗ trống")) yield break;
        Warp(a, start);
        yield return 1f;
        SquadController squad = SquadController.GetOrCreate();

        foreach (string mode in new[] { "nghi phạm chết", "nghi phạm đi khuất" })
        {
            // Đích Move To cách 9 m; nghi phạm đứng lệch đường đi, trong tầm nhìn.
            if (!TryFindPoint(a.transform.position, 9f, out Vector3 dest)) { T.Fail($"{mode}: không có đích"); continue; }
            Vector3 dir = Flat3(dest - a.transform.position).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, dir);
            Vector3 ePos = a.transform.position + dir * 5f + side * 3f;
            if (!NavMesh.SamplePosition(ePos, out NavMeshHit eh, 2f, NavMesh.AllAreas)) { T.Fail($"{mode}: không có chỗ đặt nghi phạm"); continue; }
            T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, a, dest), $"{mode}: ra lệnh Move To 9 m");
            int orderId = a.OrderId;
            yield return 0.8f;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefab);
            GameObject go = Object.Instantiate(prefab, eh.position, Quaternion.LookRotation(-side));
            go.name = "NPCTest_Enemy";
            NPC enemy = go.GetComponent<NPC>();
            yield return 0.1f;
            if (go.TryGetComponent(out BehaviorGraphAgent eg)) eg.enabled = false; // đứng yên cầm súng
            if (NPCMorale.Of(enemy) != null) NPCMorale.Of(enemy).enabled = false;

            float engaged = -1f;
            for (float t = 0f; t < 6f; t += 0.1f) { yield return 0.1f; if (a.HasEnemyTarget) { engaged = t; break; } }
            if (!T.Check(engaged >= 0f, $"{mode}: đồng đội thấy nghi phạm -> giao chiến ({engaged:0.0} s)")) { Object.Destroy(go); continue; }
            yield return 1.5f;

            if (mode == "nghi phạm chết") enemy.ApplyDamage(DamageInfo.Bullet(100000f, NPCConditionUtils.EyeOf(a.gameObject), a.gameObject));
            else go.transform.position += Vector3.up * 0f + side * 60f; // đi mất khỏi tầm nhìn
            float freeAt = -1f;
            for (float t = 0f; t < 5f; t += 0.1f) { yield return 0.1f; if (!a.HasEnemyTarget) { freeAt = t; break; } }
            T.Check(freeAt >= 0f && freeAt < 3f, $"{mode}: đồng đội hết mục tiêu ({(freeAt >= 0f ? $"{freeAt:0.0} s" : "vẫn giao chiến")})");
            T.Check(a.OrderId == orderId && a.Order == TeammateOrder.MoveTo && squad.IsBusy, $"{mode}: lệnh Move To vẫn còn (Order {a.Order}, busy {squad.IsBusy})");
            float arrived = -1f;
            for (float t = 0f; t < 15f; t += 0.2f)
            {
                yield return 0.2f;
                if (!squad.IsBusy && Flat(a.transform.position - dest) < 0.6f) { arrived = t; break; }
            }
            T.Check(arrived >= 0f, $"{mode}: làm tiếp lệnh, tới đích và xong lệnh ({(arrived >= 0f ? $"{arrived:0.0} s" : $"còn {Flat(a.transform.position - dest):0.00} m, busy {squad.IsBusy}")})");
            if (go != null) Object.Destroy(go);
            yield return 1f;
        }
    }

    // ---------- Tiện ích ----------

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
            if (NPC.Active.Any(n => n != null && Vector3.Distance(n.transform.position, hit.position) < 6f && n.GetComponent<Teammate>() == null)) continue;
            int open = 0;
            for (int k = 0; k < 12; k++)
                if (!NavMesh.Raycast(hit.position, hit.position + Quaternion.Euler(0f, k * 30f, 0f) * Vector3.forward * 9f, out _, NavMesh.AllAreas)) open++;
            if (open > best) { best = open; point = hit.position; }
            if (open == 12) break;
        }
        return best >= 8;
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
