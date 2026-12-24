using System.Collections.Generic;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Doors;

// Quy ước chung của các node làm việc theo lệnh:
// - Ghi nhớ OrderId lúc bắt đầu. OrderId đổi, hoặc có địch / có nghi phạm cần canh (Teammate.NeedsAttention)
//   thì trả Failure ngay để Selector chọn lại nhánh (lệnh mới luôn cắt lệnh cũ trong vòng 1 frame).
// - Việc thất bại (cửa khóa, hết giờ...) thì gọi ReportDone(id, false) rồi trả Success, để node ReportDone phía sau
//   chỉ đứng giữ vị trí. Việc thành công thì trả Success, node ReportDone báo true.
// - Lệnh đã báo xong (bị ngắt vì giao chiến rồi quay lại) thì trả Success ngay, không làm lại.

/// <summary>
/// Hàm dùng chung cho Condition / Action của đồng đội.
/// Lệnh (Order*) đọc từ component Teammate (nguồn chính, Teammate ghi lại lên Blackboard để xem trong graph),
/// nên node chỉ cần ô Self (chưa nối thì là GameObject đang chạy graph).
/// </summary>
public static class TeammateNodeUtils
{
    /// <summary>Mỗi bước di chuyển tối đa ngần này giây, để lệnh không bị treo.</summary>
    public const float MoveTimeout = 10f;

    public static Teammate Of(GameObject go) => NPCConditionUtils.ComponentOf<Teammate>(go);

    public static Teammate Of(BlackboardVariable<GameObject> self, GameObject graphOwner) =>
        NPCConditionUtils.ComponentOf<Teammate>(self, graphOwner);

    /// <summary>
    /// Đi tới destination: chạy nếu xa hơn RunDistance, không thì đi nhanh chiến thuật (TacticalMoveBlend; tactical
    /// = false: đi bộ thường, dùng khi đi theo người chơi). Trả false nếu không có đường.
    /// </summary>
    public static bool MoveTo(Teammate t, NavMeshAgent agent, Vector3 destination, float stoppingDistance = 0.15f, bool tactical = true)
    {
        float near = tactical ? t.TacticalMoveBlend : 1f;
        float blend = Vector3.Distance(t.transform.position, destination) > t.RunDistance ? 2f : near;
        return NPCActionUtils.MoveTo(agent, destination, NPCActionUtils.SpeedFor(t.gameObject, blend), stoppingDistance);
    }

    /// <summary>Tốc độ đi chiến thuật của đồng đội khi làm lệnh (đoạn ngắn: tới tay nắm, chỗ ném flash...).</summary>
    public static float TacticalSpeed(Teammate t) => NPCActionUtils.SpeedFor(t.gameObject, t.TacticalMoveBlend);

    /// <summary>Đứng yên, quay mặt về look và giữ súng chĩa thẳng vào look.</summary>
    public static void HoldAim(Teammate t, NavMeshAgent agent, Vector3 look)
    {
        NPCActionUtils.Stop(agent);
        look = AttentionOr(t, look);
        NPCWeaponHolder holder = t.GetComponentInChildren<NPCWeaponHolder>();
        t.LookAt(holder != null ? holder.LookPointFor(look) : look); // bị che: quay về góc khuất nòng đang chĩa
        // Đang phát idle ngẫu nhiên (đứng canh lâu, không có địch): để súng hạ, hết idle mới giơ lại.
        if (t.TryGetComponent(out NPCIdleVariety idle) && idle.Playing >= 0) return;
        if (holder != null && holder.HasWeapon && !holder.IsReloading) holder.KeepAiming(look);
    }

    /// <summary>Vừa có súng / nổ / phá cửa: chĩa súng về phía đó (NPCNoiseAttention đang quay thân sang), không thì giữ look.</summary>
    public static Vector3 AttentionOr(Teammate t, Vector3 look) =>
        t.TryGetComponent(out NPCLocomotion loco) && loco.HasAttention ? AimHeight(loco.AttentionPoint, t.transform.position) : look;

    /// <summary>Đứng yên canh người target (nghi phạm đã khống chế...): quay mặt và chĩa súng vào ngực người đó, bám theo khi họ cử động.</summary>
    public static void HoldAim(Teammate t, NavMeshAgent agent, GameObject target)
    {
        NPCActionUtils.Stop(agent);
        NPCWeaponHolder holder = t.GetComponentInChildren<NPCWeaponHolder>();
        Vector3 center = NPCConditionUtils.CenterOf(target);
        t.LookAt(holder != null ? holder.LookPointFor(center) : center); // bị che: quay về góc khuất nòng đang chĩa
        if (t.TryGetComponent(out NPCIdleVariety idle) && idle.Playing >= 0) return;
        if (holder != null && holder.HasWeapon && !holder.IsReloading) holder.KeepAiming(target);
    }


    /// <summary>
    /// Chỗ đứng quanh target (cách range.x - range.y m) mà đường bắn từ ngực tới thân target không bị tường / đồ vật /
    /// người chắn, đi tới được, không ai đứng, không nằm trong except (chỗ đã tới mà không thấy). Ưu tiên chỗ gần mình nhất. Dùng khi đang canh mà target bị khuất.
    /// </summary>
    public static bool FindClearAimSpot(Teammate t, NavMeshAgent agent, GameObject target, Vector2 range, out Vector3 spot,
        bool avoidOthersFire = false, List<Vector3> except = null)
    {
        spot = default;
        if (t == null || agent == null || target == null) return false;
        Vector3 center = NPCConditionUtils.CenterOf(target), pos = target.transform.position, self = t.transform.position;
        NPCLocomotion loco = t.GetComponent<NPCLocomotion>();
        var path = new NavMeshPath();
        float best = float.MaxValue;
        foreach (float r in new[] { (range.x + range.y) * 0.5f, range.x, range.y })
        for (int i = 0; i < 16; i++)
        {
            Vector3 dir = Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward;
            if (!NavMesh.SamplePosition(pos + dir * r, out NavMeshHit hit, 0.5f, agent.areaMask)) continue;
            Vector3 c = hit.position;
            if (Mathf.Abs(c.y - pos.y) > 0.6f) continue;
            float cost = Vector3.Distance(c, self);
            if (cost >= best) continue;
            if (!ClearShot(c + Vector3.up * 1.35f, center, t.transform, target.transform)) continue;
            if (loco != null && !NPCBodies.IsSpotFree(loco, c)) continue;
            if (avoidOthersFire && (t.BlocksOthersFire(c, center) || NPCDoorUtils.InDoorway(c, DoorClearance))) continue;
            // Súng bắn lọt mà mắt không thấy (mép tủ, đồ treo...) thì tới nơi cũng không bắn được.
            if (!NPCConditionUtils.HasLineOfSight(c + Vector3.up * NPCConditionUtils.EyeHeight, t.gameObject, target)) continue;
            if (except != null && except.Exists(e => Vector3.Distance(e, c) < 0.8f)) continue;
            if (!NavMesh.CalculatePath(agent.transform.position, c, agent.areaMask, path) || path.status != NavMeshPathStatus.PathComplete) continue;
            if (NPCDoorUtils.CrossesLockedDoor(path)) continue;
            best = cost;
            spot = c;
        }
        return best < float.MaxValue;
    }

    /// <summary>Đứng cách tay nắm / ổ khóa tối đa ngần này (m, mặt phẳng ngang) thì tay vẫn với tới.</summary>
    private const float DoorReach = 0.75f;
    private static readonly float[] s_WorkDepths = { 0.6f, 0.45f, 0.35f };
    private static readonly float[] s_WorkSides = { 0f, 0.2f, -0.2f, 0.35f, -0.35f, 0.5f, -0.5f };

    /// <summary>
    /// Chỗ đứng để mở / phá khóa cửa: wanted nếu còn trống, không thì (người chơi đứng ngay đó) chỗ trống khác cùng phía cửa
    /// mà tay vẫn với tới handle, gần wanted nhất. Không có chỗ nào: false (spot = wanted).
    /// </summary>
    public static bool FindDoorWorkSpot(Teammate t, NavMeshAgent agent, DoorController door, float side, Vector3 handle, Vector3 wanted, out Vector3 spot)
    {
        spot = wanted;
        NPCLocomotion loco = t.GetComponent<NPCLocomotion>();
        if (loco == null) return true;
        Vector3 self = t.transform.position;
        Vector3 outward = Vector3.ProjectOnPlane(door.transform.forward * side, Vector3.up).normalized, lateral = Vector3.Cross(Vector3.up, outward);
        Vector3 foot = new(handle.x, self.y, handle.z);
        var path = new NavMeshPath();
        float best = float.MaxValue;
        Vector3 found = wanted;

        void Consider(Vector3 c, float slack)
        {
            if (!NavMesh.SamplePosition(c, out NavMeshHit hit, slack, agent.areaMask)) return;
            Vector3 p = hit.position;
            if (NPCDoorUtils.DoorSide(door, p) != side || FlatDistance(p, foot) > DoorReach || !NPCBodies.IsSpotFree(loco, p)) return;
            float cost = FlatDistance(p, wanted) + 0.3f * FlatDistance(p, self);
            if (cost >= best) return;
            if (!NavMesh.CalculatePath(self, p, agent.areaMask, path) || path.status != NavMeshPathStatus.PathComplete) return;
            if (!NPCBodies.PathClear(loco, path.corners)) cost += 1f; // phải lách qua người khác mới tới
            if (cost >= best) return;
            best = cost;
            found = p;
        }

        Consider(wanted, 0.1f);
        if (best < 1f) { spot = found; return true; }
        foreach (float d in s_WorkDepths)
            foreach (float s in s_WorkSides)
                Consider(foot + outward * d + lateral * s, 0.15f);
        spot = found;
        return best < float.MaxValue;
    }

    /// <summary>
    /// Đang tới tay nắm / ổ khóa mà bị người khác (người chơi) chắn: đã với tới handle rồi thì làm luôn từ chỗ đang đứng (true).
    /// Chưa với tới: cứ 1 s tìm lại chỗ đứng khác (người chơi có thể đã dời). blocked: giữ giữa các frame.
    /// </summary>
    public static bool BlockedAtDoor(Teammate t, NavMeshAgent agent, DoorController door, float side, Vector3 handle, Vector3 wanted, ref float blocked)
    {
        if (!t.TryGetComponent(out NPCLocomotion loco) || loco.Blocking is NPCLocomotion.BlockState.Free or NPCLocomotion.BlockState.Detouring)
        {
            blocked = 0f;
            return false;
        }
        blocked += Time.deltaTime;
        if (blocked > 0.4f && FlatDistance(t.transform.position, handle) <= DoorReach) return true;
        if (blocked < 1f) return false;
        blocked = 0f;
        if (FindDoorWorkSpot(t, agent, door, side, handle, wanted, out Vector3 spot)) NPCActionUtils.MoveTo(agent, spot, TacticalSpeed(t), 0.1f);
        return false;
    }

    private static float FlatDistance(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

    private static readonly float[] s_StepRadii = { 0.4f, 0.7f, 1f, 1.4f };

    /// <summary>
    /// Chỗ cách đây một hai bước mà mắt thấy, đường đạn tới target trống VÀ đủ khoảng trống để chĩa súng (nòng không vướng tường,
    /// khung cửa, đồ vật). Dùng khi đang bị bắn mà đứng sát tường / sau con tin không bắn được, hoặc bị địch áp sát (minDistance:
    /// chỗ mới phải cách target ít nhất ngần này). Ưu tiên chỗ gần nhất, bỏ qua chỗ trong except (đã thử mà không bước tới được).
    /// </summary>
    public static bool FindStepToFire(Teammate t, NavMeshAgent agent, GameObject target, List<Vector3> except, out Vector3 spot, float minDistance = 0f)
    {
        spot = default;
        if (t == null || agent == null || target == null) return false;
        Vector3 center = NPCConditionUtils.CenterOf(target), self = agent.nextPosition;
        NPCLocomotion loco = t.GetComponent<NPCLocomotion>();
        foreach (float r in s_StepRadii)
            for (int i = 0; i < 12; i++)
            {
                Vector3 wanted = self + Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward * r;
                if (!NavMesh.SamplePosition(wanted, out NavMeshHit hit, 0.15f, agent.areaMask)) continue;
                Vector3 c = hit.position;
                if (FlatDistance(c, target.transform.position) < minDistance) continue;
                if (except.Exists(e => Vector3.Distance(e, c) < 0.3f)) continue;
                if (NavMesh.Raycast(self, c, out _, agent.areaMask)) continue; // phải bước thẳng tới được
                if (loco != null && !NPCBodies.IsSpotFree(loco, c)) continue;
                Vector3 chest = c + Vector3.up * 1.35f;
                if (!ClearShot(chest, center, t.transform, target.transform) || !GunFits(chest, center, t.transform, target.transform)) continue;
                if (t.BlocksOthersFire(c, center)) continue;
                if (!NPCConditionUtils.HasLineOfSight(c + Vector3.up * NPCConditionUtils.EyeHeight, t.gameObject, target)) continue;
                spot = c;
                return true;
            }
        return false;
    }

    /// <summary>Súng (bên vai phải, dài ~1 m) chĩa từ chest về aim không chạm gì.</summary>
    private static bool GunFits(Vector3 chest, Vector3 aim, Transform self, Transform target)
    {
        const float length = 1.1f, radius = 0.1f;
        Vector3 dir = (aim - chest).normalized;
        Vector3 shoulder = chest + Vector3.Cross(Vector3.up, dir).normalized * 0.15f;
        int n = Physics.SphereCastNonAlloc(shoulder, radius, dir, s_ShotHits, length, NPCHitboxes.SolidLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Transform hit = s_ShotHits[i].transform;
            if (hit != null && !hit.IsChildOf(self) && !hit.IsChildOf(target)) return false;
        }
        return true;
    }

    /// <summary>Đứng bắn thì cách mặt cửa (ngay trước ô cửa) ít nhất ngần này (m): người sau còn đi qua được.</summary>
    public const float DoorClearance = 1.2f;

    private static readonly RaycastHit[] s_ShotHits = new RaycastHit[32];

    /// <summary>Đoạn from -> to không bị gì chắn (bỏ qua self, target, trigger, vật rời có vật lý, vật rất nhỏ).</summary>
    public static bool ClearShot(Vector3 from, Vector3 to, Transform self, Transform target)
    {
        Vector3 d = to - from;
        float len = d.magnitude;
        if (len < 0.05f) return true;
        int n = Physics.RaycastNonAlloc(from, d / len, s_ShotHits, len, NPCHitboxes.SolidLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = s_ShotHits[i].collider;
            if (c == null) continue;
            if ((self != null && c.transform.IsChildOf(self)) || (target != null && c.transform.IsChildOf(target))) continue;
            if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
            if (c.GetComponentInParent<NPCAgentBase>() == null && SwatPlayerHealth.Of(c.gameObject) == null && c.bounds.size.magnitude < 0.3f) continue;
            return false;
        }
        return true;
    }
    /// <summary>Điểm ngắm ngang tầm ngực (đặt lệnh HoldAim bằng điểm trên sàn cũng được).</summary>
    public static Vector3 AimHeight(Vector3 point, Vector3 self) =>
        point.y < self.y + 0.5f ? new Vector3(point.x, self.y + 1.3f, point.z) : point;

    // ---------- Góc phòng ----------

    private const float SweepStep = 10f;      // độ giữa 2 tia quét
    private const float SweepFrom = 160f;     // bắt đầu từ góc chết sát tường cửa
    private const float SweepTo = -20f;       // quét qua giữa phòng một chút
    private const float SweepRange = 15f;     // m
    private const float MinCornerDist = 1.2f; // góc gần hơn thế là tường sát người, bỏ
    private const float MergeAngle = 25f;     // 2 góc cách nhau ít hơn thế thì giữ góc xa hơn

    /// <summary>
    /// Người này vào bên trái (clearLeft) hay bên phải. Cửa không đủ điểm thì theo Slot (A trái, B phải).
    /// </summary>
    public static bool IsLeftEntry(Teammate t, Vector3 from, DoorController door)
    {
        if (door != null && door.clearLeft != null && door.clearRight != null)
            return Vector3.Distance(from, door.clearLeft.position) <= Vector3.Distance(from, door.clearRight.position);
        return t.Slot == 0;
    }

    /// <summary>
    /// Các điểm chĩa súng khi clear phòng, theo thứ tự quét: góc chết phía mình -> các góc xa -> cuối cùng là look
    /// (giữa phòng). Dùng TeammateRoomCorners trên cửa nếu có, không thì tự dò bằng NavMesh.Raycast.
    /// </summary>
    public static void BuildClearPoints(Teammate t, Vector3 from, Vector3 look, DoorController door, List<Vector3> result)
    {
        result.Clear();
        Vector3 into = look - from;
        into.y = 0f;
        if (into.sqrMagnitude < 0.01f) into = t.transform.forward;
        into.y = 0f;
        into.Normalize();
        float sign = IsLeftEntry(t, from, door) ? -1f : 1f; // góc âm = bên trái

        TeammateRoomCorners manual = door != null ? door.GetComponent<TeammateRoomCorners>() : null;
        if (manual != null && manual.corners != null && manual.corners.Length > 0) AddManualCorners(t, from, into, sign, manual, result);
        else AddAutoCorners(t, from, into, sign, result);

        result.Add(AimHeight(look, from));
    }

    private static void AddManualCorners(Teammate t, Vector3 from, Vector3 into, float sign, TeammateRoomCorners manual, List<Vector3> result)
    {
        var mine = new List<(float angle, Vector3 point)>();
        var all = new List<(float angle, Vector3 point)>();
        foreach (Transform c in manual.corners)
        {
            if (c == null) continue;
            Vector3 d = c.position - from;
            d.y = 0f;
            float a = Vector3.SignedAngle(into, d, Vector3.up) * sign; // dương = phía mình
            all.Add((a, c.position));
            if (a >= -15f) mine.Add((a, c.position));
        }
        List<(float angle, Vector3 point)> list = mine.Count > 0 ? mine : all;
        list.Sort((x, y) => y.angle.CompareTo(x.angle)); // góc chết (xa trục nhất) trước
        for (int i = 0; i < list.Count && i < t.MaxCorners; i++) result.Add(AimHeight(list[i].point, from));
    }

    private static void AddAutoCorners(Teammate t, Vector3 from, Vector3 into, float sign, List<Vector3> result)
    {
        Vector3 origin = NavMesh.SamplePosition(from, out NavMeshHit onMesh, 1f, NavMesh.AllAreas) ? onMesh.position : from;
        int n = Mathf.RoundToInt((SweepFrom - SweepTo) / SweepStep) + 1;
        var angles = new float[n];
        var dist = new float[n];
        var pts = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            angles[i] = sign * (SweepFrom - i * SweepStep);
            Vector3 dir = Quaternion.AngleAxis(angles[i], Vector3.up) * into;
            Vector3 end = origin + dir * SweepRange;
            if (NavMesh.Raycast(origin, end, out NavMeshHit hit, NavMesh.AllAreas))
            {
                dist[i] = hit.distance;
                pts[i] = hit.position;
            }
            else
            {
                dist[i] = SweepRange;
                pts[i] = end;
            }
        }

        // Góc phòng = chỗ tia đi xa nhất cục bộ (phòng chữ nhật: tia vào góc dài hơn tia vào giữa tường).
        var corners = new List<int>();
        for (int i = 1; i < n - 1; i++)
        {
            if (dist[i] < MinCornerDist || dist[i] < dist[i - 1] || dist[i] <= dist[i + 1]) continue;
            int last = corners.Count - 1;
            if (last >= 0 && Mathf.Abs(angles[i] - angles[corners[last]]) < MergeAngle)
            {
                if (dist[i] > dist[corners[last]]) corners[last] = i;
                continue;
            }
            corners.Add(i);
        }

        // Không thấy góc nào (phòng tròn / hành lang): chĩa vào chỗ xa nhất phía mình.
        if (corners.Count == 0)
        {
            int best = -1;
            for (int i = 0; i < n; i++)
            {
                float a = Mathf.Abs(angles[i]);
                if (a < 30f || a > 120f) continue;
                if (best < 0 || dist[i] > dist[best]) best = i;
            }
            if (best >= 0) corners.Add(best);
        }

        // Nhiều hơn MaxCorners: bỏ góc gần nhất, giữ thứ tự quét.
        while (corners.Count > t.MaxCorners)
        {
            int nearest = 0;
            for (int k = 1; k < corners.Count; k++)
                if (dist[corners[k]] < dist[corners[nearest]]) nearest = k;
            corners.RemoveAt(nearest);
        }
        foreach (int i in corners) result.Add(AimHeight(pts[i], from));
    }
}
