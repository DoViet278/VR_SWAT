using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Giữ Animator của NPC ghi xương cả khi không camera nào thấy (prefab để CullUpdateTransforms: khuất là xương đứng yên).
///
/// Nhiều việc cần cùng lúc (ngắm súng, còng tay, chết), nên ai cần thì Hold, xong thì Release; người cuối cùng thả ra mới trả
/// chế độ cũ. Không tự lưu / trả cullingMode ở từng chỗ: việc này xong trước sẽ tắt mất anim của việc kia.
/// </summary>
[DisallowMultipleComponent]
public class NPCAnimatorAwake : MonoBehaviour
{
    private readonly HashSet<Object> _holders = new();
    private Animator _animator;
    private AnimatorCullingMode _normal;

    /// <summary>Gọi lại nhiều lần không sao. Không Release thì giữ mãi (ragdoll).</summary>
    public static void Hold(Animator animator, Object who)
    {
        if (animator == null || who == null) return;
        if (!animator.TryGetComponent(out NPCAnimatorAwake awake))
        {
            awake = animator.gameObject.AddComponent<NPCAnimatorAwake>();
            awake._animator = animator;
        }
        if (awake._holders.Count == 0) awake._normal = animator.cullingMode;
        awake._holders.Add(who);
        if (animator.cullingMode != AnimatorCullingMode.AlwaysAnimate) animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
    }

    public static void Release(Animator animator, Object who)
    {
        if (animator == null || !animator.TryGetComponent(out NPCAnimatorAwake awake)) return;
        if (awake._holders.Remove(who) && awake._holders.Count == 0) awake._animator.cullingMode = awake._normal;
    }
}
