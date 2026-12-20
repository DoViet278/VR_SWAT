using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;
using K = SurrenderKneelPlayModeTests;

/// <summary>
/// Test Play Mode Hostage.HeldVisual: nghi phạm khống chế con tin, nhìn từ phía người chơi.
/// - Sinh 1 nghi phạm + 1 con tin ở chỗ trống, người chơi đứng trước mặt 4 m: nghi phạm bắt con tin (nhánh Threaten Hostage).
/// - Con tin vào state Held (đứng giơ tay run rẩy), quay mặt về phía người chơi.
/// - Nghi phạm đứng sát sau lưng con tin (con tin chắn giữa), đầu nòng súng kề đầu con tin và chĩa vào đầu.
/// - Hô 2 lần: nghi phạm buông, con tin rời state Held.
/// Ảnh: Library/HostageHeld_&lt;góc&gt;.png (front = góc người chơi, side = nhìn ngang).
/// </summary>
[InitializeOnLoad]
public static class HostageHeldPlayModeTests
{
    private static readonly int HeldState = Animator.StringToHash("Base Layer.Held");

    static HostageHeldPlayModeTests() => T.Register("Hostage.HeldVisual", HeldVisual, 90f, true);

    [MenuItem("Tools/VR SWAT/Tests/Hostage - Held Visual")]
    private static void RunHeld() => T.Run("Hostage.HeldVisual");

    private static IEnumerator<float> HeldVisual()
    {
        K.HideSceneNpcs();
        if (!T.Check(FindSpot(out Vector3 hostagePos, out Vector3 dir), "có chỗ trống (con tin + người chơi trước mặt 4 m)")) yield break;
        Vector3 playerPos = hostagePos + dir * 4f;
        // Đứng cạnh con tin (không sau lưng: thân con tin sẽ che mất người chơi, nghi phạm không thấy ai để bắt con tin).
        Vector3 enemyNear = hostagePos + Vector3.Cross(Vector3.up, dir) * 1.5f;
        Hostage hostage = K.Spawn(T.HostagePrefabPath, hostagePos)?.GetComponent<Hostage>();
        NPC enemy = K.Spawn(T.EnemyPrefabPath, NavMesh.SamplePosition(enemyNear, out NavMeshHit eh, 1f, NavMesh.AllAreas) ? eh.position : hostagePos + Vector3.right)?.GetComponent<NPC>();
        if (!T.Check(enemy != null && hostage != null, "sinh nghi phạm + con tin")) yield break;
        enemy.SetMaxHealth(100000f);
        EnemyTactics tactics = enemy.GetComponent<EnemyTactics>();
        if (!T.Check(tactics != null, "Enemy có EnemyTactics")) yield break;
        tactics.CanTakeHostage = true;
        Animator ha = hostage.GetComponentInChildren<Animator>();
        Animator ea = enemy.GetComponentInChildren<Animator>();
        ha.cullingMode = ea.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        enemy.transform.rotation = Quaternion.LookRotation(K.Flat3(playerPos - enemy.transform.position));
        hostage.transform.rotation = Quaternion.LookRotation(dir);
        K.PlacePlayer(playerPos);
        GameObject player = GameObject.FindWithTag(NPCTags.Player);
        yield return 0.5f;
        if (player != null)
        {
            enemy.SetTarget(player);
            enemy.NotifyThreat(player);
        }
        for (float t = 0f; t < 5f && !hostage.IsHeld; t += 0.25f) yield return 0.25f;
        if (!hostage.IsHeld)
            T.Log($"   chẩn đoán: player={(player != null ? player.name : "null")} alerted={enemy.IsAlerted} sees={enemy.CanSeeTarget} " +
                  $"morale={NPCMorale.StateOf(enemy)} grabbable={(tactics.FindHostageToGrab() != null)} canGrabAgain={tactics.CanGrabAgain} " +
                  $"dist={Vector3.Distance(enemy.transform.position, hostage.transform.position):0.00}");
        if (!T.Check(hostage.IsHeld && hostage.HeldBy == enemy, "nghi phạm khống chế con tin")) yield break;
        NPCWeaponHolder eh0 = enemy.GetComponentInChildren<NPCWeaponHolder>();
        NavMeshAgent ag0 = enemy.GetComponent<NavMeshAgent>();
        float settle = 0f;
        for (float t = 0f; t < 8f; t += 0.25f)
        {
            yield return 0.25f;
            bool still = ag0 == null || ag0.velocity.magnitude < 0.05f;
            bool aimed = eh0 != null && eh0.IsAiming && eh0.AimError < 5f;
            settle = still && aimed ? settle + 0.25f : 0f;
            if (t >= 2.5f && settle >= 1f) break;
        }
        T.Log($"   nghi phạm đứng yên ngắm ổn định: {(settle >= 1f ? "có" : "KHÔNG")}");

        // Con tin
        T.Check(ha.GetCurrentAnimatorStateInfo(0).fullPathHash == HeldState, $"Hostage ở state Held (đang: {K.StateName(ha)})");
        Transform hHead = ha.GetBoneTransform(HumanBodyBones.Head);
        Transform hL = ha.GetBoneTransform(HumanBodyBones.LeftHand), hR = ha.GetBoneTransform(HumanBodyBones.RightHand);
        Transform hChest = ha.GetBoneTransform(HumanBodyBones.Chest) ?? ha.GetBoneTransform(HumanBodyBones.Spine);
        float handsUp = Mathf.Min(hL.position.y, hR.position.y) - hChest.position.y;
        T.Check(handsUp > 0.1f, $"Hostage giơ hai tay cao hơn ngực ({handsUp:0.00} m)");
        Vector3 toPlayer = K.Flat3(playerPos - hostage.transform.position).normalized;
        float face = Vector3.Angle(K.Flat3(hostage.transform.forward), toPlayer);
        T.Check(face < 40f, $"Hostage quay mặt về người chơi (lệch {face:0}°)");

        // Nghi phạm
        Vector3 toEnemy = K.Flat3(enemy.transform.position - hostage.transform.position);
        float gap = toEnemy.magnitude;
        T.Check(Vector3.Dot(toEnemy.normalized, toPlayer) < -0.7f, "Enemy đứng sau lưng con tin (con tin chắn giữa)");
        T.Check(gap < 1.2f, $"Enemy đứng sát sau con tin ({gap:0.00} m)");
        NPCWeaponHolder holder = enemy.GetComponentInChildren<NPCWeaponHolder>();
        if (T.Check(holder != null && holder.Weapon != null && holder.Weapon.Muzzle != null, "Enemy cầm súng có đầu nòng"))
        {
            Transform m = holder.Weapon.Muzzle;
            float muzzle = Vector3.Distance(m.position, hHead.position);
            float aimErr = Vector3.Angle(m.forward, hHead.position - m.position);
            T.Check(holder.IsAiming, "Enemy đang giơ súng ngắm");
            NavMeshAgent eag = enemy.GetComponent<NavMeshAgent>();
            float faceHostage = Vector3.Angle(K.Flat3(enemy.transform.forward), K.Flat3(hHead.position - enemy.transform.position));
            T.Log($"   chẩn đoán: Enemy quay lệch {faceHostage:0}° so với hướng tới con tin, aimW={holder.AimCorrectionWeight:0.00} " +
                  $"aimErr(holder)={holder.AimError:0.0}° aimTotal={holder.AimTotal:0}°, vel={(eag != null ? eag.velocity.magnitude : -1f):0.00}, " +
                  $"muzzle y={m.position.y - enemy.transform.position.y:0.00} head y={hHead.position.y - enemy.transform.position.y:0.00}, " +
                  $"barrel={m.forward}");
            T.Check(muzzle < 0.3f, $"đầu nòng kề đầu con tin ({muzzle:0.00} m)");
            T.Check(aimErr < 20f, $"nòng chĩa vào đầu con tin (lệch {aimErr:0}°)");
            T.Check(Vector3.Dot(m.forward, hHead.position - m.position) > 0f, "đầu nòng chưa chọc qua đầu con tin");
        }

        Shot(hostage.transform.position, playerPos + Vector3.up * 1.55f, "front");
        Vector3 side = Vector3.Cross(Vector3.up, toPlayer);
        Shot(hostage.transform.position - toPlayer * 0.3f, hostage.transform.position + side * 3f + Vector3.up * 1.4f, "side");
        Shot(hostage.transform.position - toPlayer * 0.3f, hostage.transform.position - toPlayer * 2.5f + side * 1.5f + Vector3.up * 1.9f, "back");
        T.Log("   ảnh: Library/HostageHeld_front.png, _side.png, _back.png");

        // Hô 2 lần -> buông
        Vector3 from = playerPos + Vector3.up * 1.6f;
        for (int i = 0; i < 2 && hostage.IsHeld; i++)
        {
            Compliance.Order(from, 15f, 15f, issuer: player);
            yield return 0.6f;
        }
        for (float t = 0f; t < 2f && hostage.IsHeld; t += 0.25f) yield return 0.25f;
        T.Check(!hostage.IsHeld, "hô 2 lần thì nghi phạm buông con tin");
        yield return 1f;
        T.Check(ha.GetCurrentAnimatorStateInfo(0).fullPathHash != HeldState, $"Hostage rời state Held (đang: {K.StateName(ha)})");
    }

    /// <summary>Chỗ trống: con tin, sau lưng 1.5 m, trước mặt 4 m đều đi được, không bị chắn.</summary>
    private static bool FindSpot(out Vector3 point, out Vector3 dir)
    {
        point = default;
        dir = Vector3.forward;
        for (int i = 0; i < 6; i++)
        {
            if (!K.FindKneelSpot(null, out Vector3 p, out _)) continue;
            for (int k = 0; k < 8; k++)
            {
                Vector3 d = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
                if (NavMesh.Raycast(p, p + d * 4.2f, out _, NavMesh.AllAreas)) continue;
                if (NavMesh.Raycast(p, p - d * 1.5f, out _, NavMesh.AllAreas)) continue;
                point = p;
                dir = d;
                return true;
            }
        }
        return false;
    }

    private static void Shot(Vector3 feet, Vector3 camPos, string tag)
    {
        var go = new GameObject("HostageHeld Snapshot Camera");
        Camera cam = go.AddComponent<Camera>();
        cam.fieldOfView = 50f;
        cam.nearClipPlane = 0.05f;
        var rt = new RenderTexture(560, 560, 24);
        cam.targetTexture = rt;
        cam.transform.position = camPos;
        cam.transform.LookAt(feet + Vector3.up * 1.15f);
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        string path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath) ?? "", "Library", $"HostageHeld_{tag}.png");
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.Destroy(tex);
        cam.targetTexture = null;
        Object.Destroy(rt);
        Object.Destroy(go);
    }
}
