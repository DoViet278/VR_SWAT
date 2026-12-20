using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: Stats.Apply — thông số NPC lấy từ ScriptableObject (Assets/Scriptable Objects/NPC):
/// prefab Enemy / Hostage / Teammate đã gán Stats; vào màn NPC chép đúng giá trị từ Stats (Stats là nguồn chính, ghi đè
/// lên Blackboard); máu / giáp / sát thương của Teammate chỉ lấy từ NPCStats (TeammateStats không có), bất tử không đổi hệ số trong Stats;
/// sửa giá trị lúc chạy không làm đổi asset dùng chung.
/// </summary>
[InitializeOnLoad]
public static class StatsPlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";
    private const string HostagePrefab = "Assets/Prefabs/NPC/Hostage.prefab";
    private const string TeammatePrefab = "Assets/Prefabs/NPC/Teammate.prefab";

    static StatsPlayModeTests() => T.Register("Stats.Apply", Test, 60f, true);

    [MenuItem("Tools/VR SWAT/Tests/Stats - ScriptableObject")]
    private static void Run() => T.Run("Stats.Apply");

    private static IEnumerator<float> Test()
    {
        foreach (Teammate m in T.ShowTeammates()) m.gameObject.SetActive(false);
        Vector3 anchor = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
        T.MovePlayerAway(anchor, 45f);

        // ---------- Enemy: NPC + NPCMorale ----------
        NPC enemy = Spawn(EnemyPrefab, anchor + Vector3.right * 20f)?.GetComponent<NPC>();
        if (!T.Check(enemy != null, "sinh Enemy")) yield break;
        yield return 0.5f;
        NPCStats es = enemy.Stats;
        if (!T.Check(es != null, $"Enemy có NPCStats ({(es != null ? es.name : "null")})")) yield break;
        T.Check(Same(enemy.MaxHealth, es.MaxHealth) && Same(enemy.Health, es.MaxHealth), $"Enemy: máu = Stats ({enemy.Health}/{enemy.MaxHealth}, Stats {es.MaxHealth})");
        T.Check(Same(enemy.AttackRange, es.AttackRange) && Same(enemy.Damage, es.Damage) && Same(enemy.ViewDistance, es.ViewDistance)
                && Same(enemy.ViewAngle, es.ViewAngle) && Same(enemy.HideThreshold, es.HideThreshold) && Same(enemy.SearchRadius, es.SearchRadius)
                && enemy.CoverTag == es.CoverTag,
            $"Enemy: combat / cover = Stats (range {enemy.AttackRange}, dmg {enemy.Damage}, view {enemy.ViewDistance}/{enemy.ViewAngle}, hide {enemy.HideThreshold}, search {enemy.SearchRadius}, tag {enemy.CoverTag})");
        T.Check(Same(EnemyCover.Of(enemy).StandUpTime, es.StandUpTime), $"Enemy: StandUpTime = Stats ({EnemyCover.Of(enemy).StandUpTime})");

        var agent = enemy.GetComponent<BehaviorGraphAgent>();
        bool bbOk = true;
        string bb = "";
        foreach ((string v, float want) in new[] { (NPC.AttackRangeVar, es.AttackRange), (NPC.DamageVar, es.Damage), (NPC.ViewDistanceVar, es.ViewDistance),
                     (NPC.ViewAngleVar, es.ViewAngle), (NPC.HideThresholdVar, es.HideThreshold), (NPC.SearchRadiusVar, es.SearchRadius) })
        {
            bool got = agent.GetVariable(v, out BlackboardVariable bv) && bv.ObjectValue is float f && Same(f, want);
            bb += $"{v}={(agent.GetVariable(v, out BlackboardVariable b2) ? b2.ObjectValue : "thiếu")} ";
            bbOk &= got;
        }
        T.Check(bbOk, $"Enemy: Stats ghi lên Blackboard ({bb.Trim()})");

        NPCMorale morale = enemy.GetComponent<NPCMorale>();
        NPCMoraleStats ms = morale != null ? morale.Stats : null;
        if (T.Check(ms != null, $"Enemy có NPCMoraleStats ({(ms != null ? ms.name : "null")})"))
        {
            T.Check(Same(morale.ComplyBelow, ms.ComplyBelow), $"Morale: ngưỡng đầu hàng = Stats ({morale.ComplyBelow})");
            if (!ms.RandomStartMorale) T.Check(Same(morale.Morale, ms.Morale), $"Morale: morale lúc vào màn = Stats ({morale.Morale:0.00})");
        }

        // Sửa lúc chạy không đổi asset dùng chung.
        float assetHp = es.MaxHealth;
        enemy.SetMaxHealth(999f);
        enemy.TakeDamage(10f);
        T.Check(Same(es.MaxHealth, assetHp) && Same(enemy.MaxHealth, 999f), $"đổi máu lúc chạy: asset giữ nguyên ({es.MaxHealth}), NPC đổi ({enemy.MaxHealth})");
        if (morale != null && ms != null)
        {
            float assetMorale = ms.Morale;
            morale.Pressure(0.2f, "test");
            T.Check(Same(ms.Morale, assetMorale), $"morale tụt lúc chạy: asset giữ nguyên ({ms.Morale:0.00})");
        }
        enemy.gameObject.SetActive(false);

        // ---------- Hostage ----------
        Hostage hostage = Spawn(HostagePrefab, anchor - Vector3.right * 20f)?.GetComponent<Hostage>();
        if (!T.Check(hostage != null, "sinh Hostage")) yield break;
        yield return 0.5f;
        HostageStats hs = hostage.Stats;
        if (T.Check(hs != null, $"Hostage có HostageStats ({(hs != null ? hs.name : "null")})"))
        {
            T.Check(Same(hostage.Health, hs.MaxHealth), $"Hostage: máu = Stats ({hostage.Health})");
            T.Check(Same(hostage.CallForHelpDuration, hs.CallForHelpDuration) && Same(hostage.FleeDistance, hs.FleeDistance)
                    && Same(hostage.CuffFlinchDelay, hs.CuffFlinchDelay),
                $"Hostage: kêu cứu / bỏ chạy / còng = Stats ({hostage.CallForHelpDuration}, {hostage.FleeDistance}, {hostage.CuffFlinchDelay})");
        }
        hostage.gameObject.SetActive(false);

        // ---------- Teammate: sinh bản tắt, bật bất tử rồi mới bật (Awake chạy lúc bật) ----------
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(TeammatePrefab);
        NavMeshHit hit = default;
        bool found = prefab != null && NavMesh.SamplePosition(anchor + Vector3.forward * 20f, out hit, 60f, NavMesh.AllAreas);
        if (!T.Check(found, "chỗ sinh Teammate")) yield break;
        var holder = new GameObject("NPCTest_StatsHolder");
        holder.SetActive(false);
        GameObject go = Object.Instantiate(prefab, hit.position, Quaternion.identity, holder.transform);
        go.name = "NPCTest_Teammate";
        var tso = new SerializedObject(go.GetComponent<Teammate>());
        tso.FindProperty("_invulnerable").boolValue = true;
        tso.ApplyModifiedPropertiesWithoutUndo();
        go.transform.SetParent(null, true);
        Object.Destroy(holder);
        yield return 0.5f;

        Teammate mate = go.GetComponent<Teammate>();
        NPC mnpc = go.GetComponent<NPC>();
        TeammateStats ts = mate.Stats;
        if (T.Check(ts != null && mnpc.Stats != null, $"Teammate có TeammateStats + NPCStats ({(ts != null ? ts.name : "null")}, {(mnpc.Stats != null ? mnpc.Stats.name : "null")})"))
        {
            NPCStats ns = mnpc.Stats;
            T.Check(Same(ns.MaxHealth, 100f) && Same(mnpc.MaxHealth, ns.MaxHealth) && Same(mnpc.Health, ns.MaxHealth), $"Teammate: máu = NPCStats = 100 ({mnpc.Health}/{mnpc.MaxHealth})");
            T.Check(Same(mnpc.BodyArmor, ns.BodyArmor) && Same(mnpc.Helmet, ns.Helmet) && Same(mate.Damage, ns.Damage),
                $"Teammate: giáp / mũ / sát thương = NPCStats ({mnpc.BodyArmor}, {mnpc.Helmet}, {mate.Damage})");
            HashSet<string> own = NPCStatsAssetTool.FieldNames(ts);
            T.Check(!new[] { "_maxHealth", "_bodyArmor", "_helmet", "_damageScale", "_damage" }.Any(own.Contains), "TeammateStats không còn máu / giáp / sát thương (một nguồn)");
            DamageInfo shot = DamageInfo.Bullet(20f, go.transform.position + go.transform.forward * 5f).WithZone(HitZone.Torso);
            mnpc.ApplyDamage(shot);
            T.Check(mnpc.Invulnerable && Same(mnpc.Health, ns.MaxHealth) && Same(mnpc.DamageTakenScale, ns.DamageTakenScale),
                $"Teammate bất tử: không mất máu ({mnpc.Health}), hệ số sát thương vẫn = Stats ({mnpc.DamageTakenScale})");
            mate.Invulnerable = false;
            mnpc.ApplyDamage(shot);
            float expected = ns.MaxHealth - 20f * (1f - ns.BodyArmor) * ns.DamageTakenScale;
            T.Check(Same(mnpc.Health, expected), $"tắt bất tử: đạn 20 trúng thân, giáp chặn bớt (còn {mnpc.Health}, đúng phải {expected})");
            T.Check(Same(mate.Accuracy, ts.Accuracy) && Same(mate.PickLockTime, ts.PickLockTime)
                    && mate.FireAtThreat == ts.FireAtThreat,
                $"Teammate: giao chiến / phá khóa = Stats (acc {mate.Accuracy}, pick {mate.PickLockTime}, {mate.FireAtThreat})");
            T.Check(Same(mnpc.ViewDistance, mnpc.Stats.ViewDistance) && mnpc.IsPolice, $"Teammate: NPC phe Police, tầm nhìn = NPCStats ({mnpc.ViewDistance})");
        }
        Object.Destroy(go);
    }

    private static bool Same(float a, float b) => Mathf.Abs(a - b) < 0.001f;

    private static GameObject Spawn(string path, Vector3 near)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null || (!NavMesh.SamplePosition(near, out NavMeshHit hit, 8f, NavMesh.AllAreas) &&
                               !NavMesh.SamplePosition(near, out hit, 60f, NavMesh.AllAreas))) return null; // NavMesh nhỏ (Main Scene): lấy điểm gần nhất
        GameObject go = Object.Instantiate(prefab, hit.position, Quaternion.identity);
        go.name = "NPCTest_" + prefab.name;
        return go;
    }
}
