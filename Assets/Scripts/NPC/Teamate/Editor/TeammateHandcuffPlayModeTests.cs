using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using VRSwat.Restraints;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: đồng đội có còng sau lưng; đồng đội còng xong thì nghi phạm / con tin có model còng trên cổ tay.
/// Chạy: Tools/VR SWAT/Tests/Teammate Handcuff. Ảnh chụp để xem vị trí còng: Library/NPCTest_Cuffs_*.png.
/// </summary>
[InitializeOnLoad]
public static class TeammateHandcuffPlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";
    private const string HostagePrefab = "Assets/Prefabs/NPC/Hostage.prefab";

    static TeammateHandcuffPlayModeTests()
    {
        T.Register("Teammate.Handcuff", Test, 120f, true);
        T.Register("Teammate.StackTogether", StackTogether, 90f, true);
    }

    /// <summary>Lệnh có mở cửa: hai đồng đội cùng đi tới hai bên cửa; Stack Up thường vẫn đi lần lượt.</summary>
    private static IEnumerator<float> StackTogether()
    {
        List<Teammate> mates = T.ShowTeammates();
        SquadController squad = SquadController.GetOrCreate();
        if (!T.Check(mates.Count > 1, "scene có 2 đồng đội")) yield break;
        foreach (NPC n in NPC.Active.Where(n => n.Team == Team.Suspect).ToList()) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        VRSwat.Doors.DoorController door = squad.FindDoorNear(mates[0].transform.position, 15f);
        if (!T.Check(door != null, "có cửa đủ điểm stack")) yield break;
        T.MovePlayerAway(door.stackLeft.position, 30f);
        Vector3 mid = (door.stackLeft.position + door.stackRight.position) * 0.5f;
        Vector3 outward = Vector3.ProjectOnPlane(mid - (door.clearLeft.position + door.clearRight.position) * 0.5f, Vector3.up).normalized;

        foreach (SquadCommand cmd in new[] { SquadCommand.StackUp, SquadCommand.OpenDoor })
        {
            squad.Cancel();
            for (int i = 0; i < 2; i++)
            {
                Vector3 from = (i == 0 ? door.stackLeft : door.stackRight).position + outward * 2.5f;
                if (NavMesh.SamplePosition(from, out NavMeshHit hit, 2f, NavMesh.AllAreas)) mates[i].GetComponent<NavMeshAgent>().Warp(hit.position);
                mates[i].GiveOrder(TeammateOrder.HoldAim, mates[i].transform.position, mid);
            }
            yield return 1f;
            Vector3 a = mates[0].transform.position, b = mates[1].transform.position;
            if (!T.Check(squad.Issue(cmd, door, null, mid + outward * 3f), $"{cmd}: ra lệnh được ({squad.LastRejectReason})")) yield break;
            yield return 1f;
            float da = Vector3.Distance(a, mates[0].transform.position), db = Vector3.Distance(b, mates[1].transform.position);
            bool both = da > 0.4f && db > 0.4f;
            T.Check(both == (cmd == SquadCommand.OpenDoor), $"{cmd}: sau 1 s đã đi {da:0.00} m / {db:0.00} m " +
                (cmd == SquadCommand.OpenDoor ? "(cùng đi)" : "(lần lượt)"));
            for (float t = 0f; t < 30f && squad.IsBusy; t += 0.25f) yield return 0.25f;
        }
    }

    [MenuItem("Tools/VR SWAT/Tests/Teammate Handcuff")]
    private static void Run() => T.Run("Teammate.Handcuff");

    private static IEnumerator<float> Test()
    {
        List<Teammate> mates = T.ShowTeammates();
        SquadController squad = Object.FindAnyObjectByType<SquadController>();
        if (!T.Check(mates.Count > 0 && squad != null, "scene có đồng đội + SquadController")) yield break;
        Teammate mate = mates[0];
        foreach (Teammate m in mates) m.gameObject.SetActive(m == mate);
        mate.GetComponent<NPC>().DamageTakenScale = 0f;
        T.MovePlayerAway(mate.transform.position, 30f);

        // ---------- 1. Còng sau lưng ----------
        Animator mateAnimator = mate.GetComponentInChildren<Animator>();
        Transform hips = mateAnimator.GetBoneTransform(HumanBodyBones.Hips);
        Transform back = hips.Find("BackHandcuff");
        if (!T.Check(back != null && back.GetComponentInChildren<Renderer>() != null, "đồng đội có model còng (con của Hips)")) yield break;
        yield return 1f;
        Vector3 local = mate.transform.InverseTransformPoint(back.GetComponentInChildren<Renderer>().bounds.center);
        T.Check(local.z < -0.05f && local.z > -0.4f && Mathf.Abs(local.x) < 0.2f && local.y > 0.5f && local.y < 1.3f,
            $"còng nằm sau thắt lưng (local {local.ToString("F2")})");
        T.Check(back.GetComponentsInChildren<Collider>().Length == 0 && back.GetComponentsInChildren<Rigidbody>().Length == 0,
            "còng sau lưng không có collider / rigidbody");
        Capture("Teammate", back.GetComponentInChildren<Renderer>().bounds.center, -mate.transform.forward, 1.3f);

        // ---------- 2. Còng nghi phạm, 3. còng con tin ----------
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        foreach (NPC n in NPC.Active.Where(n => n.Team == Team.Suspect).ToList()) n.gameObject.SetActive(false);

        foreach (string path in new[] { EnemyPrefab, HostagePrefab })
        {
            bool isEnemy = path == EnemyPrefab;
            string label = isEnemy ? "nghi phạm" : "con tin";
            if (!T.Check(TryFindSpot(mate.transform.position, out Vector3 pos), $"{label}: có chỗ đặt trước mặt đồng đội")) yield break;
            GameObject target = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path), pos, Quaternion.identity);
            if (isEnemy) target.GetComponent<NPC>().DamageTakenScale = 0f; // đồng đội đang cầm súng: không bắn chết trước khi còng
            yield return 1.5f;
            bool surrendered = isEnemy ? target.GetComponent<NPC>().Surrender() : target.GetComponent<Hostage>().Surrender();
            if (isEnemy) surrendered |= target.GetComponent<NPC>().IsSurrendered; // đồng đội hô trước: đã giơ tay
            else surrendered |= target.GetComponent<Hostage>().IsSurrendered;
            T.Check(surrendered, $"{label}: đầu hàng");
            yield return 2.5f;

            Vector3 at = target.transform.position;
            for (float t = 0f; t < 10f && (squad.IsBusy || !squad.CanIssue(SquadCommand.Restrain, null, at, at, out _)); t += 0.25f) yield return 0.25f;
            squad.CanIssue(SquadCommand.Restrain, null, at, at, out string why);
            // Mặt quay về đồng đội: đồng đội phải vòng ra sau lưng mới được còng.
            target.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(mate.transform.position - at, Vector3.up));
            bool issued = squad.Issue(SquadCommand.Restrain, null, null, at, mate, at);
            float yaw0 = target.transform.eulerAngles.y;
            if (!T.Check(issued, $"{label}: ra lệnh còng cho đồng đội ({why}, bận {squad.IsBusy})")) yield break;
            System.Func<bool> restrained = () => isEnemy ? target.GetComponent<NPC>().IsRestrained : target.GetComponent<Hostage>().IsRestrained;
            System.Func<bool> cuffing = () => isEnemy ? target.GetComponent<NPCCuffable>().IsAICuffing : target.GetComponent<HostageCuffable>().IsAICuffing;
            Animator body = target.GetComponentInChildren<Animator>();
            float cuffTime = 0f, mateDot = 1f, gap = 9f;
            Vector3 during = Vector3.zero;
            bool shot = false;
            for (float t = 0f; t < 35f && !restrained(); t += 0.1f)
            {
                yield return 0.1f;
                if (!cuffing()) { cuffTime = 0f; continue; }
                cuffTime += 0.1f;
                if (cuffTime < 1f) continue; // chờ tay đưa ra sau xong
                Vector3 l = body.GetBoneTransform(HumanBodyBones.LeftHand).position, r = body.GetBoneTransform(HumanBodyBones.RightHand).position;
                during = target.transform.InverseTransformPoint((l + r) * 0.5f);
                gap = Vector3.Distance(l, r);
                mateDot = Vector3.Dot(Vector3.ProjectOnPlane(mate.transform.position - target.transform.position, Vector3.up).normalized, target.transform.forward);
                if (!shot) Capture(isEnemy ? "EnemyDuring" : "HostageDuring", (l + r) * 0.5f, -target.transform.forward + target.transform.right, 1.8f);
                shot = true;
            }
            T.Log($"      {label}: đồng đội local {target.transform.InverseTransformPoint(mate.transform.position).ToString("F2")}, người bị còng xoay {Mathf.DeltaAngle(yaw0, target.transform.eulerAngles.y):0}°, " +
                  $"sau lưng trên NavMesh: {NavMesh.SamplePosition(target.transform.position - target.transform.forward * 0.75f, out NavMeshHit bh, 0.5f, NavMesh.AllAreas)} {target.transform.InverseTransformPoint(bh.position).ToString("F2")}");
            T.Check(mateDot < -0.5f, $"{label}: đồng đội đứng sau lưng lúc còng (dot {mateDot:0.00})");
            T.Check(during.z < -0.1f && gap < 0.3f, $"{label}: đang bị còng thì hai tay đã đưa ra sau (điểm giữa local {during.ToString("F2")}, cách {gap:0.00} m)");
            if (!T.Check(restrained(), $"{label}: đồng đội còng xong")) yield break;

            Animator animator = target.GetComponentInChildren<Animator>();
            Transform left = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform right = animator.GetBoneTransform(HumanBodyBones.RightHand);
            for (int i = 0; i < 10; i++)
            {
                AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
                string name = new[] { "Cuffed", "CuffedFlinch", "Comply", "Surrender" }.FirstOrDefault(state.IsName) ?? state.shortNameHash.ToString();
                T.Log($"      {label} +{i}s state={name} trái={target.transform.InverseTransformPoint(left.position).ToString("F2")} " +
                      $"phải={target.transform.InverseTransformPoint(right.position).ToString("F2")} cách {Vector3.Distance(left.position, right.position):0.00}");
                yield return 1f;
            }
            Transform cuffs = null;
            for (float t = 0f; t < 8f && cuffs == null; t += 0.25f)
            {
                yield return 0.25f;
                cuffs = Worn(left);
            }
            if (!T.Check(cuffs != null, $"{label}: model còng gắn vào cổ tay")) { Object.Destroy(target); continue; }
            yield return 1.5f; // còng đi theo cổ tay sau nhịp giật mình
            Bounds bounds = cuffs.GetComponentInChildren<Renderer>().bounds;
            Vector3 wrists = (left.position + right.position) * 0.5f;
            float off = Vector3.Distance(bounds.center, wrists);
            T.Check(off < 0.12f, $"{label}: còng nằm đúng cổ tay (tâm còng cách điểm giữa 2 cổ tay {off:0.00} m, " +
                $"2 cổ tay cách nhau {Vector3.Distance(left.position, right.position):0.00} m)");
            Vector3 behind = target.transform.InverseTransformPoint(wrists);
            T.Check(Vector3.Distance(left.position, right.position) < 0.25f && behind.z < -0.05f,
                $"{label}: hai tay chắp sau lưng lúc gắn còng (dù người chơi không nhìn; điểm giữa local {behind.ToString("F2")})");
            T.Check(cuffs.GetComponentsInChildren<Collider>().All(c => !c.enabled) && cuffs.GetComponentsInChildren<Rigidbody>().All(r => r.isKinematic)
                && cuffs.GetComponentsInChildren<HandcuffTool>().All(h => !h.enabled), $"{label}: còng trên tay không rơi, không cầm lại được");
            Capture(isEnemy ? "Enemy" : "Hostage", wrists, -target.transform.forward, 0.9f);

            for (float t = 0f; t < 25f && squad.IsBusy; t += 0.25f) yield return 0.25f;
            Object.Destroy(target);
            yield return 0.5f;
        }
    }

    private static Transform Worn(Transform wrist) =>
        wrist.Cast<Transform>().FirstOrDefault(c => c.name.StartsWith("Handcuff") && c.GetComponentInChildren<Renderer>() != null);

    private static bool TryFindSpot(Vector3 from, out Vector3 pos)
    {
        foreach (float d in new[] { 2.5f, 2f, 3f, 1.5f })
            for (int a = 0; a < 360; a += 30)
            {
                if (!NavMesh.SamplePosition(from + Quaternion.Euler(0f, a, 0f) * Vector3.forward * d, out NavMeshHit hit, 0.4f, NavMesh.AllAreas)) continue;
                if (NavMesh.Raycast(from, hit.position, out _, NavMesh.AllAreas)) continue;
                pos = hit.position;
                return true;
            }
        pos = from;
        return false;
    }

    /// <summary>Chụp ảnh nhìn vào point từ phía direction (chếch lên) để kiểm tra bằng mắt.</summary>
    private static void Capture(string name, Vector3 point, Vector3 direction, float distance)
    {
        var go = new GameObject("NPCTest_Camera");
        var camera = go.AddComponent<Camera>();
        var texture = new RenderTexture(800, 800, 24);
        go.transform.position = point + (direction.normalized + Vector3.up * 0.45f).normalized * distance;
        go.transform.LookAt(point);
        camera.fieldOfView = 45f;
        camera.nearClipPlane = Mathf.Max(0.05f, distance - 0.5f); // cắt tường / vật chắn giữa camera và điểm chụp
        camera.targetTexture = texture;
        camera.Render();
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = texture;
        var image = new Texture2D(800, 800, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, 800, 800), 0, 0);
        image.Apply();
        RenderTexture.active = previous;
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Application.dataPath), "Library", $"NPCTest_Cuffs_{name}.png"), image.EncodeToPNG());
        camera.targetTexture = null;
        Object.Destroy(go);
        Object.Destroy(texture);
        Object.Destroy(image);
    }
}
