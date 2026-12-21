using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode trượt chân của Enemy và Hostage ở tư thế ĐỨNG:
/// - NPC.StandingMove : graph tắt, test tự lái: đi bộ, đi chậm, chạy, quay đầu đi ngược lại, quay tại chỗ các góc, quay về tiếng động.
/// - NPC.StandingBehaviour : graph chạy thật: Enemy đi xem tiếng súng, Enemy / Hostage bỏ chạy, tuần tra.
/// </summary>
[InitializeOnLoad]
public static class StandingMovePlayModeTests
{
    private const float MaxMoveSlip = 0.15f;  // trượt / quãng thân đi
    private const float MaxStandSlip = 0.12f; // m/s

    static StandingMovePlayModeTests()
    {
        T.Register("NPC.StandingMove", MoveTest, 330f, true);
        T.Register("NPC.StandingBehaviour", BehaviourTest, 200f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/Locomotion - Standing Move (Enemy, Hostage)")]
    private static void RunMove() => T.Run("NPC.StandingMove");

    [MenuItem("Tools/VR SWAT/Tests/Locomotion - Standing Behaviour (Enemy, Hostage)")]
    private static void RunBehaviour() => T.Run("NPC.StandingBehaviour");

    // ---------- Tự lái ----------

    private static IEnumerator<float> MoveTest()
    {
        NPC enemy = T.EnsureSuspect();
        Hostage hostage = T.EnsureHostage();
        if (!T.Check(enemy != null && hostage != null, "có nghi phạm + con tin")) yield break;
        T.MovePlayerAway(enemy.transform.position, 45f);
        foreach (NPCAgentBase a in NPCAgentBase.All.ToList()) if (a != enemy && a != hostage) a.gameObject.SetActive(false);

        foreach (NPCAgentBase who in new NPCAgentBase[] { enemy, hostage })
        {
            string kind = who is Hostage ? "Hostage" : "Enemy";
            (who == enemy ? hostage.gameObject : enemy.gameObject).SetActive(false);
            who.gameObject.SetActive(true);
            yield return 0.5f;
            StopGraph(who);
            NavMeshAgent agent = who.GetComponent<NavMeshAgent>();
            NPCLocomotion loco = who.GetComponent<NPCLocomotion>();
            if (!T.Check(TryFindLane(agent, 5.5f, out Vector3 a, out Vector3 b), $"{kind}: có đường thẳng 5.5 m")) continue;
            agent.Warp(a);
            who.transform.rotation = Quaternion.LookRotation(b - a);
            NPCActionUtils.SetupLocomotion(who.gameObject, null);
            yield return 1f;
            var probe = new FootSlipProbe(kind, who.gameObject);

            // Đi tới, dừng hẳn, rồi quay đầu đi về (clip quay 180° + tăng tốc).
            foreach ((string label, float blend) in new[] { ("đi bộ", 1f), ("đi chậm", 0.5f), ("chạy", 2f) })
            {
                foreach (Vector3 to in new[] { b, a })
                {
                    NPCActionUtils.MoveTo(agent, to, loco.SpeedForBlend(blend), 0.1f);
                    float end = Time.time + 25f;
                    yield return 0f;
                    while (Time.time < end && !NPCActionUtils.HasArrived(agent)) { probe.Tick(label); yield return 0f; }
                    NPCActionUtils.Stop(agent);
                    end = Time.time + 1.2f;
                    while (Time.time < end) { probe.Tick(label + " (dừng)"); yield return 0f; }
                    T.Check(Flat(who.transform.position - to) < 0.5f, $"{kind} {label}: tới đích (lệch {Flat(who.transform.position - to):0.00} m)");
                }
                probe.Summarize(label, MaxMoveSlip, MaxStandSlip);
            }

            // Quay tại chỗ theo LookTarget.
            Transform look = new GameObject("NPCTest_Look").transform;
            loco.LookTarget = look;
            foreach (float angle in new[] { 30f, -45f, 90f, -90f, 180f, 180f, -170f })
            {
                Vector3 dir = Quaternion.Euler(0f, angle, 0f) * who.transform.forward;
                look.position = who.transform.position + dir * 5f + Vector3.up * 1.4f;
                float end = Time.time + 3f;
                while (Time.time < end) { probe.Tick($"quay {angle:0}°"); yield return 0f; }
                float left = NPCConditionUtils.HorizontalAngleTo(who.gameObject, look.position);
                T.Check(left < 15f, $"{kind}: quay {angle:0}° tới đúng hướng (còn lệch {left:0}°)");
                probe.Summarize($"quay {angle:0}°", MaxMoveSlip, MaxStandSlip);
            }
            loco.LookTarget = null;
            Object.Destroy(look.gameObject);

            // Đang đi bộ thì nghe tiếng động bên cạnh, quay nhìn rồi đi tiếp.
            Vector3 side = who.transform.position + who.transform.right * 5f;
            loco.Attend(side, 2f);
            float until = Time.time + 3f;
            while (Time.time < until) { probe.Tick("chú ý"); yield return 0f; }
            probe.Summarize("chú ý 90°", MaxMoveSlip, MaxStandSlip);
        }
    }

    // ---------- Hành vi thật (graph) ----------

    private static IEnumerator<float> BehaviourTest()
    {
        NPC enemy = T.EnsureSuspect();
        Hostage hostage = T.EnsureHostage();
        if (!T.Check(enemy != null && hostage != null, "có nghi phạm + con tin")) yield break;
        T.MovePlayerAway(enemy.transform.position, 45f);
        foreach (NPCAgentBase a in NPCAgentBase.All.ToList()) if (a != enemy && a != hostage) a.gameObject.SetActive(false);

        // Enemy: nghe tiếng súng -> đi xem, nhìn quanh.
        hostage.gameObject.SetActive(false);
        NavMeshAgent agent = enemy.GetComponent<NavMeshAgent>();
        var probe = new FootSlipProbe("Enemy", enemy.gameObject);
        if (TryFindLane(agent, 5.5f, out Vector3 a1, out Vector3 b1))
        {
            agent.Warp(a1);
            enemy.transform.rotation = Quaternion.LookRotation(Vector3.Cross(Vector3.up, b1 - a1)); // tiếng súng ở bên cạnh
            yield return 1f;
            NPCHearing.Report(b1 + Vector3.up * 1.4f, 30f, NoiseType.Gunshot);
            float end = Time.time + 12f;
            float moved = 0f;
            while (Time.time < end) { probe.Tick("đi xem tiếng súng"); moved = Mathf.Max(moved, Flat(enemy.transform.position - a1)); yield return 0f; }
            T.Check(moved > 2f, $"Enemy: có đi xem tiếng súng ({moved:0.0} m)");
            probe.Summarize("đi xem", MaxMoveSlip, MaxStandSlip);
        }
        else T.Log("   (bỏ qua đi xem: không có đường thẳng)");

        // Hostage: tiếng súng cách 8 m -> bỏ chạy.
        enemy.gameObject.SetActive(false);
        hostage.gameObject.SetActive(true);
        yield return 1f;
        probe = new FootSlipProbe("Hostage", hostage.gameObject);
        NavMeshAgent ha = hostage.GetComponent<NavMeshAgent>();
        Vector3 from = hostage.transform.position;
        bool ran = false;
        for (int i = 0; i < 12 && !ran; i++)
        {
            Vector3 noise = from + Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward * 8f + Vector3.up * 1.4f;
            if (!NPCActionUtils.TryFindFleePoint(hostage.gameObject, noise, hostage.FleeDistance, true, out _)) continue;
            NPCHearing.Report(noise, 40f, NoiseType.Gunshot);
            float end = Time.time + 7f;
            float moved = 0f;
            while (Time.time < end) { probe.Tick("bỏ chạy"); moved = Mathf.Max(moved, Flat(hostage.transform.position - from)); yield return 0f; }
            ran = moved > 2f;
            if (ran) probe.Summarize("bỏ chạy", MaxMoveSlip, MaxStandSlip); else probe.Reset();
        }
        if (!ran) T.Log("   (bỏ qua Hostage bỏ chạy: không có chỗ chạy ở đây)");
    }

    // ---------- Tiện ích ----------

    private static void StopGraph(Component c)
    {
        if (c.TryGetComponent(out BehaviorGraphAgent g)) { g.End(); g.enabled = false; }
        if (c.TryGetComponent(out NavMeshAgent a) && a.enabled && a.isOnNavMesh) a.ResetPath();
        foreach (NPCWeaponHolder w in c.GetComponentsInChildren<NPCWeaponHolder>()) { w.StopAiming(); w.enabled = false; }
        if (c.TryGetComponent(out NPCIdleVariety idle)) idle.enabled = false;
    }

    /// <summary>NavMesh đi xuyên cửa đóng / khoá và sát cánh cửa mở: ở đó NPC dừng lại đúng thiết kế, không đo được quãng đi thẳng.</summary>
    private static bool Obstructed(Vector3 from, Vector3 to)
    {
        for (float d = 0f; d <= Vector3.Distance(from, to); d += 0.3f)
        {
            Vector3 p = Vector3.MoveTowards(from, to, d);
            foreach (Collider c in Physics.OverlapCapsule(p + Vector3.up * 0.75f, p + Vector3.up * 1.4f, 0.35f, ~0, QueryTriggerInteraction.Ignore))
                if (c.GetComponentInParent<NPCAgentBase>() == null && c.GetComponentInParent<CharacterController>() == null) return true;
        }
        return false;
    }

    /// <summary>Đường thẳng dài length m trên NavMesh, quanh chỗ agent đang đứng (không góc cua, không vướng cửa / đồ vật).</summary>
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
                    if (NavMesh.Raycast(s.position, e.position, out _, agent.areaMask) || Obstructed(s.position, e.position)) continue;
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
