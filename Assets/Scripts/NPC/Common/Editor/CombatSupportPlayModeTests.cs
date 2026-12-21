using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;
using H = EnemyOfficerTagPlayModeTests;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode cho phần chú ý tiếng nguy hiểm và hỗ trợ đấu súng, dùng đúng súng / lựu đạn / bom phá cửa của người chơi:
/// - NPC.NoiseReactions : Enemy, Enemy canh con tin, Hostage, Teammate (đi theo / đứng canh) phản ứng với súng người chơi, lựu đạn
///   nổ, flash, bom phá cửa, súng NPC.
/// - Combat.Support     : người chơi bắn Enemy -> đồng đội tới hỗ trợ; một đồng đội đụng địch -> người kia tới; Enemy bị bắn ->
///   Enemy gần đó tới, trừ người canh con tin; xong việc đồng đội đứng canh quay về chỗ cũ.
/// </summary>
[InitializeOnLoad]
public static class CombatSupportPlayModeTests
{
    private const string PistolPrefab = "Assets/Prefabs/Pistol.prefab";
    private const string FragPrefab = "Assets/Prefabs/VRGrenade.prefab";
    private const string ChargePrefab = "Assets/Prefabs/explosive.prefab";

    static CombatSupportPlayModeTests()
    {
        T.Register("NPC.NoiseReactions", NoiseTest, 260f, true);
        T.Register("Combat.Support", SupportTest, 320f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/Noise Reactions (Player gun, grenade, breach)")]
    private static void RunNoise() => T.Run("NPC.NoiseReactions");

    [MenuItem("Tools/VR SWAT/Tests/Combat Support")]
    private static void RunSupport() => T.Run("Combat.Support");

    // ---------- Vũ khí thật của người chơi ----------

    /// <summary>Bắn một phát từ from tới to bằng súng của người chơi (Gun.FireRaycast: tia đạn, sát thương, event).</summary>
    private static void PlayerFires(Vector3 from, Vector3 to)
    {
        var go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PistolPrefab), from, Quaternion.LookRotation(to - from));
        go.name = "NPCTest_PlayerGun";
        foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true;
        foreach (Collider c in go.GetComponentsInChildren<Collider>()) c.enabled = false;
        Gun gun = go.GetComponentInChildren<Gun>();
        var muzzle = (Transform)typeof(Gun).GetField("muzzlePoint", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(gun);
        Transform aim = muzzle != null ? muzzle : gun.transform;
        aim.SetPositionAndRotation(from, Quaternion.LookRotation(to - from));
        typeof(Gun).GetMethod("FireRaycast", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(gun, null);
        Object.Destroy(go);
    }

    private static void ExplodeFrag(Vector3 at)
    {
        GameObject g = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(FragPrefab), at, Quaternion.identity);
        g.name = "NPCTest_Frag";
        if (g.TryGetComponent(out Rigidbody rb)) rb.isKinematic = true;
        typeof(VRGrenade).GetMethod("Explode", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(g.GetComponent<VRGrenade>(), null);
    }

    /// <summary>Bom phá cửa của người chơi nổ (BreachCharge.Fire). Cần một frame để NPCWorldListener thấy quả bom.</summary>
    private static BreachCharge PlaceCharge(Vector3 at)
    {
        GameObject g = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(ChargePrefab), at, Quaternion.identity);
        g.name = "NPCTest_Charge";
        if (g.TryGetComponent(out Rigidbody rb)) rb.isKinematic = true;
        return g.GetComponentInChildren<BreachCharge>();
    }

    private static void Detonate(BreachCharge charge) =>
        typeof(BreachCharge).GetMethod("Fire", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(charge, null);

    // ---------- Phản ứng tiếng động ----------

    private static IEnumerator<float> NoiseTest()
    {
        List<Teammate> mates = T.ShowTeammates();
        // Enemy sinh tạm: không có tuyến tuần tra (nghe xong mà đi tuần tiếp thì không phân biệt được với bỏ chỗ đi xem).
        NPC sample = T.EnsureSuspect();
        NPC enemy = sample != null ? Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(T.EnemyPrefabPath), sample.transform.position, Quaternion.identity).GetComponent<NPC>() : null;
        Hostage hostage = T.EnsureHostage();
        if (!T.Check(enemy != null && hostage != null && mates.Count > 0, "có nghi phạm, con tin, đồng đội")) yield break;
        Teammate mate = mates[0];
        foreach (NPCAgentBase a in NPCAgentBase.All.ToList())
            if (a != enemy && a != hostage && a != mate.Npc) a.gameObject.SetActive(false);
        EnemyTactics tactics = EnemyNodeUtils.TacticsOf(enemy);
        mate.Invulnerable = true;
        enemy.SetMaxHealth(100000f);
        yield return 1f;

        // Mỗi lần chỉ bật một người, đứng giữa đường thẳng trống, tiếng động cách dist m ở bên hông.
        var cases = new (string name, GameObject who)[]
        {
            ("Enemy", enemy.gameObject), ("Enemy canh con tin", enemy.gameObject), ("Teammate đi theo", mate.gameObject),
            ("Teammate đứng canh", mate.gameObject), ("Hostage", hostage.gameObject),
        };
        if (!T.Check(TryFindLane(enemy.GetComponent<NavMeshAgent>(), 6f, out Vector3 at, out Vector3 noiseAt), "có đường thẳng 6 m")) yield break;
        foreach (var (name, who) in cases)
        {
            foreach (var a in new[] { enemy.gameObject, hostage.gameObject, mate.gameObject }) a.SetActive(a == who);
            NavMeshAgent agent = who.GetComponent<NavMeshAgent>();
            bool guard = name == "Enemy canh con tin";
            if (who == enemy.gameObject)
            {
                // Con tin đứng cạnh để Enemy có người mà canh.
                hostage.gameObject.SetActive(guard);
                if (guard) H.Warp(hostage, at + Vector3.Cross(Vector3.up, (noiseAt - at).normalized));
                tactics.GuardHostage = guard ? EnemyTactics.GuardMode.Always : EnemyTactics.GuardMode.Never;
                T.Check(tactics.IsGuardingHostage == guard, $"{name}: {(guard ? "đang canh" : "không canh")} con tin");
            }

            foreach (string kind in new[] { "súng người chơi", "lựu đạn nổ", "bom phá cửa", "flash" })
            {
                if (who == hostage.gameObject && kind != "súng người chơi") continue; // nổ gần thì con tin ôm đầu (kiểm tra riêng bên dưới)
                H.Warp(who.transform, at);
                T.MovePlayerAway(at, 45f);
                Vector3 side = noiseAt - at;
                who.transform.rotation = Quaternion.LookRotation(Vector3.Cross(Vector3.up, side)); // tiếng động ở bên hông
                if (who.TryGetComponent(out NPCHearing hearing)) hearing.Consume();
                if (who.TryGetComponent(out NPCLocomotion loco)) loco.ClearAttention();
                if (who == enemy.gameObject)
                {
                    enemy.ForgetTarget();
                    NPCMorale.Of(enemy).SetMoraleValue(1f);
                }
                if (who == mate.gameObject)
                {
                    if (name == "Teammate đi theo") mate.GiveOrder(TeammateOrder.Follow);
                    else mate.GiveOrder(TeammateOrder.HoldAim, at, at + who.transform.forward * 4f + Vector3.up * 1.3f);
                    agent.isStopped = true; // đứng tại chỗ (người chơi ở xa, không chạy theo)
                }
                BreachCharge charge = kind == "bom phá cửa" ? PlaceCharge(noiseAt + Vector3.up * 1.3f) : null;
                yield return 1f;
                if (who == mate.gameObject) agent.isStopped = true;

                NPCNoiseAttention att = who.GetComponent<NPCNoiseAttention>();
                int before = att.AttentionCount;
                Vector3 source = noiseAt + Vector3.up * 1.4f;
                switch (kind)
                {
                    case "súng người chơi": PlayerFires(source, source + side.normalized * 0.5f + Vector3.down * 2f); break; // bắn xuống sàn, chỉ nghe tiếng
                    case "lựu đạn nổ": ExplodeFrag(noiseAt + side.normalized * 1.5f + Vector3.up * 0.3f); break;
                    case "bom phá cửa": Detonate(charge); break;
                    default: T.DetonateFlashbang(noiseAt + Vector3.up * 1.3f); break;
                }
                yield return 0.1f;
                if (kind == "flash" && NPCStun.IsStunnedObject(who))
                {
                    T.Check(true, $"{name} / flash: bị choáng (trong tầm chói)");
                    while (NPCStun.IsStunnedObject(who)) yield return 0.25f;
                    continue;
                }
                T.Check(att.AttentionCount > before, $"{name} / {kind}: có chú ý");
                // Quay nhìn trước rồi mới đi xem: lấy lúc nhìn đúng nhất, đang đi thì mặt theo đường đi.
                bool atLastPoint = who == mate.gameObject && kind == "súng người chơi";
                float nearest = 180f;
                for (float t = 0f; t < 1.9f; t += 0.1f)
                {
                    yield return 0.1f;
                    nearest = Mathf.Min(nearest, NPCConditionUtils.HorizontalAngleTo(who, atLastPoint ? att.LastPoint : source));
                }
                if (who == hostage.gameObject && Flat(who.transform.position - at) > 0.5f)
                {
                    float run = Vector3.Distance(who.transform.position, noiseAt);
                    T.Check(run > side.magnitude, $"{name} / {kind}: bỏ chạy ra xa ({side.magnitude:0.0} -> {run:0.0} m)");
                    continue;
                }
                float off = NPCConditionUtils.HorizontalAngleTo(who, source);
                // Đồng đội nghe người chơi bắn thì nhìn theo hướng người chơi đang chĩa, không nhìn người chơi.
                bool friendly = who == mate.gameObject && kind == "súng người chơi";
                if (friendly) off = NPCConditionUtils.HorizontalAngleTo(who, att.LastPoint);
                if (who == hostage.gameObject && off >= 35f)
                {
                    Animator ha = who.GetComponent<Animator>();
                    AnimatorStateInfo st = ha.GetCurrentAnimatorStateInfo(0);
                    string state = new[] { "Scared", "Locomotion", "CallHelp", "TurnLeft", "TurnRight", "Turn180", "Held", "HitFront" }.FirstOrDefault(x => st.IsName(x)) ?? st.shortNameHash.ToString();
                    T.Log($"      (state {state}, chuyển tiếp {ha.IsInTransition(0)}, chú ý {loco.HasAttention} về {loco.AttentionPoint}, bước xoay {who.GetComponent<NPCStepTurn>()?.StepCount}, sợ {hostage.IsScared}, ôm đầu {hostage.ShouldCower}, chạy {hostage.ShouldFlee})");
                }
                if (who == enemy.gameObject && enemy.IsAlerted) T.Log($"   ({name} / {kind}: vào giao chiến ngay, không đứng nhìn)");
                else T.Check(nearest < 35f, $"{name} / {kind}: quay về phía đó (lệch {nearest:0}°)");
                if (who == mate.gameObject)
                {
                    NPCWeaponHolder gun = who.GetComponentInChildren<NPCWeaponHolder>();
                    T.Check(gun != null && gun.IsAiming, $"{name} / {kind}: giơ súng về phía đó");
                }
                if (who == enemy.gameObject)
                {
                    float far = 0f;
                    for (float t = 0f; t < 5f; t += 0.1f) { far = Mathf.Max(far, Flat(who.transform.position - at)); yield return 0.1f; }
                    if (guard && !tactics.IsGuardingHostage) T.Log($"   ({name} / {kind}: con tin chết vì nổ, không còn ai để canh)");
                    else if (guard) T.Check(far < 0.6f, $"{name} / {kind}: không bỏ chỗ ({far:0.0} m)");
                    // Nổ gần là bị đe dọa: vào giao chiến luôn (biết người chơi ở đâu), không cần đi xem.
                    else T.Check(far > 1.5f || enemy.IsAlerted, $"{name} / {kind}: {(enemy.IsAlerted ? "vào giao chiến" : $"đi xem ({far:0.0} m)")}");
                    if (guard && far >= 0.6f)
                        T.Log($"      ({enemy.name}: canh {tactics.IsGuardingHostage}, giao chiến {enemy.IsAlerted}, waypoint {enemy.WayPoints.Count}, đích {agent.destination}, đang ở {who.transform.position}, " +
                              $"chặn {who.GetComponent<NPCLocomotion>().Blocking}, nhường {who.GetComponent<NPCLocomotion>().IsYielding}, home {tactics.Home})");
                }
                yield return 0.5f;
            }
        }

        // Con tin: lựu đạn nổ gần thì ngồi ôm đầu.
        ExplodeFrag(hostage.transform.position + hostage.transform.right * 7f + Vector3.up * 0.3f);
        yield return 0.3f;
        T.Check(hostage.IsDead || hostage.ShouldCower || hostage.IsScared, "Hostage / lựu đạn nổ gần: hoảng sợ, ôm đầu");

        // Nghe súng của chính mình thì không quay tìm "tiếng súng".
        enemy.gameObject.SetActive(true);
        mate.gameObject.SetActive(false);
        NPCNoiseAttention own = enemy.GetComponent<NPCNoiseAttention>();
        yield return 1f;
        NPCWeaponHolder holder = enemy.GetComponentInChildren<NPCWeaponHolder>();
        int count = own.AttentionCount;
        bool fired = holder != null && holder.Fire(hostage.gameObject, false);
        yield return 0.2f;
        if (fired) T.Check(own.AttentionCount == count, "Enemy: không giật mình vì tiếng súng của chính mình");
        else T.Log("   (bỏ qua súng của chính mình: súng chưa sẵn sàng)");
    }

    // ---------- Hỗ trợ đấu súng ----------

    private static IEnumerator<float> SupportTest()
    {
        List<Teammate> mates = T.ShowTeammates();
        NPC enemy = T.EnsureSuspect();
        if (!T.Check(enemy != null && mates.Count >= 2, "có nghi phạm + 2 đồng đội")) yield break;
        Teammate alpha = mates[0], bravo = mates[1];
        foreach (NPCAgentBase a in NPCAgentBase.All.ToList())
            if (a != enemy && a != alpha.Npc && a != bravo.Npc) a.gameObject.SetActive(false);
        foreach (Teammate t in mates) t.Invulnerable = true;
        enemy.SetMaxHealth(100000f);
        NPCMorale.Of(enemy).enabled = false; // đứng đánh, không đầu hàng / bỏ chạy
        Dummy(enemy);
        T.MovePlayerAway(enemy.transform.position, 45f);
        yield return 1f;

        // ---------- 1. Người chơi bắn Enemy: đồng đội khuất tầm nhìn chạy tới bắn ----------
        NavMeshAgent ea = enemy.GetComponent<NavMeshAgent>();
        if (!T.Check(TryFindArena(ea, out Vector3 arena, out Vector3 playerAt, out Vector3 hide1, out Vector3 hide2, out Vector3? locked), "có chỗ bố trí (2 chỗ khuất tầm nhìn)")) yield break;
        // ---------- 0. Đường tới chỗ địch vướng cửa khoá: không bỏ chỗ chạy tới đứng trước cửa ----------
        if (locked.HasValue)
        {
            H.Warp(enemy, arena);
            bravo.gameObject.SetActive(false);
            H.Warp(alpha, locked.Value);
            alpha.GiveOrder(TeammateOrder.HoldAim, locked.Value, locked.Value + alpha.transform.forward * 4f + Vector3.up * 1.3f);
            yield return 1f;
            for (int i = 0; i < 4; i++)
            {
                PlayerFires(playerAt + Vector3.up * 1.5f, NPCConditionUtils.CenterOf(enemy.gameObject));
                yield return 0.7f;
            }
            T.Check(!alpha.IsSupporting && Flat(alpha.transform.position - locked.Value) < 1f, "cửa khoá chặn đường: Alpha ở lại chỗ");
            for (float t = 0f; t < 12f && SquadSupport.IsContact(enemy); t += 0.25f) yield return 0.25f;
        }
        else T.Log("   (bỏ qua cửa khoá: quanh đây không có)");

        H.Warp(enemy, arena);
        bravo.gameObject.SetActive(false);
        H.Warp(alpha, hide1);
        alpha.GiveOrder(TeammateOrder.HoldAim, hide1, hide1 + alpha.transform.forward * 4f + Vector3.up * 1.3f);
        yield return 1.5f;
        T.Check(!alpha.HasEnemyTarget, "trước khi nổ súng: Alpha chưa biết có địch");
        float started = Time.time;
        NPCWeaponHolder alphaGun = alpha.GetComponentInChildren<NPCWeaponHolder>();
        Vector3 eye = playerAt + Vector3.up * 1.5f;
        float nextShot = 0f, supportAt = -1f, firedAt = -1f, maxSpeed = 0f;
        var trace = new List<string>();
        for (float t = 0f; t < 30f && firedAt < 0f; t += 0.1f)
        {
            if (Time.time >= nextShot && t < 20f) { PlayerFires(eye, NPCConditionUtils.CenterOf(enemy.gameObject)); nextShot = Time.time + 0.8f; }
            if (supportAt < 0f && alpha.IsSupporting) supportAt = Time.time - started;
            if (Mathf.RoundToInt(t * 10f) % 15 == 0) trace.Add(Where(alpha.Npc, t));
            maxSpeed = Mathf.Max(maxSpeed, alpha.GetComponent<NPCLocomotion>().CurrentSpeed);
            if (alphaGun.LastFireTime > started) firedAt = alphaGun.LastFireTime - started;
            yield return 0.1f;
        }
        T.Check(supportAt >= 0f && supportAt < 1f, $"người chơi bắn Enemy: Alpha được gọi (sau {supportAt:0.0} s)");
        if (Flat(alpha.transform.position - hide1) > 4f) T.Check(maxSpeed > 1.8f, $"Alpha chạy tới ({maxSpeed:0.0} m/s)");
        if (!T.Check(firedAt >= 0f, $"Alpha tới nơi và bắn Enemy (sau {firedAt:0.0} s, đi {Flat(alpha.transform.position - hide1):0.0} m)")) { Explain(alpha.Npc, enemy); foreach (string line in trace) T.Log(line); }
        T.Check(!alpha.BlocksOthersFire(alpha.transform.position, NPCConditionUtils.CenterOf(enemy.gameObject)) || Flat(playerAt - enemy.transform.position) < 1f,
            "Alpha không đứng chắn đường bắn của người khác");

        // ---------- 2. Một đồng đội đụng địch: người kia tới ----------
        bravo.gameObject.SetActive(true);
        yield return 0.2f;
        H.Warp(bravo, hide2);
        bravo.GiveOrder(TeammateOrder.HoldAim, hide2, hide2 + bravo.transform.forward * 4f + Vector3.up * 1.3f);
        NPCWeaponHolder bravoGun = bravo.GetComponentInChildren<NPCWeaponHolder>();
        started = Time.time;
        supportAt = firedAt = -1f;
        for (float t = 0f; t < 30f && firedAt < 0f; t += 0.1f)
        {
            if (supportAt < 0f && bravo.IsSupporting) supportAt = Time.time - started;
            if (bravoGun.LastFireTime > started) firedAt = bravoGun.LastFireTime - started;
            yield return 0.1f;
        }
        T.Check(alphaGun.LastFireTime > started - 2f, "Alpha vẫn đang bắn Enemy");
        T.Check(supportAt >= 0f && supportAt < 1.5f, $"Alpha đụng địch: Bravo được gọi (sau {supportAt:0.0} s)");
        if (!T.Check(firedAt >= 0f, $"Bravo tới nơi và bắn Enemy (sau {firedAt:0.0} s, đi {Flat(bravo.transform.position - hide2):0.0} m)")) Explain(bravo.Npc, enemy);

        // ---------- 3. Hết địch: người đứng canh quay về chỗ ----------
        enemy.gameObject.SetActive(false);
        for (float t = 0f; t < 20f && (Flat(alpha.transform.position - hide1) > 1.4f || Flat(bravo.transform.position - hide2) > 1.4f); t += 0.25f) yield return 0.25f;
        T.Check(Flat(alpha.transform.position - hide1) <= 1.5f, $"hết địch: Alpha quay về chỗ canh (lệch {Flat(alpha.transform.position - hide1):0.0} m)");
        T.Check(Flat(bravo.transform.position - hide2) <= 1.5f, $"hết địch: Bravo quay về chỗ canh (lệch {Flat(bravo.transform.position - hide2):0.0} m)");

        // ---------- 4. Enemy bị bắn: Enemy gần đó tới hỗ trợ, trừ người canh con tin ----------
        enemy.gameObject.SetActive(true);
        H.Warp(enemy, arena);
        Dummy(enemy);
        alpha.gameObject.SetActive(false);
        bravo.gameObject.SetActive(false); // đang đứng đúng chỗ sắp sinh người canh
        yield return 0.2f;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(T.EnemyPrefabPath);
        NPC helper = Object.Instantiate(prefab, hide1, Quaternion.identity).GetComponent<NPC>();
        NPC guard = Object.Instantiate(prefab, hide2, Quaternion.identity).GetComponent<NPC>();
        helper.name = "NPCTest_Helper";
        guard.name = "NPCTest_Guard";
        var hostagePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(T.HostagePrefabPath);
        Vector3 beside = NavMesh.SamplePosition(hide2 + guard.transform.right * 1.2f, out NavMeshHit hh, 1.5f, NavMesh.AllAreas) ? hh.position : hide2;
        Hostage held = Object.Instantiate(hostagePrefab, beside, Quaternion.identity).GetComponent<Hostage>();
        held.name = "NPCTest_Hostage";
        yield return 1f;
        EnemyTactics helperTactics = EnemyNodeUtils.TacticsOf(helper), guardTactics = EnemyNodeUtils.TacticsOf(guard);
        helperTactics.GuardHostage = EnemyTactics.GuardMode.Never;
        guardTactics.GuardHostage = EnemyTactics.GuardMode.Auto;
        guardTactics.CanTakeHostage = false;
        foreach (NPC n in new[] { helper, guard })
        {
            n.SetMaxHealth(100000f);
            NPCMorale.Of(n).SetMoraleValue(1f);
            n.ForgetTarget();
        }
        T.Check(guardTactics.IsGuardingHostage && guardTactics.GuardedHostage == held, "Auto: Enemy đứng cạnh con tin là người canh");
        T.Check(helperTactics.MaySupport && !guardTactics.MaySupport, "người canh con tin không thuộc diện đi hỗ trợ");

        H.Warp(bravo.transform, playerAt); // đồng đội làm người bắn Enemy
        bravo.gameObject.SetActive(true);
        H.Warp(bravo, playerAt);
        H.Freeze(bravo);
        Vector3 guardAt = guard.transform.position, helperAt = helper.transform.position;
        NPCWeaponHolder helperGun = helper.GetComponentInChildren<NPCWeaponHolder>();
        started = Time.time;
        float guardMoved = 0f, noticedAt = -1f;
        var helperTrace = new List<string>();
        float nextTrace = 0f;
        bool guardSawCop = false;
        var guardTrace = new List<string>();
        firedAt = -1f;
        nextShot = 0f;
        for (float t = 0f; t < 30f && firedAt < 0f; t += 0.1f)
        {
            if (Time.time >= nextShot)
            {
                enemy.ApplyDamage(DamageInfo.Bullet(10f, NPCConditionUtils.EyeOf(bravo.gameObject), bravo.gameObject));
                nextShot = Time.time + 1f;
            }
            guardSawCop |= guard.CanSeeTarget;
            if (t >= nextTrace) { helperTrace.Add(Where(helper, t)); nextTrace = t + (t < 12f ? 1f : 3f); }
            if (guardTrace.Count < 12 && Flat(guard.transform.position - guardAt) > 0.5f) guardTrace.Add(Where(guard, t));
            guardMoved = Mathf.Max(guardMoved, Flat(guard.transform.position - guardAt));
            if (noticedAt < 0f && helperTactics.LastSupportTime > started) noticedAt = helperTactics.LastSupportTime - started;
            if (helperGun.LastFireTime > started) firedAt = helperGun.LastFireTime - started;
            yield return 0.1f;
        }
        T.Check(noticedAt >= 0f && noticedAt < 1.5f, $"Enemy bị bắn: Enemy gần đó nhận lời (sau {noticedAt:0.0} s)");
        if (!T.Check(firedAt >= 0f, $"Enemy gần đó tới và bắn trả (sau {firedAt:0.0} s, đi {Flat(helper.transform.position - helperAt):0.0} m)"))
        {
            Explain(helper, bravo.Npc);
            foreach (string line in helperTrace) T.Log(line);
            for (int i = 0; i < 15; i++) { yield return 0.2f; T.Log(Detail(helper)); }
        }
        // Tự nó nhìn thấy cảnh sát thì được đánh / đuổi: chỉ cấm bỏ chỗ đi hỗ trợ.
        if (!T.Check(guardTactics.LastSupportTime < started && (guardMoved < 1f || guardSawCop), $"người canh con tin ở lại ({guardMoved:0.0} m; canh {guardTactics.IsGuardingHostage}, tự thấy địch {guardSawCop}, giao chiến {guard.IsAlerted}, con tin cách {Vector3.Distance(held.transform.position, guard.transform.position):0.0} m)"))
            foreach (string line in guardTrace) T.Log(line);
    }

    // ---------- Tiện ích ----------

    private static string DoorOf(NPC who) =>
        who.TryGetComponent(out NPCDoorPassage p) && p.WaitingDoor != null
            ? $"{p.WaitingDoor.name} {p.WaitingDoor.State} {p.WaitingDoor.Angle:0}° đang quay {p.WaitingDoor.IsMoving}" : "-";

    private static string Where(NPC who, float t)
    {
        var agent = who.GetComponent<NavMeshAgent>();
        var doors = who.GetComponent<NPCDoorPassage>();
        Teammate mate = who.GetComponent<Teammate>();
        DoorController door = doors != null ? doors.WaitingDoor : null;
        return $"         {t,4:0.0} s: {who.transform.position}, thấy {who.CanSeeTarget}, giao chiến {who.IsAlerted}, hỗ trợ {(mate != null && mate.IsSupporting)}, đường {agent.hasPath}/{agent.pathStatus} còn {agent.remainingDistance:0.0} m tới {agent.destination}, " +
               $"dừng {agent.isStopped}, chặn {who.GetComponent<NPCLocomotion>().Blocking}, cửa {(door != null ? $"{door.State} {door.Angle:0}°" : "-")}";
    }

    /// <summary>Ghi vì sao who chưa bắn được target (chỉ khi FAIL).</summary>
    private static void Explain(NPC who, NPC target)
    {
        var agent = who.GetComponent<NavMeshAgent>();
        var loco = who.GetComponent<NPCLocomotion>();
        NPCWeaponHolder gun = who.GetComponentInChildren<NPCWeaponHolder>();
        Teammate mate = who.GetComponent<Teammate>();
        T.Log($"      ({who.name} ở {who.transform.position}, địch {target.name} ở {target.transform.position}: mục tiêu {(who.Target != null ? who.Target.name : "-")}, thấy {who.CanSeeTarget}, " +
              $"giao chiến {who.IsAlerted}, đường thấy {NPCConditionUtils.HasLineOfSight(who.gameObject, target.gameObject)}, góc {NPCConditionUtils.HorizontalAngleTo(who.gameObject, target.transform.position):0}°, " +
              $"hỗ trợ {(mate != null ? mate.IsSupporting : false)}, đường đi {agent.hasPath}/{agent.pathStatus} đích {agent.destination} còn {agent.remainingDistance:0.0} m dừng {agent.isStopped}, " +
              $"chặn {loco.Blocking}, cửa {DoorOf(who)}, súng {(gun != null ? $"có {gun.HasWeapon} hết đạn {gun.IsOutOfAmmo} ngắm {gun.IsAiming} thay {gun.IsReloading} ném {gun.IsThrowing} vướng {gun.IsFireObstructed} ({gun.LineOfFireBlock}) vào nòng {gun.IsAimSettledOn(target.gameObject)}" : "-")}, ngồi {who.IsCrouching}, graph {T.GraphOn(who)})");
        T.Log($"      (thân: tốc độ {loco.Velocity.magnitude:0.00}, agent muốn {agent.desiredVelocity.magnitude:0.00} tới {agent.steeringTarget}, đang xoay {loco.IsTurning}, bị đẩy {loco.LastSolidPush}, gỡ kẹt {loco.IsUnsticking}, " +
              $"lệch agent {Vector3.Distance(agent.nextPosition, who.transform.position):0.00}, chạm {Touching(who)})");
    }

    private static string Detail(NPC who)
    {
        var agent = who.GetComponent<NavMeshAgent>();
        var loco = who.GetComponent<NPCLocomotion>();
        NPCWeaponHolder gun = who.GetComponentInChildren<NPCWeaponHolder>();
        EnemyCover cover = EnemyCover.Of(who);
        var anim = who.GetComponent<Animator>();
        var avoid = who.GetComponentInChildren<NPCWeaponWallAvoid>();
        bool drawn = who.GetComponentsInChildren<SkinnedMeshRenderer>().Any(r => r.isVisible);
        return $"            [camera thấy {drawn}, súng vướng {avoid.Blocked}, hạ {avoid.LowerAngle:0}°, kéo {avoid.Pull:0.00}] {who.transform.position} tốc độ {loco.Velocity.magnitude:0.00} muốn {agent.desiredVelocity.magnitude:0.00} đích {agent.destination} đường {agent.hasPath} chờ {agent.pathPending} dừng {agent.isStopped} " +
               $"ngắm {gun.IsAiming} chắn {gun.LineOfFireBlock} vướng {gun.IsFireObstructed} thay {gun.IsReloading} nấp {(cover != null && cover.IsInCover)} ngồi {who.IsCrouching} xoay {loco.IsTurning} choáng {NPCStun.IsStunnedObject(who.gameObject)} " +
               $"state {anim.GetCurrentAnimatorStateInfo(0).shortNameHash} MoveY {anim.GetFloat("MoveY"):0.00}";
    }

    /// <summary>Vật đang chạm thân who (tìm chỗ bị kẹt).</summary>
    private static string Touching(NPC who)
    {
        Vector3 p = who.transform.position;
        var names = Physics.OverlapCapsule(p + Vector3.up * 0.7f, p + Vector3.up * 1.5f, 0.4f, ~0, QueryTriggerInteraction.Ignore)
            .Where(c => !c.transform.IsChildOf(who.transform)).Select(c => $"{c.name}{(c.gameObject.isStatic ? "*" : "")}").Distinct().Take(6);
        return string.Join(", ", names);
    }

    /// <summary>Đứng yên làm bia nhưng vẫn cầm súng (đồng đội được phép bắn).</summary>
    private static void Dummy(NPC npc)
    {
        if (npc.TryGetComponent(out BehaviorGraphAgent g)) { g.End(); g.enabled = false; }
        if (npc.TryGetComponent(out NavMeshAgent a) && a.enabled && a.isOnNavMesh) a.ResetPath();
    }

    /// <summary>
    /// Chỗ cho Enemy có: một điểm nhìn thấy nó cách 4 - 7 m (người bắn), và 2 điểm khuất tầm nhìn đi bộ tới được trong 5 - 16 m.
    /// </summary>
    private static bool TryFindArena(NavMeshAgent agent, out Vector3 enemy, out Vector3 shooter, out Vector3 hide1, out Vector3 hide2, out Vector3? locked)
    {
        locked = null;
        enemy = shooter = hide1 = hide2 = default;
        Vector3 origin = agent.transform.position;
        var path = new NavMeshPath();
        var random = new System.Random(7);
        for (int i = 0; i < 400; i++)
        {
            Vector3 p = origin + new Vector3((float)random.NextDouble() * 24f - 12f, 0f, (float)random.NextDouble() * 24f - 12f);
            if (!NavMesh.SamplePosition(p, out NavMeshHit e, 0.5f, agent.areaMask) || Mathf.Abs(e.position.y - origin.y) > 0.8f) continue;
            if (NearDoor(e.position)) continue; // đứng sau cánh cửa mở thì không ai bắn tới được
            Vector3? see = null;
            locked = null;
            var hidden = new List<Vector3>();
            for (int k = 0; k < 60 && (see == null || hidden.Count < 6); k++)
            {
                float r = 4f + (float)random.NextDouble() * 9f, a = (float)random.NextDouble() * 360f;
                if (!NavMesh.SamplePosition(e.position + Quaternion.Euler(0f, a, 0f) * Vector3.forward * r, out NavMeshHit q, 0.5f, agent.areaMask)) continue;
                if (Mathf.Abs(q.position.y - e.position.y) > 0.8f || NearDoor(q.position)) continue;
                bool visible = !Physics.Linecast(q.position + Vector3.up * 1.5f, e.position + Vector3.up * 1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                if (visible)
                {
                    // Đi bộ tới được (lòng bồn tắm cũng có NavMesh nhưng tách rời).
                    if (see == null && r < 7f && NavMesh.CalculatePath(q.position, e.position, agent.areaMask, path)
                        && path.status == NavMeshPathStatus.PathComplete) see = q.position;
                    continue;
                }
                if (!NavMesh.CalculatePath(q.position, e.position, agent.areaMask, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                if (NPCDoorUtils.CrossesLockedDoor(path)) { locked ??= q.position; continue; }
                float len = 0f;
                for (int c = 1; c < path.corners.Length; c++) len += Vector3.Distance(path.corners[c - 1], path.corners[c]);
                // Hai người không đứng chắn đường nhau (lối hẹp thì người sau không qua được).
                if (len < 5f || len > 16f || hidden.Any(h => Vector3.Distance(h, q.position) < 4f || Passes(path.corners, h))) continue;
                hidden.Add(q.position);
            }
            if (see == null) continue;
            hidden.RemoveAll(h => !Physics.Linecast(h + Vector3.up * 1.5f, see.Value + Vector3.up * 1.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore));
            if (hidden.Count < 2) continue;
            if (!NavMesh.CalculatePath(hidden[0], e.position, agent.areaMask, path) || Passes(path.corners, hidden[1])) continue;
            enemy = e.position;
            shooter = see.Value;
            hide1 = hidden[0];
            hide2 = hidden[1];
            return true;
        }
        return false;
    }

    private static bool Passes(Vector3[] corners, Vector3 p)
    {
        for (int i = 1; i < corners.Length; i++)
        {
            Vector3 ab = corners[i] - corners[i - 1];
            float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - corners[i - 1], ab) / ab.sqrMagnitude) : 0f;
            if (Vector3.Distance(p, corners[i - 1] + ab * t) < 1.3f) return true;
        }
        return false;
    }

    private static bool NearDoor(Vector3 p) =>
        DoorController.All.Any(d => d != null && Mathf.Abs(d.transform.position.y - p.y) < 1.5f
                                    && Flat(d.transform.TransformPoint(d.HingeLocalPosition + Vector3.right * (0.5f * d.LeafAxisSign)) - p) < 2f);

    /// <summary>Đường thẳng dài length m trên NavMesh quanh agent, tiếng động từ đầu kia tới tai không bị chắn.</summary>
    private static bool TryFindLane(NavMeshAgent agent, float length, out Vector3 from, out Vector3 to)
    {
        Vector3 origin = agent.transform.position;
        for (float r = 0f; r <= 14f; r += 1f)
            for (int i = 0; i < 360; i += 30)
            {
                if (!NavMesh.SamplePosition(origin + Quaternion.Euler(0f, i, 0f) * Vector3.forward * r, out NavMeshHit s, 0.4f, agent.areaMask)) continue;
                if (Mathf.Abs(s.position.y - origin.y) > 1f) continue;
                for (int k = 0; k < 360; k += 15)
                {
                    Vector3 dir = Quaternion.Euler(0f, k, 0f) * Vector3.forward;
                    if (!NavMesh.SamplePosition(s.position + dir * length, out NavMeshHit e, 0.3f, agent.areaMask)) continue;
                    if (NavMesh.Raycast(s.position, e.position, out _, agent.areaMask)) continue;
                    if (Physics.Linecast(s.position + Vector3.up * 1.5f, e.position + Vector3.up * 1.3f, out RaycastHit hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                        && hit.collider.GetComponentInParent<NPCAgentBase>() == null) continue;
                    from = s.position;
                    to = e.position;
                    return true;
                }
            }
        from = to = origin;
        return false;
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
}
