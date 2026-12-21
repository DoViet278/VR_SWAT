using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode trượt chân của đồng đội lúc SẮP TỚI ĐÍCH: Move To chạy (xa) và đi bộ (gần). Đo bàn chân đang chạm đất
/// trượt trên sàn bao nhiêu trong đoạn 1.5 m cuối + 1.5 s sau khi tới, so với quãng thân đi được, và có đi lố đích không.
/// Bắt 2 lỗi đã sửa: layer UpperBody không có Avatar Mask (giơ súng gần đích làm chân đứng cứng, thân trôi) và blend tree
/// làm clip đi chậm lại lúc giảm tốc (LocoSpeed bù, NPCLocomotion.UpdateLocoSpeed).
/// Chạy: Tools/VR SWAT/Tests/Teammate - Arrive, hoặc NPCPlayModeTests.Run("Teammate.Arrive").
/// </summary>
[InitializeOnLoad]
public static class TeammateArrivePlayModeTests
{
    private const float Window = 1.5f;          // m cuối đường được đo
    private const float MaxSlipRatio = 0.15f;   // trượt / quãng thân đi khi đang đi
    private const float MaxStandSlip = 0.05f;   // m trượt cộng dồn sau khi đã dừng hẳn
    private const float MaxOvershoot = 0.15f;   // m đi lố đích

    static TeammateArrivePlayModeTests() => T.Register("Teammate.Arrive", Test, 200f);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Arrive")]
    private static void RunTest() => T.Run("Teammate.Arrive");

    private static IEnumerator<float> Test()
    {
        SquadController squad = SquadController.GetOrCreate();
        Teammate lead = Teammate.Active.FirstOrDefault(t => t.Slot == 0);
        if (!T.Check(lead != null, "scene có đồng đội")) yield break;
        foreach (NPC n in NPC.Active.Where(n => n != null && n.GetComponent<Teammate>() == null).ToList()) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.Where(h => h != null).ToList()) h.gameObject.SetActive(false);
        T.MovePlayerAway(lead.transform.position, 30f);

        var anim = lead.GetComponent<Animator>();
        var loco = lead.GetComponent<NPCLocomotion>();
        var agent = lead.GetComponent<NavMeshAgent>();
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        Transform[] pts =
        {
            anim.GetBoneTransform(HumanBodyBones.LeftFoot), anim.GetBoneTransform(HumanBodyBones.RightFoot),
            anim.GetBoneTransform(HumanBodyBones.LeftToes), anim.GetBoneTransform(HumanBodyBones.RightToes),
        };
        for (int i = 2; i < 4; i++) if (pts[i] == null) pts[i] = pts[i - 2];
        yield return 1f;

        foreach ((string label, float dist) in new[] { ("chạy", 9f), ("đi bộ", 3.5f), ("chạy 2", 7f), ("đi bộ 2", 2.5f) })
        {
            if (!TryFindPoint(lead.transform.position, dist, out Vector3 target)) { T.Log($"   (bỏ qua {label}: không có điểm)"); continue; }
            if (!T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, lead, target), $"{label}: ra lệnh Move To {dist} m")) continue;

            var ground = new float[4];
            for (int i = 0; i < 4; i++) ground[i] = float.MaxValue;
            var prevW = new Vector3[4];
            Vector3 prevBody = lead.transform.position;
            float prevYaw = lead.transform.eulerAngles.y;
            int lastFrame = -1, prevFoot = -1;
            float moveSlip = 0f, moveBody = 0f, standSlip = 0f, closest = float.MaxValue, stoppedAt = -1f;
            var modes = new Dictionary<string, float>();
            var log = new List<string>();
            float end = Time.time + 25f;
            while (Time.time < end)
            {
                yield return 0f;
                if (Time.frameCount == lastFrame) continue;
                bool consecutive = Time.frameCount == lastFrame + 1;
                lastFrame = Time.frameCount;

                var local = new Vector3[4];
                for (int i = 0; i < 4; i++) { local[i] = lead.transform.InverseTransformPoint(pts[i].position); ground[i] = Mathf.Min(ground[i], local[i].y); }
                int PointOf(int s) => local[s].y - ground[s] <= local[s + 2].y - ground[s + 2] ? s : s + 2;
                float H(int p) => local[p].y - ground[p];
                int pl = PointOf(0), pr = PointOf(1);
                int planted = H(pl) <= H(pr) ? pl : pr;

                float toTarget = Flat(lead.transform.position - target);
                closest = Mathf.Min(closest, toTarget);
                float body = Flat(lead.transform.position - prevBody);
                bool busy = squad.IsBusy;
                if (!busy && stoppedAt < 0f && body / Mathf.Max(Time.deltaTime, 1e-4f) < 0.02f) stoppedAt = Time.time;

                bool inWindow = toTarget < Window || !busy;
                if (consecutive && inWindow && planted % 2 == prevFoot && H(planted) < 0.02f)
                {
                    float slip = Flat(pts[planted].position - prevW[planted]);
                    if (body / Time.deltaTime > 0.05f) { moveSlip += slip; moveBody += body; }
                    else if (stoppedAt >= 0f) standSlip += slip;
                    string m = loco.LastMoveMode.ToString();
                    modes[m] = (modes.TryGetValue(m, out float c) ? c : 0f) + slip;
                    if (log.Count < 400)
                        log.Add($"{label} d {toTarget:0.00} rem {(agent.hasPath ? agent.remainingDistance : -1f):0.00} want {agent.desiredVelocity.magnitude:0.00} " +
                                $"blend {new Vector2(anim.GetFloat("MoveX"), anim.GetFloat("MoveY")).magnitude:0.00} mode {m} body {body / Time.deltaTime:0.00} " +
                                $"slip {slip / Time.deltaTime:0.00} m/s state {State(anim)} order {lead.Order} ty {loco.TravelYaw:0} locoSpeed {anim.GetFloat("LocoSpeed"):0.00} turn {Mathf.Abs(Mathf.DeltaAngle(prevYaw, lead.transform.eulerAngles.y)) / Time.deltaTime:0}°/s");
                }
                prevFoot = planted % 2;
                for (int i = 0; i < 4; i++) prevW[i] = pts[i].position;
                prevBody = lead.transform.position;
                prevYaw = lead.transform.eulerAngles.y;
                if (!busy && stoppedAt >= 0f && Time.time - stoppedAt > 1.5f) break;
            }

            foreach (string l in log.Where((_, i) => i % 3 == 0)) T.Log("      " + l);
            float ratio = moveBody > 0.01f ? moveSlip / moveBody : 0f;
            float overshoot = Mathf.Max(0f, Flat(lead.transform.position - target) > closest + 0.01f ? Flat(lead.transform.position - target) - closest : 0f);
            T.Log($"   [{label}] trượt theo chế độ: {string.Join(", ", modes.Select(kv => $"{kv.Key} {kv.Value:0.000} m"))}");
            T.Check(Flat(lead.transform.position - target) < 0.6f, $"{label}: tới đích ({Flat(lead.transform.position - target):0.00} m)");
            T.Check(ratio <= MaxSlipRatio, $"{label}: đoạn {Window} m cuối chân trụ trượt {ratio:P0} quãng đi (≤ {MaxSlipRatio:P0}, thân {moveBody:0.00} m)");
            T.Check(standSlip <= MaxStandSlip, $"{label}: sau khi dừng chân trượt {standSlip:0.000} m (≤ {MaxStandSlip})");
            T.Check(overshoot <= MaxOvershoot, $"{label}: không đi lố rồi quay lại (lố {overshoot:0.00} m)");
            yield return 0.5f;
        }
    }

    private static string State(Animator a)
    {
        AnimatorStateInfo s = a.IsInTransition(0) ? a.GetNextAnimatorStateInfo(0) : a.GetCurrentAnimatorStateInfo(0);
        foreach (string n in new[] { "Locomotion", "Crouch", "TurnLeft", "TurnRight", "Turn180" })
            if (s.shortNameHash == Animator.StringToHash(n)) return n + (a.IsInTransition(0) ? "*" : "");
        return s.shortNameHash.ToString();
    }

    private static bool TryFindPoint(Vector3 from, float dist, out Vector3 point)
    {
        var path = new NavMeshPath();
        for (int i = 0; i < 24; i++)
        {
            Vector3 dir = Quaternion.Euler(0f, i * 15f + 7f, 0f) * Vector3.forward;
            if (!NavMesh.SamplePosition(from + dir * dist, out NavMeshHit hit, 1f, NavMesh.AllAreas)) continue;
            if (!NavMesh.CalculatePath(from, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
            float len = 0f;
            for (int k = 1; k < path.corners.Length; k++) len += Vector3.Distance(path.corners[k - 1], path.corners[k]);
            if (len < dist * 1.4f && len > dist * 0.7f) { point = hit.position; return true; }
        }
        point = from;
        return false;
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
}
