using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;
using W = WeaponLineOfFirePlayModeTests;

/// <summary>
/// Test Play Mode "NPC.Hitboxes" (NPCHitboxes), gộp một lượt cho Enemy, Teammate, Hostage:
/// - hitbox đi theo xương, phủ gần hết model nhìn thấy;
/// - súng thật của người chơi: bắn cẳng tay đang vươn ra ngoài capsule gốc thì trúng, tính là tay chân; bắn sượt capsule gốc
///   mà không qua người thì không mất máu; bắn ngực vẫn trúng;
/// - đạn NPC trúng cẳng tay đang vươn ra;
/// - hitbox không cản tầm nhìn, không bị script chặn thân người chơi / súng đang cầm coi là vật cản;
/// - chết thì hết hitbox, ragdoll vẫn dựng được.
/// </summary>
[InitializeOnLoad]
public static class HitboxPlayModeTests
{
    private const float Damage = 1f;

    static HitboxPlayModeTests() => T.Register("NPC.Hitboxes", Run, 80f);

    [MenuItem("Tools/VR SWAT/Tests/NPC - Hitboxes")]
    private static void RunMenu() => T.Run("NPC.Hitboxes");

    private static void KeepTime()
    {
        if (!EditorApplication.isPlaying) EditorApplication.update -= KeepTime;
        else if (Time.timeScale == 0f) Time.timeScale = 1f;
    }

    private static Gun s_Gun;
    private static Transform s_Muzzle;
    private static MethodInfo s_Fire;

    private static IEnumerator<float> Run()
    {
        T.ShowTeammates();
        yield return 0.3f;
        Teammate mate = Teammate.Active.FirstOrDefault(t => t != null && !t.IsDead);
        NPC enemy = T.FirstSuspect();
        Hostage hostage = T.FirstHostage();
        if (mate == null || enemy == null || hostage == null) { T.Fail("scene thiếu Teammate / Enemy / Hostage"); yield break; }
        mate.Invulnerable = false;
        // Nghi phạm / con tin chết hết là nhiệm vụ kết thúc, menu đặt timeScale = 0: test đứng mãi.
        EditorApplication.update += KeepTime;
        var all = new NPCAgentBase[] { enemy, mate.GetComponent<NPC>(), hostage };
        foreach (NPCAgentBase a in NPCAgentBase.All.Where(a => a != null && !all.Contains(a)).ToList()) a.gameObject.SetActive(false);
        foreach (SquadController c in Object.FindObjectsByType<SquadController>(FindObjectsSortMode.None)) c.enabled = false;
        T.Check(NPCHitboxes.Layer >= 0 && Enumerable.Range(0, 32).All(i => Physics.GetIgnoreLayerCollision(NPCHitboxes.Layer, i)),
            $"layer {NPCHitboxes.LayerName} = {NPCHitboxes.Layer}, không va chạm với layer nào");
        if (!SpawnGun()) { T.Fail("không dựng được súng người chơi"); yield break; }
        if (!W.FindOpenPair(out Vector3 p, out Vector3 q)) { T.Fail("không có chỗ trống 5 m"); yield break; }
        Vector3 dir = (q - p).normalized, side = Vector3.Cross(Vector3.up, dir);

        foreach (NPCAgentBase npc in all)
        {
            string who = npc is Hostage ? "Hostage" : npc.TryGetComponent(out Teammate _) ? "Teammate" : "Enemy";
            W.Freeze(npc.gameObject);
            foreach (NPCAgentBase o in all) if (o != null && o != npc && !o.IsDead) W.Place(o.gameObject, p + side * 20f, true);
            W.Place(npc.gameObject, p);
            npc.transform.rotation = Quaternion.LookRotation(dir);
            yield return 1.2f; // qua ít nhất một lượt NPCHitboxes canh lại theo xương

            Animator anim = npc.GetComponentInChildren<Animator>();
            NPCHitboxes boxes = npc.GetComponent<NPCHitboxes>();
            if (!T.Check(boxes != null && boxes.Boxes.Count == NPCBullet.BodyParts.Count(b => NPCBullet.TryGetPart(anim, b, out _, out _, out _)) + 1, $"{who}: đủ hitbox ({(boxes != null ? boxes.Boxes.Count : 0)})")) continue;

            // 1. Theo xương + phủ model.
            float drift = Drift(anim, boxes, out string worst);
            Coverage(npc, boxes, out float within2, out float within8);
            T.Check(drift < 0.005f && within8 > 0.95f,
                $"{who}: hitbox bám xương (lệch nhất {drift * 1000f:0.0} mm ở {worst}), phủ model: {within2:P0} đỉnh trong 2 cm, {within8:P0} trong 8 cm");

            // 2. Vươn tay phải sang ngang (sau khi Animator tính pose), bắn vào cẳng tay ngoài capsule gốc.
            anim.enabled = false;
            foreach (var off in npc.GetComponentsInChildren<MonoBehaviour>().Where(m => m is NPCWeaponHolder or NPCWeaponWallAvoid or NPCGrounding or NPCLocomotion or NPCIdleVariety)) off.enabled = false;
            // Trong lúc chờ NPC có thể đã xoay người: tay sẽ khuất sau thân, đạn trúng ngực là đúng. Đặt lại hướng.
            float turned = Vector3.Angle(npc.transform.forward, dir);
            float lateral = Mathf.Abs(Vector3.Dot(npc.transform.right, side)) * 0.55f;
            T.Log($"   (thông tin) {who}: tự xoay {turned:0}° trong lúc chờ, tay vươn ra lệch đường bắn ~{lateral:0.00} m nếu không đặt lại");
            if (npc.TryGetComponent(out NPCStepTurn step)) step.enabled = false;
            npc.transform.rotation = Quaternion.LookRotation(dir);
            Transform upper = anim.GetBoneTransform(HumanBodyBones.RightUpperArm), lower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            upper.rotation = Quaternion.FromToRotation(lower.position - upper.position, npc.transform.right) * upper.rotation;
            lower.rotation = Quaternion.FromToRotation(hand.position - lower.position, npc.transform.right) * lower.rotation;
            yield return 0.1f;
            Vector3 arm = Vector3.Lerp(lower.position, hand.position, 0.6f);
            float outside = Flat(arm - npc.transform.position).magnitude;

            float hp = npc.Health;
            Collider hitBy = FirePlayer(arm, -dir);
            T.Check(outside > 0.4f && NPCHitboxes.IsHitbox(hitBy) && npc.Health < hp && npc.LastDamage.Zone == HitZone.Limb,
                $"{who}: người chơi bắn cẳng tay cách tâm người {outside:0.00} m -> trúng ({(hitBy != null ? hitBy.name : "không trúng gì")}), vùng {npc.LastDamage.Zone}, máu {hp:0.##} -> {npc.Health:0.##}");

            // 3. Sượt capsule gốc: tia thẳng đứng mép capsule, cạnh cổ (trên vai, xa đầu) hoặc giữa hai chân... tìm tia không qua người.
            if (FindGap(npc, dir, out Vector3 gap))
            {
                hp = npc.Health;
                hitBy = FirePlayer(gap, -dir);
                T.Check(hitBy != null && hitBy.transform == npc.transform && Mathf.Approximately(npc.Health, hp),
                    $"{who}: đạn chỉ sượt capsule gốc -> không mất máu (chạm {(hitBy != null ? hitBy.name : "không gì")}, máu {hp:0.##} -> {npc.Health:0.##})");
            }
            else T.Fail($"{who}: không tìm được khe sượt capsule để thử");
            hp = npc.Health;
            Vector3 chest = anim.GetBoneTransform(HumanBodyBones.Chest).position;
            FirePlayer(chest, -dir);
            T.Check(npc.Health < hp, $"{who}: bắn giữa ngực vẫn trúng (máu {hp:0.##} -> {npc.Health:0.##})");

            // 4. Đạn NPC vào cẳng tay.
            hp = npc.Health;
            NPCBullet.Fire(arm + dir * 2.5f, -dir, NPCBullet.DefaultSpeed, NPCBullet.DefaultMass, NPCBullet.DefaultDrag,
                NPCHitboxes.SolidLayers | NPCHitboxes.LayerBit, null, new BulletPayload { Damage = Damage, Accuracy = 1f }, null, 1f, 10f);
            yield return 0.3f;
            T.Check(npc.Health < hp && npc.LastDamage.Zone == HitZone.Limb, $"{who}: đạn NPC bắn cẳng tay -> trúng, vùng {npc.LastDamage.Zone}, máu {hp:0.##} -> {npc.Health:0.##}");

            // 5. Không ảnh hưởng thứ khác: người chơi / súng cầm chỉ bỏ qua vật có Rigidbody động; tia dò không thấy hitbox.
            bool ignored = boxes.Boxes.All(c => c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic && !c.isTrigger);
            bool seen = Physics.Linecast(arm + dir * 0.5f, arm - dir * 0.5f, out RaycastHit block, NPCHitboxes.SolidLayers, QueryTriggerInteraction.Ignore);
            T.Check(ignored && !seen, $"{who}: tay vươn ra không chắn tia dò ({(seen ? block.collider.name : "trống")}), script chặn người chơi bỏ qua hitbox");

            // 6. Chết: hết hitbox, ragdoll dựng được.
            anim.enabled = true;
            npc.ApplyDamage(new DamageInfo { Amount = 10000f, Type = DamageType.Bullet, Zone = HitZone.Torso, ZoneKnown = true });
            for (float t = 0f; t < 8f && !(npc.TryGetComponent(out NPCRagdoll r) && r.IsRagdoll); t += 0.1f) yield return 0.1f;
            bool ragdoll = npc.TryGetComponent(out NPCRagdoll rag) && rag.IsRagdoll;
            int left = npc.GetComponentsInChildren<Collider>(true).Count(NPCHitboxes.IsHitbox);
            T.Check(npc.IsDead && ragdoll && left == 0, $"{who}: chết -> hết hitbox (còn {left}), ragdoll {(ragdoll ? "chạy" : "KHÔNG chạy")}");
            npc.gameObject.SetActive(false);
        }
        Object.Destroy(s_Gun.transform.root.gameObject);
    }

    // ---------- Súng người chơi ----------

    private static bool SpawnGun()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Pistol.prefab");
        if (prefab == null) return false;
        GameObject go = Object.Instantiate(prefab, Vector3.up * 200f, Quaternion.identity);
        foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>()) { rb.isKinematic = true; rb.useGravity = false; }
        foreach (Collider c in go.GetComponentsInChildren<Collider>()) c.enabled = false;
        s_Gun = go.GetComponentInChildren<Gun>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        s_Fire = typeof(Gun).GetMethod("FireRaycast", flags);
        if (s_Gun == null || s_Fire == null) return false;
        s_Muzzle = typeof(Gun).GetField("muzzlePoint", flags)?.GetValue(s_Gun) as Transform;
        if (s_Muzzle == null) s_Muzzle = s_Gun.transform;
        typeof(Gun).GetField("damage", flags)?.SetValue(s_Gun, Damage);
        return true;
    }

    /// <summary>Đặt nòng cách target 2.5 m, chĩa theo dir rồi gọi đúng hàm bắn của Gun. Trả collider đầu tiên trên đường đạn.</summary>
    private static Collider FirePlayer(Vector3 target, Vector3 dir)
    {
        Transform gun = s_Gun.transform;
        gun.rotation = Quaternion.FromToRotation(s_Muzzle.forward, dir) * gun.rotation;
        gun.position += target - dir * 2.5f - s_Muzzle.position;
        Physics.SyncTransforms();
        Physics.Raycast(s_Muzzle.position, s_Muzzle.forward, out RaycastHit hit, 100f, ~0, QueryTriggerInteraction.Ignore);
        s_Fire.Invoke(s_Gun, null);
        return hit.collider;
    }

    // ---------- Đo ----------

    /// <summary>Lệch lớn nhất giữa tâm hitbox và tâm đoạn xương ở tư thế hiện tại (m).</summary>
    private static float Drift(Animator anim, NPCHitboxes boxes, out string worst)
    {
        float max = 0f;
        worst = "";
        int i = 0;
        foreach (var part in NPCBullet.BodyParts)
        {
            if (!NPCBullet.TryGetPart(anim, part, out _, out Vector3 a, out Vector3 b)) continue;
            float d = Vector3.Distance(boxes.Boxes[i++].transform.position, (a + b) * 0.5f);
            if (d <= max) continue;
            max = d;
            worst = part.a.ToString();
        }
        return max;
    }

    /// <summary>Phần đỉnh model nằm trong / cách hitbox không quá 2 cm và 8 cm tính từ bán kính gốc.</summary>
    private static void Coverage(NPCAgentBase npc, NPCHitboxes boxes, out float within2, out float within8)
    {
        int n = 0, ok2 = 0, ok8 = 0;
        var mesh = new Mesh();
        foreach (SkinnedMeshRenderer smr in npc.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            smr.BakeMesh(mesh, true);
            Vector3[] v = mesh.vertices;
            Matrix4x4 m = smr.transform.localToWorldMatrix;
            for (int i = 0; i < v.Length; i += 7)
            {
                Vector3 p = m.MultiplyPoint3x4(v[i]);
                float d = boxes.Boxes.Min(c => Vector3.Distance(c.ClosestPoint(p), p)); // hitbox đã nới 2 cm
                n++;
                if (d < 0.0005f) ok2++;
                if (d < 0.06f) ok8++;
            }
        }
        Object.Destroy(mesh);
        within2 = n > 0 ? (float)ok2 / n : 0f;
        within8 = n > 0 ? (float)ok8 / n : 0f;
    }

    /// <summary>Điểm mà tia theo -dir chạm capsule gốc nhưng cách mọi phần thân hơn 10 cm.</summary>
    private static bool FindGap(NPCAgentBase npc, Vector3 dir, out Vector3 gap)
    {
        Vector3 side = Vector3.Cross(Vector3.up, dir);
        for (float y = 1.72f; y > 0.1f; y -= 0.03f)
        for (float x = -0.27f; x <= 0.27f; x += 0.03f)
        {
            gap = npc.transform.position + Vector3.up * y + side * x;
            if (!Physics.Raycast(gap + dir * 2.5f, -dir, out RaycastHit h, 5f, ~0, QueryTriggerInteraction.Ignore) || h.collider.transform != npc.transform) continue;
            if (!NPCBullet.BodyHit(npc, h.point + dir * 0.05f, -dir, 1.2f, out _, out _, 0.1f)) return true;
        }
        gap = default;
        return false;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
