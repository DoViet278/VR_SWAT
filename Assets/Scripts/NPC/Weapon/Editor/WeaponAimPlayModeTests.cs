using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode Weapon.AimDirection: hướng đạn của Enemy / Teammate phải khớp với nòng súng.
/// Bia (capsule) đặt ở nhiều độ cao / lệch ngang; Enemy giơ súng ngắm rồi bắn thật (sát thương 0). Mỗi phát đo:
/// - góc giữa trục nòng (muzzle.forward) và đường bay thực của viên đạn (đầu nòng -> điểm trúng);
/// - góc giữa trục nòng và hướng tới bia (nòng có chĩa vào bia không).
/// </summary>
[InitializeOnLoad]
public static class WeaponAimPlayModeTests
{
    static WeaponAimPlayModeTests() => T.Register("Weapon.AimDirection", Run, 180f, true);

    [MenuItem("Tools/VR SWAT/Tests/Weapon - Aim Direction")]
    private static void RunMenu() => T.Run("Weapon.AimDirection");

    /// <summary>Chẩn đoán: trục nòng theo mesh súng, hướng muzzle, yaw / pitch so với thân, trạng thái animator.</summary>
    private static void LogDiag(GameObject self, NPCWeaponHolder holder, Animator anim, Vector3 aim)
    {
        Transform muzzle = holder.Weapon.Muzzle;
        Vector3 f = muzzle.forward;
        Vector3 body = self.transform.forward;
        float yaw = Vector3.SignedAngle(Vector3.ProjectOnPlane(body, Vector3.up), Vector3.ProjectOnPlane(f, Vector3.up), Vector3.up);
        float pitch = Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg;
        T.Log($"   [diag] muzzle yaw so với thân {yaw:0.0}°, pitch {pitch:0.0}°, muzzle cách gốc {(muzzle.position - self.transform.position).ToString("F2")}");
        foreach (MeshFilter mf in holder.Weapon.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue;
            Vector3 s = mf.sharedMesh.bounds.size;
            Vector3 axis = s.x >= s.y && s.x >= s.z ? mf.transform.right : s.y >= s.z ? mf.transform.up : mf.transform.forward;
            float ang = Vector3.Angle(axis, f);
            T.Log($"   [diag] mesh {mf.name} size {s.ToString("F2")} trục dài lệch muzzle.forward {Mathf.Min(ang, 180f - ang):0.0}°");
        }
        SkinnedMeshRenderer smr = holder.Weapon.GetComponentInChildren<SkinnedMeshRenderer>();
        if (smr != null) T.Log($"   [diag] skinned {smr.name} bounds {smr.bounds.size.ToString("F2")}");
        Transform rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
        Transform lh = anim.GetBoneTransform(HumanBodyBones.LeftHand);
        if (rh != null && lh != null)
        {
            Vector3 hands = lh.position - rh.position;
            T.Log($"   [diag] tay phải -> tay trái lệch muzzle.forward {Vector3.Angle(hands, f):0.0}°, lệch hướng bia {Vector3.Angle(hands, aim - rh.position):0.0}°");
        }
        for (int l = 0; l < anim.layerCount; l++)
        {
            AnimatorClipInfo[] clips = anim.GetCurrentAnimatorClipInfo(l);
            T.Log($"   [diag] layer {l} {anim.GetLayerName(l)} w {anim.GetLayerWeight(l):0.00}: {string.Join(", ", clips.Select(ci => ci.clip.name + "(" + ci.weight.ToString("0.00") + ")"))}");
        }
    }

    // Ngưỡng: nòng lệch đường đạn / hướng bia không quá bấy nhiêu độ (tính cả độ giật của anim bắn).
    private const float MaxBarrelVsBullet = 3f;
    private const float MaxBarrelVsTarget = 4f;

    private static IEnumerator<float> Run()
    {
        // Bãi thử trống ngoài bản đồ (nhà trong scene quá chật cho bia 12 m): sàn tạm, NPC đứng yên không cần NavMesh.
        Vector3 spot = new Vector3(0f, -200f, 0f);
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "NPCTest_AimFloor";
        floor.transform.position = spot - Vector3.up * 0.5f;
        floor.transform.localScale = new Vector3(60f, 1f, 60f);
        T.MovePlayerAway(spot, 45f);
        // Bia: capsule cao 0.5 m.
        GameObject target = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        target.name = "NPCTest_AimTarget";
        target.transform.localScale = new Vector3(0.4f, 0.25f, 0.4f);
        Collider targetCol = target.GetComponent<Collider>();

        foreach ((string who, string path) in new[] { ("Enemy", T.EnemyPrefabPath), ("Teammate", "Assets/Prefabs/NPC/Teammate.prefab") })
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!T.Check(prefab != null, $"{who}: có prefab")) continue;
            GameObject eGo = Object.Instantiate(prefab, spot, Quaternion.identity);
            eGo.SetActive(false);
            eGo.name = "NPCTest_Aim" + who;
            var agent = eGo.GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (agent != null) agent.enabled = false;
            if (eGo.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent g)) g.enabled = false;
            eGo.SetActive(true);
            if (eGo.TryGetComponent(out NPC enemy) && NPCMorale.Of(enemy) != null) NPCMorale.Of(enemy).enabled = false;
            Animator anim = eGo.GetComponentInChildren<Animator>();
            if (anim != null) anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            NPCWeaponHolder holder = eGo.GetComponentInChildren<NPCWeaponHolder>();
            yield return 1f;
            if (!T.Check(holder != null && holder.HasWeapon && holder.Weapon.Muzzle != null, $"{who}: có súng, có đầu nòng"))
            {
                Object.Destroy(eGo);
                continue;
            }
            Transform muzzle = holder.Weapon.Muzzle;

            var cases = new List<(string name, float dist, float h, float yaw)>
            {
                ("thẳng, ngang ngực, 6 m", 6f, 1.35f, 0f),
                ("thẳng, thấp (ngồi), 6 m", 6f, 0.7f, 0f),
                ("thẳng, cao, 4 m", 4f, 2.2f, 0f),
                ("lệch trái 12°, 6 m", 6f, 1.35f, -12f),
                ("lệch phải 12°, 6 m", 6f, 1.35f, 12f),
                ("gần 2.5 m", 2.5f, 1.2f, 0f),
                ("xa 12 m", 12f, 1.35f, 0f),
            };

            float worstBullet = 0f, worstTarget = 0f;
            int shots = 0, onTarget = 0;
            foreach (var c in cases)
            {
                // NPC quay mặt theo hướng gốc, bia lệch yaw độ (EnemyAttackAction / đồng đội bắn khi lệch <= 15°).
                Vector3 face = eGo.transform.forward;
                face.y = 0f;
                face.Normalize();
                Vector3 dir = Quaternion.Euler(0f, c.yaw, 0f) * face;
                target.transform.position = eGo.transform.position + dir * c.dist + Vector3.up * c.h;
                Physics.SyncTransforms();
                Vector3 aimCenter = target.transform.position;

                for (float t = 0f; t < 1.2f; t += 0.05f)
                {
                    holder.KeepAiming(target);
                    yield return 0.05f;
                }

                if (c.yaw == 0f && c.h > 1.3f && c.dist == 6f) LogDiag(eGo, holder, anim, aimCenter);
                float caseBullet = 0f, caseTarget = 0f;
                int caseOn = 0, caseShots = 0;
                for (int k = 0; k < 3; k++)
                {
                    holder.KeepAiming(target);
                    Vector3 m = muzzle.position, fwd = muzzle.forward;
                    float vsTarget = Vector3.Angle(fwd, aimCenter - m);
                    if (k == 0 && c.dist < 3f) T.Log($"   [diag] {who} gần: AimError sau chỉnh {holder.AimError:0.0}°, đã xoay {holder.AimTotal:0.0}°, weight {holder.AimCorrectionWeight:0.00}, nòng cách bia {(aimCenter - m).magnitude:0.00} m");
                    var payload = new BulletPayload { Damage = 0f, Accuracy = 1f, Shooter = eGo };
                    bool fired = holder.Fire(target, true, payload);
                    yield return 0.1f;
                    if (!fired) continue;
                    Vector3 hit = NPCBullet.LastHitPoint;
                    caseBullet = Mathf.Max(caseBullet, Vector3.Angle(fwd, hit - m));
                    caseTarget = Mathf.Max(caseTarget, vsTarget);
                    caseShots++;
                    if (NPCBullet.LastHitCollider == targetCol) caseOn++;
                    yield return 0.25f;
                }
                shots += caseShots;
                onTarget += caseOn;
                T.Log($"   {who} {c.name}: nòng lệch đường đạn {caseBullet:0.0}°, nòng lệch hướng bia {caseTarget:0.0}°, trúng bia {caseOn}/{caseShots}");
                worstBullet = Mathf.Max(worstBullet, caseBullet);
                worstTarget = Mathf.Max(worstTarget, caseTarget);
            }

            T.Check(shots >= cases.Count * 2, $"{who}: bắn được ({shots} phát)");
            T.Check(worstBullet <= MaxBarrelVsBullet, $"{who}: đạn bay theo nòng súng (lệch tối đa {worstBullet:0.0}° <= {MaxBarrelVsBullet}°)");
            T.Check(worstTarget <= MaxBarrelVsTarget, $"{who}: nòng súng chĩa vào bia lúc bắn (lệch tối đa {worstTarget:0.0}° <= {MaxBarrelVsTarget}°)");
            T.Check(onTarget >= shots * 0.9f, $"{who}: đạn trúng bia ({onTarget}/{shots})");

            // Hạ súng: thân trên trả về đúng anim (không còn bị xoay).
            holder.StopAiming();
            yield return 0.6f;
            T.Check(holder.AimCorrectionWeight == 0f, $"{who}: hạ súng thì thôi xoay thân trên");
            Object.Destroy(eGo);
            yield return 0.2f;
        }
        Object.Destroy(target);
        Object.Destroy(floor);
    }
}
