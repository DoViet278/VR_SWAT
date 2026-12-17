using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: người chơi đi vòng quanh nghi phạm / con tin thì họ quay bằng BƯỚC CHÂN (NPCStepTurn), không xoay
/// trượt: trong mỗi nhịp luôn có một chân đứng yên trên sàn. Thử lúc quỳ giơ tay và quỳ bị còng; đứng thì xem góc nhỏ
/// có bước chân. Ảnh giữa nhịp: Library/StepTurn_&lt;loại&gt;.png.
/// Chạy: Tools/VR SWAT/Tests/Step Turn, hoặc NPCPlayModeTests.Run("Turn.Step").
/// </summary>
[InitializeOnLoad]
public static class StepTurnPlayModeTests
{
    static StepTurnPlayModeTests() => T.Register("Turn.Step", Test, 90f, true);

    [MenuItem("Tools/VR SWAT/Tests/Step Turn")]
    private static void Run() => T.Run("Turn.Step");

    private static IEnumerator<float> Test()
    {
        Camera cam = Camera.main;
        if (!T.Check(cam != null, "có Camera.main (đầu người chơi)")) yield break;
        T.HideTeammates();
        Vector3 home = cam.transform.position;

        foreach (string kind in new[] { "Enemy", "Hostage" })
        {
            Vector3 flat = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            if (!T.Check(NavMesh.SamplePosition(home + flat * 2f, out NavMeshHit hit, 4f, NavMesh.AllAreas), $"{kind}: có chỗ đứng")) break;
            GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/NPC/{kind}.prefab"),
                hit.position, Quaternion.LookRotation(-flat));
            go.name = "NPCTest_" + kind;

            // Đứng yên, nhìn một điểm lệch 40° (nhỏ hơn góc phát clip quay): phải bước chân. Dùng bản riêng đã tắt graph
            // và chú ý tiếng súng, để chỉ NPCLocomotion quyết định hướng.
            GameObject stand = Object.Instantiate(go, hit.position, go.transform.rotation);
            go.SetActive(false);
            if (stand.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent graph)) graph.enabled = false;
            stand.GetComponentInChildren<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
            yield return 1f;
            if (stand.TryGetComponent(out NPCNoiseAttention noise)) noise.enabled = false;
            Vector3 look = Quaternion.Euler(0f, 40f, 0f) * stand.transform.forward;
            var target = new GameObject("NPCTest_LookPoint");
            target.transform.position = stand.transform.position + look * 4f;
            stand.GetComponent<NPCLocomotion>().LookTarget = target.transform;
            yield return 2f;
            var standTurn = stand.GetComponent<NPCStepTurn>();
            float off = Vector3.Angle(stand.transform.forward, look);
            T.Check(standTurn != null && standTurn.StepCount > 0 && off < 15f,
                $"{kind} đứng: góc nhỏ quay bằng bước chân ({(standTurn != null ? standTurn.StepCount : 0)} nhịp, còn lệch {off:0}°)");
            Object.Destroy(stand);
            Object.Destroy(target);

            go.SetActive(true);
            var agent = go.GetComponent<NPCAgentBase>();
            Animator anim = go.GetComponentInChildren<Animator>();
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            yield return 1f;
            T.Check(agent.Surrender(), $"{kind}: đầu hàng");
            yield return 5f;

            foreach (string pose in new[] { "quỳ giơ tay", "quỳ bị còng" })
            {
                if (pose == "quỳ bị còng")
                {
                    T.Check(go.GetComponent<CuffableBase>().CuffNow(), $"{kind}: còng");
                    // Turn Away When Cuffing: quay lưng xong mới khoá còng, rồi mới quay mặt lại.
                    for (float w = 0f; w < 6f && !agent.IsRestrained; w += 0.1f) yield return 0.1f;
                    yield return 6f;
                    // Còng xong: quay MẶT về phía người chơi.
                    float faced = Vector3.Angle(go.transform.forward, Vector3.ProjectOnPlane(cam.transform.position - go.transform.position, Vector3.up));
                    T.Check(faced < 40f, $"{kind}: còng xong quay mặt về người chơi (lệch {faced:0}°)");
                }

                // Người chơi vòng sang hông.
                Vector3 side = Quaternion.Euler(0f, 100f, 0f) * go.transform.forward;
                MovePlayer(cam, new Vector3(hit.position.x, home.y, hit.position.z) + side * 1.8f);
                Vector3 want = side;

                Transform lf = anim.GetBoneTransform(HumanBodyBones.LeftFoot), rf = anim.GetBoneTransform(HumanBodyBones.RightFoot);
                Vector3 prevL = lf.position, prevR = rf.position;
                float prevYaw = go.transform.eulerAngles.y;
                float slideBoth = 0f, turned = 0f, lifted = 0f, floorL = lf.position.y, floorR = rf.position.y;
                bool snapped = false;
                var turn = go.GetComponent<NPCStepTurn>();
                AnimatorStateInfo info = anim.GetCurrentAnimatorStateInfo(0);
                string state = "?";
                foreach (string n in new[] { "Locomotion", "Surrender", "SurrenderStand", "SurrenderCrouch", "Comply", "ComplyFlinch", "Cuffed", "CuffedFlinch" })
                    if (info.IsName(n)) state = n;
                T.Log($"      (state {state}, đang chuyển = {anim.IsInTransition(0)}, normalizedTime {info.normalizedTime:0.0})");
                for (float t = 0f; t < 5f; t += 0.02f)
                {
                    yield return 0.02f;
                    float yaw = go.transform.eulerAngles.y;
                    float dYaw = Mathf.Abs(Mathf.DeltaAngle(prevYaw, yaw));
                    // Phần thân đã xoay mà CẢ HAI bàn chân cùng dịch (xoay trượt).
                    if (dYaw > 0.1f && Flat(lf.position - prevL) > 0.01f && Flat(rf.position - prevR) > 0.01f) slideBoth += dYaw;
                    turned += dYaw;
                    lifted = Mathf.Max(lifted, lf.position.y - floorL, rf.position.y - floorR);
                    if (!snapped && turn != null && turn.IsStepping && Mathf.Max(lf.position.y - floorL, rf.position.y - floorR) > 0.04f)
                    {
                        FullBody(go.transform, $"{kind}_{(pose == "quỳ bị còng" ? "Cong" : "GioTay")}");
                        snapped = true;
                    }
                    prevL = lf.position; prevR = rf.position; prevYaw = yaw;
                }
                float error = Vector3.Angle(go.transform.forward, want);
                T.Check(turn != null && turn.StepCount > 0, $"{kind} {pose}: quay bằng nhịp bước ({(turn != null ? turn.StepCount : 0)} nhịp)");
                T.Check(error < 40f, $"{kind} {pose}: quay tới đúng hướng (còn lệch {error:0}°)");
                T.Check(lifted > 0.03f, $"{kind} {pose}: bàn chân có nhấc lên ({lifted * 100f:0.0} cm)");
                T.Check(turned > 30f && slideBoth < turned * 0.4f,
                    $"{kind} {pose}: không trượt cả hai chân ({slideBoth:0}° / {turned:0}° xoay)");
                MovePlayer(cam, home);
            }
            Object.Destroy(go);
            yield return 0.5f;
        }
        MovePlayer(cam, home);
    }

    /// <summary>Camera do XR điều khiển (ghi đè vị trí mỗi frame): dời cả rig để đầu người chơi tới đúng chỗ.</summary>
    private static void MovePlayer(Camera cam, Vector3 head) => cam.transform.root.position += head - cam.transform.position;

    private static void FullBody(Transform npc, string tag)
    {
        var go = new GameObject("StepTurn Snapshot Camera");
        Camera cam = go.AddComponent<Camera>();
        cam.fieldOfView = 40f;
        var rt = new RenderTexture(640, 480, 24);
        cam.targetTexture = rt;
        Vector3 focus = npc.position + Vector3.up * 0.6f;
        cam.transform.position = focus + (npc.right - npc.forward).normalized * 2.4f + Vector3.up * 0.5f;
        cam.transform.LookAt(focus);
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        RenderTexture.active = null;
        System.IO.File.WriteAllBytes($"Library/StepTurn_{tag}.png", tex.EncodeToPNG());
        cam.targetTexture = null;
        Object.Destroy(tex);
        Object.Destroy(rt);
        Object.Destroy(go);
    }

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
}
