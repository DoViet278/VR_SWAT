using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Thân người trong scene (mọi NPC có NPCLocomotion: đồng đội, nghi phạm, con tin; và người chơi) để NPC không đẩy / đi
/// xuyên qua nhau:
/// - Constrain: bỏ phần chuyển động đi lấn vào thân người khác (giữ phần trượt ngang), nên hai người không bao giờ chồng
///   lên nhau và NPC không đẩy CharacterController của người chơi. Con tin đang bị nghi phạm giữ thì không xét cặp đó.
/// - TryFindDetour: điểm đi vòng sang trái / phải người đang chặn đường (trên NavMesh, đi thẳng tới được, không vướng
///   người khác, từ đó đi tiếp được về đường cũ).
/// - EnsureWorldObstacles: vật mang tag "Cover" chưa có NavMeshObstacle thì thêm obstacle khoét NavMesh (đặt lại sau
///   lần bake vẫn được đi vòng). Người chơi không có obstacle (xem EnsureWorldObstacles).
/// </summary>
public static class NPCBodies
{
    public const float DefaultRadius = 0.3f;
    public const float PlayerRadius = 0.25f;
    /// <summary>Khoảng hở thêm giữa hai thân (m).</summary>
    public const float Margin = 0.05f;
    /// <summary>Kiểm tra đường đi cho phép lướt sát hơn tổng bán kính ngần này (m).</summary>
    private const float PathSlack = 0.03f;

    /// <summary>
    /// Nghiêng vai lách qua người chơi (NPCLocomotion.SqueezePastPlayer): được sát thêm ngần này (m). Người chơi đứng giữa hành
    /// lang trước cửa của Main Scene chỉ chừa 0.47 m tới mép NavMesh, phải nhỏ hơn thế mới có người qua được.
    /// </summary>
    private const float SqueezeSlack = 0.15f;

    /// <summary>Khoảng cách tâm - tâm tối thiểu giữa self và b.</summary>
    public static float Limit(NPCLocomotion self, Body b) =>
        (self != null ? self.BodyRadius : DefaultRadius) + b.Radius + Margin - (b.IsPlayer && self != null && self.SqueezePastPlayer ? SqueezeSlack : 0f);

    public struct Body
    {
        public Vector3 Position;
        public float Radius;
        public Vector3 Velocity;
        public NPCLocomotion Npc; // null = người chơi
        public bool IsPlayer => Npc == null;
    }

    private static readonly List<NPCLocomotion> s_All = new();
    private static readonly List<Body> s_Bodies = new();
    private static int s_BodiesFrame = -1;
    private static Vector3 s_PlayerPrev;
    private static Vector3 s_PlayerVel;
    private static int s_PlayerFrame = -1;
    private static bool s_CoversDone;

    public static void Register(NPCLocomotion npc)
    {
        if (npc != null && !s_All.Contains(npc)) s_All.Add(npc);
        EnsureWorldObstacles();
    }

    public static void Unregister(NPCLocomotion npc) => s_All.Remove(npc);

    /// <summary>Mọi thân trong scene của frame này (NPC đang bật + người chơi).</summary>
    public static List<Body> All
    {
        get
        {
            if (s_BodiesFrame == Time.frameCount) return s_Bodies;
            s_BodiesFrame = Time.frameCount;
            s_Bodies.Clear();
            foreach (NPCLocomotion n in s_All)
                if (n != null && n.IsBody)
                    s_Bodies.Add(new Body { Position = n.transform.position, Radius = n.BodyRadius, Velocity = n.Velocity, Npc = n });
            Camera cam = Camera.main;
            if (cam != null)
            {
                Vector3 p = cam.transform.position;
                if (s_PlayerFrame >= 0 && Time.deltaTime > 0f)
                {
                    Vector3 v = Flat(p - s_PlayerPrev) / Time.deltaTime;
                    s_PlayerVel = v.magnitude > 10f ? Vector3.zero : Vector3.Lerp(s_PlayerVel, v, 0.3f); // bỏ teleport
                }
                s_PlayerPrev = p;
                s_PlayerFrame = Time.frameCount;
                s_Bodies.Add(new Body { Position = p, Radius = PlayerRadius, Velocity = s_PlayerVel, Npc = null });
            }
            return s_Bodies;
        }
    }

    /// <summary>
    /// Bỏ phần delta đi lấn vào thân người khác (chỉ xét phần đang tiến lại gần; đi ra xa / trượt ngang vẫn được).
    /// blocker = thân chặn nhiều nhất (hasBlocker = false nếu không bị chặn).
    /// </summary>
    public static Vector3 Constrain(NPCLocomotion self, Vector3 from, Vector3 delta, out Body blocker, out bool hasBlocker)
    {
        blocker = default;
        hasBlocker = false;
        float worstCut = 0f;
        List<Body> bodies = All;
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (Body b in bodies)
            {
                if (b.Npc == self || Ignore(self, b)) continue;
                if (Mathf.Abs(b.Position.y - from.y) > 2.2f) continue; // tầng khác
                Vector3 to = Flat(b.Position - from);
                float limit = Limit(self, b);
                float dist = to.magnitude;
                if (dist > limit + delta.magnitude + 0.01f) continue;
                Vector3 next = Flat(from + delta - b.Position);
                if (next.magnitude >= limit) continue;
                Vector3 n = dist > 0.0001f ? to / dist : Flat(self.transform.forward);
                float approach = Vector3.Dot(Flat(delta), n);
                if (approach <= 0f) continue;
                float allowed = Mathf.Max(0f, dist - limit);
                float cut = approach - Mathf.Min(approach, allowed);
                if (cut <= 0f) continue;
                delta -= n * cut;
                if (cut > worstCut)
                {
                    worstCut = cut;
                    blocker = b;
                    hasBlocker = true;
                }
            }
        }
        return delta;
    }

    /// <summary>Con tin đang bị nghi phạm giữ (bắt làm lá chắn) đứng sát nghi phạm: không chặn nhau.</summary>
    private static bool Ignore(NPCLocomotion self, Body other)
    {
        if (other.Npc == null || self == null) return false;
        return IsHeldBy(self, other.Npc) || IsHeldBy(other.Npc, self);
    }

    private static bool IsHeldBy(NPCLocomotion who, NPCLocomotion holder) =>
        who.TryGetComponent(out NPCAgentBase agent) && agent.HeldByObject == holder.gameObject;

    /// <summary>
    /// Điểm đi vòng qua người đang chặn: thử 2 bên (cạnh người đó và nhích lên trước một chút), điểm phải trên NavMesh,
    /// đi thẳng tới được, đường tới đó không sát người khác, và từ đó đi thẳng được tới next (góc đường kế tiếp).
    /// Chọn điểm làm tổng quãng đường ngắn nhất. false = không vòng được.
    /// </summary>
    public static bool TryFindDetour(NPCLocomotion self, Body blocker, Vector3 next, out Vector3 point)
    {
        point = default;
        Vector3 me = self.transform.position;
        Vector3 fwd = Flat(blocker.Position - me);
        if (fwd.sqrMagnitude < 0.0001f) fwd = Flat(next - me);
        if (fwd.sqrMagnitude < 0.0001f) return false;
        fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        float side = Limit(self, blocker) + 0.2f;
        float best = float.PositiveInfinity;
        Vector3 blockerFeet = new(blocker.Position.x, me.y, blocker.Position.z);
        foreach (float s in new[] { 1f, -1f })
        foreach (float along in new[] { 0.3f, 0f, 0.7f })
        {
            Vector3 wanted = blockerFeet + right * (s * side) + fwd * along;
            if (!NavMesh.SamplePosition(wanted, out NavMeshHit hit, 0.3f, NavMesh.AllAreas)) continue;
            Vector3 c = hit.position;
            if (NavMesh.Raycast(me, c, out _, NavMesh.AllAreas)) continue;
            if (!SegmentClear(self, me, c)) continue;
            if (NavMesh.Raycast(c, next, out NavMeshHit toNext, NavMesh.AllAreas) && Vector3.Distance(toNext.position, next) > 0.5f) continue;
            float cost = Vector3.Distance(me, c) + Vector3.Distance(c, next);
            if (cost < best)
            {
                best = cost;
                point = c;
            }
        }
        return best < float.PositiveInfinity;
    }

    /// <summary>
    /// Có thân người nằm ngay trên hướng dir, khoảng hở (sau khi trừ tổng bán kính) dưới maxGap m: đi tiếp là lấn vào.
    /// blocker = thân gần nhất như vậy.
    /// </summary>
    public static bool IsBodyAhead(NPCLocomotion self, Vector3 from, Vector3 dir, float maxGap, out Body blocker)
    {
        blocker = default;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.0001f) return false;
        dir.Normalize();
        float best = float.PositiveInfinity;
        foreach (Body b in All)
        {
            if (b.Npc == self || Ignore(self, b)) continue;
            if (Mathf.Abs(b.Position.y - from.y) > 2.2f) continue;
            Vector3 to = Flat(b.Position - from);
            float along = Vector3.Dot(to, dir);
            if (along <= 0f) continue;
            float rs = Limit(self, b);
            float lateral = (to - dir * along).magnitude;
            if (lateral >= rs) continue;
            float gap = along - Mathf.Sqrt(Mathf.Max(0f, rs * rs - lateral * lateral));
            if (gap > maxGap || gap >= best) continue;
            best = gap;
            blocker = b;
        }
        return best < float.PositiveInfinity;
    }

    private static readonly NavMeshPath s_PathA = new();
    private static readonly NavMeshPath s_PathB = new();

    /// <summary>
    /// Đường khác khi không né ngang được: điểm trung gian quanh người chặn (12 hướng, 2 bán kính) mà tới đó có đường
    /// NavMesh không lướt qua ai, và từ đó tới destination cũng có đường không lướt qua ai. Trả các góc đường đi tới điểm
    /// trung gian (đi theo từng góc). false = không còn đường nào.
    /// </summary>
    public static bool TryFindReroute(NPCLocomotion self, Body blocker, Vector3 destination, List<Vector3> corners)
    {
        corners.Clear();
        Vector3 me = self.transform.position;
        float ring = Limit(self, blocker);
        Vector3 blockerFeet = new(blocker.Position.x, me.y, blocker.Position.z);
        float best = float.PositiveInfinity;
        Vector3[] bestCorners = null;
        foreach (float r in new[] { ring + 0.15f, ring + 0.5f, ring + 1f })
        for (int i = 0; i < 12; i++)
        {
            Vector3 wanted = blockerFeet + Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward * r;
            if (!NavMesh.SamplePosition(wanted, out NavMeshHit hit, 0.5f, NavMesh.AllAreas)) continue;
            Vector3 c = hit.position;
            if (!IsSpotFree(self, c)) continue;
            if (!NavMesh.CalculatePath(me, c, NavMesh.AllAreas, s_PathA) || s_PathA.status != NavMeshPathStatus.PathComplete) continue;
            if (!PathClear(self, s_PathA.corners)) continue;
            if (!NavMesh.CalculatePath(c, destination, NavMesh.AllAreas, s_PathB) || s_PathB.status != NavMeshPathStatus.PathComplete) continue;
            if (!PathClear(self, s_PathB.corners)) continue;
            float cost = Length(s_PathA.corners) + Length(s_PathB.corners);
            if (cost >= best) continue;
            best = cost;
            bestCorners = s_PathA.corners;
        }
        if (bestCorners == null) return false;
        for (int i = 1; i < bestCorners.Length; i++) corners.Add(bestCorners[i]);
        return corners.Count > 0;
    }

    private static float Length(Vector3[] c)
    {
        float l = 0f;
        for (int i = 1; i < c.Length; i++) l += Vector3.Distance(c[i - 1], c[i]);
        return l;
    }

    /// <summary>Chỗ point không có ai đứng (cách mọi thân khác ít nhất tổng bán kính). self null = bán kính mặc định.</summary>
    public static bool IsSpotFree(NPCLocomotion self, Vector3 point, GameObject ignore = null)
    {
        foreach (Body b in All)
        {
            if (b.Npc == self || (self != null && Ignore(self, b)) || (ignore != null && b.Npc != null && b.Npc.gameObject == ignore)) continue;
            if (Mathf.Abs(b.Position.y - point.y) > 2.2f) continue;
            if (Flat(b.Position - point).magnitude < Limit(self, b)) return false;
        }
        return true;
    }

    /// <summary>Đường đi (các góc của NavMeshPath) không lướt qua sát thân nào khác (người chơi, NPC đang đứng).</summary>
    public static bool PathClear(NPCLocomotion self, Vector3[] corners, GameObject ignore = null)
    {
        for (int i = 1; i < corners.Length; i++)
            if (!SegmentClear(self, corners[i - 1], corners[i], ignore)) return false;
        return true;
    }

    /// <summary>Đoạn a -> b không đi sát thân nào (trừ self) dưới tổng bán kính.</summary>
    private static bool SegmentClear(NPCLocomotion self, Vector3 a, Vector3 b, GameObject ignore = null)
    {
        Vector3 ab = Flat(b - a);
        float len2 = ab.sqrMagnitude;
        foreach (Body body in All)
        {
            if (body.Npc == self || Ignore(self, body) || (ignore != null && body.Npc != null && body.Npc.gameObject == ignore)) continue;
            Vector3 ap = Flat(body.Position - a);
            float t = len2 > 0.0001f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / len2) : 0f;
            float d = (ap - ab * t).magnitude;
            // Lướt qua sát hơn tổng bán kính một chút vẫn được: Constrain tự trượt ngang lúc đi qua.
            if (d < Limit(self, body) - PathSlack) return false;
        }
        return true;
    }

    /// <summary>
    /// Vật tag "Cover" chưa có NavMeshObstacle: thêm obstacle khoét NavMesh (cover đặt / dời sau lần bake vẫn được đi
    /// vòng). Người chơi KHÔNG có obstacle: obstacle của agent (RVO) làm đồng đội đứng ì khi cần tới sát người chơi
    /// (tay nắm cửa, chỗ còng...); Constrain + TryFindDetour đã lo việc không đẩy và đi vòng người chơi.
    /// </summary>
    public static void EnsureWorldObstacles()
    {
        if (!Application.isPlaying) return;
        if (s_CoversDone) return;
        s_CoversDone = true;
        GameObject[] covers;
        try { covers = GameObject.FindGameObjectsWithTag("Cover"); }
        catch (UnityException) { return; } // project không có tag Cover
        foreach (GameObject c in covers)
        {
            if (c.GetComponentInChildren<NavMeshObstacle>() != null) continue;
            Collider col = c.GetComponent<Collider>();
            if (col == null || col.isTrigger) continue;
            var ob = c.AddComponent<NavMeshObstacle>();
            ob.shape = NavMeshObstacleShape.Box;
            Bounds local = new(c.transform.InverseTransformPoint(col.bounds.center), Vector3.Scale(col.bounds.size, Inverse(c.transform.lossyScale)));
            ob.center = local.center;
            ob.size = local.size;
            ob.carving = true;
            ob.carveOnlyStationary = true;
        }
    }

    private static Vector3 Inverse(Vector3 s) =>
        new(Mathf.Abs(s.x) > 1e-4f ? 1f / s.x : 1f, Mathf.Abs(s.y) > 1e-4f ? 1f / s.y : 1f, Mathf.Abs(s.z) > 1e-4f ? 1f / s.z : 1f);

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        s_All.Clear();
        s_Bodies.Clear();
        s_BodiesFrame = -1;
        s_PlayerFrame = -1;
        s_CoversDone = false;
    }
}

