using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;
using K = SurrenderKneelPlayModeTests;

/// <summary>
/// Test Play Mode "Surrender.MakeWay": luật tránh đường của nghi phạm / con tin theo trạng thái.
/// - Đang đầu hàng (quỳ giơ tay, chưa còng): người chơi đi thẳng tới -> lết gối (state ComplyMove) ra khỏi đường đi, hai
///   tay vẫn giơ, quỳ yên lại ở Comply, vẫn đầu hàng chưa còng.
/// - Đang trong quá trình còng (đồng đội đang tới còng: HoldStillForAICuff mỗi frame) -> người chơi đi xuyên qua cũng
///   KHÔNG lết.
/// - Đồng đội đi xuyên qua chỗ con tin đầu hàng (lệnh Move To) -> lết tránh.
/// - Lệnh còng (Restrain) cho đồng đội: suốt lúc đồng đội tới còng, nghi phạm không lết đi; còng xong (đã còng) thì
///   lại tránh đường cho người chơi (state CuffedMove).
/// Trường hợp đã còng tránh người chơi / đồng đội đo kỹ ở test Cuffed.MakeWay.
/// </summary>
[InitializeOnLoad]
public static class SurrenderMakeWayPlayModeTests
{
    static SurrenderMakeWayPlayModeTests()
    {
        T.Register("Surrender.MakeWay", Run, 200f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/Surrender - Make Way (surrendered / cuffing / cuffed)")]
    private static void RunMenu() => T.Run("Surrender.MakeWay");

    private class WalkResult
    {
        public int Moves;
        public bool SawMove;
        public float Moved, Off, HandMin = float.MaxValue;
    }

    private static IEnumerator<float> Run()
    {
        K.HideSceneNpcs();
        bool ok1 = K.FindKneelSpot(null, out Vector3 p1, out Vector3 open1);
        bool ok2 = K.FindKneelSpot(p1, out Vector3 p2, out Vector3 open2);
        if (!T.Check(ok1 && ok2, "có chỗ quỳ, một bên trống đủ để lết tránh")) yield break;
        NPC enemy = K.Spawn(T.EnemyPrefabPath, p1)?.GetComponent<NPC>();
        Hostage hostage = K.Spawn(T.HostagePrefabPath, p2)?.GetComponent<Hostage>();
        if (!T.Check(enemy != null && hostage != null, "sinh nghi phạm + con tin")) yield break;
        var openSide = new Dictionary<NPCAgentBase, Vector3> { [enemy] = open1, [hostage] = open2 };
        var who2 = new NPCAgentBase[] { enemy, hostage };
        enemy.SetMaxHealth(100000f);
        if (NPCMorale.Of(enemy) != null) NPCMorale.Of(enemy).enabled = false;
        T.MovePlayerAway(p1, 40f);
        yield return 1.5f;

        foreach (NPCAgentBase who in who2)
        {
            who.GetComponentInChildren<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
            T.Check(who.Surrender() && who.IsSurrendered, $"{who.name}: đầu hàng");
        }
        for (float t = 0f; t < 10f; t += 0.2f)
        {
            yield return 0.2f;
            if (who2.All(w => InState(w, "Comply"))) break;
        }
        yield return 1.5f;

        // 1. Đầu hàng (chưa còng): người chơi đi qua -> lết tránh, tay vẫn giơ.
        foreach (NPCAgentBase who in who2)
        {
            Animator a = who.GetComponentInChildren<Animator>();
            var way = who.GetComponent<NPCCuffedMakeWay>();
            if (!T.Check(InState(who, "Comply") && way != null && !who.IsRestrained, $"{who.name}: quỳ giơ tay (Comply), chưa còng, có NPCCuffedMakeWay")) continue;
            float handIdle = HandHeight(who, a);
            var r = new WalkResult();
            foreach (float w in Walk(who, openSide[who], "ComplyMove", r, null)) yield return w;
            T.Log($"   (thông tin) {who.name}: lết {r.Moves} lần, dời {r.Moved:0.00} m, cách đường đi {r.Off:0.00} m; tay lúc quỳ yên cao {handIdle:0.00} m, lúc lết thấp nhất {r.HandMin:0.00} m");
            T.Check(r.Moves > 0 && r.SawMove, $"{who.name} (đầu hàng): lết gối tránh người chơi (state ComplyMove)");
            T.Check(r.Moved > 0.4f && r.Off > 0.7f, $"{who.name} (đầu hàng): ra khỏi đường đi (dời {r.Moved:0.00} m, cách {r.Off:0.00} m)");
            T.Check(r.HandMin > handIdle - 0.2f, $"{who.name} (đầu hàng): lết mà hai tay vẫn giơ (thấp nhất {r.HandMin:0.00} / lúc yên {handIdle:0.00} m)");
            T.Check(InState(who, "Comply") && !way.IsMoving, $"{who.name}: quỳ yên lại ở Comply (state {K.StateName(a)})");
            T.Check(who.IsSurrendered && !who.IsRestrained, $"{who.name}: vẫn đầu hàng, chưa còng");
            K.Snapshot(who, a, $"{who.name}_DauHangLetTranh");
            K.PlacePlayer(who.transform.position + Vector3.forward * 30f);
            yield return 1f;
        }

        // 2. Đang trong quá trình còng (đồng đội đang tới còng): người chơi đi qua -> không lết.
        {
            CuffableBase cb = hostage.GetComponent<CuffableBase>();
            var r = new WalkResult();
            Vector3 open = OpenDir(hostage.transform.position);
            foreach (float w in Walk(hostage, open, "ComplyMove", r, () => cb.HoldStillForAICuff())) yield return w;
            T.Log($"   (thông tin) con tin đang được còng: lết {r.Moves} lần, dời {r.Moved:0.00} m");
            T.Check(r.Moves == 0 && r.Moved < 0.1f && !r.SawMove, $"{hostage.name}: đang trong quá trình còng thì không lết tránh người chơi (lết {r.Moves} lần, dời {r.Moved:0.00} m)");
            K.PlacePlayer(hostage.transform.position + Vector3.forward * 30f);
            yield return 1.5f;
        }

        // 3. Đồng đội đi xuyên qua chỗ con tin đầu hàng -> lết tránh.
        List<Teammate> mates = T.ShowTeammates();
        if (mates.Count == 0) { T.Log("   (bỏ qua phần đồng đội: scene không có đồng đội)"); yield break; }
        Teammate mate = mates[0];
        foreach (Teammate m in mates.Skip(1)) m.gameObject.SetActive(false);
        mate.Invulnerable = true;
        SquadController squad = SquadController.GetOrCreate();
        {
            var hw = hostage.GetComponent<NPCCuffedMakeWay>();
            Vector3 h0 = hostage.transform.position;
            if (!StraightThrough(h0, out Vector3 s, out Vector3 e)) T.Log("   (bỏ qua: không có đường thẳng 6 m xuyên qua chỗ con tin)");
            else
            {
                WarpMate(mate, s);
                yield return 1f;
                int hm0 = hw.MoveCount;
                bool saw = false;
                T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, mate, e), "ra lệnh đồng đội đi xuyên qua chỗ con tin đầu hàng");
                for (float t = 0f; t < 12f; t += 0.1f)
                {
                    yield return 0.1f;
                    saw |= InState(hostage, "ComplyMove");
                }
                T.Log($"   (thông tin) con tin đầu hàng: lết {hw.MoveCount - hm0} lần, dời {K.Flat(hostage.transform.position - h0):0.00} m");
                T.Check(hw.MoveCount > hm0 && saw, "con tin đầu hàng lết tránh đường cho đồng đội (ComplyMove)");
                T.Check(hostage.IsSurrendered && !hostage.IsRestrained, "con tin vẫn đầu hàng, chưa còng");
            }
            for (float t = 0f; t < 15f && squad.IsBusy; t += 0.25f) yield return 0.25f;
        }

        // 4. Lệnh còng cho đồng đội: suốt lúc tới còng nghi phạm không lết; còng xong lại tránh người chơi.
        {
            var ew = enemy.GetComponent<NPCCuffedMakeWay>();
            CuffableBase cb = enemy.GetComponent<CuffableBase>();
            Vector3 at = enemy.transform.position;
            // Đồng đội đứng phía trước nghi phạm 4 m: đường tới còng đi thẳng qua chỗ quỳ.
            Vector3 front = at + Flat3(enemy.transform.forward).normalized * 4f;
            if (NavMesh.SamplePosition(front, out NavMeshHit fh, 1f, NavMesh.AllAreas)) WarpMate(mate, fh.position);
            yield return 1f;
            int em0 = ew.MoveCount;
            for (float t = 0f; t < 10f && (squad.IsBusy || !squad.CanIssue(SquadCommand.Restrain, null, at, at, out _)); t += 0.25f) yield return 0.25f;
            squad.CanIssue(SquadCommand.Restrain, null, at, at, out string why);
            if (!T.Check(squad.Issue(SquadCommand.Restrain, null, null, at, mate, at), $"ra lệnh đồng đội còng nghi phạm ({why})")) yield break;
            // Trước khi có lệnh, nghi phạm vẫn được lết nhường đường cho đồng đội đang đi lại: chỉ đo từ lúc ra lệnh còng.
            Vector3 ordered = enemy.transform.position;
            T.Log($"   (thông tin) trước lúc ra lệnh còng: đã dời {K.Flat(ordered - at):0.00} m, đang lết {InState(enemy, "ComplyMove")}");
            bool process = false;
            float moved = 0f;
            for (float t = 0f; t < 40f && !(enemy.IsRestrained && !cb.IsCuffSettling); t += 0.1f)
            {
                yield return 0.1f;
                process |= cb.IsInCuffProcess;
                float now = K.Flat(enemy.transform.position - ordered);
                if (now > moved + 0.15f)
                    T.Log($"      ({t:0.0} s: nghi phạm dời {now:0.00} m, lết {ew.MoveCount - em0}, ComplyMove {InState(enemy, "ComplyMove")}, đang còng {cb.IsInCuffProcess}, đã còng {enemy.IsRestrained}, đồng đội cách {K.Flat(mate.transform.position - enemy.transform.position):0.00} m)");
                moved = Mathf.Max(moved, now);
                // Người chơi cũng đi ngang qua trong lúc đồng đội đang còng.
                K.PlacePlayer(at - Vector3.forward * 3f + Vector3.forward * Mathf.PingPong(t * 1.2f, 6f));
            }
            T.Log($"   (thông tin) nghi phạm lúc đồng đội còng: lết {ew.MoveCount - em0} lần, dời tối đa {moved:0.00} m, còng xong {enemy.IsRestrained}");
            T.Check(enemy.IsRestrained, "đồng đội còng xong nghi phạm");
            T.Check(process, "trong lúc đồng đội còng, IsInCuffProcess = true");
            T.Check(ew.MoveCount == em0 && moved < 0.15f, $"nghi phạm không lết tránh trong lúc đang bị còng (lết {ew.MoveCount - em0} lần, dời {moved:0.00} m)");
            K.PlacePlayer(enemy.transform.position + Vector3.forward * 30f);
            for (float t = 0f; t < 15f && squad.IsBusy; t += 0.25f) yield return 0.25f;
            mate.gameObject.SetActive(false); // không đứng chắn phía trống
            for (float t = 0f; t < 6f && !InState(enemy, "Cuffed"); t += 0.2f) yield return 0.2f;
            yield return 1.5f;
            T.Check(!cb.IsInCuffProcess, "còng xong: hết quá trình còng");
            var r = new WalkResult();
            foreach (float w in Walk(enemy, OpenDir(enemy.transform.position), "CuffedMove", r, null)) yield return w;
            T.Log($"   (thông tin) nghi phạm đã còng: lết {r.Moves} lần, dời {r.Moved:0.00} m, cách đường đi {r.Off:0.00} m");
            T.Check(r.Moves > 0 && r.SawMove && r.Moved > 0.4f, "nghi phạm đã còng lại lết tránh người chơi (CuffedMove)");
        }
    }

    // ---------- Người chơi đi xuyên qua chỗ quỳ ----------

    /// <summary>Người chơi đi thẳng qua chỗ quỳ (vuông góc với phía trống, lệch về phía kia 0.15 m), 5 m trước tới 3 m sau.</summary>
    private static IEnumerable<float> Walk(NPCAgentBase who, Vector3 open, string moveState, WalkResult r, System.Action eachFrame)
    {
        Animator a = who.GetComponentInChildren<Animator>();
        var way = who.GetComponent<NPCCuffedMakeWay>();
        Vector3 p0 = who.transform.position;
        Vector3 dir = Quaternion.Euler(0f, -90f, 0f) * open;
        Vector3 from = p0 - dir * 5f - open * 0.15f, to = p0 + dir * 3f - open * 0.15f;
        eachFrame?.Invoke();
        K.PlacePlayer(from);
        for (float t = 0f; t < 0.6f; t += Time.deltaTime) { eachFrame?.Invoke(); yield return 0f; }
        int m0 = way.MoveCount;
        float mt0 = way.MoveTime;
        bool shot = false;
        const float speed = 1.2f;
        float total = Vector3.Distance(from, to), walked = 0f, last = Time.time;
        while (walked < total + 3f)
        {
            eachFrame?.Invoke();
            yield return 0f;
            float dt = Time.time - last;
            last = Time.time;
            if (walked < total) K.PlacePlayer(Vector3.Lerp(from, to, Mathf.Min(1f, (walked += speed * dt) / total)));
            else walked += speed * dt;
            bool moving = a.GetCurrentAnimatorStateInfo(0).IsName(moveState) && !a.IsInTransition(0);
            r.SawMove |= moving;
            if (moving) r.HandMin = Mathf.Min(r.HandMin, HandHeight(who, a));
            if (moving && !shot && way.MoveTime - mt0 > 0.6f) { shot = true; K.Snapshot(who, a, $"{who.name}_{moveState}_DangLet"); }
            if (walked > total + 0.5f && !way.IsMoving) break;
        }
        r.Moves = way.MoveCount - m0;
        r.Moved = K.Flat(who.transform.position - p0);
        r.Off = Vector3.Cross(Flat3(to - from).normalized, Flat3(who.transform.position - from)).magnitude;
        if (r.HandMin == float.MaxValue) r.HandMin = HandHeight(who, a);
    }

    // ---------- Tiện ích ----------

    private static bool InState(NPCAgentBase who, string state)
    {
        Animator a = who.GetComponentInChildren<Animator>();
        return a != null && !a.IsInTransition(0) && a.GetCurrentAnimatorStateInfo(0).IsName(state);
    }

    /// <summary>Tay thấp hơn trong hai tay, cao bao nhiêu so với gốc (sàn).</summary>
    private static float HandHeight(NPCAgentBase who, Animator a) =>
        Mathf.Min(who.transform.InverseTransformPoint(a.GetBoneTransform(HumanBodyBones.LeftHand).position).y,
                  who.transform.InverseTransformPoint(a.GetBoneTransform(HumanBodyBones.RightHand).position).y);

    /// <summary>Hướng trống nhất quanh p trên NavMesh.</summary>
    private static Vector3 OpenDir(Vector3 p)
    {
        float best = -1f;
        Vector3 dir = Vector3.forward;
        for (int k = 0; k < 8; k++)
        {
            Vector3 d = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
            float o = NavMesh.Raycast(p, p + d * 4f, out NavMeshHit h, NavMesh.AllAreas) ? h.distance : 4f;
            if (o > best) { best = o; dir = d; }
        }
        return dir;
    }

    private static bool StraightThrough(Vector3 h0, out Vector3 s, out Vector3 e)
    {
        for (int k = 0; k < 12; k++)
        {
            Vector3 d = Quaternion.Euler(0f, k * 30f, 0f) * Vector3.forward;
            if (NavMesh.SamplePosition(h0 - d * 3f, out NavMeshHit a, 0.5f, NavMesh.AllAreas) && NavMesh.SamplePosition(h0 + d * 3f, out NavMeshHit b, 0.5f, NavMesh.AllAreas)
                && !NavMesh.Raycast(a.position, h0, out _, NavMesh.AllAreas) && !NavMesh.Raycast(h0, b.position, out _, NavMesh.AllAreas))
            {
                s = a.position;
                e = b.position;
                return true;
            }
        }
        s = e = default;
        return false;
    }

    private static void WarpMate(Teammate mate, Vector3 at)
    {
        NavMeshAgent ma = mate.GetComponent<NavMeshAgent>();
        if (ma != null && ma.enabled) ma.Warp(at); else mate.transform.position = at;
    }

    private static Vector3 Flat3(Vector3 v) => new(v.x, 0f, v.z);
}
