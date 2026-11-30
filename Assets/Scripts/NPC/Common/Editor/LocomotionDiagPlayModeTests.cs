using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Chẩn đoán foot plant (không PASS / FAIL): cho đồng đội chạy / đi khom, in từng frame trạng thái nội bộ của
/// NPCLocomotion (đọc field private bằng reflection) để biết vì sao không khoá được chân.
/// NPCPlayModeTests.Run("Locomotion.Diag").
/// </summary>
[InitializeOnLoad]
public static class LocomotionDiagPlayModeTests
{
    static LocomotionDiagPlayModeTests() => T.Register("Locomotion.Diag", Diag, 200f);

    private static object F(object o, string name) =>
        typeof(NPCLocomotion).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(o);

    private static IEnumerator<float> Diag()
    {
        Teammate mate = Teammate.Active.FirstOrDefault();
        if (!T.Check(mate != null, "có đồng đội")) yield break;
        foreach (Teammate t in Teammate.Active) Freeze(t.gameObject);
        foreach (NPC n in NPC.Active) if (n != null) Freeze(n.gameObject);
        GameObject go = mate.gameObject;
        var agent = go.GetComponent<NavMeshAgent>();
        var loco = go.GetComponent<NPCLocomotion>();
        var anim = go.GetComponent<Animator>();
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        Transform[] pts =
        {
            anim.GetBoneTransform(HumanBodyBones.LeftFoot), anim.GetBoneTransform(HumanBodyBones.RightFoot),
            anim.GetBoneTransform(HumanBodyBones.LeftToes), anim.GetBoneTransform(HumanBodyBones.RightToes),
        };
        T.Log($"toes: {pts[2] != null} {pts[3] != null}, scale {go.transform.lossyScale}, humanScale {anim.humanScale:0.00}");
        yield return 0.5f;

        foreach ((string label, float blend, bool crouch) in new[] { ("chạy", 2f, false), ("khom", 1f, true) })
        {
            anim.SetBool("IsCrouching", crouch);
            yield return 0.8f;
            Vector3 from = go.transform.position, target = from;
            for (int i = 0; i < 24; i++)
            {
                Vector3 dir = Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward;
                if (NavMesh.SamplePosition(from + dir * 8f, out NavMeshHit h, 1f, NavMesh.AllAreas)) { target = h.position; break; }
            }
            loco.DriveFromAgent = true;
            agent.speed = loco.SpeedForBlend(blend);
            agent.isStopped = false;
            agent.SetDestination(target);
            float start = Time.time;
            int frame = 0, last = -1;
            var prevW = new Vector3[4];
            while (Time.time - start < 4f)
            {
                yield return 0f;
                if (Time.frameCount == last) continue;
                last = Time.frameCount;
                frame++;
                if (Time.time - start > 1.2f && frame % 2 == 0)
                {
                    string h = string.Join(" ", Enumerable.Range(0, 4).Select(i => $"{go.transform.InverseTransformPoint(pts[i] != null ? pts[i].position : pts[i - 2].position).y:0.000}"));
                    string zz = string.Join(" ", Enumerable.Range(0, 2).Select(i => $"{go.transform.InverseTransformPoint(pts[i].position).z:0.00}"));
                    string slip = string.Join(" ", Enumerable.Range(0, 4).Select(i => $"{Flat(pts[i] != null ? pts[i].position - prevW[i] : Vector3.zero) / Time.deltaTime:0.00}"));
                    T.Log($"{label} f{frame} y[{h}] z[{zz}] wslip[{slip}] lock {loco.FootLocked} pl {loco.PlantedPoint} cur {loco.CurrentSpeed:0.00} " +
                          $"step {F(loco, "_hasFrameStep")} fs {(float)F(loco, "_footSpeed"):0.00} prog {(float)F(loco, "_progressAvg"):0.00} " +
                          $"blend {(float)F(loco, "_pendingBlend"):0.00} fb {(float)F(loco, "_pendingFallback"):0.00} back {loco.LastBackClamp:0.000} " +
                          $"gnd[{string.Join(" ", ((float[])F(loco, "_pointGround")).Select(v => v.ToString("0.000")))}]");
                }
                for (int i = 0; i < 4; i++) if (pts[i] != null) prevW[i] = pts[i].position;
                if (frame > 400) break;
            }
            agent.ResetPath();
            anim.SetBool("IsCrouching", false);
            yield return 1f;
            agent.Warp(from);
            yield return 0.5f;
        }
    }

    private static void Freeze(GameObject go)
    {
        if (go.TryGetComponent(out BehaviorGraphAgent g)) { g.End(); g.enabled = false; }
        if (go.TryGetComponent(out NavMeshAgent a) && a.enabled && a.isOnNavMesh) a.ResetPath();
        foreach (NPCWeaponHolder w in go.GetComponentsInChildren<NPCWeaponHolder>()) { w.StopAiming(); w.enabled = false; }
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
}
