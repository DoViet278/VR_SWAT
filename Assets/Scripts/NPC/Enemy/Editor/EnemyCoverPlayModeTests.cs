using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using H = EnemyOfficerTagPlayModeTests;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode cho các component ghép thêm của nghi phạm mà NPC không biết tới:
/// - Enemy.Cover: EnemyCover (tìm chỗ nấp, ngồi nấp, nhô lên bắn, tự rời khi vật che mất tác dụng / hết giao chiến / đầu
///   hàng), rồi để graph tự chạy ra nấp.
/// - Enemy.MoraleEvents: NPCMorale tự nghe event (đồng đội đầu hàng / bị hạ, bị choáng); EnemyTactics ngắt tuần tra.
/// Vật che sinh tạm trong Play Mode (không đụng scene).
/// </summary>
[InitializeOnLoad]
public static class EnemyCoverPlayModeTests
{
    static EnemyCoverPlayModeTests()
    {
        T.Register("Enemy.Cover", CoverTest, 60f, true);
        T.Register("Enemy.MoraleEvents", MoraleEventsTest, 40f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/Enemy Cover")]
    private static void RunCover() => T.Run("Enemy.Cover");

    [MenuItem("Tools/VR SWAT/Tests/Enemy Morale Events")]
    private static void RunMorale() => T.Run("Enemy.MoraleEvents");

    private static IEnumerator<float> CoverTest()
    {
        // ---------- Bố cục: Enemy và một đồng đội đứng yên cách 6 m, vật che thấp ở giữa ----------
        List<Teammate> mates = T.ShowTeammates();
        NPC enemy = T.EnsureSuspect();
        if (!T.Check(enemy != null && mates.Count > 0, "có nghi phạm + đồng đội")) yield break;
        Teammate cop = mates[0];
        foreach (Teammate m in mates) m.gameObject.SetActive(m == cop);
        H.Freeze(cop);
        cop.enabled = false;
        cop.Npc.DamageTakenScale = 0f;
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        foreach (NPC n in NPC.Active.ToList()) if (n != enemy && n.Team == Team.Suspect) n.gameObject.SetActive(false);

        NPCMorale morale = NPCMorale.Of(enemy);
        NPCWeaponHolder gun = enemy.GetComponentInChildren<NPCWeaponHolder>();
        BehaviorGraphAgent graph = enemy.GetComponent<BehaviorGraphAgent>();
        if (!T.Check(morale != null && gun != null && graph != null, "Enemy có NPCMorale, súng, graph")) yield break;
        T.Check(enemy.TryGetComponent(out EnemyCover cover), "prefab Enemy có EnemyCover");
        if (cover == null) cover = EnemyCover.Of(enemy);
        enemy.SetMaxHealth(100000f);
        morale.SetMoraleValue(1f);
        graph.End();
        graph.enabled = false;
        T.MovePlayerAway(enemy.transform.position, 45f);
        if (!T.Check(H.TryFindOpenPair(enemy.GetComponent<NavMeshAgent>(), out Vector3 enemyPos, out Vector3 copPos), "tìm được chỗ trống")) yield break;

        ClearSurroundings(enemyPos, enemy, cop);
        H.Warp(enemy, enemyPos);
        H.Warp(cop, copPos);
        H.Face(enemy, copPos);
        Vector3 forward = (copPos - enemyPos).normalized;
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = "NPCTest_Cover";
        box.tag = "Cover";
        box.transform.localScale = new Vector3(1f, 0.9f, 0.4f);
        box.transform.SetPositionAndRotation(enemyPos + forward * 1.8f + Vector3.up * 0.45f, Quaternion.LookRotation(forward));
        Collider boxCollider = box.GetComponent<Collider>();
        Physics.SyncTransforms();
        for (float t = 0f; t < 5f && !(enemy.CanSeeTarget && enemy.Target == cop.gameObject); t += 0.25f) yield return 0.25f;
        if (!T.Check(enemy.IsAlerted && enemy.Target == cop.gameObject, "Enemy đang giao chiến với đồng đội")) yield break;

        // ---------- 1. Tìm và vào chỗ nấp ----------
        bool found = EnemyCover.TryFind(enemy, out CoverSpot spot);
        T.Check(found && spot.Cover == boxCollider, $"TryFind thấy vật che trước mặt ({(found ? spot.Cover.name : "không có")})");
        if (!found) yield break;
        T.Check(Vector3.Dot(spot.Point - box.transform.position, forward) < 0f, "điểm nấp ở phía khuất khỏi đồng đội");
        T.Check(!cover.IsInCover && !cover.HasSpot && !enemy.IsCrouching, "chưa vào nấp: đứng, chưa có chỗ nấp");
        H.Warp(enemy, spot.Point);
        H.Face(enemy, copPos);
        float now = Time.time;
        cover.Enter(spot);
        T.Check(cover.IsInCover && cover.HasSpot && enemy.IsCrouching, "Enter: ngồi sau vật che, IsInCover");
        T.Check(Mathf.Abs(cover.ReadyTime - now - enemy.Stats.CrouchSettleTime) < 0.05f, $"Enter: chờ {cover.ReadyTime - now:0.00} s mới nhô lên (Stats {enemy.Stats.CrouchSettleTime:0.00})");
        yield return 1f;
        T.Check(cover.IsInCover && enemy.IsCrouching, "sau 1 s vẫn ngồi nấp");

        // ---------- 2. Nhô lên bắn rồi ngồi lại: không mất chỗ nấp ----------
        enemy.SetCrouch(false);
        yield return 0.5f;
        T.Check(!enemy.IsCrouching && cover.IsInCover && cover.HasSpot, "nhô lên: đứng nhưng vẫn giữ chỗ nấp");
        enemy.SetCrouch(true);
        yield return 0.5f;
        T.Check(enemy.IsCrouching && cover.IsInCover, "ngồi lại sau khi bắn");

        // ---------- 3. Số phát / thời gian nấp theo Stats và morale ----------
        Vector2Int shots = enemy.Stats.CoverShots;
        Vector2 hide = enemy.Stats.CoverHideTime;
        T.Check(Enumerable.Range(0, 60).All(_ => InRange(cover.RollShots(), shots.x, shots.y)), $"Aggressive: bắn {shots.x}-{shots.y} phát mỗi lần nhô lên");
        T.Check(Enumerable.Range(0, 60).All(_ => InRange(cover.RollHideTime(), hide.x, hide.y)), $"Aggressive: nấp {hide.x}-{hide.y} s");
        morale.SetMoraleValue(0.12f);
        T.Check(NPCMorale.StateOf(enemy) == MoraleState.Panicked && Enumerable.Range(0, 60).All(_ => InRange(cover.RollShots(), 1, 2)), "Panicked: bắn 1-2 phát");
        T.Check(Enumerable.Range(0, 60).All(_ => InRange(cover.RollHideTime(), hide.x * 2.2f, hide.y * 2.2f)), "Panicked: nấp lâu gấp 2.2 lần");
        morale.SetMoraleValue(1f);

        // ---------- 4. Tự rời chỗ nấp ----------
        boxCollider.enabled = false;
        yield return 0.3f;
        T.Check(!cover.HasSpot && !enemy.IsCrouching, "vật che biến mất: tự đứng dậy");
        boxCollider.enabled = true;

        cover.Enter(spot);
        H.Warp(cop, enemyPos - forward * 0.5f);
        H.Warp(enemy, spot.Point);
        H.Face(enemy, cop.transform.position);
        yield return 1f;
        T.Check(!cover.HasSpot && !enemy.IsCrouching, "địch vòng ra cùng phía vật che: tự đứng dậy");
        H.Warp(cop, copPos);
        H.Face(enemy, copPos);
        yield return 1f;

        cover.Enter(spot);
        enemy.StandUp();
        T.Check(!cover.HasSpot && !enemy.IsCrouching, "NPC.StandUp: bỏ luôn chỗ nấp");

        cover.Enter(spot);
        cop.gameObject.SetActive(false);
        enemy.ForgetTarget();
        yield return 0.6f;
        T.Check(!enemy.IsAlerted && !cover.HasSpot && !enemy.IsCrouching, "hết giao chiến: đứng dậy khỏi chỗ nấp");
        cop.gameObject.SetActive(true);
        H.Freeze(cop);

        // ---------- 5. Graph tự chạy ra nấp, bắn từ chỗ nấp ----------
        H.Warp(enemy, enemyPos);
        H.Warp(cop, copPos);
        H.Face(enemy, copPos);
        for (float t = 0f; t < 5f && !(enemy.CanSeeTarget && enemy.Target == cop.gameObject); t += 0.25f) yield return 0.25f;
        graph.enabled = true;
        graph.Restart();
        float started = Time.time;
        for (float t = 0f; t < 8f && !cover.IsInCover; t += 0.1f) yield return 0.1f;
        T.Check(cover.IsInCover && enemy.IsCrouching, $"graph: Enemy tự chạy ra ngồi nấp (sau {Time.time - started:0.0} s)");
        bool shotFromCover = false, hidAgain = false;
        for (float t = 0f; t < 12f && !hidAgain; t += 0.1f)
        {
            if (cover.IsInCover && gun.LastFireTime > started) shotFromCover = true;
            hidAgain = shotFromCover && cover.IsInCover && enemy.IsCrouching;
            yield return 0.1f;
        }
        T.Check(shotFromCover, "graph: nhô lên bắn từ chỗ nấp");
        T.Check(hidAgain, "graph: bắn xong ngồi nấp lại");

        // ---------- 6. Đầu hàng lúc đang nấp ----------
        graph.End();
        graph.enabled = false;
        H.Warp(enemy, spot.Point);
        cover.Enter(spot);
        for (float t = 0f; t < 4f && !enemy.IsSurrendered; t += 0.1f) { enemy.Surrender(); yield return 0.1f; }
        yield return 0.3f;
        T.Check(enemy.IsSurrendered && !cover.HasSpot, "đầu hàng lúc đang nấp: bỏ chỗ nấp");
        Object.Destroy(box);
    }

    private static IEnumerator<float> MoraleEventsTest()
    {
        NPC enemy = T.EnsureSuspect();
        if (!T.Check(enemy != null, "có nghi phạm")) yield break;
        NPCMorale morale = NPCMorale.Of(enemy);
        if (!T.Check(morale != null, "Enemy có NPCMorale")) yield break;
        T.MovePlayerAway(enemy.transform.position, 45f);
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        foreach (NPC n in NPC.Active.ToList()) if (n != enemy) n.gameObject.SetActive(false);

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(T.EnemyPrefabPath);
        NPC first = Spawn(prefab, enemy, 2f), second = Spawn(prefab, enemy, -2f), far = Spawn(prefab, enemy, 2f);
        yield return 1f;
        far.transform.position += Vector3.up * 200f; // ngoài AllyRadius
        foreach (NPC n in new[] { enemy, first, second, far }) H.Freeze(n);

        NPCMoraleStats s = morale.Stats;
        morale.SetMoraleValue(1f);
        NPCMorale.Of(far).SetMoraleValue(1f);
        for (float t = 0f; t < 3f && !first.IsSurrendered; t += 0.1f) { first.Surrender(); if (!first.IsSurrendered) yield return 0.1f; }
        T.Check(first.IsSurrendered && Near(morale.Morale, 1f - s.AllySurrendered), $"đồng đội ở gần đầu hàng: morale 1 -> {morale.Morale:0.00} (cần {1f - s.AllySurrendered:0.00})");
        T.Check(Near(NPCMorale.Of(far).Morale, 1f), "đồng đội ở xa: morale không đổi");

        morale.SetMoraleValue(1f);
        Damage.Apply(second.gameObject, DamageInfo.Bullet(99999f, enemy.transform.position).WithZone(HitZone.Torso));
        T.Check(second.IsDead && Near(morale.Morale, 1f - s.AllyKilled), $"đồng đội ở gần bị hạ: morale 1 -> {morale.Morale:0.00} (cần {1f - s.AllyKilled:0.00})");

        morale.SetMoraleValue(1f);
        NPCStun stun = NPCStun.For(enemy.gameObject);
        bool stunned = stun.Stun(1f);
        T.Check(stunned && Near(morale.Morale, 1f - stun.MoralePressure * stun.Intensity), $"bị choáng: morale 1 -> {morale.Morale:0.00} (cần {1f - stun.MoralePressure * stun.Intensity:0.00})");

        // EnemyTactics: nghe tiếng động thì ngắt tuần tra, hoảng loạn thì không.
        IPatrolInterrupter interrupter = enemy.GetComponent<IPatrolInterrupter>();
        if (!T.Check(interrupter != null, "Enemy có IPatrolInterrupter (EnemyTactics)")) yield break;
        morale.SetMoraleValue(1f);
        if (enemy.TryGetComponent(out NPCHearing heard)) heard.Consume();
        T.Check(!interrupter.WantsToInterruptPatrol, "yên ắng: không ngắt tuần tra");
        NPCHearing.Report(enemy.transform.position + enemy.transform.forward * 4f, 20f, NoiseType.Gunshot);
        T.Check(interrupter.WantsToInterruptPatrol, "nghe tiếng súng: ngắt tuần tra để đi xem");
        morale.SetMoraleValue(0.12f);
        T.Check(!interrupter.WantsToInterruptPatrol, "hoảng loạn: không dám đi xem");
    }

    /// <summary>
    /// Tắt collider của đồ đạc quanh chỗ test (NPC đi bằng NavMesh đã bake nên không cần sàn). EnemyCover.TryFind chỉ xét
    /// 32 collider đầu tiên trong SearchRadius, trong nhà có vài trăm nên vật che của test có thể bị bỏ sót.
    /// </summary>
    private static void ClearSurroundings(Vector3 center, params Component[] keep)
    {
        int count = 0;
        foreach (Collider c in Physics.OverlapSphere(center, 20f, Physics.AllLayers, QueryTriggerInteraction.Collide))
        {
            if (keep.Any(k => c.transform.IsChildOf(k.transform))) continue;
            c.enabled = false;
            count++;
        }
        T.Log($"   (tạm tắt {count} collider đồ đạc quanh chỗ test)");
    }

    private static NPC Spawn(GameObject prefab, NPC near, float side)
    {
        Vector3 wanted = near.transform.position + near.transform.right * side;
        Vector3 pos = NavMesh.SamplePosition(wanted, out NavMeshHit hit, 3f, NavMesh.AllAreas) ? hit.position : near.transform.position;
        GameObject go = Object.Instantiate(prefab, pos, Quaternion.identity);
        go.name = "NPCTest_Ally";
        return go.GetComponent<NPC>();
    }

    private static bool InRange(float v, float min, float max) => v >= min - 0.001f && v <= max + 0.001f;
    private static bool Near(float a, float b) => Mathf.Abs(a - b) < 0.02f;
}
