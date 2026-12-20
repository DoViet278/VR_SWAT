using System.Collections.Generic;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode Hostage.StopCallHelp: con tin đang quỳ kêu cứu mà có việc gấp (súng nổ) thì đứng dậy ngay
/// (<see cref="Hostage.StopCallForHelp"/>), ngắt ở lúc nào thì bàn chân cũng không nhảy chỗ trong một frame.
/// </summary>
[InitializeOnLoad]
public static class HostageStopCallHelpPlayModeTests
{
    private const float MaxJump = 0.06f; // m mỗi frame (cộng tốc độ chân vung bình thường)
    private const float SwingSpeed = 6f;

    static HostageStopCallHelpPlayModeTests() => T.Register("Hostage.StopCallHelp", Test, 60f, true);

    [MenuItem("Tools/VR SWAT/Tests/Hostage - Stop Call Help")]
    private static void Run() => T.Run("Hostage.StopCallHelp");

    private static IEnumerator<float> Test()
    {
        Hostage hostage = T.EnsureHostage();
        if (!T.Check(hostage != null, "có con tin")) yield break;
        T.MovePlayerAway(hostage.transform.position, 45f);
        if (hostage.TryGetComponent(out BehaviorGraphAgent graph)) { graph.End(); graph.enabled = false; }
        if (hostage.TryGetComponent(out NPCIdleVariety idle)) idle.enabled = false;
        Animator anim = hostage.GetComponent<Animator>();
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate; // không camera nào nhìn thấy
        Transform left = anim.GetBoneTransform(HumanBodyBones.LeftFoot), right = anim.GetBoneTransform(HumanBodyBones.RightFoot);
        yield return 1f;

        foreach (string moment in new[] { "đang quỳ xuống", "đang quỳ", "đang đứng dậy" })
        {
            hostage.CallForHelp();
            bool reached = false;
            for (float t = 0f; t < 15f && !reached; t += Time.deltaTime)
            {
                yield return 0f;
                bool blending = anim.IsInTransition(0);
                bool now = anim.GetCurrentAnimatorStateInfo(0).IsName("CallHelp"), next = blending && anim.GetNextAnimatorStateInfo(0).IsName("CallHelp");
                float into = blending ? anim.GetAnimatorTransitionInfo(0).normalizedTime : 0f;
                reached = moment == "đang quỳ xuống" ? next && into > 0.4f
                    : moment == "đang quỳ" ? now && !blending && anim.GetCurrentAnimatorStateInfo(0).normalizedTime > 0.4f
                    : now && blending && into > 0.4f;
            }
            if (!T.Check(reached, $"{moment}: tới đúng lúc cần ngắt")) continue;

            hostage.StopCallForHelp();
            float worst = 0f, worstLimit = 0f, stoodAt = -1f;
            Vector3 l = left.position, r = right.position;
            for (float t = 0f; t < 3f; t += Time.deltaTime)
            {
                yield return 0f;
                float jump = Mathf.Max(Flat(left.position - l), Flat(right.position - r)), limit = MaxJump + SwingSpeed * Time.deltaTime;
                if (jump - limit > worst - worstLimit || worstLimit == 0f) { worst = jump; worstLimit = limit; }
                l = left.position;
                r = right.position;
                if (stoodAt < 0f && !anim.IsInTransition(0) && anim.GetCurrentAnimatorStateInfo(0).IsName("Locomotion")) stoodAt = t;
            }
            T.Check(stoodAt >= 0f && stoodAt < 1f, $"{moment}: đứng dậy ngay (sau {stoodAt:0.00} s)");
            T.Check(worst <= worstLimit, $"{moment}: chân không nhảy chỗ (lớn nhất {worst * 100f:0.0} cm một frame, cho phép {worstLimit * 100f:0.0})");
            yield return 1f;
        }
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
}
