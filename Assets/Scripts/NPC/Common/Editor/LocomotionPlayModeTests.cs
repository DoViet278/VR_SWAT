using System.Collections.Generic;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode trượt chân: cho Enemy, Hostage, Teammate đi bộ / chạy / đi khom theo NavMeshAgent (graph tắt) và đo
/// bàn chân đang chạm đất trượt trên sàn bao nhiêu so với tốc độ thân. Chân khớp thì chân trụ đứng yên (trượt ~0).
/// Chạy: Tools/VR SWAT/Tests/Locomotion - Foot Slide, hoặc NPCPlayModeTests.Run("Locomotion.FootSlide").
/// </summary>
[InitializeOnLoad]
public static class LocomotionPlayModeTests
{
    /// <summary>Trượt / tốc độ thân tối đa được chấp nhận.</summary>
    private const float MaxSlipRatio = 0.15f;

    private static readonly int IsCrouchingHash = Animator.StringToHash("IsCrouching");

    static LocomotionPlayModeTests()
    {
        T.Register("Locomotion.FootSlide", FootSlideTest, 480f);
        T.Register("Locomotion.WallClip", WallClipTest, 480f);
    }

    [MenuItem("Tools/VR SWAT/Tests/Locomotion - Wall Clip")]
    private static void RunWallClip() => T.Run("Locomotion.WallClip");

    /// <summary>
    /// Xuyên tường: cho Enemy, Hostage, Teammate đi bộ / chạy theo đường vòng qua góc tường (nhiều góc cua), mỗi frame
    /// kiểm tra thân có vượt qua mép NavMesh (NavMesh.Raycast giữa 2 vị trí liên tiếp) hay lấn vào collider tường không.
    /// </summary>
    private static IEnumerator<float> WallClipTest()
    {
        var subjects = new List<(string name, GameObject go)>();
        NPC enemy = T.FirstSuspect();
        if (enemy != null) subjects.Add(("Enemy", enemy.gameObject));
        Hostage hostage = T.FirstHostage();
        if (hostage != null) subjects.Add(("Hostage", hostage.gameObject));
        Teammate mate = Teammate.Active.FirstOrDefault();
        if (mate != null) subjects.Add(("Teammate", mate.gameObject));
        if (!T.Check(subjects.Count == 3, "scene có Enemy, Hostage, Teammate")) yield break;
        foreach (var s in subjects) Freeze(s.go);
        foreach (Teammate t in Teammate.Active) if (t.gameObject != mate?.gameObject) Freeze(t.gameObject);
        yield return 0.5f;

        foreach (var (name, go) in subjects)
        {
            foreach (float blend in new[] { 1f, 2f })
            {
                string label = blend > 1.5f ? "chạy" : "đi bộ";
                NavMeshAgent agent = go.GetComponent<NavMeshAgent>();
                NPCLocomotion loco = go.GetComponent<NPCLocomotion>();
                Animator anim = go.GetComponent<Animator>();
                if (!TryFindCornerTarget(go.transform.position, out Vector3 target, out int corners))
                {
                    T.Log($"   ({name} {label}: bỏ qua, không có đường vòng qua góc tường)");
                    continue;
                }
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                loco.DriveFromAgent = true;
                agent.speed = loco.SpeedForBlend(blend);
                agent.isStopped = false;
                agent.SetDestination(target);

                int frames = 0, crossings = 0, overlaps = 0;
                float maxOff = 0f;
                var hitNames = new HashSet<string>();
                Vector3 prev = go.transform.position;
                float start = Time.time;
                int lastFrame = Time.frameCount;
                while (Time.time - start < 40f)
                {
                    yield return 0f;
                    if (Time.frameCount == lastFrame) continue;
                    lastFrame = Time.frameCount;
                    Vector3 cur = go.transform.position;
                    frames++;
                    // Ra khỏi NavMesh: vị trí cách NavMesh > 5 cm, hoặc vượt mép NavMesh mà điểm sau nằm ngoài NavMesh.
                    // (Đi men sát mép thì NavMesh.Raycast cũng "chạm" mép nhưng vẫn ở trên NavMesh: không tính.)
                    float off = NavMesh.SamplePosition(cur, out NavMeshHit on, 2f, NavMesh.AllAreas) ? Flat(on.position - cur) : 2f;
                    maxOff = Mathf.Max(maxOff, off);
                    if (off > 0.05f && NavMesh.Raycast(prev, cur, out NavMeshHit edge, NavMesh.AllAreas)) crossings++;
                    // Thân (bán kính thật ~0.2 m, ngang hông-vai) lấn vào tường STATIC. Cánh cửa / khung cửa (không static)
                    // lúc đi qua ô cửa đang mở không tính.
                    const float body = 0.2f;
                    foreach (Collider c in Physics.OverlapCapsule(cur + Vector3.up * (0.6f + body), cur + Vector3.up * 1.5f, body, ~0, QueryTriggerInteraction.Ignore))
                    {
                        if (!c.gameObject.isStatic || c.transform.IsChildOf(go.transform)) continue;
                        overlaps++;
                        hitNames.Add(c.name);
                        break;
                    }
                    prev = cur;
                    if (!agent.pathPending && agent.remainingDistance < 0.4f) break;
                }
                agent.ResetPath();
                float end = Flat(go.transform.position - target);
                T.Log($"   {name} {label}: {corners} góc cua, {frames} frame, lệch khỏi NavMesh tối đa {maxOff:0.00} m, " +
                      $"lấn collider {overlaps} frame {(hitNames.Count > 0 ? "(" + string.Join(", ", hitNames.Take(5)) + ")" : "")}, còn cách đích {end:0.00} m");
                T.Check(crossings == 0 && maxOff < 0.05f, $"{name} {label}: không đi ra ngoài NavMesh ({crossings} lần vượt mép, lệch tối đa {maxOff:0.00} m)");
                T.Check(overlaps == 0, $"{name} {label}: không lấn vào tường ({overlaps} frame)");
                T.Check(end < 0.8f, $"{name} {label}: tới đích ({end:0.00} m)");
                yield return 0.5f;
            }
        }
    }

    /// <summary>Điểm 6–14 m mà đường đi phải vòng qua ≥ 2 góc (đi sát tường / qua cửa).</summary>
    private static bool TryFindCornerTarget(Vector3 from, out Vector3 target, out int corners)
    {
        var path = new NavMeshPath();
        for (int i = 0; i < 36; i++)
        {
            Vector3 dir = Quaternion.Euler(0f, i * 10f, 0f) * Vector3.forward;
            float dist = 6f + (i % 4) * 2f;
            if (!NavMesh.SamplePosition(from + dir * dist, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)) continue;
            if (!NavMesh.CalculatePath(from, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
            float length = 0f;
            for (int k = 1; k < path.corners.Length; k++) length += Vector3.Distance(path.corners[k - 1], path.corners[k]);
            if (path.corners.Length >= 4 && length < 20f) { target = hit.position; corners = path.corners.Length - 2; return true; }
        }
        target = default;
        corners = 0;
        return false;
    }

    [MenuItem("Tools/VR SWAT/Tests/Locomotion - Foot Slide")]
    private static void RunFootSlide() => T.Run("Locomotion.FootSlide");

    private static IEnumerator<float> FootSlideTest()
    {
        var subjects = new List<(string name, GameObject go, bool canCrouch)>();
        NPC enemy = T.FirstSuspect();
        if (enemy != null) subjects.Add(("Enemy", enemy.gameObject, true));
        Hostage hostage = T.FirstHostage();
        if (hostage != null) subjects.Add(("Hostage", hostage.gameObject, false));
        Teammate mate = Teammate.Active.FirstOrDefault();
        if (mate != null) subjects.Add(("Teammate", mate.gameObject, true));
        if (!T.Check(subjects.Count == 3, $"scene có Enemy, Hostage, Teammate ({string.Join(", ", subjects.Select(s => s.name))})")) yield break;

        // Tắt graph / súng của mọi NPC để chỉ còn test lái chúng đi.
        foreach (var s in subjects) Freeze(s.go);
        foreach (Teammate t in Teammate.Active) if (t.gameObject != mate?.gameObject) Freeze(t.gameObject);
        yield return 0.5f;

        foreach (var (name, go, canCrouch) in subjects)
        {
            var modes = new List<(string label, float blend, bool crouch)> { ("đi bộ", 1f, false), ("chạy", 2f, false) };
            if (canCrouch) modes.Add(("đi khom", 1f, true));
            foreach (var (label, blend, crouch) in modes)
            {
                var r = new Result();
                IEnumerator<float> run = Drive(go, blend, crouch, r);
                while (run.MoveNext()) yield return run.Current;
                if (r.Skipped != null) { T.Log($"   ({name} {label}: bỏ qua, {r.Skipped})"); continue; }
                float ratio = r.BodySpeed > 0.05f ? r.SlipSpeed / r.BodySpeed : 1f;
                T.Check(r.BodySpeed > 0.2f, $"{name} {label}: có di chuyển ({r.BodySpeed:0.00} m/s, {r.Frames} frame)");
                T.Check(ratio <= MaxSlipRatio,
                    $"{name} {label}: chân trụ trượt {r.SlipSpeed:0.00} m/s / thân {r.BodySpeed:0.00} m/s = {ratio:P0} (≤ {MaxSlipRatio:P0}), clip bước lệch {r.TravelYaw:0}°, " +
                    $"khoá chân {r.LockedShare:P0} frame (trượt lúc khoá {r.LockedSlip:0.00} m/s)");
                T.Check(r.EndError < 0.8f, $"{name} {label}: tới đích (lệch {r.EndError:0.00} m)");
            }
        }
    }

    private class Result
    {
        public float SlipSpeed, BodySpeed, TravelYaw, EndError, LockedShare, LockedSlip;
        public int Frames;
        public string Skipped;
    }

    /// <summary>Cho NPC đi tới một điểm ~8 m trên NavMesh với blend cho trước, đo trượt chân mỗi frame.</summary>
    private static IEnumerator<float> Drive(GameObject go, float blend, bool crouch, Result r)
    {
        NavMeshAgent agent = go.GetComponent<NavMeshAgent>();
        NPCLocomotion loco = go.GetComponent<NPCLocomotion>();
        Animator anim = go.GetComponent<Animator>();
        if (agent == null || loco == null || anim == null || !anim.isHuman) { r.Skipped = "thiếu agent / locomotion / animator humanoid"; yield break; }
        if (!agent.enabled || !agent.isOnNavMesh) { r.Skipped = "agent không ở trên NavMesh"; yield break; }
        if (!loco.enabled) loco.enabled = true;
        // Ngoài tầm camera thì Animator (CullUpdateTransforms) không cập nhật xương: bật luôn để đo được chân.
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        anim.SetBool(IsCrouchingHash, crouch);
        yield return 0.6f; // chờ đổi state đứng / ngồi

        if (!TryFindTarget(go.transform.position, out Vector3 target)) { r.Skipped = "không tìm được đường thẳng ~8 m"; anim.SetBool(IsCrouchingHash, false); yield break; }

        loco.DriveFromAgent = true;
        agent.speed = loco.SpeedForBlend(blend);
        agent.isStopped = false;
        agent.SetDestination(target);

        // 4 điểm chạm: cổ chân trái / phải, mũi chân trái / phải. Mỗi điểm so với CHÍNH NÓ ở frame trước (đổi gót -> mũi
        // trong cùng bàn chân không bị tính là trượt).
        Transform[] points =
        {
            anim.GetBoneTransform(HumanBodyBones.LeftFoot), anim.GetBoneTransform(HumanBodyBones.RightFoot),
            anim.GetBoneTransform(HumanBodyBones.LeftToes), anim.GetBoneTransform(HumanBodyBones.RightToes),
        };
        for (int i = 2; i < 4; i++) if (points[i] == null) points[i] = points[i - 2];
        var prevWorld = new Vector3[4];
        var prevLocal = new Vector3[4];
        // Mức chạm đất riêng của từng điểm (cổ chân luôn cao hơn mũi chân vài cm dù bàn chân đặt phẳng).
        var ground = new[] { float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue };

        float start = Time.time;
        int lastFrame = -1, lastFoot = -1;
        Vector3 lastBody = default;
        float travelYaw = 0f;
        float slip = 0f, body = 0f, time = 0f, lockedSlip = 0f, lockedTime = 0f;
        int lockedFrames = 0, samePoint = 0;
        float moveError = 0f, backClamp = 0f, nextTrace = 0f;
        var trace = new List<string>();

        while (Time.time - start < 40f)
        {
            yield return 0f;
            if (Time.frameCount == lastFrame) continue;
            bool consecutive = Time.frameCount == lastFrame + 1;
            lastFrame = Time.frameCount;

            var local = new Vector3[4];
            for (int i = 0; i < 4; i++)
            {
                local[i] = go.transform.InverseTransformPoint(points[i].position);
                ground[i] = Mathf.Min(ground[i], local[i].y);
            }
            // Chân trụ (giống sinh cơ học, độc lập với runtime): trong các bàn chân sát đất, bàn chân đang lùi về sau so
            // với thân. Mỗi bàn chân lấy điểm (gót / mũi) sát đất hơn.
            int PointOf(int side) => local[side].y - ground[side] <= local[side + 2].y - ground[side + 2] ? side : side + 2;
            float HeightOf(int p) => local[p].y - ground[p];
            int pl = PointOf(0), pr = PointOf(1);
            // Chỉ đo lúc MỘT chân chạm đất (chân kia đang nhấc rõ): không mơ hồ chân nào là chân trụ, và đây là lúc trượt
            // chân lộ rõ nhất. Pha hai chân cùng chạm đất (đổi chân) bỏ qua.
            bool lowL = HeightOf(pl) < 0.015f, lowR = HeightOf(pr) < 0.015f;
            bool upL = HeightOf(pl) > 0.04f, upR = HeightOf(pr) > 0.04f;
            bool single = (lowL && upR) || (lowR && upL);
            int planted = lowL && upR ? pl : lowR && upL ? pr : (HeightOf(pl) <= HeightOf(pr) ? pl : pr);
            float height = single ? HeightOf(planted) : 1f;
            for (int i = 0; i < 4; i++) prevLocal[i] = local[i];
            Vector3 c = points[planted].position, b = go.transform.position;
            bool warm = Time.time - start > 1.2f;
            bool arriving = agent.pathPending || agent.remainingDistance < 1.5f;
            // Chỉ tính lúc điểm chạm thật sự sát đất (≤ 2 cm trên mức đất của nó): lúc gót / mũi đang nhấc không phải trượt.
            if (warm && consecutive && !arriving && planted % 2 == lastFoot && height < 0.02f && Time.deltaTime > 0f)
            {
                float s = Flat(c - prevWorld[planted]);
                slip += s;
                body += Flat(b - lastBody);
                time += Time.deltaTime;
                travelYaw += loco.TravelYaw;
                r.Frames++;
                if (loco.FootLocked)
                {
                    lockedSlip += s; lockedTime += Time.deltaTime; lockedFrames++;
                    moveError += loco.LastMoveError;
                    backClamp += loco.LastBackClamp;
                    if (loco.PlantedPoint == planted) samePoint++;
                }
            }
            if (Time.time >= nextTrace)
            {
                nextTrace = Time.time + 2f;
                trace.Add($"t={Time.time - start:0} pos {go.transform.position} còn {agent.remainingDistance:0.0} m, steer {agent.steeringTarget}, " +
                          $"desired {agent.desiredVelocity.magnitude:0.00} m/s lệch {Vector3.SignedAngle(go.transform.forward, agent.desiredVelocity, Vector3.up):0}°, " +
                          $"cur {loco.CurrentSpeed:0.00}, crouch {anim.GetBool(IsCrouchingHash)}, travelYaw {loco.TravelYaw:0}");
            }
            lastFoot = planted % 2;
            for (int i = 0; i < 4; i++) prevWorld[i] = points[i].position;
            lastBody = b;
            if (!agent.pathPending && agent.remainingDistance < 0.4f) break;
        }
        r.LockedShare = r.Frames > 0 ? (float)lockedFrames / r.Frames : 0f;
        r.LockedSlip = lockedTime > 0f ? lockedSlip / lockedTime : 0f;
        T.Log($"      (chẩn đoán) frame khoá: cùng điểm chạm với test {(lockedFrames > 0 ? (float)samePoint / lockedFrames : 0f):P0}, " +
              $"NavMesh kẹp lệch {(lockedTime > 0f ? moveError / lockedTime : 0f):0.00} m/s, " +
              $"bỏ phần kéo lùi {(lockedTime > 0f ? backClamp / lockedTime : 0f):0.00} m/s");

        agent.ResetPath();
        anim.SetBool(IsCrouchingHash, false);
        r.SlipSpeed = time > 0f ? slip / time : 0f;
        r.BodySpeed = time > 0f ? body / time : 0f;
        r.TravelYaw = r.Frames > 0 ? travelYaw / r.Frames : 0f;
        // Đi có đúng đường không: lệch khỏi đích (chéo kiểu cua thì không tới được đích).
        r.EndError = Flat(go.transform.position - target);
        if (r.EndError > 0.8f)
        {
            T.Log($"      (hành trình) từ đích {target}:");
            foreach (string line in trace) T.Log($"         {line}");
        }
        if (r.Frames < 20) r.Skipped = $"chỉ đo được {r.Frames} frame";
        yield return 0.5f;
    }

    /// <summary>Điểm cách ~8 m mà đường đi gần như thẳng (ít góc cua), để đo lúc đi đều.</summary>
    private static bool TryFindTarget(Vector3 from, out Vector3 target)
    {
        var path = new NavMeshPath();
        for (int i = 0; i < 24; i++)
        {
            Vector3 dir = Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward;
            if (!NavMesh.SamplePosition(from + dir * 8f, out NavMeshHit hit, 1f, NavMesh.AllAreas)) continue;
            if (!NavMesh.CalculatePath(from, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
            float length = 0f;
            for (int k = 1; k < path.corners.Length; k++) length += Vector3.Distance(path.corners[k - 1], path.corners[k]);
            if (path.corners.Length <= 3 && length < 10f && length > 6f) { target = hit.position; return true; }
        }
        target = default;
        return false;
    }

    private static void Freeze(GameObject go)
    {
        if (go.TryGetComponent(out BehaviorGraphAgent g)) { g.End(); g.enabled = false; }
        if (go.TryGetComponent(out NavMeshAgent a) && a.enabled && a.isOnNavMesh) a.ResetPath();
        foreach (NPCWeaponHolder w in go.GetComponentsInChildren<NPCWeaponHolder>()) { w.StopAiming(); w.enabled = false; }
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
}
