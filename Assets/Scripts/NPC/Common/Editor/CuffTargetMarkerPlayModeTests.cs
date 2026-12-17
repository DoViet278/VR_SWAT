using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using VRSwat.Restraints;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: dấu nhận diện người đang được người chơi chọn để còng (<see cref="CuffTargetMarker"/>).
/// - Tay trần tới cổ tay -> Selected; chuyển sang người bên cạnh -> chỉ người mới sáng; rời tay -> tắt.
/// - Giữ nút còng -> Locked; buông giữa chừng -> về Selected.
/// - Đồng đội AI còng -> không hiện dấu.
/// - Cặp còng cầm tay chĩa vào -> Selected; bóp cò rồi chĩa đi chỗ khác -> vẫn Locked tới khi CuffAnimFinished mới tắt.
/// - Còng tay trần tới hết -> vẫn Locked trong lúc anim bị còng, xong mới tắt.
/// Chạy: Tools/VR SWAT/Tests/Cuff Target Marker, hoặc NPCPlayModeTests.Run("Cuff.TargetMarker").
/// </summary>
[InitializeOnLoad]
public static class CuffTargetMarkerPlayModeTests
{
    static CuffTargetMarkerPlayModeTests() => T.Register("Cuff.TargetMarker", Test, 150f, true);

    [MenuItem("Tools/VR SWAT/Tests/Cuff Target Marker")]
    private static void Run() => T.Run("Cuff.TargetMarker");

    private static IEnumerator<float> Test()
    {
        Camera cam = Camera.main;
        if (!T.Check(cam != null, "có Camera.main (đầu người chơi)")) yield break;
        SurrenderKneelPlayModeTests.HideSceneNpcs();

        if (!T.Check(SurrenderKneelPlayModeTests.FindKneelSpot(null, out Vector3 p1, out Vector3 open), "có chỗ trống")) yield break;
        Vector3 side = Vector3.Cross(Vector3.up, open).normalized;
        Vector3 p2 = NavMesh.SamplePosition(p1 + side * 1.3f, out NavMeshHit h2, 1f, NavMesh.AllAreas) ? h2.position
                   : NavMesh.SamplePosition(p1 - side * 1.3f, out h2, 1f, NavMesh.AllAreas) ? h2.position : p1 + side * 1.3f;

        GameObject eGo = SurrenderKneelPlayModeTests.Spawn(T.EnemyPrefabPath, p1);
        GameObject hGo = SurrenderKneelPlayModeTests.Spawn(T.HostagePrefabPath, p2);
        if (!T.Check(eGo != null && hGo != null, "sinh nghi phạm + con tin")) yield break;
        var enemy = eGo.GetComponent<NPC>();
        var hostage = hGo.GetComponent<Hostage>();
        enemy.SetMaxHealth(100000f);
        if (enemy.MoraleComponent != null) enemy.MoraleComponent.enabled = false;
        var eCuff = eGo.GetComponent<CuffableBase>();
        var hCuff = hGo.GetComponent<CuffableBase>();
        var eMark = eGo.GetComponent<CuffTargetMarker>();
        var hMark = hGo.GetComponent<CuffTargetMarker>();
        if (!T.Check(eMark != null && hMark != null, "CuffableBase tự gắn CuffTargetMarker")) yield break;
        foreach (GameObject go in new[] { eGo, hGo })
            go.GetComponentInChildren<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;

        // Người chơi đứng trước hai người, cách ~1.3 m (trong tầm còng 2.2 m).
        Vector3 mid = (p1 + p2) * 0.5f;
        Vector3 wantHead = mid + open * 1.3f;
        Vector3 delta = wantHead - cam.transform.position;
        delta.y = 0f;
        cam.transform.root.position += delta;

        T.Check(enemy.Surrender(), "nghi phạm đầu hàng");
        T.Check(hostage.Surrender(), "con tin đầu hàng");
        for (float w = 0f; w < 10f && !(eCuff.CanBeCuffed && hCuff.CanBeCuffed && Comply(eGo) && Comply(hGo)); w += 0.2f)
            yield return 0.2f;
        yield return 0.5f;
        if (!T.Check(eCuff.CanBeCuffed && hCuff.CanBeCuffed, "cả hai quỳ giơ tay, đứng đủ gần để còng")) yield break;

        // Tay giả + nút giả cho PlayerCuffInput.
        var hand = new GameObject("NPCTest_PlayerHand").transform;
        hand.position = mid + Vector3.up * 5f;
        PlayerCuffInput input = PlayerCuffInput.Instance;
        FieldInfo handField = typeof(PlayerCuffInput).GetField("_rightHand", BindingFlags.NonPublic | BindingFlags.Instance);
        object oldHand = handField.GetValue(input);
        var oldButton = PlayerCuffInput.SimulatedButtonHeld;
        handField.SetValue(input, hand);
        bool pressed = false;
        PlayerCuffInput.SimulatedButtonHeld = h => h == 1 && pressed;

        yield return 0.4f;
        T.Check(eMark.State == CuffTargetMarker.MarkerState.Hidden && hMark.State == CuffTargetMarker.MarkerState.Hidden
                && !eMark.IsVisible && !hMark.IsVisible, "chưa ai chọn: không hiện dấu");

        // --- Tay trần ---
        hand.position = eCuff.RightWrist.position;
        yield return 0.3f;
        T.Check(eMark.State == CuffTargetMarker.MarkerState.Selected && eMark.IsVisible, $"tay tới cổ tay nghi phạm: nghi phạm Selected ({eMark.State})");
        T.Check(hMark.State == CuffTargetMarker.MarkerState.Hidden, $"con tin bên cạnh không sáng ({hMark.State})");

        hand.position = hCuff.RightWrist.position;
        int both = 0;
        for (int i = 0; i < 10; i++)
        {
            yield return 0.05f;
            if (eMark.State != CuffTargetMarker.MarkerState.Hidden && hMark.State != CuffTargetMarker.MarkerState.Hidden) both++;
        }
        T.Check(hMark.State == CuffTargetMarker.MarkerState.Selected && eMark.State == CuffTargetMarker.MarkerState.Hidden,
            $"chuyển tay sang con tin: chỉ con tin Selected (con tin {hMark.State}, nghi phạm {eMark.State})");
        T.Check(both == 0, $"không lúc nào hai người cùng sáng ({both} lần)");

        hand.position = mid + Vector3.up * 5f;
        yield return 0.5f;
        T.Check(hMark.State == CuffTargetMarker.MarkerState.Hidden && !hMark.IsVisible, $"rút tay ra: tắt dấu ({hMark.State})");

        // --- Giữ nút rồi buông giữa chừng ---
        hand.position = hCuff.RightWrist.position;
        yield return 0.3f;
        pressed = true;
        yield return 0.4f;
        T.Check(hMark.State == CuffTargetMarker.MarkerState.Locked, $"giữ nút còng: con tin Locked ({hMark.State}, tiến độ {hCuff.CuffProgress:0.00})");
        pressed = false;
        yield return 0.4f;
        T.Check(!hostage.IsRestrained && hMark.State == CuffTargetMarker.MarkerState.Selected,
            $"buông giữa chừng: về Selected ({hMark.State})");

        // --- Đồng đội AI còng: không hiện dấu ---
        var ai = new GameObject("NPCTest_Cuffer");
        T.Check(hCuff.BeginAICuff(ai), "đồng đội bắt đầu còng con tin");
        yield return 0.3f;
        T.Check(hMark.State == CuffTargetMarker.MarkerState.Hidden, $"đồng đội AI còng: không hiện dấu dù tay người chơi ở gần ({hMark.State})");
        hCuff.CancelAICuff(ai);
        Object.Destroy(ai);
        hand.position = mid + Vector3.up * 5f;
        yield return 1.5f;

        // --- Cặp còng cầm tay: chĩa vào nghi phạm, bóp cò, chĩa đi chỗ khác ---
        GameObject cuffsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Handcuff.prefab");
        GameObject toolGo = cuffsPrefab != null ? Object.Instantiate(cuffsPrefab, eCuff.CuffPoint.position, Quaternion.identity) : null;
        HandcuffTool tool = toolGo != null ? toolGo.GetComponentInChildren<HandcuffTool>() : null;
        var grab = tool != null ? tool.GetComponent<XRBaseInteractable>() : null;
        var manager = Object.FindAnyObjectByType<XRInteractionManager>();
        GameObject socketGo = null;
        if (T.Check(tool != null && grab != null && manager != null, "có Handcuff.prefab (HandcuffTool + interactable) và XRInteractionManager"))
        {
            socketGo = new GameObject("NPCTest_Holder");
            socketGo.transform.position = eCuff.CuffPoint.position + Vector3.up * 0.1f;
            socketGo.AddComponent<SphereCollider>().isTrigger = true;
            var socket = socketGo.AddComponent<XRSocketInteractor>();
            socket.interactionManager = manager;
            yield return 0.1f;
            manager.SelectEnter((IXRSelectInteractor)socket, (IXRSelectInteractable)grab);
            yield return 0.5f;
            T.Check(tool.Held, "cặp còng đang được cầm");
            T.Check(tool.CurrentEnemyTarget == (NPCCuffable)eCuff, $"cặp còng chĩa vào nghi phạm ({(tool.CurrentEnemyTarget != null ? tool.CurrentEnemyTarget.name : "null")})");
            T.Check(eMark.State == CuffTargetMarker.MarkerState.Selected && hMark.State == CuffTargetMarker.MarkerState.Hidden,
                $"cầm còng chĩa vào: nghi phạm Selected ({eMark.State}), con tin không ({hMark.State})");

            bool finished = false;
            var enemyCuff = (NPCCuffable)eCuff;
            System.Action<NPCCuffable> onDone = _ => finished = true;
            enemyCuff.CuffAnimFinished += onDone;
            grab.activated.Invoke(new ActivateEventArgs { interactableObject = (IXRActivateInteractable)grab });
            yield return 0.05f;
            T.Check(enemy.IsRestrained || enemyCuff.IsCuffSettling, "bóp cò: nghi phạm bị còng");
            T.Check(eMark.State == CuffTargetMarker.MarkerState.Locked, $"bóp cò: nghi phạm Locked ({eMark.State})");

            // Chĩa đi chỗ khác (dời tay cầm còng ra xa): dấu vẫn giữ tới khi còng xong hẳn.
            socketGo.transform.position = mid + open * 3f + Vector3.up;
            bool stayed = true;
            for (float t = 0f; t < 12f && !finished; t += 0.1f)
            {
                if (eMark.State != CuffTargetMarker.MarkerState.Locked || !eMark.IsVisible) stayed = false;
                yield return 0.1f;
            }
            T.Check(finished, "có CuffAnimFinished");
            T.Check(stayed, "trong lúc anim bị còng dấu luôn ở Locked (dù cặp còng đã chĩa đi)");
            yield return 0.1f;
            T.Check(eMark.State == CuffTargetMarker.MarkerState.Hidden && !eMark.IsVisible, $"còng xong: tắt dấu ({eMark.State})");
            enemyCuff.CuffAnimFinished -= onDone;
        }

        // --- Còng tay trần tới hết (con tin) ---
        {
            bool finished = false;
            var hostCuff = (HostageCuffable)hCuff;
            System.Action<HostageCuffable> onDone = _ => finished = true;
            hostCuff.CuffAnimFinished += onDone;
            hand.position = hCuff.RightWrist.position;
            yield return 0.3f;
            pressed = true;
            yield return 1.6f;
            pressed = false;
            T.Check(hostage.IsRestrained, "giữ đủ lâu: con tin bị còng");
            hand.position = mid + Vector3.up * 5f;
            bool stayed = true;
            for (float t = 0f; t < 12f && !finished; t += 0.1f)
            {
                if (hMark.State != CuffTargetMarker.MarkerState.Locked) stayed = false;
                yield return 0.1f;
            }
            T.Check(finished, "con tin: có CuffAnimFinished");
            T.Check(stayed, "con tin: dấu giữ Locked tới khi anim bị còng xong");
            yield return 0.1f;
            T.Check(hMark.State == CuffTargetMarker.MarkerState.Hidden && !hMark.IsVisible, $"con tin còng xong: tắt dấu ({hMark.State})");
            hostCuff.CuffAnimFinished -= onDone;
        }

        PlayerCuffInput.SimulatedButtonHeld = oldButton;
        handField.SetValue(input, oldHand);
        Object.Destroy(hand.gameObject);
        if (socketGo != null) Object.Destroy(socketGo);
        Object.Destroy(eGo);
        Object.Destroy(hGo);
        yield return 0.3f;
        T.Check(CuffTargetMarker.Active.All(m => m == null || m.gameObject != eGo && m.gameObject != hGo), "xoá NPC thì gỡ dấu");
    }

    private static bool Comply(GameObject go)
    {
        Animator a = go.GetComponentInChildren<Animator>();
        return !a.IsInTransition(0) && a.GetCurrentAnimatorStateInfo(0).IsName("Comply");
    }
}
