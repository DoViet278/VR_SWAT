using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode: xác Enemy / Hostage vẫn là vật lý sau khi nằm yên (NPCRagdoll ngủ chứ không đóng băng):
/// - collider xác còn bật, Rigidbody không kinematic, xác không bị xóa;
/// - bắn trúng xác (raycast thật + IDamageable như Gun.cs) thì xương trúng đạn bị đẩy, xác không mất máu / không lỗi;
/// - nổ gần (AddExplosionForce như VRGrenade / NPCGrenade) thì xác bị hất đi, rồi nằm yên ngủ lại;
/// - xác bỏ va chạm với collider người chơi.
/// Chạy: Tools/VR SWAT/Tests/Phase 4 - Corpse Physics, hoặc NPCPlayModeTests.Run("Phase4.CorpsePhysics").
/// </summary>
[InitializeOnLoad]
public static class CorpsePhysicsPlayModeTests
{
    static CorpsePhysicsPlayModeTests()
    {
        T.Register("Phase4.CorpsePhysics", CorpsePhysicsTest, 90f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/Phase 4 - Corpse Physics")]
    private static void Run() => T.Run("Phase4.CorpsePhysics");

    private static IEnumerator<float> CorpsePhysicsTest()
    {
        NPC enemy = T.EnsureSuspect();
        Hostage hostage = T.EnsureHostage(enemy != null ? enemy.transform.position : (Vector3?)null, 4f);
        if (!T.Check(enemy != null && hostage != null, "scene có nghi phạm + con tin")) yield break;
        T.MovePlayerAway(enemy.transform.position);

        var victims = new List<(string label, GameObject go)> { ("Enemy", enemy.gameObject), ("Hostage", hostage.gameObject) };
        foreach (var v in victims)
            Damage.Apply(v.go, DamageInfo.Bullet(1000f, v.go.transform.position + v.go.transform.forward * 5f).WithZone(HitZone.Torso));

        yield return 10f; // anim chết + ragdoll đổ + nằm yên
        foreach (var v in victims)
        {
            NPCRagdoll r = v.go != null ? v.go.GetComponent<NPCRagdoll>() : null;
            if (!T.Check(r != null && r.IsSettled, $"{v.label}: xác đã nằm yên ({(r != null ? r.State.ToString() : "-")})")) continue;
            Rigidbody[] bodies = v.go.GetComponentsInChildren<Rigidbody>().Where(b => b.GetComponent<CharacterJoint>() != null || b.transform == Hips(v.go)).ToArray();
            T.Check(bodies.Length >= 10 && bodies.All(b => !b.isKinematic), $"{v.label}: {bodies.Length} xương vẫn dynamic (không kinematic)");
            T.Check(bodies.All(b => b.IsSleeping()), $"{v.label}: các xương đang ngủ (không tốn physics)");
            Collider[] cols = bodies.SelectMany(b => b.GetComponents<Collider>()).ToArray();
            T.Check(cols.Length > 0 && cols.All(c => c.enabled), $"{v.label}: {cols.Length} collider xác còn bật (bắn trúng được)");

            Collider playerCol = Camera.main != null ? Camera.main.transform.root.GetComponentsInChildren<Collider>().FirstOrDefault(c => !c.isTrigger) : null;
            if (playerCol != null)
                T.Check(cols.All(c => Physics.GetIgnoreCollision(c, playerCol)), $"{v.label}: xác không va với người chơi ({playerCol.name})");
            else T.Log($"   (thông tin) {v.label}: không tìm thấy collider người chơi để kiểm tra");
        }

        // ---- Bắn vào xác: raycast thật xuống ngực như Gun.cs, rồi IDamageable.ApplyDamage ----
        var before = new Dictionary<GameObject, (Vector3 chest, Vector3 hips)>();
        foreach (var v in victims)
        {
            NPCRagdoll r = v.go.GetComponent<NPCRagdoll>();
            Transform chest = Bone(v.go, HumanBodyBones.Spine);
            Vector3 origin = chest.position + (Vector3.up + v.go.transform.right).normalized * 2f;
            Vector3 dir = (chest.position - origin).normalized;
            bool hitCorpse = Physics.Raycast(origin, dir, out RaycastHit hit, 4f, ~0, QueryTriggerInteraction.Ignore)
                             && hit.collider.transform.IsChildOf(v.go.transform);
            if (!T.Check(hitCorpse, $"{v.label}: tia đạn trúng collider xác ({(hit.collider != null ? hit.collider.name : "trượt")})")) continue;
            before[v.go] = (chest.position, Hips(v.go).position);
            float hp = v.go.GetComponent<NPCAgentBase>().Health;
            IDamageable dmg = hit.collider.GetComponentInParent<IDamageable>();
            if (!T.Check(dmg != null, $"{v.label}: xác vẫn có IDamageable")) continue;
            dmg.ApplyDamage(50f, hit);
            T.Check(r.CorpseHits == 1, $"{v.label}: xác nhận xung lực đạn (CorpseHits {r.CorpseHits})");
            T.Check(r.State == NPCRagdoll.Phase.Ragdoll, $"{v.label}: bị bắn thì thức dậy ({r.State})");
            T.Check(Mathf.Approximately(v.go.GetComponent<NPCAgentBase>().Health, hp), $"{v.label}: xác không bị trừ máu / chết lại");
        }
        yield return 0.3f;
        foreach (var v in victims)
        {
            if (!before.TryGetValue(v.go, out var b)) continue;
            float moved = Vector3.Distance(Bone(v.go, HumanBodyBones.Spine).position, b.chest);
            T.Check(moved > 0.02f, $"{v.label}: bắn trúng làm thân xác giật {moved:0.000} m (> 0.02)");
        }

        // ---- Nổ cạnh xác: như VRGrenade / NPCGrenade (AddExplosionForce lên Rigidbody không kinematic) ----
        yield return 4f; // nằm yên lại sau phát bắn
        foreach (var v in victims)
            T.Check(v.go.GetComponent<NPCRagdoll>().IsSettled, $"{v.label}: sau khi bị bắn lại nằm yên ({v.go.GetComponent<NPCRagdoll>().State})");

        var hipsBefore = victims.ToDictionary(v => v.go, v => Hips(v.go).position);
        foreach (var v in victims)
        {
            Vector3 center = Hips(v.go).position + v.go.transform.right * 1.5f;
            var pushed = new HashSet<Rigidbody>();
            foreach (Collider c in Physics.OverlapSphere(center, 5f, ~0, QueryTriggerInteraction.Ignore))
            {
                Rigidbody rb = c.attachedRigidbody;
                if (rb == null || rb.isKinematic || !rb.transform.IsChildOf(v.go.transform) || !pushed.Add(rb)) continue;
                rb.AddExplosionForce(400f, center, 5f, 0.5f, ForceMode.Impulse);
            }
            Damage.Apply(v.go, DamageInfo.Explosion(100f, center)); // NPCGrenade còn gọi sát thương lên xác
            T.Check(pushed.Count >= 10, $"{v.label}: vụ nổ trúng {pushed.Count} xương xác");
        }
        yield return 1.5f;
        foreach (var v in victims)
        {
            Vector3 d = Hips(v.go).position - hipsBefore[v.go];
            d.y = 0f;
            float away = Vector3.Dot(d, -v.go.transform.right);
            T.Check(away > 0.3f, $"{v.label}: nổ hất xác ra xa tâm nổ {away:0.00} m (> 0.3)");
        }
        yield return 8f;
        foreach (var v in victims)
        {
            if (!T.Check(v.go != null, $"{v.label}: xác vẫn còn (không bị xóa)")) continue;
            NPCRagdoll r = v.go.GetComponent<NPCRagdoll>();
            T.Check(r.IsSettled, $"{v.label}: sau vụ nổ lại nằm yên ngủ ({r.State})");
            float y = Hips(v.go).position.y - v.go.transform.position.y;
            T.Check(y > -0.3f, $"{v.label}: xác không rơi xuyên sàn (hips {y:0.00} m so với chân lúc chết)");
        }
    }

    private static Transform Bone(GameObject go, HumanBodyBones b) => go.GetComponentInChildren<Animator>().GetBoneTransform(b);
    private static Transform Hips(GameObject go) => Bone(go, HumanBodyBones.Hips);
}
