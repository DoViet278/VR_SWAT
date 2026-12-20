using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: đồng đội chỉ còng nghi phạm / con tin từ SAU LƯNG.
/// - Chỗ trống: người bị còng quay mặt về đồng đội; từ lúc ra lệnh tới khi bắt đầu còng người đó không xoay, không dời
///   chỗ; đồng đội vòng ra sau lưng rồi mới còng; không lúc nào đồng đội chen sát vào người đó.
/// - Lưng sát tường (không có chỗ sau lưng): đồng đội đứng cạnh, người bị còng bước gối quay lưng lại rồi mới còng.
/// - Suốt lúc tới gần và chờ: đứng thẳng, súng chĩa vào ĐẦU người đó; còng được rồi mới cúi xuống.
/// - Người đó chưa quay lưng lại được (giữ cứng 35 s): vẫn chĩa súng chờ, không cúi, không bỏ lệnh; quay được rồi thì còng.
/// Chạy: Tools/VR SWAT/Tests/Teammate Cuff From Behind.
/// </summary>
[InitializeOnLoad]
public static class TeammateCuffFromBehindPlayModeTests
{
    private const float Ring = 0.75f;

    static TeammateCuffFromBehindPlayModeTests() => T.Register("Teammate.CuffFromBehind", Test, 420f, true);

    [MenuItem("Tools/VR SWAT/Tests/Teammate Cuff From Behind")]
    private static void Run() => T.Run("Teammate.CuffFromBehind");

    private static IEnumerator<float> Test()
    {
        List<Teammate> mates = T.ShowTeammates();
        SquadController squad = Object.FindAnyObjectByType<SquadController>();
        if (!T.Check(mates.Count > 0 && squad != null, "scene có đồng đội + SquadController")) yield break;
        Teammate mate = mates[0];
        foreach (Teammate m in mates) m.gameObject.SetActive(m == mate);
        mate.GetComponent<NPC>().DamageTakenScale = 0f;
        mate.GetComponentInChildren<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate; // người chơi ở xa: không thì xương đứng im, không đo được nòng
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        foreach (NPC n in NPC.Active.Where(n => n.Team == Team.Suspect).ToList()) n.gameObject.SetActive(false);
        T.MovePlayerAway(mate.transform.position, 30f);
        NavMeshAgent mateAgent = mate.GetComponent<NavMeshAgent>();

        foreach (var (wall, blocked) in new[] { (false, false), (true, false), (true, true) })
        foreach (string kind in new[] { "Enemy", "Hostage" })
        {
            float blockTurn = blocked ? 35f : 0f; // giữ cứng hướng mặt ngần này giây
            string label = $"{kind} {(blocked ? "lưng sát tường, chưa quay được" : wall ? "lưng sát tường" : "chỗ trống")}";
            bool found = wall ? FindWallSpot(mate.transform.position, out Vector3 pos, out Vector3 face)
                              : FindOpenSpot(mate.transform.position, out pos, out face);
            if (!T.Check(found, $"{label}: có chỗ đặt")) continue;

            // Đồng đội đứng trước mặt người đó ~2.5 m.
            Vector3 front = pos + face * 2.5f;
            if (NavMesh.SamplePosition(front, out NavMeshHit fh, 1.5f, NavMesh.AllAreas)) mateAgent.Warp(fh.position);
            mate.GiveOrder(TeammateOrder.HoldAim, mate.transform.position, pos);

            GameObject target = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/NPC/{kind}.prefab"),
                pos, Quaternion.LookRotation(face));
            target.name = "NPCTest_" + kind;
            target.GetComponentInChildren<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
            NPCAgentBase agent = target.GetComponent<NPCAgentBase>();
            if (target.TryGetComponent(out NPC npc)) npc.DamageTakenScale = 0f;
            CuffableBase cuff = target.GetComponent<CuffableBase>();
            yield return 1f;
            T.Check(agent.Surrender() || agent.IsSurrendered, $"{label}: đầu hàng");
            Animator body = target.GetComponentInChildren<Animator>();
            for (float w = 0f; w < 10f && (body.IsInTransition(0) || !body.GetCurrentAnimatorStateInfo(0).IsName("Comply")); w += 0.1f)
                yield return 0.1f;
            yield return 0.5f;

            Vector3 at = target.transform.position;
            for (float t = 0f; t < 10f && (squad.IsBusy || !squad.CanIssue(SquadCommand.Restrain, null, at, at, out _)); t += 0.25f) yield return 0.25f;
            target.transform.rotation = Quaternion.LookRotation(face); // mặt về phía đồng đội
            float yaw0 = target.transform.eulerAngles.y;
            Vector3 pos0 = target.transform.position;
            if (!T.Check(squad.Issue(SquadCommand.Restrain, null, null, at, mate, at), $"{label}: ra lệnh còng")) { Object.Destroy(target); continue; }

            float maxYaw = 0f, drift = 0f, minGap = 9f, startDot = 1f, startDist = 9f, waitTurn = 0f;
            float holdLeft = 9f, holdRight = 9f;
            bool started = false;
            Animator mateAnim = mate.GetComponentInChildren<Animator>();
            TeammateCuffingMotion motion = null;
            NPCWeaponHolder gun = mate.GetComponentInChildren<NPCWeaponHolder>();
            Transform headBone = body.GetBoneTransform(HumanBodyBones.Head);
            NPC mateNpc = mate.GetComponent<NPC>();
            int held = 0, onHead = 0, crouchedEarly = 0;
            float worstAim = 0f, nearMuzzle = 9f, sumAim = 0f, firstAim = -1f, lastAim = -1f;
            string lost = null;
            for (float t = 0f; t < 40f + blockTurn && (!agent.IsRestrained || (motion != null && motion.IsActive)); t += 0.05f)
            {
                yield return 0.05f;
                if (motion == null) motion = mate.GetComponentInChildren<TeammateCuffingMotion>();
                if (motion != null && motion.IsActive && motion.CurrentStep == TeammateCuffingMotion.Step.Hold && holdLeft > 8f)
                {
                    holdLeft = Vector3.Distance(mateAnim.GetBoneTransform(HumanBodyBones.LeftHand).position, body.GetBoneTransform(HumanBodyBones.LeftHand).position);
                    holdRight = Vector3.Distance(mateAnim.GetBoneTransform(HumanBodyBones.RightHand).position, body.GetBoneTransform(HumanBodyBones.RightHand).position);
                }
                Vector3 rel = Flat(mate.transform.position - target.transform.position);
                minGap = Mathf.Min(minGap, rel.magnitude);
                var avoid = mate.GetComponentInChildren<NPCWeaponWallAvoid>();
                if (!started && Mathf.RoundToInt(t / 0.05f) % 10 == 0 && t < 12f)
                    T.Log($"         súng: giơ {gun.IsAiming}, lệch {gun.AimError:0}°, mức chỉnh {gun.AimCorrectionWeight:0.0}, hạ vì vướng {avoid.LowerAngle:0}°, thay đạn {gun.IsReloading}, mặt lệch đầu {NPCConditionUtils.HorizontalAngleTo(mate.gameObject, headBone.position):0}°, đầu cách {Flat(headBone.position - mate.transform.position).magnitude:0.00} m");
                if (!started && wall && Mathf.RoundToInt(t / 0.05f) % 10 == 0)
                    T.Log($"      {label} +{t:0.0}s: đồng đội cách {rel.magnitude:0.00} m, lệch sau lưng " + $"{Vector3.Angle(-Flat(target.transform.forward), rel):0}°, xoay {Mathf.DeltaAngle(yaw0, target.transform.eulerAngles.y):0}°, " +
                          $"tốc độ {mateAgent.velocity.magnitude:0.00}");
                // Giữ cứng hướng mặt: tắt bước xoay (đặt lại góc mỗi nhịp thì giữa hai nhịp người đó vẫn xoay được mấy chục độ).
                if (blocked) NPCStepTurn.Of(target).enabled = t >= blockTurn;
                if (t < blockTurn) target.transform.rotation = Quaternion.LookRotation(face);
                if (!started && !cuff.IsAICuffing)
                {
                    if (mateNpc.IsCrouching) crouchedEarly++;
                    // Đã đứng lại cạnh người đó: nòng phải nằm trên đầu.
                    if (rel.magnitude < 1.7f && mate.GetComponent<NPCLocomotion>().CurrentSpeed < 0.05f && gun.Weapon != null && gun.Weapon.Muzzle != null)
                    {
                        Transform muzzle = gun.Weapon.Muzzle;
                        Vector3 toHead = headBone.position + Vector3.up * 0.05f - muzzle.position;
                        float miss = Vector3.Cross(muzzle.forward, toHead).magnitude; // đường đạn cách tâm đầu
                        held++;
                        if (onHead == 10) SurrenderKneelPlayModeTests.Snapshot(target.transform, body, $"ChiaSung_{kind}{(blocked ? "_cho" : wall ? "_tuong" : "")}");
                        if (Vector3.Dot(toHead, muzzle.forward) > 0f && miss < 0.16f)
                        {
                            onHead++;
                            if (firstAim < 0f) firstAim = t;
                            lastAim = t;
                        }
                        else worstAim = Mathf.Max(worstAim, miss);
                        sumAim += miss;
                        nearMuzzle = Mathf.Min(nearMuzzle, toHead.magnitude);
                    }
                }
                if (blocked && t > 2f && t < blockTurn && (mate.Order != TeammateOrder.Restrain || mate.IsOrderFinished)) lost ??= $"{t:0.0} s: lệnh {mate.Order}, xong {mate.IsOrderFinished}";

                if (!started)
                {
                    maxYaw = Mathf.Max(maxYaw, Mathf.Abs(Mathf.DeltaAngle(yaw0, target.transform.eulerAngles.y)));
                    drift = Mathf.Max(drift, Flat(target.transform.position - pos0).magnitude);
                    if (cuff.IsAICuffing)
                    {
                        started = true;
                        startDot = Vector3.Dot(rel.normalized, Flat(target.transform.forward).normalized);
                        startDist = rel.magnitude;
                        waitTurn = t;
                    }
                }
            }
            float yawEnd = Mathf.Abs(Mathf.DeltaAngle(yaw0, target.transform.eulerAngles.y));
            T.Log($"   (thông tin) {label}: bắt đầu còng sau {waitTurn:0.0} s, đồng đội lệch sau lưng {Mathf.Acos(Mathf.Clamp(-startDot, -1f, 1f)) * Mathf.Rad2Deg:0}° " +
                  $"cách {startDist:0.00} m; người bị còng xoay {maxYaw:0}° (cuối {yawEnd:0}°), dời {drift:0.000} m; đồng đội sát nhất {minGap:0.00} m");
            T.Log($"   (thông tin) {label}: đứng cạnh chĩa súng {held * 0.05f:0.0} s, nòng trên đầu {(held > 0 ? 100f * onHead / held : 0f):0} % (lệch trung bình {(held > 0 ? sumAim / held : 0f) * 100f:0} cm, tệ nhất {worstAim * 100f:0} cm), đầu nòng cách đầu gần nhất {nearMuzzle:0.00} m");
            T.Check(onHead * 0.05f >= 0.6f, $"{label}: đứng chĩa súng vào đầu trước khi còng ({onHead * 0.05f:0.0} s, từ {firstAim:0.0} tới {lastAim:0.0} s)");
            T.Check(crouchedEarly == 0, $"{label}: còng được rồi mới cúi xuống (cúi sớm {crouchedEarly * 0.05f:0.0} s)");
            T.Check(nearMuzzle > 0.08f, $"{label}: nòng không chọc vào đầu ({nearMuzzle:0.00} m)");
            if (blocked)
            {
                T.Check(onHead >= 0.75f * 20f * (lastAim - firstAim) && lastAim - firstAim > blockTurn * 0.6f, $"{label}: suốt lúc chờ nòng vẫn trên đầu ({onHead * 0.05f:0.0} s trong {lastAim - firstAim:0.0} s)");
                T.Check(lost == null, $"{label}: chờ quay lưng suốt {blockTurn:0} s không bỏ lệnh ({lost ?? "giữ nguyên"})");
                T.Check(waitTurn > blockTurn - 1f, $"{label}: chưa quay lưng thì chưa còng (còng lúc {waitTurn:0.0} s)");
            }
            T.Check(started, $"{label}: đồng đội bắt đầu còng");
            T.Check(agent.IsRestrained, $"{label}: còng xong");
            T.Check(startDot < -0.7f, $"{label}: chỉ còng từ sau lưng (dot {startDot:0.00})");
            T.Check(holdLeft < 0.15f && holdRight < 0.15f,
                $"{label}: hai tay đồng đội tới được cổ tay (cách {startDist:0.00} m; tay trái {holdLeft:0.00} m, phải {holdRight:0.00} m)");
            T.Check(minGap > 0.45f, $"{label}: đồng đội không chen vào người bị còng (sát nhất {minGap:0.00} m)");
            T.Check(drift < 0.05f, $"{label}: người bị còng không dời chỗ trước khi còng ({drift:0.000} m)");
            // Sát tường mà vẫn vòng ra sau được thì không cần quay.
            if (wall) T.Check(maxYaw > 45f || (!blocked && startDot < -0.9f), $"{label}: không ra sau được thì người bị còng quay lưng lại ({maxYaw:0}°, còng lệch sau lưng dot {startDot:0.00})");
            else T.Check(maxYaw < 3f, $"{label}: ra sau được thì người bị còng không xoay ({maxYaw:0}°)");

            for (float t = 0f; t < 10f && squad.IsBusy; t += 0.25f) yield return 0.25f;
            Object.Destroy(target);
            yield return 0.5f;
        }
    }

    // ---------- Chỗ đặt ----------

    private static bool OnMesh(Vector3 p, out Vector3 snapped)
    {
        snapped = p;
        if (!NavMesh.SamplePosition(p, out NavMeshHit h, 0.5f, NavMesh.AllAreas)) return false;
        snapped = h.position;
        return Flat(h.position - p).magnitude < 0.1f && Mathf.Abs(h.position.y - p.y) < 0.3f;
    }

    private static bool Reachable(Vector3 from, Vector3 to)
    {
        var path = new NavMeshPath();
        return NavMesh.CalculatePath(from, to, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
    }

    /// <summary>Chỗ quanh nó trống (vòng 0.75 m đủ 8 hướng), trước mặt 2.5 m cũng trống.</summary>
    private static bool FindOpenSpot(Vector3 near, out Vector3 pos, out Vector3 face)
    {
        for (int i = 0; i < 400; i++)
        {
            Vector2 c = Random.insideUnitCircle * 8f;
            if (!NavMesh.SamplePosition(near + new Vector3(c.x, 0f, c.y), out NavMeshHit h, 1f, NavMesh.AllAreas)) continue;
            pos = h.position;
            if (NavMesh.FindClosestEdge(pos, out NavMeshHit edge, NavMesh.AllAreas) && edge.distance < 1.3f) continue;
            face = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
            if (!OnMesh(pos + face * 2.5f, out _) || !Reachable(near, pos + face * 2.5f)) continue;
            // Chỗ trống thật: từ trước mặt tới sau lưng thông thẳng (không cửa / vật chắn), hai bên hông cũng thông.
            Vector3 side = Vector3.Cross(Vector3.up, face);
            if (NavMesh.Raycast(pos + face * 2.5f, pos - face * 1.6f, out _, NavMesh.AllAreas)) continue; // sau lưng đủ chỗ đứng chĩa súng
            if (!OnMesh(pos - face * 1.4f, out _)) continue;
            if (NavMesh.Raycast(pos - side * 1.2f, pos + side * 1.2f, out _, NavMesh.AllAreas)) continue;
            return true;
        }
        pos = face = default;
        return false;
    }

    /// <summary>Lưng sát tường: không có chỗ sau lưng (cả chéo sau), hai bên hông có chỗ, trước mặt 2.5 m trống.</summary>
    private static bool FindWallSpot(Vector3 near, out Vector3 pos, out Vector3 face)
    {
        for (int i = 0; i < 600; i++)
        {
            Vector2 c = Random.insideUnitCircle * 10f;
            if (!NavMesh.SamplePosition(near + new Vector3(c.x, 0f, c.y), out NavMeshHit h, 1f, NavMesh.AllAreas)) continue;
            if (!NavMesh.FindClosestEdge(h.position, out NavMeshHit edge, NavMesh.AllAreas)) continue;
            face = Flat(edge.normal).normalized;
            if (face.sqrMagnitude < 0.5f) continue;
            if (!OnMesh(edge.position + face * 0.3f, out pos)) continue;
            Vector3 right = Vector3.Cross(Vector3.up, face);
            Vector3 p0 = pos;
            bool behindBlocked = new[] { -face, -face + right, -face - right }
                .All(d => !OnMesh(p0 + d.normalized * Ring, out _));
            if (!behindBlocked) continue;
            if (!OnMesh(pos + right * Ring, out _) || !OnMesh(pos - right * Ring, out _)) continue;
            if (!OnMesh(pos + face * 2.5f, out _) || !Reachable(near, pos + face * 2.5f)) continue;
            return true;
        }
        pos = face = default;
        return false;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
