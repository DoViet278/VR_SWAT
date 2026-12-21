using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: Enemy nhận biết cảnh sát bằng tag Player / Teammate để tấn công, ẩn nấp, đầu hàng.
/// Chạy: Tools/VR SWAT/Tests/Enemy Officer Tags. Scene cần 1 đồng đội; thiếu Enemy thì sinh tạm từ prefab.
/// Vật che dùng trong test được sinh tạm trong Play Mode (không đụng scene).
/// </summary>
[InitializeOnLoad]
public static class EnemyOfficerTagPlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";
    private const string TeammatePrefab = "Assets/Prefabs/NPC/Teammate.prefab";

    static EnemyOfficerTagPlayModeTests() => T.Register("Enemy.OfficerTags", Test, 90f, true);

    [MenuItem("Tools/VR SWAT/Tests/Enemy Officer Tags")]
    private static void Run() => T.Run("Enemy.OfficerTags");

    private static IEnumerator<float> Test()
    {
        // ---------- Tag ----------
        string[] tags = InternalEditorUtility.tags;
        T.Check(tags.Contains(NPCTags.Teammate) && !tags.Contains("Teamate"), "Tag Manager có 'Teammate', không còn 'Teamate'");
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(TeammatePrefab);
        T.Check(prefab != null && prefab.CompareTag(NPCTags.Teammate), "prefab Teammate gắn tag Teammate");

        List<Teammate> mates = T.ShowTeammates();
        if (!T.Check(mates.Count > 0, "scene có đồng đội")) yield break;
        T.Check(mates.All(m => m.CompareTag(NPCTags.Teammate)), "đồng đội trong scene gắn tag Teammate");
        GameObject player = GameObject.FindWithTag(NPCTags.Player);
        if (!T.Check(player != null, "scene có object tag Player")) yield break;

        Teammate cop = mates[0];
        NPC copNpc = cop.GetComponent<NPC>();
        foreach (Teammate m in mates) m.gameObject.SetActive(m == cop);
        Freeze(cop);
        cop.enabled = false; // không tự hô: test điều khiển lệnh hô
        copNpc.DamageTakenScale = 0f;
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);

        NPC enemy = T.FirstSuspect();
        if (enemy == null)
        {
            var enemyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefab);
            NavMesh.SamplePosition(cop.transform.position, out NavMeshHit at, 3f, NavMesh.AllAreas);
            enemy = Object.Instantiate(enemyPrefab, at.position, Quaternion.identity).GetComponent<NPC>();
            T.Log("   (scene không có Enemy: sinh tạm từ prefab)");
            yield return 1.5f;
        }
        NPCMorale morale = enemy.GetComponent<NPCMorale>();
        if (!T.Check(morale != null && enemy.TryGetComponent(out NavMeshAgent agent), "Enemy có NPCMorale, NavMeshAgent")) yield break;
        enemy.TryGetComponent(out agent);
        NPCWeaponHolder gun = enemy.GetComponentInChildren<NPCWeaponHolder>();
        if (!T.Check(gun != null && gun.HasWeapon, "Enemy có súng")) yield break;
        enemy.SetMaxHealth(100000f);
        morale.SetMoraleValue(0.95f);
        BehaviorGraphAgent graph = enemy.GetComponent<BehaviorGraphAgent>();
        graph.enabled = false; // dựng bố cục xong mới chạy graph

        T.MovePlayerAway(enemy.transform.position, 45f);
        if (!T.Check(TryFindOpenPair(agent, out Vector3 enemyPos, out Vector3 copPos), "tìm được chỗ trống cho Enemy và đồng đội")) yield break;
        Warp(enemy, enemyPos);
        Warp(cop, copPos);
        Face(enemy, copPos);
        Face(cop, enemyPos);
        enemy.ForgetTarget();

        // ---------- 1. Không có tag thì không nhận ra ----------
        cop.gameObject.tag = "Untagged";
        yield return 3f; // quá TargetHoldTime
        enemy.ForgetTarget();
        yield return 1f;
        T.Check(!(enemy.Target == cop.gameObject && enemy.CanSeeTarget), "bỏ tag: Enemy không nhắm đồng đội đứng trước mặt");

        // ---------- 2. Tấn công đồng đội ----------
        cop.gameObject.tag = NPCTags.Teammate;
        Face(enemy, copPos);
        for (float t = 0f; t < 5f && !(enemy.Target == cop.gameObject && enemy.CanSeeTarget); t += 0.25f) yield return 0.25f;
        T.Check(enemy.Target == cop.gameObject && enemy.IsAlerted, "tag Teammate: Enemy nhận ra và nhắm đồng đội");
        float started = Time.time;
        graph.enabled = true;
        graph.Restart();
        for (float t = 0f; t < 8f && gun.LastFireTime < started; t += 0.25f) yield return 0.25f;
        T.Check(gun.LastFireTime >= started, "tag Teammate: Enemy bắn đồng đội");

        // ---------- 3. Ẩn nấp khỏi đồng đội ----------
        graph.End();
        graph.enabled = false;
        enemy.StandUp();
        gun.StopAiming();
        Warp(enemy, enemyPos);
        Face(enemy, copPos);
        // Vật che thấp sinh tạm, nằm lệch bên đường nhìn giữa hai người.
        Vector3 forward = (copPos - enemyPos).normalized;
        Vector3 side = Vector3.Cross(Vector3.up, forward);
        GameObject cover = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cover.name = "NPCTest_Cover";
        cover.tag = "Cover";
        cover.transform.localScale = new Vector3(0.8f, 0.9f, 0.4f);
        cover.transform.SetPositionAndRotation(enemyPos + forward * 1.8f + side * 0.9f + Vector3.up * 0.45f, Quaternion.LookRotation(forward));
        Physics.SyncTransforms();
        yield return 0.5f;
        T.Check(enemy.IsAlerted && enemy.Target == cop.gameObject, "ẩn nấp: Enemy đang giao chiến với đồng đội");
        graph.enabled = true;
        graph.Restart();
        for (float t = 0f; t < 8f && !EnemyCover.Of(enemy).IsInCover; t += 0.1f) yield return 0.1f;
        T.Check(EnemyCover.Of(enemy).IsInCover, "ẩn nấp: Enemy chạy ra sau vật che để tránh đồng đội");
        graph.End();
        graph.enabled = false;
        enemy.StandUp();
        gun.StopAiming();
        Object.Destroy(cover);

        // ---------- 4. Bị đồng đội hô mà không hàng: quay sang đúng người hô ----------
        Warp(enemy, enemyPos);
        Face(enemy, enemyPos - (copPos - enemyPos)); // quay lưng, không thấy ai
        morale.SetMoraleValue(1f);
        enemy.SetTarget(player);
        enemy.ForgetTarget();
        yield return 0.3f;
        bool complied = morale.ReceiveComplianceOrder(cop.transform.position, cop.gameObject);
        T.Check(!complied && enemy.Target == cop.gameObject && enemy.IsAlerted,
            $"đồng đội hô, không hàng: Enemy chuyển sang đồng đội (mục tiêu {Name(enemy.Target)})");

        // ---------- 5. Tấn công người chơi ----------
        cop.gameObject.SetActive(false);
        player.transform.position += Flat(copPos - HeadOf(player));
        Physics.SyncTransforms();
        Face(enemy, copPos);
        for (float t = 0f; t < 6f && !(enemy.Target == player && enemy.CanSeeTarget); t += 0.25f) yield return 0.25f;
        T.Check(enemy.Target == player && enemy.IsAlerted,
            $"tag Player: Enemy nhận ra và nhắm người chơi (mục tiêu {Name(enemy.Target)}, thấy {enemy.CanSeeTarget})");

        // ---------- 6. Người chơi hô mà không hàng ----------
        T.MovePlayerAway(enemy.transform.position, 45f);
        cop.gameObject.SetActive(true);
        Face(enemy, enemyPos - (copPos - enemyPos));
        enemy.SetTarget(cop.gameObject);
        enemy.ForgetTarget();
        yield return 0.3f;
        Compliance.Order(enemyPos + Vector3.up * 1.6f, 5f, 5f, issuer: player);
        T.Check(enemy.Target == player, $"người chơi hô, không hàng: Enemy chuyển sang người chơi (mục tiêu {Name(enemy.Target)})");

        // ---------- 7. Đầu hàng trước đồng đội ----------
        Face(enemy, copPos);
        morale.SetMoraleValue(0.15f);
        yield return 0.3f;
        for (int i = 0; i < 3 && !enemy.IsSurrendered; i++)
        {
            Compliance.Order(cop.transform.position + Vector3.up * 1.6f, 15f, 15f, issuer: cop.gameObject);
            yield return 1.2f;
        }
        T.Check(enemy.IsSurrendered, "đồng đội hô, morale thấp: Enemy đầu hàng");
    }

    private static string Name(GameObject go) => go != null ? go.name : "-";

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    private static Vector3 HeadOf(GameObject player) =>
        Camera.main != null && Camera.main.transform.IsChildOf(player.transform) ? Camera.main.transform.position : player.transform.position;

    internal static void Warp(Component c, Vector3 pos)
    {
        if (c.TryGetComponent(out NavMeshAgent a) && a.enabled) a.Warp(pos);
        else c.transform.position = pos;
        Physics.SyncTransforms();
    }

    internal static void Face(Component c, Vector3 point)
    {
        Vector3 dir = Flat(point - c.transform.position);
        if (dir.sqrMagnitude > 0.01f) c.transform.rotation = Quaternion.LookRotation(dir);
    }

    /// <summary>Đứng yên làm bia: tắt graph, cất súng.</summary>
    internal static void Freeze(Component c)
    {
        if (c.TryGetComponent(out BehaviorGraphAgent g)) { g.End(); g.enabled = false; }
        if (c.TryGetComponent(out NavMeshAgent a) && a.enabled && a.isOnNavMesh) { a.ResetPath(); a.isStopped = true; }
        foreach (NPCWeaponHolder h in c.GetComponentsInChildren<NPCWeaponHolder>()) { h.StopAiming(); h.enabled = false; }
    }

    /// <summary>Hai điểm NavMesh cách nhau 6 m, đường giữa và hai bên (2 m) trống, ở quanh vị trí Enemy.</summary>
    internal static bool TryFindOpenPair(NavMeshAgent agent, out Vector3 from, out Vector3 to)
    {
        Vector3 origin = agent.transform.position;
        for (float r = 0f; r <= 12f; r += 1.5f)
            for (int a = 0; a < 360; a += 30)
            {
                if (!NavMesh.SamplePosition(origin + Quaternion.Euler(0f, a, 0f) * Vector3.forward * r, out NavMeshHit start, 0.5f, agent.areaMask)) continue;
                for (int b = 0; b < 360; b += 30)
                {
                    Vector3 dir = Quaternion.Euler(0f, b, 0f) * Vector3.forward;
                    Vector3 side = Vector3.Cross(Vector3.up, dir);
                    if (!NavMesh.SamplePosition(start.position + dir * 6f, out NavMeshHit end, 0.5f, agent.areaMask)) continue;
                    if (NavMesh.Raycast(start.position, end.position, out _, agent.areaMask)) continue;
                    if (NavMesh.Raycast(start.position, start.position + dir * 2f + side * 2f, out _, agent.areaMask)) continue;
                    Vector3 up = Vector3.up * 1.2f;
                    if (Physics.Linecast(start.position + up, end.position + up, out RaycastHit hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                        && hit.collider.GetComponentInParent<NPC>() == null) continue;
                    from = start.position;
                    to = end.position;
                    return true;
                }
            }
        from = to = origin;
        return false;
    }
}
