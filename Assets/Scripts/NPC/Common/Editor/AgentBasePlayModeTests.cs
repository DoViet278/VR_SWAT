using System.Collections.Generic;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: AgentBase.Damage — phần máu / sát thương / chết chung (NPCAgentBase) của NPC và Hostage:
/// SendMessage("TakeDamage") (hàm ở lớp cơ sở) vẫn tới; IDamageable (súng người chơi) trừ máu, người chơi là nguồn;
/// sự kiện OnDamaged / AnyDamaged; bất tử chặn sát thương nhưng vẫn biết bị bắn; con tin bị bắn thì sợ;
/// chết chỉ xử lý một lần (OnDied / AnyDied đúng 1 lần), sát thương sau khi chết bị bỏ qua, graph tắt, IsDying xong thì hết.
/// </summary>
[InitializeOnLoad]
public static class AgentBasePlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";
    private const string HostagePrefab = "Assets/Prefabs/NPC/Hostage.prefab";
    private const string TeammatePrefab = "Assets/Prefabs/NPC/Teammate.prefab";

    static AgentBasePlayModeTests() => T.Register("AgentBase.Damage", Test, 60f, true);

    [MenuItem("Tools/VR SWAT/Tests/AgentBase - Damage")]
    private static void Run() => T.Run("AgentBase.Damage");

    private static IEnumerator<float> Test()
    {
        foreach (Teammate m in T.ShowTeammates()) m.gameObject.SetActive(false);
        Vector3 anchor = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
        T.MovePlayerAway(anchor, 45f);

        NPC enemy = Spawn(EnemyPrefab, anchor + Vector3.right * 20f)?.GetComponent<NPC>();
        Hostage hostage = Spawn(HostagePrefab, anchor - Vector3.right * 20f)?.GetComponent<Hostage>();
        NPC mate = Spawn(TeammatePrefab, anchor + Vector3.forward * 20f)?.GetComponent<NPC>();
        if (!T.Check(enemy != null && hostage != null && mate != null, "sinh Enemy + Hostage + Teammate")) yield break;
        yield return 1f;
        T.Check(enemy is NPCAgentBase && hostage is NPCAgentBase && enemy is IDamageable && hostage is IDamageable,
            "NPC và Hostage kế thừa NPCAgentBase (IDamageable)");
        foreach (Component c in new Component[] { enemy, hostage, mate })
            if (c.TryGetComponent(out BehaviorGraphAgent g)) g.enabled = false; // đứng yên, không bắn / chạy
        if (enemy.MoraleComponent != null) enemy.MoraleComponent.enabled = false;

        // ---------- Enemy: SendMessage + sự kiện ----------
        int unityDamaged = 0, anyDamaged = 0, unityDied = 0, anyDied = 0;
        enemy.OnDamaged.AddListener(_ => unityDamaged++);
        enemy.OnDied.AddListener(() => unityDied++);
        void OnAnyDamaged(NPC n, float a, DamageInfo i) { if (n == enemy) anyDamaged++; }
        void OnAnyDied(NPC n) { if (n == enemy) anyDied++; }
        NPC.AnyDamaged += OnAnyDamaged;
        NPC.AnyDied += OnAnyDied;
        try
        {
            float hp0 = enemy.Health;
            enemy.gameObject.SendMessage("TakeDamage", 10f, SendMessageOptions.RequireReceiver);
            T.Check(enemy.Health < hp0 && enemy.LastDamage.Type == DamageType.Bullet,
                $"Enemy: SendMessage(\"TakeDamage\") tới hàm lớp cơ sở ({hp0} -> {enemy.Health}, {enemy.LastDamage.Zone})");
            T.Check(unityDamaged == 1 && anyDamaged == 1, $"Enemy: OnDamaged / AnyDamaged mỗi lần trúng ({unityDamaged}, {anyDamaged})");

            // IDamageable (súng người chơi): người chơi là nguồn sát thương.
            GameObject player = GameObject.FindWithTag(NPCTags.Player);
            float hp1 = enemy.Health;
            var hit = new RaycastHit { point = enemy.transform.position + Vector3.up * 1.2f, normal = Vector3.forward };
            ((IDamageable)enemy).ApplyDamage(5f, hit);
            T.Check(enemy.Health < hp1 && enemy.LastDamage.Source == player && enemy.LastDamage.HasPoint,
                $"Enemy: IDamageable trừ máu, nguồn = người chơi ({hp1} -> {enemy.Health}, nguồn {(enemy.LastDamage.Source != null ? enemy.LastDamage.Source.name : "null")})");

            // Chết: chỉ một lần, sát thương sau đó bỏ qua.
            enemy.ApplyDamage(DamageInfo.Explosion(100000f, enemy.transform.position + Vector3.forward));
            enemy.ApplyDamage(DamageInfo.Explosion(100000f, enemy.transform.position + Vector3.forward));
            enemy.TakeDamage(50f);
            T.Check(enemy.IsDead && Mathf.Approximately(enemy.Health, 0f), $"Enemy: hết máu thì chết (máu {enemy.Health})");
            T.Check(unityDied == 1 && anyDied == 1, $"Enemy: OnDied / AnyDied đúng 1 lần ({unityDied}, {anyDied})");
            var eg = enemy.GetComponent<BehaviorGraphAgent>();
            T.Check(eg == null || !eg.enabled, "Enemy chết: Behavior Graph tắt");
            yield return 1f;
            T.Check(!enemy.IsDying, "Enemy chết vì nổ: không chờ anim trúng đạn (IsDying = false)");
        }
        finally
        {
            NPC.AnyDamaged -= OnAnyDamaged;
            NPC.AnyDied -= OnAnyDied;
        }

        // ---------- Teammate bất tử: không mất máu nhưng vẫn biết bị bắn ----------
        mate.DamageTakenScale = 0f;
        float mhp = mate.Health;
        mate.ApplyDamage(DamageInfo.Bullet(50f, mate.transform.position + mate.transform.forward * 5f));
        T.Check(Mathf.Approximately(mate.Health, mhp) && mate.LastDamage.Type == DamageType.Bullet && !mate.IsDead,
            $"Teammate bất tử: không mất máu ({mate.Health}), vẫn ghi lần trúng (LastDamage)");
        mate.DamageTakenScale = 1f;
        mate.ApplyDamage(DamageInfo.Bullet(20f, mate.transform.position + mate.transform.forward * 5f));
        T.Check(mate.Health < mhp && !mate.IsDead, $"Teammate hết bất tử: mất máu, giáp chặn bớt ({mhp} -> {mate.Health})");

        // ---------- Hostage ----------
        int hostageDied = 0;
        hostage.OnDied.AddListener(() => hostageDied++);
        float hh = hostage.Health;
        hostage.gameObject.SendMessage("TakeDamage", 5f, SendMessageOptions.RequireReceiver);
        T.Check(hostage.Health < hh && !hostage.IsDead, $"Hostage: SendMessage(\"TakeDamage\") trừ máu ({hh} -> {hostage.Health})");
        T.Check(hostage.IsScared, "Hostage: bị bắn thì sợ (NotifyThreat)");
        hostage.ApplyDamage(DamageInfo.Bullet(100000f, hostage.transform.position - hostage.transform.forward * 5f));
        hostage.ApplyDamage(DamageInfo.Bullet(100000f, hostage.transform.position - hostage.transform.forward * 5f));
        T.Check(hostage.IsDead && hostageDied == 1, $"Hostage: chết, OnDied đúng 1 lần ({hostageDied})");
        T.Check(hostage.IsDying, "Hostage trúng đạn chết: đang phát anim trúng đạn (IsDying)");
        var hg = hostage.GetComponent<BehaviorGraphAgent>();
        T.Check(hg == null || !hg.enabled, "Hostage chết: Behavior Graph tắt");
        float wait = 0f;
        while (hostage.IsDying && wait < 4f) { yield return 0.1f; wait += 0.1f; }
        Collider body = hostage.GetComponent<Collider>();
        T.Check(!hostage.IsDying && (body == null || !body.enabled), $"Hostage: hết anim trúng đạn thì phát anim chết, tắt collider ({wait:0.0} s)");

        Object.Destroy(mate.gameObject);
    }

    private static GameObject Spawn(string path, Vector3 near)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null || !NavMesh.SamplePosition(near, out NavMeshHit hit, 8f, NavMesh.AllAreas)) return null;
        GameObject go = Object.Instantiate(prefab, hit.position, Quaternion.identity);
        go.name = "NPCTest_" + prefab.name;
        return go;
    }
}
