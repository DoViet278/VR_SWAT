using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: Idle.Random — Enemy, Hostage, Teammate (đứng canh HoldAim) đứng im thì phát idle ngẫu nhiên:
/// có phát, nhiều idle khác nhau, không lặp liền một idle, thân không trôi khỏi chỗ, hết idle về Locomotion
/// (đồng đội giơ súng lại). Đang phát idle mà có lệnh đi thì cắt ngay và đi.
/// </summary>
[InitializeOnLoad]
public static class IdleVarietyPlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";
    private const string HostagePrefab = "Assets/Prefabs/NPC/Hostage.prefab";
    private static readonly int LocomotionHash = Animator.StringToHash("Locomotion");

    static IdleVarietyPlayModeTests() => T.Register("Idle.Random", Test, 150f, true);

    [MenuItem("Tools/VR SWAT/Tests/Idle - Random Idles")]
    private static void Run() => T.Run("Idle.Random");

    private static IEnumerator<float> Test()
    {
        List<Teammate> mates = T.ShowTeammates();
        if (!T.Check(mates.Count > 0, "scene có đồng đội")) yield break;
        Teammate mate = mates[0];
        foreach (Teammate m in mates.Skip(1)) m.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        foreach (NPC n in NPC.Active.Where(n => n != null && n.GetComponent<Teammate>() == null).ToList()) n.gameObject.SetActive(false);
        Vector3 anchor = mate.transform.position;
        T.MovePlayerAway(anchor, 45f);

        NPC enemy = Spawn(EnemyPrefab, anchor + Vector3.right * 20f)?.GetComponent<NPC>();
        Hostage hostage = Spawn(HostagePrefab, anchor - Vector3.right * 20f)?.GetComponent<Hostage>();
        if (!T.Check(enemy != null && hostage != null, "sinh Enemy + Hostage")) yield break;
        mate.Invulnerable = true;
        mate.GiveOrder(TeammateOrder.HoldAim, mate.transform.position, mate.transform.position + mate.transform.forward * 3f + Vector3.up * 1.3f);
        yield return 2f;

        var subjects = new (string label, Component who)[] { ("Enemy", enemy), ("Hostage", hostage), ("Teammate", mate) };
        var idles = new Dictionary<Component, NPCIdleVariety>();
        foreach ((string label, Component who) in subjects)
        {
            NPCIdleVariety iv = who.GetComponent<NPCIdleVariety>();
            if (!T.Check(iv != null && iv.Count >= 2, $"{label}: có NPCIdleVariety, controller có {iv?.Count ?? 0} idle")) yield break;
            var so = new SerializedObject(iv);
            so.FindProperty("_interval").vector2Value = new Vector2(0.8f, 1.5f); // test nhanh
            so.ApplyModifiedProperties();
            idles[who] = iv;
            who.GetComponentInChildren<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }

        var seq = subjects.ToDictionary(s => s.who, _ => new List<int>());
        var start = subjects.ToDictionary(s => s.who, s => s.who.transform.position);
        var maxDrift = subjects.ToDictionary(s => s.who, _ => 0f);
        var backToLoco = subjects.ToDictionary(s => s.who, _ => 0);
        var aimBack = 0;
        var prevPlaying = subjects.ToDictionary(s => s.who, _ => -1);
        NPCWeaponHolder mateGun = mate.GetComponentInChildren<NPCWeaponHolder>();
        float end = Time.time + 40f;
        while (Time.time < end)
        {
            yield return 0.1f;
            foreach ((string label, Component who) in subjects)
            {
                NPCIdleVariety iv = idles[who];
                int p = iv.Playing;
                if (p >= 0 && p != prevPlaying[who]) seq[who].Add(p);
                if (p < 0 && prevPlaying[who] >= 0)
                {
                    Animator a = who.GetComponentInChildren<Animator>();
                    AnimatorStateInfo info = a.IsInTransition(0) ? a.GetNextAnimatorStateInfo(0) : a.GetCurrentAnimatorStateInfo(0);
                    if (info.shortNameHash == LocomotionHash) backToLoco[who]++;
                }
                if (who == mate && p < 0 && prevPlaying[who] < 0 && seq[who].Count > 0 && mateGun != null && mateGun.IsAiming) aimBack++;
                prevPlaying[who] = p;
                maxDrift[who] = Mathf.Max(maxDrift[who], Flat(who.transform.position - start[who]));
            }
        }
        foreach ((string label, Component who) in subjects)
        {
            List<int> s = seq[who];
            T.Log($"   (thông tin) {label}: phát {s.Count} lần, thứ tự [{string.Join(", ", s)}]");
            T.Check(s.Count >= 3, $"{label}: đứng im thì phát idle ngẫu nhiên ({s.Count} lần trong 40 s)");
            T.Check(s.Distinct().Count() >= 2, $"{label}: nhiều idle khác nhau ({s.Distinct().Count()} loại)");
            bool repeat = false;
            for (int i = 1; i < s.Count; i++) repeat |= s[i] == s[i - 1];
            T.Check(!repeat, $"{label}: không lặp liền một idle");
            T.Check(backToLoco[who] >= 1, $"{label}: hết idle về Locomotion");
            T.Check(maxDrift[who] < 0.05f, $"{label}: thân không trôi khỏi chỗ đứng ({maxDrift[who]:0.000} m)");
        }
        T.Check(aimBack > 0, "Teammate: hết idle thì giơ súng canh lại");

        // Đang phát idle mà có lệnh đi: cắt ngay và đi.
        NPCIdleVariety mi = idles[mate];
        float wait = 0f;
        while (mi.Playing < 0 && wait < 6f) { yield return 0.05f; wait += 0.05f; }
        if (!T.Check(mi.Playing >= 0, "Teammate đang phát idle")) yield break;
        Vector3 from = mate.transform.position;
        Vector3 dest = from;
        for (int k = 0; k < 12; k++)
        {
            Vector3 c = from + Quaternion.Euler(0f, k * 30f, 0f) * Vector3.forward * 5f;
            if (NavMesh.SamplePosition(c, out NavMeshHit hit, 0.5f, NavMesh.AllAreas) && !NavMesh.Raycast(from, hit.position, out _, NavMesh.AllAreas)) { dest = hit.position; break; }
        }
        SquadController.GetOrCreate().Issue(SquadCommand.MoveTo, null, null, null, mate, dest);
        float cut = -1f, moved = -1f;
        for (float t = 0f; t < 4f; t += 0.05f)
        {
            yield return 0.05f;
            if (cut < 0f && mi.Playing < 0) cut = t;
            if (moved < 0f && Flat(mate.transform.position - from) > 0.3f) { moved = t; break; }
        }
        T.Check(cut >= 0f && cut < 0.5f, $"có lệnh đi: cắt idle ngay ({cut:0.00} s)");
        T.Check(moved >= 0f, $"rồi đi theo lệnh ({moved:0.00} s)");
    }

    private static GameObject Spawn(string path, Vector3 near)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null || !NavMesh.SamplePosition(near, out NavMeshHit hit, 6f, NavMesh.AllAreas)) return null;
        GameObject go = Object.Instantiate(prefab, hit.position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        go.name = "NPCTest_" + prefab.name;
        return go;
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
}
