using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using G = NPCGearPlayModeTests;
using T = NPCPlayModeTests;
using W = WeaponLineOfFirePlayModeTests;

/// <summary>
/// Test Play Mode "Teammate.FlashGrip": Teammate rút rồi ném flashbang, tay phải phải nắm quả flashbang (bốn đầu ngón chạm
/// thân) suốt từ lúc rút tới lúc ném. Ảnh: Library/NPCTest_Gear_FlashGrip_*.png.
/// </summary>
[InitializeOnLoad]
public static class TeammateFlashGripPlayModeTests
{
    // Thân FlashGrenade trong toạ độ của GrenadeGrip (prefab phóng 1.5): trục song song Y, qua điểm này.
    private static readonly Vector3 BodyCenter = new(-0.0015f, 0f, -0.0115f);
    private const float BodyRadius = 0.0235f, FingerRadius = 0.0115f, MaxGap = 0.008f;

    static TeammateFlashGripPlayModeTests() => T.Register("Teammate.FlashGrip", Run, 40f);

    [MenuItem("Tools/VR SWAT/Tests/Teammate - Flash Grip")]
    private static void RunMenu() => T.Run("Teammate.FlashGrip");

    private static IEnumerator<float> Run()
    {
        T.ShowTeammates();
        yield return 0.3f;
        Teammate mate = Teammate.Active.FirstOrDefault(t => t != null && !t.IsDead);
        if (mate == null) { T.Fail("scene thiếu Teammate"); yield break; }
        foreach (NPC n in NPC.Active.Where(n => n != null && n.gameObject != mate.gameObject).ToList()) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.Where(h => h != null).ToList()) h.gameObject.SetActive(false);
        foreach (SquadController c in Object.FindObjectsByType<SquadController>(FindObjectsSortMode.None)) c.enabled = false;
        W.Freeze(mate.gameObject);
        if (!W.FindOpenPair(out Vector3 p, out Vector3 q)) { T.Fail("không có chỗ trống 5 m"); yield break; }
        T.MovePlayerAway(p, 25f);
        W.Place(mate.gameObject, p);
        mate.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(q - p, Vector3.up));
        yield return 0.8f;

        Animator anim = mate.GetComponentInChildren<Animator>();
        NPCGrenadeThrower thrower = mate.GetComponentInChildren<NPCGrenadeThrower>();
        Transform hand = anim.GetBoneTransform(HumanBodyBones.RightHand), grip = hand.Find("GrenadeGrip");
        Transform[] tips = new[] { HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleDistal, HumanBodyBones.RightRingDistal, HumanBodyBones.RightLittleDistal }
            .Select(b => anim.GetBoneTransform(b).GetChild(0)).ToArray();

        if (!thrower.BeginThrowFlashbangAt(q)) { T.Fail("không bắt đầu ném được flashbang"); yield break; }
        float heldAt = -1f, worst = 0f;
        int frames = 0, shots = 0;
        bool released = false;
        for (float t = 0f; t < 5f && !released; t += Time.deltaTime)
        {
            yield return 0f;
            bool held = grip.GetComponentInChildren<VRGrenade>() != null;
            if (held && heldAt < 0f) heldAt = Time.time;
            released = !held && heldAt >= 0f;
            if (!held || Time.time - heldAt < 0.2f) continue; // ngón tay đang khép lại
            frames++;
            foreach (Transform tip in tips)
            {
                Vector3 d = grip.InverseTransformPoint(tip.position) - BodyCenter;
                worst = Mathf.Max(worst, Mathf.Abs(new Vector2(d.x, d.z).magnitude - BodyRadius - FingerRadius));
            }
            Vector3 at = hand.TransformPoint(-0.02f, 0.085f, 0.03f);
            if (shots == 0 && Time.time - heldAt > 0.45f)
            {
                shots++;
                G.Capture("FlashGrip_Fingers", at, hand.forward + hand.up * 0.6f + hand.right * 0.5f, 0.4f, false);
                G.Capture("FlashGrip_Body", mate.transform.position + Vector3.up * 1.2f, mate.transform.forward + mate.transform.right * 0.6f, 1.9f);
            }
            else if (shots == 1 && Time.time - heldAt > 1.4f)
            {
                shots++;
                G.Capture("FlashGrip_Throw", at, mate.transform.right + mate.transform.forward * 0.4f, 1.2f, false);
            }
        }
        T.Check(frames > 0 && worst <= MaxGap, $"bốn đầu ngón tay chạm thân flashbang suốt lúc cầm (lệch nhiều nhất {worst * 1000f:0.0} mm, {frames} frame)");
        T.Check(released, "flashbang rời tay khi ném");
        yield return 0.2f;
    }
}
