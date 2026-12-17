using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode:
/// Surrender.KneelAnim: Enemy (đứng) và Hostage đầu hàng: đi đúng chuỗi state quỳ xuống rồi giơ tay
///   (Enemy: SurrenderStand -> SurrenderKneel -> SurrenderHandsUp -> Comply; Hostage: Surrender -> SurrenderHandsUp -> Comply),
///   hông hạ xuống liền mạch (không tụt / nhảy), cuối cùng quỳ sát sàn, hai tay giơ cao ngang đầu.
///   Chụp ảnh từng giai đoạn ra Library/SurrenderKneel_&lt;ai&gt;_&lt;giai đoạn&gt;.png.
/// Cuffed.MakeWay: Enemy / Hostage đã bị còng; người chơi đi thẳng tới (1.2 m/s) -> lết gối (state CuffedMove) sang bên,
///   ra khỏi đường đi; thân dời theo gối trụ (đầu gối trụ không trượt trên sàn); quỳ yên lại ở chỗ mới.
///   Rồi đồng đội đi xuyên qua chỗ quỳ theo lệnh Move To -> cũng lết tránh.
/// </summary>
[InitializeOnLoad]
public static class SurrenderKneelPlayModeTests
{
    static SurrenderKneelPlayModeTests()
    {
        T.Register("Surrender.KneelAnim", KneelAnim, 90f, true);
        T.Register("Cuffed.MakeWay", CuffedMakeWay, 150f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/Surrender - Kneel Anim")]
    private static void RunKneel() => T.Run("Surrender.KneelAnim");

    [MenuItem("Tools/VR SWAT/Tests/Cuffed - Make Way (kneel shuffle)")]
    private static void RunMakeWay() => T.Run("Cuffed.MakeWay");

    // ---------- Anim quỳ đầu hàng ----------

    private static IEnumerator<float> KneelAnim()
    {
        HideSceneNpcs();
        bool ok1 = FindKneelSpot(null, out Vector3 p1, out _);
        bool ok2 = FindKneelSpot(p1, out Vector3 p2, out _);
        if (!T.Check(ok1 && ok2, "có chỗ trống cho 2 người quỳ")) yield break;
        NPC enemy = Spawn(T.EnemyPrefabPath, p1)?.GetComponent<NPC>();
        Hostage hostage = Spawn(T.HostagePrefabPath, p2)?.GetComponent<Hostage>();
        if (!T.Check(enemy != null && hostage != null, "sinh nghi phạm + con tin")) yield break;
        T.MovePlayerAway(p1, 40f);
        yield return 1.5f;

        var subjects = new (string label, NPCAgentBase who, string[] chain)[]
        {
            ("Enemy", enemy, new[] { "SurrenderStand", "SurrenderKneel", "SurrenderHandsUp", "Comply" }),
            ("Hostage", hostage, new[] { "Surrender", "SurrenderHandsUp", "Comply" }),
        };
        foreach (var (label, who, chain) in subjects)
        {
            Animator a = who.GetComponentInChildren<Animator>();
            a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (label == "Enemy") enemy.SetMaxHealth(100000f);
            if (enemy.MoraleComponent != null) enemy.MoraleComponent.enabled = false;
        }
        yield return 0.5f;

        foreach (var (label, who, chain) in subjects)
        {
            Animator a = who.GetComponentInChildren<Animator>();
            Snapshot(who, a, $"{label}_0_Dung");
            float standHips = Hips(who, a);
            T.Check(who.Surrender(), $"{label}: đầu hàng");
            var seen = new List<string>();
            float prevHips = standHips, maxStep = 0f, prevTime = Time.time;
            string maxStepAt = "";
            int shot = 1;
            float compliedAt = -1f;
            for (float t = 0f; t < 10f; t += 0.05f)
            {
                yield return 0.05f;
                string st = State(a, chain);
                if (st != null && (seen.Count == 0 || seen[seen.Count - 1] != st)) { seen.Add(st); Snapshot(who, a, $"{label}_{shot++}_{st}"); }
                float hips = Hips(who, a);
                // Quy về mỗi 0.05 s theo thời gian game thật đã trôi (frame giật của editor, vd. lúc chụp ảnh: một frame 0.33 s).
                float step = Mathf.Abs(hips - prevHips) * 0.05f / Mathf.Max(0.05f, Time.time - prevTime);
                float span = Time.time - prevTime;
                prevTime = Time.time;
                if (step > maxStep) { maxStep = step; maxStepAt = $"{StateName(a)} t={t:0.00}, cách lần đo trước {span:0.000} s, frame {Time.deltaTime:0.000} s; hông tuyệt đối {a.GetBoneTransform(HumanBodyBones.Hips).position.y - who.transform.position.y:0.00} m so với gốc, sàn {GroundInfo(who, a.GetBoneTransform(HumanBodyBones.Hips).position)}"; }
                prevHips = hips;
                if (Mathf.Abs(t % 0.5f) < 0.025f) T.Log($"      {label} t={t:0.0} {StateName(a)} hông={hips:0.00} m");
                if (st == "Comply" && !a.IsInTransition(0)) { compliedAt = t; break; }
            }
            yield return 0.3f;
            Snapshot(who, a, $"{label}_{shot}_QuyGioTay");
            T.Log($"   (thông tin) {label}: chuỗi state {string.Join(" -> ", seen)}; tới Comply sau {compliedAt:0.0} s; hông đứng {standHips:0.00} m");
            T.Check(seen.SequenceEqual(chain), $"{label}: chuỗi anim {string.Join(" -> ", chain)} (thấy {string.Join(" -> ", seen)})");
            // 0.05 s mà hông đổi hơn 0.12 m (2.4 m/s) là bị tụt / nhảy, không phải động tác quỳ.
            T.Check(maxStep < 0.12f, $"{label}: hông hạ liền mạch (bước lớn nhất {maxStep:0.000} m / 0.05 s lúc {maxStepAt})");

            float hipsEnd = Hips(who, a);
            float gap = LowestGap(who, a);
            Transform head = a.GetBoneTransform(HumanBodyBones.Head);
            float handL = a.GetBoneTransform(HumanBodyBones.LeftHand).position.y - head.position.y;
            float handR = a.GetBoneTransform(HumanBodyBones.RightHand).position.y - head.position.y;
            T.Log($"   (thông tin) {label} quỳ: hông {hipsEnd:0.00} m, chân hở sàn {gap:0.00} m, tay so với đầu L {handL:+0.00;-0.00} R {handR:+0.00;-0.00} m");
            T.Check(hipsEnd < standHips - 0.25f, $"{label}: đã quỳ (hông {hipsEnd:0.00} m, lúc đứng {standHips:0.00} m)");
            T.Check(gap > -0.12f && gap < 0.12f, $"{label}: quỳ sát sàn (hở {gap:0.00} m)");
            T.Check(handL > -0.1f && handR > -0.1f, $"{label}: hai tay giơ cao ngang đầu (L {handL:+0.00;-0.00}, R {handR:+0.00;-0.00} m)");
        }
    }

    // ---------- Bị còng: lết gối tránh đường ----------

    private static IEnumerator<float> CuffedMakeWay()
    {
        HideSceneNpcs();
        bool ok1 = FindKneelSpot(null, out Vector3 p1, out Vector3 open1);
        bool ok2 = FindKneelSpot(p1, out Vector3 p2, out Vector3 open2);
        if (!T.Check(ok1 && ok2, "có chỗ quỳ, một bên trống đủ để lết tránh")) yield break;
        NPC enemy = Spawn(T.EnemyPrefabPath, p1)?.GetComponent<NPC>();
        Hostage hostage = Spawn(T.HostagePrefabPath, p2)?.GetComponent<Hostage>();
        if (!T.Check(enemy != null && hostage != null, "sinh nghi phạm + con tin")) yield break;
        var openSide = new Dictionary<NPCAgentBase, Vector3> { [enemy] = open1, [hostage] = open2 };
        enemy.SetMaxHealth(100000f);
        if (enemy.MoraleComponent != null) enemy.MoraleComponent.enabled = false;
        T.MovePlayerAway(p1, 40f);
        yield return 1.5f;

        foreach (NPCAgentBase who in new NPCAgentBase[] { enemy, hostage })
        {
            who.GetComponentInChildren<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
            T.Check(who.GetComponent<CuffableBase>().CuffNow(forceSurrender: true), $"{who.name}: còng tay");
        }
        for (float t = 0f; t < 12f; t += 0.2f)
        {
            yield return 0.2f;
            if (new NPCAgentBase[] { enemy, hostage }.All(w => w.IsRestrained && !w.GetComponent<CuffableBase>().IsCuffSettling)) break;
        }
        yield return 1.5f;

        foreach (NPCAgentBase who in new NPCAgentBase[] { enemy, hostage })
        {
            var way = who.GetComponent<NPCCuffedMakeWay>();
            Animator a = who.GetComponentInChildren<Animator>();
            if (!T.Check(who.IsRestrained && way != null, $"{who.name}: đã bị còng, có NPCCuffedMakeWay")) continue;
            { var so = new SerializedObject(way); so.FindProperty("_log").boolValue = true; so.ApplyModifiedProperties(); }

            // Người chơi đi thẳng qua chỗ quỳ (vuông góc với phía còn trống, lệch về phía kia 0.15 m), từ 5 m trước tới 3 m sau.
            Vector3 p0 = who.transform.position;
            Vector3 open = openSide[who];
            Vector3 dir = Quaternion.Euler(0f, -90f, 0f) * open; // bên phải của hướng đi = phía trống
            Vector3 from = p0 - dir * 5f - open * 0.15f, to = p0 + dir * 3f - open * 0.15f;
            T.Log($"   (thông tin) {who.name}: phía trống {open}, người chơi đi {dir}");
            PlacePlayer(from);
            yield return 0.6f;
            int moves0 = way.MoveCount;
            float planted0 = way.PlantedTravel, slide0 = way.SlideTravel, mt0 = way.MoveTime;
            bool midShot = false;
            float minDist = float.MaxValue, slideSum = 0f, slideTime = 0f, maxSlide = 0f;
            bool sawMoveState = false;
            CuffableBase cb = who.GetComponent<CuffableBase>();
            float ringErr = 0f, ringErrMove = 0f;
            float handTop = 0f;
            float maxFix = 0f;
            T.Check(cb.WornCuffs != null, $"{who.name}: có model còng trên cổ tay");
            Transform lk = a.GetBoneTransform(HumanBodyBones.LeftLowerLeg), rk = a.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            Vector3 pl = lk.position, pr = rk.position;
            const float speed = 1.2f;
            float total = Vector3.Distance(from, to), walked = 0f, last = Time.time, nextLog = 0f;
            while (walked < total + 3f)
            {
                yield return 0f;
                float dt = Time.time - last;
                last = Time.time;
                if (walked < total) PlacePlayer(Vector3.Lerp(from, to, Mathf.Min(1f, (walked += speed * dt) / total)));
                else walked += speed * dt; // người chơi đã qua: chờ thêm cho xong động tác
                Vector3 head = Camera.main.transform.position;
                minDist = Mathf.Min(minDist, Flat(who.transform.position - head));
                bool moving = a.GetCurrentAnimatorStateInfo(0).IsName("CuffedMove") && !a.IsInTransition(0);
                sawMoveState |= moving;
                maxFix = Mathf.Max(maxFix, cb.WristCorrection);
                handTop = Mathf.Max(handTop, who.transform.InverseTransformPoint(a.GetBoneTransform(HumanBodyBones.LeftHand).position).y, who.transform.InverseTransformPoint(a.GetBoneTransform(HumanBodyBones.RightHand).position).y);
                if (cb.TryGetCuffRingError(out float el, out float er)) { ringErr = Mathf.Max(ringErr, el, er); if (moving) ringErrMove = Mathf.Max(ringErrMove, el, er); }
                if (moving && !midShot && way.MoveTime - mt0 > 0.6f) { midShot = true; Snapshot(who, a, $"{who.name}_DangLet"); }
                if (moving && dt > 0f)
                {
                    // Gối trụ = gối đứng yên nhất trên sàn: trượt bao nhiêu (m/s)?
                    float slide = Mathf.Min(Flat(lk.position - pl), Flat(rk.position - pr)) / dt;
                    slideSum += slide * dt;
                    slideTime += dt;
                    maxSlide = Mathf.Max(maxSlide, slide);
                }
                pl = lk.position;
                pr = rk.position;
                if (Time.time >= nextLog)
                {
                    nextLog = Time.time + 0.4f;
                    T.Log($"      {who.name}: người chơi cách {Flat(who.transform.position - head):0.00} m, state {StateName(a)}, lết={way.IsMoving}, dời {Flat(who.transform.position - p0):0.00} m");
                }
                if (walked > total + 0.5f && !way.IsMoving) break;
            }
            float moved = Flat(who.transform.position - p0);
            float avgSlide = slideTime > 0f ? slideSum / slideTime : 0f;
            float moveTime = way.MoveTime - mt0;
            float compSlide = moveTime > 0f ? (way.SlideTravel - slide0) / moveTime : 0f;
            float bodySpeed = moveTime > 0f ? (way.PlantedTravel - planted0) / moveTime : 0f;
            Vector3 line = to - from;
            float off = Vector3.Cross(Flat3(line).normalized, Flat3(who.transform.position - from)).magnitude;
            Snapshot(who, a, $"{who.name}_LetTranh");
            T.Log($"   (thông tin) {who.name}: lết {way.MoveCount - moves0} lần, dời {moved:0.00} m (theo gối trụ {way.PlantedTravel - planted0:0.00} m), cách đường đi {off:0.00} m, " +
                  $"người chơi đi sát nhất {minDist:0.00} m; gối trụ trượt (đo mỗi frame trong component) {compSlide:0.000} m/s khi thân lết {bodySpeed:0.00} m/s trong {moveTime:0.0} s; (đo từ test, thô) TB {avgSlide:0.000}, lớn nhất {maxSlide:0.000} m/s; bị cắt tổng {way.CappedTravel:0.00} m");
            T.Check(way.MoveCount > moves0 && sawMoveState, $"{who.name}: lết gối tránh (state CuffedMove)");
            T.Check(moved > 0.4f, $"{who.name}: đã dời chỗ ({moved:0.00} m)");
            T.Check(off > 0.7f, $"{who.name}: ra khỏi đường đi của người chơi (cách {off:0.00} m)");
            T.Check(compSlide < 0.05f && compSlide < bodySpeed * 0.2f, $"{who.name}: lết không trượt (gối trụ trượt {compSlide:0.000} m/s, thân {bodySpeed:0.00} m/s)");
            T.Check(!way.IsMoving && a.GetCurrentAnimatorStateInfo(0).IsName("Cuffed"), $"{who.name}: quỳ yên lại (state {StateName(a)})");
            float nav0 = UnityEngine.AI.NavMesh.SamplePosition(p0, out UnityEngine.AI.NavMeshHit navHit0, 1f, UnityEngine.AI.NavMesh.AllAreas) ? navHit0.position.y - p0.y : 99f;
            float nav1 = UnityEngine.AI.NavMesh.SamplePosition(who.transform.position, out UnityEngine.AI.NavMeshHit navHit1, 1f, UnityEngine.AI.NavMesh.AllAreas) ? navHit1.position.y - p0.y : 99f;
            T.Log($"   (thông tin) {who.name}: NavMesh chỗ xuất phát {nav0:+0.00;-0.00} m, chỗ dừng {nav1:+0.00;-0.00} m so với gốc lúc đầu");
            // Sàn vật lý ngay dưới chỗ xuất phát / chỗ dừng (thông tin).
            float floor0 = Ground(who, p0), floor1 = Ground(who, who.transform.position);
            T.Log($"   (thông tin) {who.name}: sàn vật lý chỗ xuất phát {floor0 - p0.y:+0.00;-0.00} m, chỗ dừng {floor1 - p0.y:+0.00;-0.00} m so với gốc lúc đầu");
            // Lết bám NavMesh (agent.nextPosition): gốc phải nằm đúng trên NavMesh chỗ dừng. NavMesh bake lệch sàn vật lý vài
            // cm tùy chỗ (sai số voxel), phần đó chỉ ghi lại làm thông tin.
            T.Check(Mathf.Abs(nav1 - (who.transform.position.y - p0.y)) < 0.05f, $"{who.name}: vẫn bám mặt NavMesh (gốc lệch NavMesh {who.transform.position.y - p0.y - nav1:+0.00;-0.00} m; so với chỗ cũ {who.transform.position.y - p0.y:+0.00;-0.00} m)");
            T.Check(ringErr < 0.02f, $"{who.name}: lết thì còng vẫn ôm đúng cổ tay (lệch lớn nhất {ringErr:0.000} m, lúc lết {ringErrMove:0.000} m)");
            PlacePlayer(who.transform.position + Vector3.forward * 30f);
            yield return 1f;

            // Bước gối quay người 150° (như lúc quay lưng cho đồng đội còng): còng vẫn ôm cổ tay.
            NPCStepTurn turn = NPCStepTurn.Of(who.gameObject);
            Vector3 faceTo = Quaternion.Euler(0f, 150f, 0f) * who.transform.forward;
            int steps0 = turn.StepCount;
            float turnErr = 0f;
            for (float t = 0f; t < 4f; t += Time.deltaTime)
            {
                yield return 0f;
                turn.Face(faceTo, 90f, 5f);
                if (cb.TryGetCuffRingError(out float el, out float er)) turnErr = Mathf.Max(turnErr, el, er);
                handTop = Mathf.Max(handTop, who.transform.InverseTransformPoint(a.GetBoneTransform(HumanBodyBones.LeftHand).position).y, who.transform.InverseTransformPoint(a.GetBoneTransform(HumanBodyBones.RightHand).position).y);
                maxFix = Mathf.Max(maxFix, cb.WristCorrection);
            }
            T.Check(turn.StepCount > steps0, $"{who.name}: bước gối quay người ({turn.StepCount - steps0} nhịp)");
            T.Check(turnErr < 0.02f, $"{who.name}: quay người thì còng vẫn ôm đúng cổ tay (lệch lớn nhất {turnErr:0.000} m)");
            T.Check(handTop < 0.95f, $"{who.name}: hai tay vẫn chắp sau lưng, không bật lên (tay cao nhất {handTop:0.00} m so với sàn; kéo cổ tay nhiều nhất {maxFix:0.000} m)");
            Snapshot(who, a, $"{who.name}_CongSauQuay");
        }

        // Đồng đội đi xuyên qua chỗ quỳ của con tin.
        List<Teammate> mates = T.ShowTeammates();
        if (mates.Count == 0) { T.Log("   (bỏ qua phần đồng đội: scene không có đồng đội)"); yield break; }
        Teammate mate = mates[0];
        foreach (Teammate m in mates.Skip(1)) m.gameObject.SetActive(false);
        mate.Invulnerable = true;
        var hw = hostage.GetComponent<NPCCuffedMakeWay>();
        Vector3 h0 = hostage.transform.position;
        NavMeshHit s = default, e = default;
        bool found = false;
        for (int k = 0; k < 12 && !found; k++)
        {
            Vector3 d = Quaternion.Euler(0f, k * 30f, 0f) * Vector3.forward;
            found = NavMesh.SamplePosition(h0 - d * 3f, out s, 0.5f, NavMesh.AllAreas) && NavMesh.SamplePosition(h0 + d * 3f, out e, 0.5f, NavMesh.AllAreas)
                    && !NavMesh.Raycast(s.position, h0, out _, NavMesh.AllAreas) && !NavMesh.Raycast(h0, e.position, out _, NavMesh.AllAreas);
        }
        if (!found) { T.Log("   (bỏ qua phần đồng đội: không có đường thẳng 6 m xuyên qua chỗ con tin)"); yield break; }
        NavMeshAgent ma = mate.GetComponent<NavMeshAgent>();
        if (ma != null && ma.enabled) ma.Warp(s.position); else mate.transform.position = s.position;
        yield return 1f;
        int hm0 = hw.MoveCount;
        float near = float.MaxValue;
        SquadController squad = SquadController.GetOrCreate();
        T.Check(squad.Issue(SquadCommand.MoveTo, null, null, null, mate, e.position), "ra lệnh đồng đội đi xuyên qua chỗ con tin quỳ");
        for (float t = 0f; t < 12f; t += 0.1f)
        {
            yield return 0.1f;
            near = Mathf.Min(near, Flat(mate.transform.position - hostage.transform.position));
        }
        T.Log($"   (thông tin) con tin: lết {hw.MoveCount - hm0} lần, dời {Flat(hostage.transform.position - h0):0.00} m; đồng đội đi sát nhất {near:0.00} m");
        T.Check(hw.MoveCount > hm0, "con tin bị còng lết tránh đường cho đồng đội");
    }

    // ---------- Tiện ích ----------

    /// <summary>Tạm tắt nghi phạm / con tin sẵn có của scene (không bắn người chơi / chiếm chỗ trong lúc test).</summary>
    internal static void HideSceneNpcs()
    {
        int n = 0;
        foreach (NPC x in NPC.Active.Where(x => x != null && x.GetComponent<Teammate>() == null).ToList()) { x.gameObject.SetActive(false); n++; }
        foreach (Hostage h in Hostage.Active.Where(h => h != null).ToList()) { h.gameObject.SetActive(false); n++; }
        if (n > 0) T.Log($"   (tạm tắt {n} nghi phạm / con tin của scene)");
    }

    /// <summary>
    /// Chỗ quỳ trên NavMesh (cả scene nhỏ nhiều phòng): cách avoid >= 2.5 m, có một hướng trống >= 1.6 m (open) để lết tránh.
    /// Ưu tiên chỗ thoáng nhất.
    /// </summary>
    internal static bool FindKneelSpot(Vector3? avoid, out Vector3 point, out Vector3 open)
    {
        point = default;
        open = Vector3.forward;
        NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
        if (tri.vertices.Length == 0) return false;
        float best = -1f;
        for (int i = 0; i < 500; i++)
        {
            int t = Random.Range(0, tri.indices.Length / 3) * 3;
            Vector3 a = tri.vertices[tri.indices[t]], b = tri.vertices[tri.indices[t + 1]], c = tri.vertices[tri.indices[t + 2]];
            float u = Random.value, v = Random.value;
            if (u + v > 1f) { u = 1f - u; v = 1f - v; }
            if (!NavMesh.SamplePosition(a + (b - a) * u + (c - a) * v, out NavMeshHit hit, 0.3f, NavMesh.AllAreas)) continue;
            Vector3 p = hit.position;
            if (avoid.HasValue && Vector3.Distance(p, avoid.Value) < 2.5f) continue;
            float sum = 0f, maxOpen = 0f;
            Vector3 bestDir = Vector3.forward;
            for (int k = 0; k < 8; k++)
            {
                Vector3 d = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
                float o = NavMesh.Raycast(p, p + d * 4f, out NavMeshHit h2, NavMesh.AllAreas) ? h2.distance : 4f;
                sum += o;
                if (o > maxOpen) { maxOpen = o; bestDir = d; }
            }
            if (maxOpen < 1.6f || sum <= best) continue;
            best = sum;
            point = p;
            open = bestDir;
        }
        return best > 0f;
    }

    internal static GameObject Spawn(string path, Vector3 near)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null || !NavMesh.SamplePosition(near, out NavMeshHit hit, 2f, NavMesh.AllAreas)) return null;
        GameObject go = Object.Instantiate(prefab, hit.position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        go.name = "NPCTest_" + prefab.name;
        return go;
    }

    internal static void PlacePlayer(Vector3 feet)
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        cam.transform.root.position += feet + Vector3.up * 1.6f - cam.transform.position;
    }

    private static string State(Animator a, string[] names)
    {
        AnimatorStateInfo s = a.GetCurrentAnimatorStateInfo(0);
        foreach (string n in names) if (s.IsName(n)) return n;
        return null;
    }

    internal static string StateName(Animator a)
    {
        AnimatorStateInfo s = a.GetCurrentAnimatorStateInfo(0);
        foreach (string n in new[] { "Locomotion", "Crouch", "SurrenderStand", "SurrenderCrouch", "Surrender", "SurrenderKneel", "SurrenderHandsUp",
                     "Comply", "ComplyFlinch", "Cuffed", "CuffedMove", "CuffedFlinch", "ComplyHitFront", "CuffedHitFront", "Held", "Scared" })
            if (s.IsName(n)) return a.IsInTransition(0) ? n + "*" : n;
        return a.IsInTransition(0) ? "?*" : "?";
    }

    private static float Ground(Component who, Vector3 at)
    {
        foreach (RaycastHit hit in Physics.RaycastAll(at + Vector3.up * 1.5f, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
        {
            if (hit.collider.transform.IsChildOf(who.transform)) continue;
            if (hit.collider.attachedRigidbody != null && !hit.collider.attachedRigidbody.isKinematic) continue;
            return hit.point.y;
        }
        return who.transform.position.y;
    }


    private static string GroundInfo(Component who, Vector3 at)
    {
        foreach (RaycastHit hit in Physics.RaycastAll(at + Vector3.up * 1.5f, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
        {
            if (hit.collider.transform.IsChildOf(who.transform)) continue;
            if (hit.collider.attachedRigidbody != null && !hit.collider.attachedRigidbody.isKinematic) continue;
            return $"{hit.collider.name} {hit.point.y - who.transform.position.y:+0.00;-0.00} m";
        }
        return "-";
    }
    private static float Hips(Component who, Animator a)
    {
        Transform t = a.GetBoneTransform(HumanBodyBones.Hips);
        return t.position.y - Ground(who, t.position);
    }

    private static float LowestGap(Component who, Animator a)
    {
        float best = float.MaxValue;
        foreach (HumanBodyBones b in new[] { HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes })
        {
            Transform t = a.GetBoneTransform(b);
            if (t != null) best = Mathf.Min(best, t.position.y - Ground(who, t.position));
        }
        return best;
    }

    /// <summary>Ảnh chéo 3/4 phía trước, ngang ngực người quỳ: Library/SurrenderKneel_&lt;tag&gt;.png.</summary>
    internal static void Snapshot(Component who, Animator a, string tag)
    {
        var go = new GameObject("SurrenderKneel Snapshot Camera");
        Camera cam = go.AddComponent<Camera>();
        cam.fieldOfView = 50f;
        cam.nearClipPlane = 0.05f;
        var rt = new RenderTexture(480, 480, 24);
        cam.targetTexture = rt;
        Vector3 focus = who.transform.position + Vector3.up * 0.75f;
        cam.transform.position = who.transform.position + (who.transform.forward + who.transform.right * 0.6f).normalized * 2.8f + Vector3.up * 1.1f;
        cam.transform.LookAt(focus);
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        string path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath) ?? "", "Library", $"SurrenderKneel_{tag}.png");
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.Destroy(tex);
        cam.targetTexture = null;
        Object.Destroy(rt);
        Object.Destroy(go);
    }

    internal static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    internal static Vector3 Flat3(Vector3 v) => new(v.x, 0f, v.z);
}
