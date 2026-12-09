using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode:
/// Death.HitFirst: Enemy, Hostage, Teammate trúng đạn chết -> phát anim trúng đạn cho xong rồi mới phát anim chết
///   (đang IsDying, anim chết chưa chạy khi anim trúng đạn chưa xong). Chết vì nổ thì chết ngay.
/// Morale.Slider: thanh Morale trong Inspector: morale lúc vào màn = giá trị thanh; đang Play kéo thanh là đổi morale.
/// </summary>
[InitializeOnLoad]
public static class HitDeathPlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";
    private const string HostagePrefab = "Assets/Prefabs/NPC/Hostage.prefab";

    private static readonly int[] DieStates =
    {
        Animator.StringToHash("DieFront"), Animator.StringToHash("DieBack"), Animator.StringToHash("DieLeft"), Animator.StringToHash("DieRight"),
        Animator.StringToHash("ComplyDieFront"), Animator.StringToHash("ComplyDieBack"), Animator.StringToHash("ComplyDieLeft"), Animator.StringToHash("ComplyDieRight"),
    };

    static HitDeathPlayModeTests()
    {
        T.Register("Death.HitFirst", HitFirst, 120f, true);
        T.Register("Morale.Slider", MoraleSlider, 60f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/Death - Hit Anim Before Die")]
    private static void RunHit() => T.Run("Death.HitFirst");

    [MenuItem("Tools/VR SWAT/Tests/Morale - Inspector Slider")]
    private static void RunMorale() => T.Run("Morale.Slider");

    private static IEnumerator<float> HitFirst()
    {
        List<Teammate> mates = T.ShowTeammates();
        Vector3 anchor = mates.Count > 0 ? mates[0].transform.position : Camera.main.transform.position;
        foreach (Teammate m in mates.Skip(1)) m.gameObject.SetActive(false);
        T.MovePlayerAway(anchor, 40f);
        Vector3 shooter = anchor + Vector3.forward * 6f + Vector3.up * 1.5f;

        // Enemy đứng, Enemy đầu hàng (quỳ), Hostage đứng, Hostage đầu hàng, Teammate.
        var subjects = new List<(string label, Component who)>();
        NPC e1 = Spawn(EnemyPrefab, anchor + Vector3.right * 4f)?.GetComponent<NPC>();
        NPC e2 = Spawn(EnemyPrefab, anchor + Vector3.right * 8f)?.GetComponent<NPC>();
        Hostage h1 = Spawn(HostagePrefab, anchor - Vector3.right * 4f)?.GetComponent<Hostage>();
        Hostage h2 = Spawn(HostagePrefab, anchor - Vector3.right * 8f)?.GetComponent<Hostage>();
        if (!T.Check(e1 != null && e2 != null && h1 != null && h2 != null, "sinh 2 Enemy + 2 Hostage")) yield break;
        // Đồng đội chỉ là đối tượng test (bị bắn cuối cùng): tắt graph để nó không tự bắn "Enemy đứng" (còn cầm súng).
        if (mates.Count > 0 && mates[0].TryGetComponent(out Unity.Behavior.BehaviorGraphAgent mg)) mg.enabled = false;
        yield return 1.5f;
        foreach (Component c in new Component[] { e1, e2, h1, h2 })
            if (c.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent g)) g.enabled = false; // đứng yên, không bắn / chạy
        // Morale tắt Update nhưng lệnh hô của đồng đội đang bật (ReceiveComplianceOrder) vẫn tới: đặt morale tối đa để
        // "Enemy đứng" không đầu hàng theo khi thấy e2 đầu hàng + bị hô.
        if (e1.MoraleComponent != null)
        {
            e1.MoraleComponent.SetMoraleValue(1f);
            e1.MoraleComponent.enabled = false;
        }
        e2.Surrender();
        h2.Surrender();
        yield return 3f;
        T.Check(!e1.IsSurrendered, "Enemy đứng: chưa đầu hàng (morale tối đa)");
        subjects.Add(("Enemy đứng", e1));
        subjects.Add(("Enemy đầu hàng", e2));
        subjects.Add(("Hostage đứng", h1));
        subjects.Add(("Hostage đầu hàng", h2));
        if (mates.Count > 0)
        {
            mates[0].Invulnerable = false;
            subjects.Add(("Teammate", mates[0]));
        }

        foreach ((string label, Component who) in subjects)
        {
            Animator anim = who.GetComponentInChildren<Animator>();
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (!T.Check(!IsDead(who), $"{label}: còn sống trước khi bị bắn")) continue;
            float t0 = Time.time;
            Kill(who, shooter, true);
            float hitSeen = -1f, hitEnd = -1f, dieAt = -1f;
            bool dyingSeen = false;
            for (float t = 0f; t < 5f; t += 0f)
            {
                yield return 0f;
                t = Time.time - t0;
                dyingSeen |= IsDying(who);
                float hp = NPCHitReaction.HitProgress(anim);
                if (hp >= 0f && hitSeen < 0f) hitSeen = t;
                if (hp >= NPCHitReaction.EndTime && hitEnd < 0f) hitEnd = t;
                if (InDie(anim)) { dieAt = t; break; }
            }
            T.Log($"   (thông tin) {label}: anim trúng đạn từ {hitSeen:0.00} s, xong {hitEnd:0.00} s, anim chết từ {dieAt:0.00} s");
            T.Check(IsDead(who), $"{label}: chết");
            T.Check(hitSeen >= 0f && dyingSeen, $"{label}: phát anim trúng đạn trước (IsDying)");
            T.Check(dieAt >= 0f && (hitEnd < 0f || dieAt >= hitEnd - 0.05f) && dieAt > hitSeen + 0.3f,
                $"{label}: anim chết chỉ chạy sau khi anim trúng đạn xong (chết lúc {dieAt:0.00} s)");
        }

        // Bị bắn chết khi đang thả súng (SurrenderStand, trước khi quỳ hẳn): vẫn phát anim trúng đạn (ComplyHitX) rồi mới chết.
        NPC e4 = Spawn(EnemyPrefab, anchor + Vector3.forward * 8f)?.GetComponent<NPC>();
        if (T.Check(e4 != null, "sinh Enemy (đang thả súng)"))
        {
            yield return 1.5f;
            if (e4.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent g4)) g4.enabled = false;
            Animator a4 = e4.GetComponentInChildren<Animator>();
            a4.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            e4.Surrender();
            yield return 0.6f; // đang giữa anim thả súng (2.9 s)
            float t0 = Time.time;
            Kill(e4, shooter, true);
            float hitSeen = -1f, dieAt = -1f;
            bool dyingSeen = false;
            for (float t = 0f; t < 5f; t = Time.time - t0)
            {
                yield return 0f;
                dyingSeen |= e4.IsDying;
                if (NPCHitReaction.HitProgress(a4) >= 0f && hitSeen < 0f) hitSeen = Time.time - t0;
                if (InDie(a4)) { dieAt = Time.time - t0; break; }
            }
            T.Log($"   (thông tin) Enemy đang thả súng: anim trúng đạn từ {hitSeen:0.00} s, anim chết từ {dieAt:0.00} s");
            T.Check(hitSeen >= 0f && hitSeen < 0.3f && dyingSeen, "Enemy đang thả súng: phát anim trúng đạn trước (IsDying)");
            T.Check(dieAt > hitSeen + 0.3f, $"Enemy đang thả súng: anim chết sau anim trúng đạn (chết lúc {dieAt:0.00} s)");
        }

        // Chết vì nổ: chết ngay, không chờ anim trúng đạn.
        NPC e3 = Spawn(EnemyPrefab, anchor + Vector3.forward * 4f)?.GetComponent<NPC>();
        if (e3 != null)
        {
            yield return 1.5f;
            Animator a3 = e3.GetComponentInChildren<Animator>();
            a3.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            float t0 = Time.time;
            Kill(e3, shooter, false);
            float dieAt = -1f;
            for (float t = 0f; t < 2f; t = Time.time - t0) { yield return 0f; if (InDie(a3)) { dieAt = Time.time - t0; break; } }
            T.Check(dieAt >= 0f && dieAt < 0.4f, $"Enemy chết vì nổ: phát anim chết ngay ({dieAt:0.00} s)");
        }
    }

    private static IEnumerator<float> MoraleSlider()
    {
        T.ShowTeammates().ForEach(m => m.gameObject.SetActive(false));
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefab);
        var pm = prefab.GetComponent<NPCMorale>();
        var pso = new SerializedObject(pm);
        // Có Stats (ScriptableObject) thì morale lúc vào màn lấy từ Stats.
        float prefabMorale = pm.Stats != null ? pm.Stats.Morale : pso.FindProperty("_morale").floatValue;
        bool random = pm.Stats != null ? pm.Stats.RandomStartMorale : pso.FindProperty("_randomStartMorale").boolValue;
        T.Check(pso.FindProperty("_morale") != null, $"NPCMorale có thanh Morale (prefab = {prefabMorale:0.00}, random = {random})");
        NPC e = Spawn(EnemyPrefab, Camera.main.transform.position + Vector3.forward * 30f)?.GetComponent<NPC>();
        if (!T.Check(e != null, "sinh Enemy")) yield break;
        yield return 0.5f;
        NPCMorale m = e.GetComponent<NPCMorale>();
        if (!random) T.Check(Mathf.Abs(m.Morale - prefabMorale) < 0.02f, $"vào màn: morale = thanh Morale ({m.Morale:0.00})");
        var so = new SerializedObject(m);
        so.Update();
        so.FindProperty("_morale").floatValue = 0.2f;
        so.ApplyModifiedProperties(); // như kéo thanh trong Inspector (gọi OnValidate)
        yield return 0.2f;
        T.Check(Mathf.Abs(m.Morale - 0.2f) < 0.01f && m.State == MoraleState.Panicked, $"kéo thanh về 0.2: morale {m.Morale:0.00}, {m.State}");
        T.Check(Mathf.Abs(m.BaseMorale - 0.2f) < 0.01f, $"mức hồi phục theo thanh ({m.BaseMorale:0.00})");
        m.Pressure(0.1f, "test");
        so.Update();
        T.Check(Mathf.Abs(so.FindProperty("_morale").floatValue - m.Morale) < 0.001f, $"thanh chạy theo morale thật ({so.FindProperty("_morale").floatValue:0.00})");
        so.FindProperty("_morale").floatValue = 0.9f;
        so.ApplyModifiedProperties();
        yield return 0.2f;
        T.Check(Mathf.Abs(m.Morale - 0.9f) < 0.01f && m.State == MoraleState.Aggressive, $"kéo thanh lên 0.9: morale {m.Morale:0.00}, {m.State}");
    }

    // ---------- Tiện ích ----------

    private static void Kill(Component who, Vector3 from, bool bullet)
    {
        DamageInfo info = bullet ? DamageInfo.Bullet(100000f, from) : DamageInfo.Explosion(100000f, from);
        if (who is Teammate tm) tm.Npc.ApplyDamage(info);
        else if (who is NPC n) n.ApplyDamage(info);
        else if (who is Hostage h) h.ApplyDamage(info);
    }

    private static bool IsDead(Component who) => who is Teammate tm ? tm.IsDead : who is NPC n ? n.IsDead : who is Hostage h && h.IsDead;

    private static bool IsDying(Component who) =>
        who is Teammate tm ? tm.Npc.IsDying : who is NPC n ? n.IsDying : who is Hostage h && h.IsDying;

    private static bool InDie(Animator a)
    {
        AnimatorStateInfo info = a.IsInTransition(0) ? a.GetNextAnimatorStateInfo(0) : a.GetCurrentAnimatorStateInfo(0);
        return System.Array.IndexOf(DieStates, info.shortNameHash) >= 0;
    }

    private static GameObject Spawn(string path, Vector3 near)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null || !NavMesh.SamplePosition(near, out NavMeshHit hit, 3f, NavMesh.AllAreas)) return null;
        GameObject go = Object.Instantiate(prefab, hit.position, Quaternion.identity);
        go.name = "NPCTest_" + prefab.name;
        return go;
    }
}
