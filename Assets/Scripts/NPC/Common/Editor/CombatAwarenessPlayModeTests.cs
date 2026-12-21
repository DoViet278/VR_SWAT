using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: phản ứng chiến đấu.
/// Combat.ReturnFire:
///   1. Enemy bị đồng đội bắn từ sau lưng: nhắm ngay đồng đội đó, quay lại và bắn trả.
///   2. Đồng đội đó chết: Enemy bỏ mục tiêu ngay, không bắn tiếp vào xác.
///   3. Đồng đội khác bị Enemy bắn từ sau lưng: nhắm ngay Enemy, quay lại bắn trả (không chờ hô).
/// Combat.Attention: tiếng súng bên cạnh -> Enemy (chưa giao chiến), Teammate (đang Follow), Hostage quay về hướng tiếng súng.
/// </summary>
[InitializeOnLoad]
public static class CombatAwarenessPlayModeTests
{
    static CombatAwarenessPlayModeTests()
    {
        T.Register("Combat.ReturnFire", ReturnFire, 120f, true);
        T.Register("Combat.Attention", Attention, 150f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/Combat - Return Fire")]
    private static void RunReturnFire() => T.Run("Combat.ReturnFire");

    [MenuItem("Tools/VR SWAT/Tests/Combat - Gunshot Attention")]
    private static void RunAttention() => T.Run("Combat.Attention");

    // ---------- Bắn trả / mục tiêu chết ----------

    private static IEnumerator<float> ReturnFire()
    {
        List<Teammate> mates = T.ShowTeammates();
        if (!T.Check(mates.Count > 0, $"scene có đồng đội ({mates.Count})")) yield break;
        foreach (Teammate m in mates) m.gameObject.SetActive(false);
        NPC enemy = EnsureEnemy(mates[0].transform.position);
        if (!T.Check(enemy != null, "có nghi phạm (scene / sinh tạm từ prefab)")) yield break;
        yield return 1.5f; // graph của Enemy mới sinh chạy
        foreach (Teammate m in mates) m.gameObject.SetActive(true);
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        T.MovePlayerAway(enemy.transform.position, 45f);
        enemy.SetMaxHealth(100000f); // không chết vì đạn của đồng đội trong lúc test
        if (NPCMorale.Of(enemy) != null) NPCMorale.Of(enemy).enabled = false;
        NPCWeaponHolder enemyGun = enemy.GetComponentInChildren<NPCWeaponHolder>();
        if (!T.Check(enemyGun != null && enemyGun.HasWeapon, "Enemy có súng")) yield break;

        Teammate a = mates[0];
        foreach (Teammate m in mates) m.Invulnerable = true;
        foreach (Teammate m in mates.Skip(1)) m.gameObject.SetActive(false);
        SetGraph(a, false);
        yield return 1f;

        // 1. Đồng đội A đứng sau lưng Enemy, bắn trúng Enemy.
        if (!T.Check(TryFindBehind(enemy.gameObject, 4f, 7f, out Vector3 behind), "có chỗ đứng sau lưng Enemy (thấy nhau, trên NavMesh)")) yield break;
        Warp(a, behind);
        Face(a.gameObject, enemy.transform.position);
        yield return 0.5f;
        T.Log($"   (thông tin) A sau lưng Enemy: góc {NPCConditionUtils.HorizontalAngleTo(enemy.gameObject, a.transform.position):0}°, cách {Vector3.Distance(a.transform.position, enemy.transform.position):0.0} m");
        float t0 = Time.time;
        enemy.ApplyDamage(DamageInfo.Bullet(1f, NPCConditionUtils.EyeOf(a.gameObject), a.gameObject));
        T.Check(enemy.Target == a.gameObject, $"Enemy bị bắn: nhắm ngay người bắn (Target = {(enemy.Target != null ? enemy.Target.name : "null")})");
        T.Check(enemy.IsAlerted, "Enemy bị bắn: vào giao chiến");
        float fired = -1f;
        for (float t = 0f; t < 6f; t += 0.1f)
        {
            yield return 0.1f;
            if (enemyGun.LastFireTime > t0) { fired = enemyGun.LastFireTime - t0; break; }
        }
        T.Check(fired >= 0f, $"Enemy quay lại bắn trả ({(fired >= 0f ? $"sau {fired:0.00} s" : "không bắn trong 6 s")})");

        // 2. A chết: Enemy thôi bắn A.
        a.Invulnerable = false;
        a.Npc.ApplyDamage(DamageInfo.Bullet(100000f, NPCConditionUtils.EyeOf(enemy.gameObject), enemy.gameObject));
        float tDeath = Time.time;
        T.Check(a.IsDead, "A chết");
        T.Check(enemy.Target != a.gameObject, $"A chết: Enemy bỏ mục tiêu ngay (Target = {(enemy.Target != null ? enemy.Target.name : "null")})");
        float lastShotAfter = -1f;
        bool targetedCorpse = false;
        for (float t = 0f; t < 4f; t += 0.1f)
        {
            yield return 0.1f;
            if (enemyGun.LastFireTime > tDeath + 0.05f) lastShotAfter = enemyGun.LastFireTime - tDeath;
            targetedCorpse |= enemy.Target == a.gameObject;
        }
        T.Check(lastShotAfter < 0f, $"A chết: Enemy không bắn tiếp vào xác ({(lastShotAfter < 0f ? "không bắn" : $"còn bắn lúc +{lastShotAfter:0.00} s")})");
        T.Check(!targetedCorpse, "A chết: Enemy không nhắm lại xác");
        T.Log($"   (thông tin) sau khi A chết: Enemy alerted = {enemy.IsAlerted}, Target = {(enemy.Target != null ? enemy.Target.name : "null")}");

        // 3. Đồng đội B bị Enemy bắn từ sau lưng: bắn trả.
        if (mates.Count < 2) { T.Log("   (bỏ qua phần 3: chỉ có 1 đồng đội)"); yield break; }
        Teammate b = mates[1];
        b.gameObject.SetActive(true);
        b.Invulnerable = true;
        SetGraph(enemy, false);
        NPCActionUtils.Stop(enemy.GetComponent<NavMeshAgent>());
        yield return 1f;
        if (!T.Check(TryFindBehind(enemy.gameObject, 4f, 7f, out Vector3 spot), $"có chỗ cho B trước mặt Enemy (Enemy ở {enemy.transform.position})")) yield break;
        // B đứng quay lưng về Enemy.
        Warp(b, spot);
        Face(b.gameObject, b.transform.position + (b.transform.position - enemy.transform.position));
        Face(enemy.gameObject, b.transform.position);
        yield return 1f;
        NPCWeaponHolder bGun = b.GetComponentInChildren<NPCWeaponHolder>();
        if (!T.Check(bGun != null && bGun.HasWeapon, "B có súng")) yield break;
        T.Log($"   (thông tin) Enemy sau lưng B: góc {NPCConditionUtils.HorizontalAngleTo(b.gameObject, enemy.transform.position):0}°, B thấy Enemy = {b.Npc.CanSeeTarget}");
        float t1 = Time.time;
        float bFired = -1f;
        bool targeted = false;
        float nextShot = 0f;
        for (float t = 0f; t < 6f; t += 0.05f)
        {
            if (t >= nextShot)
            {
                // Enemy (graph tắt) nổ súng trúng B mỗi 0.6 s.
                Face(enemy.gameObject, b.transform.position);
                enemyGun.Fire(b.gameObject, true);
                Vector3 muzzle = enemyGun.Weapon != null && enemyGun.Weapon.Muzzle != null ? enemyGun.Weapon.Muzzle.position : NPCConditionUtils.EyeOf(enemy.gameObject);
                b.Npc.ApplyDamage(DamageInfo.Bullet(1f, muzzle, enemy.gameObject));
                if (t == 0f) targeted = b.Npc.Target == enemy.gameObject;
                nextShot += 0.6f;
            }
            yield return 0.05f;
            if (bGun.LastFireTime > t1) { bFired = bGun.LastFireTime - t1; break; }
        }
        T.Check(targeted, "B bị bắn: nhắm ngay Enemy");
        T.Check(bFired >= 0f, $"B quay lại bắn trả ({(bFired >= 0f ? $"sau {bFired:0.00} s" : "không bắn trong 6 s")})");
        T.Log($"   (thông tin) Enemy đầu hàng = {enemy.IsSurrendered}");
    }

    // ---------- Chú ý tiếng súng ----------

    private static IEnumerator<float> Attention()
    {
        List<Teammate> mates = T.ShowTeammates();
        if (!T.Check(mates.Count > 0, "scene có đồng đội")) yield break;
        Vector3 anchor = mates[0].transform.position;
        NPC enemy = EnsureEnemy(anchor);
        Hostage hostage = EnsureHostage(enemy != null ? enemy.transform.position : anchor);
        if (!T.Check(enemy != null && hostage != null, "có nghi phạm, con tin (scene / sinh tạm từ prefab)")) yield break;
        yield return 1.5f;
        enemy.ForgetTarget();
        T.MovePlayerAway(enemy.transform.position, 45f);
        foreach (Teammate m in mates) m.Invulnerable = true;
        // Test phần "đồng đội đang Follow": ra lệnh rõ ràng, không phụ thuộc ô Follow Player On Start của scene
        // (Duong's Scene tắt ô này -> vào màn là HoldAim, đồng đội đang làm lệnh thì không quay theo tiếng súng).
        foreach (Teammate m in mates) m.GiveOrder(TeammateOrder.Follow);
        yield return 6f; // đồng đội về chỗ đứng theo người chơi

        // Con tin: súng xa (ngoài FleeHearRadius 15 m) thì quay nhìn; súng gần thì bỏ chạy (phần cuối).
        var subjects = new (string label, Component who, float dist)[] { ("Enemy", enemy, 7f), ("Teammate", mates[0], 7f), ("Hostage", hostage, 20f) };
        foreach (var (label, who, dist) in subjects)
        {
            NPCNoiseAttention att = who.GetComponent<NPCNoiseAttention>();
            if (!T.Check(att != null, $"{label}: có NPCNoiseAttention")) continue;
            // Chờ đứng yên (đồng đội còn đang đi theo người chơi).
            NPCLocomotion wl = who.GetComponent<NPCLocomotion>();
            // Chờ tới chỗ đứng hẳn: không còn đường đi + đứng yên 2 s (đồng đội Follow dừng tạm ở góc tường thì chưa tính).
            NavMeshAgent wa = who.GetComponent<NavMeshAgent>();
            for (float t = 0f, still = 0f; t < 45f && still < 2f; t += 0.2f)
            {
                yield return 0.2f;
                bool arrived = wa == null || !wa.enabled || !wa.hasPath || wa.remainingDistance < 0.3f;
                still = wl.CurrentSpeed < 0.05f && arrived ? still + 0.2f : 0f;
            }
            int count = att.AttentionCount;
            Vector3 pos = who.transform.position;
            if (!TryFindSideShot(who.gameObject, dist, out Vector3 shot) && !(who is Teammate)
                && TryRelocateForShot(who.gameObject, dist))
            {
                yield return 1f; // vừa dời chỗ: đứng ổn định
                pos = who.transform.position;
                T.Log($"   ({label}: dời tới {pos} để có hướng {dist:0} m thông thoáng)");
            }
            if (!TryFindSideShot(who.gameObject, dist, out shot)) { T.Log($"   (bỏ qua {label}: không có hướng {dist:0} m thông thoáng)"); continue; }
            float before = NPCConditionUtils.HorizontalAngleTo(who.gameObject, shot);
            NPCHearing.Report(shot, 30f, NoiseType.Gunshot);
            T.Check(att.AttentionCount > count, $"{label}: nghe tiếng súng, chú ý ({att.AttentionCount - count} lần)");
            yield return 2.5f;
            float after = NPCConditionUtils.HorizontalAngleTo(who.gameObject, shot);
            float moved = Vector3.Distance(who.transform.position, pos);
            Animator anim = who.GetComponent<Animator>();
            AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);
            T.Log($"   (thông tin) {label}: Locomotion state = {st.IsName("Locomotion")}, chú ý = {wl.HasAttention}, đang quay = {wl.IsTurning}, LookTarget = {(wl.LookTarget != null ? wl.LookTarget.name : "-")}"
                  + (who is Teammate tm ? $", lệnh {tm.Order} (xong {tm.IsOrderFinished}), giao chiến {tm.HasEnemyTarget}, canh {tm.HasGuardTarget}" : ""));
            T.Check(after < 35f, $"{label}: quay về hướng tiếng súng ({before:0}° -> {after:0}°, đi {moved:0.0} m)");
        }

        // Đồng đội: hết thời gian chú ý thì thôi.
        NPCLocomotion loco = mates[0].GetComponent<NPCLocomotion>();
        yield return 1.5f;
        T.Check(!loco.HasAttention, "Teammate: hết thời gian chú ý thì thôi");

        // Con tin: súng nổ gần (5-15 m) thì bỏ chạy ra xa chỗ tiếng súng.
        if (TryFindSideShot(hostage.gameObject, 8f, out Vector3 near))
        {
            float d0 = Vector3.Distance(Flatten(hostage.transform.position), Flatten(near));
            NPCHearing.Report(near, 30f, NoiseType.Gunshot);
            yield return 4f;
            float d1 = Vector3.Distance(Flatten(hostage.transform.position), Flatten(near));
            T.Log($"   (thông tin) Hostage: thấy cảnh sát {hostage.SeesPolice}, bị giữ {hostage.IsHeld}, sợ {hostage.IsScared}, ngồi ôm đầu {hostage.ShouldCower} " +
                  $"(nấp {hostage.IsHiding}, súng sát bên {hostage.IsCloseViolence}), nên chạy {hostage.ShouldFlee}, đầu hàng {hostage.IsSurrendered}/{hostage.ComplyOrdered}, graph {T.GraphOn(hostage)}");
            // Thấy cảnh sát thì con tin ở lại sợ / chờ hô (Hostage), không chạy.
            if (hostage.SeesPolice) T.Log($"   (thông tin) Hostage thấy cảnh sát: ở lại ({d0:0.0} -> {d1:0.0} m)");
            else T.Check(d1 > d0 + 1f, $"Hostage: súng nổ gần thì chạy ra xa ({d0:0.0} -> {d1:0.0} m)");
        }
    }

    /// <summary>Điểm tiếng súng cách go dist m, ưu tiên bên phải / trái (lệch ~90°), đường tới tai không bị chắn.</summary>
    private static bool TryFindSideShot(GameObject go, float dist, out Vector3 shot)
    {
        Vector3 ear = NPCConditionUtils.EyeOf(go);
        foreach (float yaw in new[] { 90f, -90f, 70f, -70f, 110f, -110f, 50f, -50f, 130f, -130f })
        {
            Vector3 p = ear + Quaternion.Euler(0f, yaw, 0f) * go.transform.forward * dist;
            if (NPCConditionUtils.ClearPath(p, ear, go.transform)) { shot = p; return true; }
        }
        shot = default;
        return false;
    }

    /// <summary>
    /// Chỗ hiện tại không có hướng dist m thông thoáng: dời go (warp, chỉ trong Play Mode) tới điểm NavMesh gần đó có một
    /// hướng như vậy, quay người để hướng đó lệch 90° (bên phải) — tiếng súng thử bắn từ bên hông.
    /// </summary>
    private static bool TryRelocateForShot(GameObject go, float dist)
    {
        Vector3 eyeOffset = NPCConditionUtils.EyeOf(go) - go.transform.position;
        Vector3 origin = go.transform.position;
        for (int i = 0; i < 300; i++)
        {
            Vector2 r = Random.insideUnitCircle * 30f;
            if (!NavMesh.SamplePosition(origin + new Vector3(r.x, 0f, r.y), out NavMeshHit hit, 1f, NavMesh.AllAreas)) continue;
            if (Mathf.Abs(hit.position.y - origin.y) > 1f) continue;
            if (NPC.Active.Any(n => n != null && n.gameObject != go && Vector3.Distance(n.transform.position, hit.position) < 3f)) continue;
            Vector3 ear = hit.position + eyeOffset;
            for (int k = 0; k < 12; k++)
            {
                Vector3 dir = Quaternion.Euler(0f, k * 30f, 0f) * Vector3.forward;
                if (!NPCConditionUtils.ClearPath(ear + dir * dist, ear, go.transform)) continue;
                if (go.TryGetComponent(out NavMeshAgent agent) && agent.enabled) agent.Warp(hit.position);
                else go.transform.position = hit.position;
                go.transform.rotation = Quaternion.LookRotation(Quaternion.Euler(0f, -90f, 0f) * dir);
                return true;
            }
        }
        return false;
    }

    private static Vector3 Flatten(Vector3 v) => new(v.x, 0f, v.z);

    // ---------- Tiện ích ----------
    /// <summary>Scene không có nghi phạm / con tin: sinh tạm từ prefab (chỉ trong Play Mode) ở chỗ trống gần anchor.</summary>
    private static NPC EnsureEnemy(Vector3 anchor) => T.EnsureSuspect(anchor);

    private static Hostage EnsureHostage(Vector3 anchor) => T.EnsureHostage(anchor);

    /// <summary>Điểm cách self minDist..maxDist phía sau lưng (góc >= 110°), trên NavMesh, đi thẳng tới được, thấy nhau.</summary>
    private static bool TryFindBehind(GameObject self, float minDist, float maxDist, out Vector3 point)
    {
        Vector3 origin = self.transform.position;
        foreach (float yaw in new[] { 180f, 160f, 200f, 140f, 220f, 120f, 240f })
        {
            for (float d = maxDist; d >= minDist; d -= 1f)
            {
                Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * self.transform.forward;
                if (!NavMesh.SamplePosition(origin + dir * d, out NavMeshHit hit, 0.6f, NavMesh.AllAreas)) continue;
                if (NavMesh.Raycast(origin, hit.position, out _, NavMesh.AllAreas)) continue;
                if (Physics.Linecast(origin + Vector3.up * 1.4f, hit.position + Vector3.up * 1.4f, out RaycastHit block, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    && !block.transform.IsChildOf(self.transform)) continue;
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

    private static void Face(GameObject go, Vector3 point)
    {
        Vector3 d = point - go.transform.position;
        d.y = 0f;
        if (d.sqrMagnitude > 0.0001f) go.transform.rotation = Quaternion.LookRotation(d);
    }

    private static void SetGraph(Component c, bool on)
    {
        if (c.TryGetComponent(out BehaviorGraphAgent g)) g.enabled = on;
    }
}
