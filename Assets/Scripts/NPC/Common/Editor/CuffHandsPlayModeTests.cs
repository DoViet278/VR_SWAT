using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: nghi phạm / con tin đã đầu hàng KHÔNG chìa tay ra trước khi người chơi lại gần; chỉ khi bị còng
/// (người chơi giữ nút còng ở cổ tay, hoặc đồng đội AI còng) mới đưa tay ra sau lưng, buông / huỷ thì giơ tay lại.
/// Chạy: Tools/VR SWAT/Tests/Phase 2 - Cuff Hands, hoặc NPCPlayModeTests.Run("Phase2.CuffHands").
/// </summary>
[InitializeOnLoad]
public static class CuffHandsPlayModeTests
{
    static CuffHandsPlayModeTests() => T.Register("Phase2.CuffHands", CuffHandsTest, 90f, true);

    [MenuItem("Tools/VR SWAT/Tests/Phase 2 - Cuff Hands")]
    private static void Run() => T.Run("Phase2.CuffHands");

    private static IEnumerator<float> CuffHandsTest()
    {
        Camera cam = Camera.main;
        if (!T.Check(cam != null, "có Camera.main (đầu người chơi)")) yield break;
        T.HideTeammates();

        var hand = new GameObject("NPCTest_PlayerHand").transform;
        PlayerCuffInput input = PlayerCuffInput.Instance;
        FieldInfo handField = typeof(PlayerCuffInput).GetField("_rightHand", BindingFlags.NonPublic | BindingFlags.Instance);
        object oldHand = handField.GetValue(input);
        var oldButton = PlayerCuffInput.SimulatedButtonHeld;
        handField.SetValue(input, hand);
        bool pressed = false;
        PlayerCuffInput.SimulatedButtonHeld = h => h == 1 && pressed;

        foreach (string kind in new[] { "Enemy", "Hostage" })
        {
            Vector3 flat = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            Vector3 wanted = cam.transform.position + flat * 1.4f;
            if (!T.Check(NavMesh.SamplePosition(wanted, out NavMeshHit hit, 4f, NavMesh.AllAreas), $"{kind}: có chỗ đứng trên NavMesh")) break;
            GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/NPC/{kind}.prefab"),
                hit.position, Quaternion.LookRotation(-flat));
            go.name = "NPCTest_" + kind;
            var agent = go.GetComponent<NPCAgentBase>();
            var cuff = go.GetComponent<CuffableBase>();
            Animator anim = go.GetComponentInChildren<Animator>();
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            yield return 1f;
            T.Check(agent.Surrender(), $"{kind}: đầu hàng");
            // Chuỗi đầu hàng (đứng giơ tay > quỳ xuống > giơ tay) dài vài giây: chờ quỳ giơ tay hẳn (Comply).
            for (float w = 0f; w < 10f && (anim.IsInTransition(0) || !anim.GetCurrentAnimatorStateInfo(0).IsName("Comply")); w += 0.1f)
                yield return 0.1f;
            yield return 0.5f;

            // Người chơi đứng sát (đầu cách 1.2 m theo mặt phẳng ngang).
            Vector3 head = cam.transform.position;
            cam.transform.position = new Vector3(hit.position.x, head.y, hit.position.z) - flat * 1.2f;
            yield return 1.5f;
            T.Check(cuff.CanBeCuffed, $"{kind}: đứng gần thì còng được");
            T.Check(cuff.HandsBehindWeight <= 0f, $"{kind}: đứng gần vẫn giơ tay (IK = {cuff.HandsBehindWeight:0.00})");
            float up = HandsHeight(go.transform, anim);
            T.Check(up > 0.9f, $"{kind}: hai tay vẫn giơ cao ({up:0.00} m)");

            // Đưa tay tới cổ tay trái, giữ nút một lúc rồi buông trước khi xong.
            hand.position = anim.GetBoneTransform(HumanBodyBones.LeftHand).position;
            yield return 0.2f;
            pressed = true;
            yield return 0.7f;
            T.Check(cuff.HandsBehindWeight > 0.9f && !agent.IsRestrained,
                $"{kind}: giữ nút còng thì đưa tay ra sau (IK = {cuff.HandsBehindWeight:0.00}, tiến độ {cuff.CuffProgress:0.00})");
            float z = HandsForward(go.transform, anim);
            T.Check(z < 0f, $"{kind}: cổ tay ở phía sau thân (z = {z:0.00} m)");
            T.Check(anim.GetCurrentAnimatorStateInfo(0).IsName("Cuffed"), $"{kind}: đang còng dùng đúng tư thế Cuffed (không IK)");
            pressed = false;
            yield return 1.5f;
            T.Check(anim.GetCurrentAnimatorStateInfo(0).IsName("Comply") && HandsHeight(go.transform, anim) > 0.9f, $"{kind}: buông thì về tư thế giơ tay");
            T.Check(cuff.HandsBehindWeight <= 0f && !agent.IsRestrained, $"{kind}: buông sớm thì giơ tay lại");

            // Đồng đội AI còng: đưa tay ra sau; huỷ thì giơ lại.
            var ai = new GameObject("NPCTest_Cuffer");
            T.Check(cuff.BeginAICuff(ai), $"{kind}: đồng đội bắt đầu còng");
            yield return 1f;
            z = HandsForward(go.transform, anim);
            T.Check(cuff.HandsBehindWeight > 0.9f && z < 0f, $"{kind}: đồng đội còng thì đưa tay ra sau (z = {z:0.00} m)");
            cuff.CancelAICuff(ai);
            yield return 1.5f;
            T.Check(cuff.HandsBehindWeight <= 0f, $"{kind}: đồng đội huỷ thì giơ tay lại");
            Object.Destroy(ai);

            // Người chơi giữ nút đủ lâu: còng xong.
            hand.position = anim.GetBoneTransform(HumanBodyBones.RightHand).position;
            yield return 0.2f;
            pressed = true;
            yield return 1.6f;
            pressed = false;
            T.Check(agent.IsRestrained, $"{kind}: giữ đủ lâu thì còng xong");
            yield return 6f;
            z = HandsForward(go.transform, anim);
            T.Check(cuff.HandsBehindWeight <= 0f && z < 0f, $"{kind}: sau khi còng tay vẫn ở sau lưng (z = {z:0.00} m)");
            float faced = Vector3.Angle(go.transform.forward, Vector3.ProjectOnPlane(cam.transform.position - go.transform.position, Vector3.up));
            T.Check(faced < 40f, $"{kind}: còng xong quay mặt về người chơi (lệch {faced:0}°)");
            if (faced >= 40f)
            {
                NPCStepTurn st = go.GetComponent<NPCStepTurn>();
                NPCCuffedMakeWay mw = go.GetComponent<NPCCuffedMakeWay>();
                T.Log($"      (chẩn đoán) giữ cho đồng đội {cuff.IsHeldForAICuff}, AI còng {cuff.IsAICuffing}, settling {cuff.IsCuffSettling}, " +
                      $"surrendered {agent.IsSurrendered}, state {(anim.GetCurrentAnimatorStateInfo(0).IsName("Cuffed") ? "Cuffed" : anim.GetCurrentAnimatorStateInfo(0).shortNameHash.ToString())}, " +
                      $"chuyển {anim.IsInTransition(0)}, bước gối {(st != null ? st.StepCount + "/" + st.IsStepping : "-")}, lết {(mw != null ? mw.MoveCount + "/" + mw.IsMoving : "-")}");
            }

            cam.transform.position = head;
            Object.Destroy(go);
            yield return 0.5f;
        }

        PlayerCuffInput.SimulatedButtonHeld = oldButton;
        handField.SetValue(input, oldHand);
        Object.Destroy(hand.gameObject);
    }

    private static Vector3 Wrists(Transform root, Animator a) => root.InverseTransformPoint(
        (a.GetBoneTransform(HumanBodyBones.LeftHand).position + a.GetBoneTransform(HumanBodyBones.RightHand).position) * 0.5f);

    private static float HandsHeight(Transform root, Animator a) => Wrists(root, a).y;

    private static float HandsForward(Transform root, Animator a) => Wrists(root, a).z;
}
