using System;
using Unity.Behavior;
using UnityEngine;

/// <summary>
/// Hàm dùng chung cho các Condition và Action của NPC.
///
/// Ô của node được NỐI với biến Blackboard thì dùng giá trị Blackboard.
/// Ô CHƯA NỐI thì lấy từ component NPC (một nguồn thông số chung), nên graph vẫn chạy đúng khi quên nối.
/// </summary>
public static class NPCConditionUtils
{
    public const float EyeHeight = 1.6f;

    /// <summary>Biến runtime đã nối với Blackboard thì có tên, ô để giá trị riêng thì tên rỗng.</summary>
    public static bool IsLinked(BlackboardVariable variable) => variable != null && !string.IsNullOrEmpty(variable.Name);

    /// <summary>Component T trên go (null nếu go null hoặc không có). Dùng chung cho NPC, Hostage, Teammate...</summary>
    public static T ComponentOf<T>(GameObject go) where T : Component => go != null && go.TryGetComponent(out T c) ? c : null;

    /// <summary>Component T của Self (Self chưa nối / trống thì là GameObject đang chạy graph).</summary>
    public static T ComponentOf<T>(BlackboardVariable<GameObject> self, GameObject graphOwner) where T : Component =>
        ComponentOf<T>(ResolveSelf(self, graphOwner));

    public static NPC StatsOf(GameObject go) => ComponentOf<NPC>(go);

    /// <summary>Self chưa nối hoặc trống thì dùng chính GameObject đang chạy graph.</summary>
    public static GameObject ResolveSelf(BlackboardVariable<GameObject> self, GameObject graphOwner) =>
        IsLinked(self) && self.Value != null ? self.Value : graphOwner;

    /// <summary>
    /// Target phải là object trong scene và còn sống. Trống, là prefab asset hoặc đã chết (xác đồng đội...) thì lấy NPC.Target;
    /// NPC.Target cũng đã chết thì null (không bắn / đuổi / ném bom vào xác).
    /// </summary>
    public static GameObject ResolveTarget(BlackboardVariable<GameObject> target, NPC npc)
    {
        GameObject go = target?.Value;
        if (go != null && go.scene.IsValid() && NPC.IsAliveTarget(go)) return go;
        GameObject fallback = npc != null ? npc.Target : null;
        return NPC.IsAliveTarget(fallback) ? fallback : null;
    }

    /// <summary>
    /// Ô nối Blackboard (hoặc không có component nguồn) thì lấy giá trị của ô; chưa nối thì lấy từ component
    /// (NPC, Hostage...).
    /// </summary>
    public static T Resolve<T, TOwner>(BlackboardVariable<T> variable, TOwner owner, Func<TOwner, T> fromOwner) where TOwner : Component
    {
        // Ép kiểu để dùng phép so sánh null của Unity (component đã bị hủy cũng coi là null).
        if (IsLinked(variable) || (UnityEngine.Object)owner == null) return variable != null ? variable.Value : default;
        return fromOwner(owner);
    }

    /// <summary>Điểm giữa thân của object (tâm collider), không phải chân. Không có collider thì lấy pivot + 1m.</summary>
    public static Vector3 CenterOf(GameObject go)
    {
        Collider col = go.GetComponentInChildren<Collider>();
        return col != null ? col.bounds.center : go.transform.position + Vector3.up;
    }

    public static Vector3 EyeOf(GameObject go) => go.transform.position + Vector3.up * EyeHeight;

    public static bool IsWithin(Vector3 a, Vector3 b, float range) => (a - b).sqrMagnitude <= range * range;

    /// <summary>Góc (độ) giữa hướng mặt của self và điểm, chỉ tính trên mặt phẳng ngang.</summary>
    public static float HorizontalAngleTo(GameObject self, Vector3 point)
    {
        Vector3 flat = Vector3.ProjectOnPlane(point - self.transform.position, Vector3.up);
        return Vector3.Angle(self.transform.forward, flat);
    }

    /// <summary>Target trong tầm nhìn: đủ gần, trong góc nhìn ngang và không bị chắn.</summary>
    public static bool CanSee(GameObject self, GameObject target, float viewDistance, float viewAngle)
    {
        Vector3 aim = CenterOf(target);
        return IsWithin(EyeOf(self), aim, viewDistance)
            && HorizontalAngleTo(self, aim) <= viewAngle * 0.5f
            && HasLineOfSight(self, target);
    }

    /// <summary>Không có gì chắn giữa mắt self và thân target (bỏ qua collider của chính hai bên).</summary>
    public static bool HasLineOfSight(GameObject self, GameObject target) => HasLineOfSight(EyeOf(self), self, target);

    /// <summary>Như trên nhưng nhìn từ điểm eye (vd. chỗ self định chạy tới).</summary>
    public static bool HasLineOfSight(Vector3 eye, GameObject self, GameObject target)
    {
        // Không dùng Linecast (chỉ trả vật chạm đầu tiên): nếu vật đầu tiên là collider của chính self (súng, ragdoll...)
        // thì bức tường phía sau nó sẽ bị bỏ qua -> "thấy" và bắn xuyên tường. Bỏ qua self, vật gần nhất còn lại quyết định.
        Vector3 from = eye, to = CenterOf(target);
        Vector3 d = to - from;
        float len = d.magnitude;
        if (len < 1e-3f) return true;
        int n = Physics.RaycastNonAlloc(from, d / len, s_LosHits, len, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        Transform blocker = null;
        for (int i = 0; i < n; i++)
        {
            Transform t = s_LosHits[i].transform;
            if (t == null || t.IsChildOf(self.transform)) continue;
            if (s_LosHits[i].distance < nearest)
            {
                nearest = s_LosHits[i].distance;
                blocker = t;
            }
        }
        return blocker == null || blocker.IsChildOf(target.transform);
    }

    /// <summary>Không có vật cản giữa hai điểm (vật chắn thuộc ignore thì bỏ qua). Dùng cho tiếng động, tiếng hô, vụ nổ.</summary>
    public static bool ClearPath(Vector3 from, Vector3 to, Transform ignore)
    {
        if (!Physics.Linecast(from, to, out RaycastHit hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return true;
        return hit.transform.IsChildOf(ignore);
    }

    private static readonly RaycastHit[] s_LosHits = new RaycastHit[16];
}
