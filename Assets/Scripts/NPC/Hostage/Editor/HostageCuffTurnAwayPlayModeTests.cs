using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: còng con tin bằng cặp còng cầm tay (CuffNow, đường bóp cò của HandcuffTool) khi người chơi đứng gần
/// và bật Turn Away When Cuffing: con tin phải quay LƯNG lại người chơi rồi mới bị khoá còng (không khoá ngay trong
/// frame bóp cò). Tắt Turn Away When Cuffing thì còng ngay như cũ.
/// Chạy: Tools/VR SWAT/Tests/Hostage Cuff Turn Away, hoặc NPCPlayModeTests.Run("Hostage.CuffTurnAway").
/// </summary>
[InitializeOnLoad]
public static class HostageCuffTurnAwayPlayModeTests
{
    private const string HostagePrefab = "Assets/Prefabs/NPC/Hostage.prefab";

    static HostageCuffTurnAwayPlayModeTests() => T.Register("Hostage.CuffTurnAway", Test, 60f, true);

    [MenuItem("Tools/VR SWAT/Tests/Hostage Cuff Turn Away")]
    private static void Run() => T.Run("Hostage.CuffTurnAway");

    private static IEnumerator<float> Test()
    {
        Camera cam = Camera.main;
        if (!T.Check(cam != null, "có Camera.main (đầu người chơi)")) yield break;
        T.HideTeammates();

        foreach (bool turnAway in new[] { true, false })
        {
            Vector3 flat = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            if (!T.Check(NavMesh.SamplePosition(cam.transform.position + flat * 1.6f, out NavMeshHit hit, 3f, NavMesh.AllAreas),
                    "có chỗ đứng trước người chơi")) yield break;
            // Quay mặt về người chơi (đầu hàng thì Always Face Player giữ hướng này).
            GameObject go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(HostagePrefab), hit.position,
                Quaternion.LookRotation(-flat));
            go.name = "NPCTest_HostageTurnAway";
            var hostage = go.GetComponent<Hostage>();
            var cuff = go.GetComponent<HostageCuffable>();
            go.GetComponentInChildren<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var so = new SerializedObject(cuff);
            so.FindProperty("_turnAwayWhenCuffing").boolValue = turnAway;
            so.ApplyModifiedPropertiesWithoutUndo();
            string tag = turnAway ? "Turn Away bật" : "Turn Away tắt";

            yield return 1f;
            T.Check(hostage.Surrender(), $"{tag}: đầu hàng");
            yield return 4f;
            T.Check(cuff.CanBeCuffed, $"{tag}: người chơi đứng đủ gần để còng ({Flat(go.transform.position - cam.transform.position):0.0} m)");
            float before = AwayAngle(go.transform, cam.transform);
            T.Log($"      trước khi còng: lệch hướng quay lưng {before:0}°");

            T.Check(cuff.CuffNow(), $"{tag}: CuffNow nhận lệnh");
            bool lockedAtOnce = hostage.IsRestrained;
            float t = 0f;
            for (; t < 8f && !hostage.IsRestrained; t += 0.05f) yield return 0.05f;
            float atLock = AwayAngle(go.transform, cam.transform);
            T.Log($"      khoá còng sau {t:0.00} s, lúc đó lệch hướng quay lưng {atLock:0}°");

            T.Check(hostage.IsRestrained, $"{tag}: đã bị còng");
            if (turnAway)
            {
                T.Check(!lockedAtOnce, "Turn Away bật: không khoá còng ngay trong frame bóp cò");
                T.Check(atLock <= 25f, $"Turn Away bật: quay lưng lại người chơi rồi mới khoá còng (lệch {atLock:0}°)");
            }
            else
            {
                T.Check(lockedAtOnce, "Turn Away tắt: khoá còng ngay");
            }

            yield return 1f;
            Object.Destroy(go);
            yield return 0.5f;
        }
    }

    /// <summary>Góc giữa hướng mặt NPC và hướng "quay lưng lại người chơi" (0 = quay lưng hẳn).</summary>
    private static float AwayAngle(Transform npc, Transform player) =>
        Vector3.Angle(Vector3.ProjectOnPlane(npc.forward, Vector3.up),
            Vector3.ProjectOnPlane(npc.position - player.position, Vector3.up));

    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
}
