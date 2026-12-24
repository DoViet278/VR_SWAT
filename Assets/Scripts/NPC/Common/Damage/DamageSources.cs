using UnityEngine;

/// <summary>
/// Nhận biết nguồn sát thương đi qua IDamageable (Gun.cs / VRGrenade.cs nằm ngoài folder NPC, không sửa): cả súng lẫn
/// lựu đạn của người chơi đều gọi ApplyDamage(float, RaycastHit), không cho biết loại.
/// VRGrenade.Explode tắt hết collider của quả bom rồi mới gây sát thương (ApplyBlast) và Destroy cuối frame, nên quả
/// VRGrenade đã tắt hết collider trong tầm nổ = vụ nổ đang gây sát thương.
/// </summary>
public static class DamageSources
{
    private const float MaxBlastRadius = 8f;

    public static bool TryFindExplodingGrenade(Vector3 point, out Vector3 center)
    {
        center = point;
        float best = MaxBlastRadius;
        bool found = false;
        foreach (VRGrenade g in Object.FindObjectsByType<VRGrenade>(FindObjectsSortMode.None))
        {
            if (g == null) continue;
            float d = Vector3.Distance(g.transform.position, point);
            if (d > best || !AllCollidersOff(g)) continue;
            best = d;
            center = g.transform.position;
            found = true;
        }
        return found;
    }

    /// <summary>
    /// Hướng bay thật của phát đạn người chơi vừa trúng hit. Gun không cho biết đầu nòng, nhưng hit.distance đo từ đúng đó:
    /// tìm Transform thuộc một khẩu Gun cách hit.point đúng quãng ấy và đang chĩa về phía đó.
    /// false = không phải Gun bắn (tia dò của test, nguồn khác): đừng suy ra trúng / trượt.
    /// </summary>
    public static bool TryFindShotDirection(in RaycastHit hit, out Vector3 dir)
    {
        const float DistanceTolerance = 0.002f, MaxAngle = 25f; // góc: gồm cả độ tản
        dir = default;
        float best = DistanceTolerance;
        bool found = false;
        foreach (Gun gun in Object.FindObjectsByType<Gun>(FindObjectsSortMode.None))
        {
            if (Mathf.Abs(Vector3.Distance(gun.transform.position, hit.point) - hit.distance) > 1.5f) continue;
            foreach (Transform t in gun.GetComponentsInChildren<Transform>())
            {
                Vector3 to = hit.point - t.position;
                float error = Mathf.Abs(to.magnitude - hit.distance);
                if (error > best || Vector3.Angle(t.forward, to) > MaxAngle) continue;
                best = error;
                dir = to.normalized;
                found = true;
            }
        }
        return found;
    }

    private static bool AllCollidersOff(VRGrenade g)
    {
        Collider[] cols = g.GetComponentsInChildren<Collider>();
        if (cols.Length == 0) return false;
        foreach (Collider c in cols) if (c.enabled) return false;
        return true;
    }
}
