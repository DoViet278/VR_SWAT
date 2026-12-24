using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using H = EnemyOfficerTagPlayModeTests;
using T = NPCPlayModeTests;

/// <summary>
/// NPC.Footsteps.Gait / .Team / .Player: tiếng bước chân của NPC và người chơi, và nghi phạm nghe được bước chân.
/// - Nghi phạm đi / chạy: số bước hợp lý (cả khi đo theo chân lẫn khi Animator bị cull), không báo cho NPCHearing; đứng yên: im.
/// - Đồng đội đi gần: nghi phạm nghe thấy.
/// - Người chơi: đi thường thì nghe, rón rén / teleport thì không; sau lưng nghi phạm thì nghi phạm quay lại.
/// </summary>
[InitializeOnLoad]
public static class FootstepPlayModeTests
{
    private enum Part { Gait, Team, Player }

    static FootstepPlayModeTests()
    {
        T.Register("NPC.Footsteps.Gait", () => FootstepTest(Part.Gait), 60f);
        T.Register("NPC.Footsteps.Team", () => FootstepTest(Part.Team), 60f);
        T.Register("NPC.Footsteps.Player", () => FootstepTest(Part.Player), 60f);
    }

    [MenuItem("Tools/VR SWAT/Tests/Footsteps (Player)")]
    private static void Run() => T.Run("NPC.Footsteps.Player");

    private static IEnumerator<float> FootstepTest(Part part)
    {
        NPCFootstepSet set = NPCFootstepSet.Instance;
        T.Check(set.ClipCount >= 4, $"có clip bước chân ({set.ClipCount})");

        NPC enemy = NPC.Active.FirstOrDefault(n => n.Team == Team.Suspect && n.TryGetComponent(out EnemyTactics t) && t.MayInvestigate) ?? T.EnsureSuspect();
        if (!T.Check(enemy != null, "có nghi phạm")) yield break;
        T.Check(NPCAgentBase.All.All(a => a.TryGetComponent(out NPCFootsteps _)), "mọi NPC đều có NPCFootsteps");
        foreach (NPCAgentBase x in NPCAgentBase.All.ToList()) if (x != enemy) x.gameObject.SetActive(false);
        SwatPlayerHealth player = SwatPlayerHealth.Instance;
        if (!T.Check(player != null && player.TryGetComponent(out PlayerFootsteps _), "người chơi có PlayerFootsteps")) yield break;
        player.Invulnerable = true;
        var steps = player.GetComponent<PlayerFootsteps>();
        T.MovePlayerAway(enemy.transform.position, 45f);
        var behaviour = enemy.GetComponent<Unity.Behavior.BehaviorGraphAgent>();
        H.Freeze(enemy);
        var agent = enemy.GetComponent<NavMeshAgent>();
        var feet = enemy.GetComponent<NPCFootsteps>();
        var animator = enemy.GetComponentInChildren<Animator>();
        yield return 1f;
        if (!T.Check(H.TryFindOpenPair(agent, out Vector3 from, out Vector3 to), "có đoạn 6 m trống")) yield break;

        int fromSuspect = 0;
        void Count(NPCHearing h, HeardNoise n) { if (n.Type == NoiseType.Footstep && n.Source == enemy.gameObject) fromSuspect++; }
        NPCHearing.AnyHeard += Count;

        // ---------- 1. Nghi phạm đi, chạy ----------
        AnimatorCullingMode culling = animator.cullingMode;
        var gaits = part == Part.Gait ? new[] { (1f, true), (1f, false), (2f, true) } : new (float, bool)[0];
        foreach ((float blend, bool visible) in gaits)
        {
            animator.cullingMode = visible ? AnimatorCullingMode.AlwaysAnimate : AnimatorCullingMode.CullUpdateTransforms;
            agent.Warp(from);
            enemy.transform.rotation = Quaternion.LookRotation(to - from);
            yield return 0.6f;
            int s0 = feet.StepCount, f0 = feet.FootStepCount;
            agent.isStopped = false;
            NPCActionUtils.MoveTo(agent, to, NPCActionUtils.SpeedFor(enemy.gameObject, blend), 0.3f);
            Vector3 start = enemy.transform.position;
            bool ran = false;
            for (float t = 0f; t < 10f && !NPCActionUtils.HasArrived(agent); t += 0.1f) { ran |= feet.StepCount > s0 && feet.LastGait == FootstepGait.Run; yield return 0.1f; }
            NPCActionUtils.Stop(agent);
            float dist = Vector3.Distance(start, enemy.transform.position);
            int n = feet.StepCount - s0, byFoot = feet.FootStepCount - f0;
            string label = $"{(blend > 1f ? "chạy" : "đi")}{(visible ? "" : ", Animator bị cull")}";
            float stride = n > 0 ? dist / n : 0f;
            T.Check(dist > 4f && stride > 0.4f && stride < (blend > 1f ? 2.2f : 1.2f), $"{label}: {dist:0.0} m, {n} bước ({byFoot} theo chân), sải {stride:0.00} m");
            if (visible) T.Check(byFoot >= n * 0.6f, $"{label}: phần lớn bước khớp chân trụ ({byFoot}/{n})");
            if (blend > 1f) T.Check(ran, "chạy: nhận ra kiểu chạy");
            yield return 1f;
        }
        animator.cullingMode = culling;
        NPCHearing.AnyHeard -= Count;
        if (part == Part.Gait)
        {
            int idle = feet.StepCount;
            yield return 2f;
            T.Check(feet.StepCount == idle, "đứng yên 2 s: không có tiếng bước chân");
            yield break;
        }

        // ---------- 2. Đồng đội đi gần nghi phạm ----------
        Vector3 along = (to - from).normalized, side = Vector3.Cross(Vector3.up, along);
        if (part == Part.Team)
        {
            agent.Warp(from + along * 5f);
            enemy.transform.rotation = Quaternion.LookRotation(side);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NPC/Teammate.prefab");
            GameObject mateGo = Object.Instantiate(prefab, from, Quaternion.LookRotation(along));
            yield return 0.5f; // chờ Start chạy xong rồi mới tắt được graph
            H.Freeze(mateGo.GetComponent<NPC>());
            var mateAgent = mateGo.GetComponent<NavMeshAgent>();
            mateAgent.Warp(from);
            Forget(enemy);
            yield return 0.6f;
            mateAgent.isStopped = false;
            NPCActionUtils.MoveTo(mateAgent, from + along * 2.5f, NPCActionUtils.SpeedFor(mateGo, 1f), 0.2f);
            bool heard = false;
            for (float t = 0f; t < 4f && !heard; t += 0.1f)
            {
                heard = NPCHearing.TryGetNoise(enemy.gameObject, 1f, out HeardNoise n) && n.Type == NoiseType.Footstep && n.Source == mateGo;
                yield return 0.1f;
            }
            var mateLoco = mateGo.GetComponent<NPCLocomotion>();
            T.Check(heard, $"đồng đội đi gần: nghi phạm nghe thấy ({mateGo.GetComponent<NPCFootsteps>().StepCount} bước, đi {Vector3.Distance(from, mateGo.transform.position):0.00} m, {mateLoco.LastMoveMode}, {mateLoco.Blocking})");
            // Nghi phạm đi cạnh đồng bọn: không ai nghe (đếm ở phần 1 chỉ có một mình nên thử lại có người nghe).
            Forget(mateGo.GetComponent<NPC>());
            NPCHearing.AnyHeard += Count;
            fromSuspect = 0;
            int e0 = feet.StepCount;
            agent.isStopped = false;
            NPCActionUtils.MoveTo(agent, from + along * 3.8f + side, NPCActionUtils.SpeedFor(enemy.gameObject, 1f), 0.1f);
            yield return 2.5f;
            NPCActionUtils.Stop(agent);
            NPCHearing.AnyHeard -= Count;
            T.Check(feet.StepCount > e0 && fromSuspect == 0, $"nghi phạm đi {feet.StepCount - e0} bước: không báo tiếng cho ai");
            yield break;
        }

        // ---------- 3. Người chơi ----------
        agent.Warp(from + along * 3f + side * 1.5f);
        enemy.transform.rotation = Quaternion.LookRotation(side); // quay lưng về đường người chơi đi
        yield return 0.5f;
        foreach ((float speed, bool expect) in new[] { (2.5f, true), (0.9f, false) })
        {
            Place(player, from);
            yield return 0.3f;
            Forget(enemy);
            int s0 = steps.StepCount;
            bool heard = false;
            float last = Time.time;
            for (float gone = 0f; gone < 6f;)
            {
                float move = Mathf.Min(speed * (Time.time - last), 6f - gone);
                last = Time.time;
                gone += move;
                Place(player, from + along * gone);
                heard |= NPCHearing.TryGetNoise(enemy.gameObject, 0.5f, out HeardNoise n) && n.Type == NoiseType.Footstep;
                yield return 0f;
            }
            yield return 0.1f;
            int made = steps.StepCount - s0;
            T.Check(made >= 5 && made <= 12, $"người chơi đi 6 m ở {speed} m/s: {made} bước, kiểu {steps.LastGait}");
            T.Check(heard == expect, $"người chơi đi {speed} m/s cách 1.5 m sau lưng: nghi phạm {(expect ? "nghe thấy" : "không nghe")}");
        }
        yield return 0.5f;
        int tp = steps.StepCount;
        Place(player, from);
        yield return 0.5f;
        T.Check(steps.StepCount == tp, "teleport: không tính là bước chân");

        // ---------- 4. Phản ứng thật: đi sau lưng thì nghi phạm quay lại ----------
        T.Log($"   MayInvestigate = {enemy.GetComponent<EnemyTactics>().MayInvestigate}, tinh thần {NPCMorale.StateOf(enemy)}");
        Forget(enemy);
        foreach (NPCWeaponHolder w in enemy.GetComponentsInChildren<NPCWeaponHolder>()) w.enabled = true;
        agent.isStopped = false;
        behaviour.enabled = true;
        behaviour.Restart();
        Place(player, from);
        yield return 0.2f;
        float back = Vector3.Angle(enemy.transform.forward, Flat(player.transform.position - enemy.transform.position));
        float best = 180f, t0 = Time.time, prev = Time.time;
        bool reacted = false;
        for (float gone = 0f; Time.time - t0 < 6f && !reacted;)
        {
            gone = Mathf.Min(gone + 2.5f * (Time.time - prev), 3f);
            prev = Time.time;
            Place(player, from + along * gone);
            best = Mathf.Min(best, Vector3.Angle(enemy.transform.forward, Flat(PlayerRig.Head.position - enemy.transform.position)));
            reacted = best < 60f;
            yield return 0f;
        }
        T.Check(back > 70f && reacted, $"đi sau lưng: nghi phạm quay về phía người chơi (lệch {back:0}° còn {best:0}° sau {Time.time - t0:0.0} s)");
    }

    private static void Forget(Component c)
    {
        if (c.TryGetComponent(out NPCHearing h)) h.Consume();
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    /// <summary>Dời cả rig để đầu người chơi ở ngay trên point, chân ngang mặt sàn point.</summary>
    private static void Place(SwatPlayerHealth player, Vector3 point)
    {
        Vector3 head = PlayerRig.Head.position;
        player.transform.root.position += new Vector3(point.x - head.x, point.y - player.transform.position.y, point.z - head.z);
        Physics.SyncTransforms();
    }
}
