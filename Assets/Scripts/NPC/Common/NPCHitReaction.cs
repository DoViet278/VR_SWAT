using System.Collections;
using UnityEngine;

/// <summary>
/// Trúng đạn chết: phát anim trúng đạn cho xong rồi mới chết (NPC.Die, Hostage). WaitForHit chờ tới khi một layer bất kỳ
/// của Animator vào một trong các state trúng đạn và chạy tới EndTime (hết anim, trước khi tự chuyển về state cũ).
/// Không vào state trúng đạn trong EnterTimeout giây (controller không có anim / đang bị state khác chặn) thì thôi chờ.
/// </summary>
public static class NPCHitReaction
{
    /// <summary>Mặc định: hết anim tới mốc này (normalizedTime) là xong, khớp exit time 0.9 của state trúng đạn.</summary>
    public const float EndTime = 0.9f;
    private const float EnterTimeout = 0.3f;

    /// <summary>Tên các state trúng đạn (Enemy / Teammate: HitX ở UpperBody, ComplyHitX / CuffedHitX khi quỳ; Hostage: HitX, ComplyFlinch / CuffedFlinch).</summary>
    public static readonly int[] States =
    {
        Animator.StringToHash("HitFront"), Animator.StringToHash("HitBack"),
        Animator.StringToHash("HitLeft"), Animator.StringToHash("HitRight"),
        Animator.StringToHash("ComplyHitFront"), Animator.StringToHash("ComplyHitBack"),
        Animator.StringToHash("ComplyHitLeft"), Animator.StringToHash("ComplyHitRight"),
        Animator.StringToHash("CuffedHitFront"), Animator.StringToHash("CuffedHitBack"),
        Animator.StringToHash("CuffedHitLeft"), Animator.StringToHash("CuffedHitRight"),
        Animator.StringToHash("ComplyFlinch"), Animator.StringToHash("CuffedFlinch"),
    };

    /// <summary>Đang ở (hoặc đang chuyển vào) state trúng đạn: normalizedTime của nó, không thì -1.</summary>
    public static float HitProgress(Animator animator)
    {
        if (animator == null || !animator.isActiveAndEnabled) return -1f;
        for (int i = 0; i < animator.layerCount; i++)
        {
            AnimatorStateInfo info = animator.IsInTransition(i) ? animator.GetNextAnimatorStateInfo(i) : animator.GetCurrentAnimatorStateInfo(i);
            if (System.Array.IndexOf(States, info.shortNameHash) >= 0) return info.normalizedTime;
        }
        return -1f;
    }

    /// <summary>Chờ anim trúng đạn phát xong (tối đa maxTime giây).</summary>
    public static IEnumerator WaitForHit(Animator animator, float maxTime)
    {
        float start = Time.time;
        bool entered = false;
        while (Time.time - start < maxTime)
        {
            yield return null;
            float t = HitProgress(animator);
            if (t >= 0f)
            {
                entered = true;
                if (t >= EndTime) yield break;
            }
            else if (entered || Time.time - start > EnterTimeout) yield break;
        }
    }
}
