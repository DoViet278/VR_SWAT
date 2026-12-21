using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode Flash.Stun: flashbang thật (prefab FlashGrenade, VRGrenade.Explode) nổ trong vùng ảnh hưởng của
/// Enemy / Hostage / Teammate thì từng người phải bị choáng thật (NPCStun.IsStunned, graph dừng, đứng yên, không bắn).
/// </summary>
[InitializeOnLoad]
public static class FlashStunPlayModeTests
{
    static FlashStunPlayModeTests()
    {
        T.Register("Flash.Stun", Stun, 240f, false);
    }

    [MenuItem("Tools/VR SWAT/Tests/Flash - Stun NPC")]
    private static void RunMenu() => T.Run("Flash.Stun");

    /// <summary>Điểm nổ cách mắt người đó ~dist m về phía trước (hoặc hướng khác), thấy được tâm nổ, có sàn bên dưới.</summary>
    private static bool TryFlashSpot(NPCAgentBase p, float dist, out Vector3 pos)
    {
        Vector3 eye = NPCConditionUtils.EyeOf(p.gameObject);
        for (int k = 0; k < 12; k++)
        {
            Vector3 dir = Quaternion.Euler(0f, k * 30f * (k % 2 == 0 ? 1f : -1f), 0f) * p.transform.forward;
            pos = eye + dir * dist - Vector3.up * 0.6f;
            if (!NPCConditionUtils.ClearPath(pos, eye, p.transform)) continue;
            if (!Physics.Raycast(pos, Vector3.down, 2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
            return true;
        }
        pos = default;
        return false;
    }

    private static string States(Animator a)
    {
        if (a == null) return "-";
        var parts = new List<string>();
        for (int l = 0; l < a.layerCount; l++)
        {
            var clips = a.GetCurrentAnimatorClipInfo(l);
            parts.Add($"{a.GetLayerName(l)}({a.GetLayerWeight(l):0.0}): {string.Join("+", clips.Select(c => c.clip.name))}");
        }
        return string.Join(" | ", parts);
    }

    private static IEnumerator<float> Stun()
    {
        yield return 1f;
        T.MovePlayerAway(T.DefaultAnchor, 60f);
        var people = new List<(string kind, NPCAgentBase who)>();
        NPC enemy = NPC.Active.FirstOrDefault(n => n != null && !n.IsDead && !n.IsSurrendered && n.Team == Team.Suspect);
        Hostage hostage = Hostage.Active.FirstOrDefault(h => h != null && !h.IsDead && !h.IsSurrendered);
        Teammate mate = Teammate.Active.FirstOrDefault(t => t != null && !t.IsDead);
        if (enemy != null) people.Add(("Enemy", enemy));
        if (hostage != null) people.Add(("Hostage", hostage));
        if (mate != null) people.Add(("Teammate", mate.GetComponent<NPCAgentBase>()));
        T.Check(people.Count == 3, $"scene có Enemy / Hostage / Teammate ({people.Count})");

        foreach ((string kind, NPCAgentBase p) in people)
        {
            if (!T.Check(TryFlashSpot(p, 2.5f, out Vector3 pos), $"{kind}: có chỗ nổ trong tầm nhìn")) continue;
            Animator anim = p.GetComponentInChildren<Animator>();
            NPCWeaponHolder holder = p.GetComponentInChildren<NPCWeaponHolder>();
            var graph = p.GetComponent<Unity.Behavior.BehaviorGraphAgent>();
            Vector3 start = p.transform.position;
            // Test không nhìn được NPC (camera ở chỗ khác): Animator Cull Update Transforms không ghi pose → ép cập nhật xương để đo.
            AnimatorCullingMode cull0 = anim != null ? anim.cullingMode : AnimatorCullingMode.AlwaysAnimate;
            if (anim != null) anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Transform hips = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Hips) : null;
            float hips0 = hips != null ? hips.position.y - start.y : 0f;
            float rise = 0f, hipsRise = 0f;
            var trace = new System.Text.StringBuilder();
            float lastFire = holder != null ? holder.LastFireTime : 0f;
            T.DetonateFlashbang(pos);
            NPCStun stun = p.GetComponent<NPCStun>();
            T.Check(stun != null && stun.IsStunned, $"{kind}: bị choáng ngay khi nổ (cường độ {(stun != null ? stun.Intensity : 0f):0.00}, {(stun != null ? stun.StunRemaining : 0f):0.0} s)");

            NPC npcComp = p.GetComponent<NPC>();
            bool alwaysStunned = true, graphOff = true, aimed = false, fired = false, alwaysCrouched = true;
            float moved = 0f;
            for (float t = 0f; t < 2.5f; t += 0.1f)
            {
                yield return 0.1f;
                if (p == null) break;
                alwaysStunned &= stun != null && stun.IsStunned;
                graphOff &= graph == null || !graph.enabled;
                if (npcComp != null && t > 0.5f) alwaysCrouched &= npcComp.IsCrouching;
                if (holder != null)
                {
                    aimed |= holder.IsAiming;
                    fired |= holder.LastFireTime > lastFire;
                }
                Vector3 d = p.transform.position - start;
                d.y = 0f;
                moved = Mathf.Max(moved, d.magnitude);
                rise = Mathf.Max(rise, p.transform.position.y - start.y);
                if (hips != null) hipsRise = Mathf.Max(hipsRise, hips.position.y - p.transform.position.y - hips0);
                if (hips != null) trace.Append($" {t:0.0}:{p.transform.position.y - start.y:0.00}/{hips.position.y - p.transform.position.y:0.00}");
                if (Mathf.Abs(t - 1f) < 0.05f) T.Log($"   {kind} @1s anim: {States(anim)}");
            }
            if (holder != null && holder.HasWeapon) T.Check(holder.IsReaching, $"{kind}: tay trái đưa lên che mắt");
            T.Check(alwaysStunned, $"{kind}: vẫn choáng suốt 2.5 s");
            T.Check(graphOff, $"{kind}: graph dừng trong lúc choáng");
            T.Check(moved < 0.3f, $"{kind}: đứng yên (dịch {moved:0.00} m)");
            T.Log($"   {kind} độ cao gốc/hông theo thời gian (hông lúc đầu {hips0:0.00}):{trace}");
            T.Check(rise < 0.15f && hipsRise < 0.15f, $"{kind}: thân không bị nhấc lên (gốc +{rise:0.00} m, hông +{hipsRise:0.00} m)");
            if (npcComp != null) T.Check(alwaysCrouched, $"{kind}: ngồi thụp suốt lúc choáng");
            if (npcComp != null && hips != null)
            {
                // Ngồi thụp thật: hông hạ thấp, bàn chân vẫn sát sàn (không lơ lửng vì anim không bake độ cao vào pose).
                float hipsNow = hips.position.y - p.transform.position.y;
                Transform lf = anim.GetBoneTransform(HumanBodyBones.LeftFoot), rf = anim.GetBoneTransform(HumanBodyBones.RightFoot);
                float foot = Mathf.Min(lf.position.y, rf.position.y) - p.transform.position.y;
                T.Check(hipsNow < hips0 - 0.25f, $"{kind}: ngồi thụp hạ thấp hông ({hips0:0.00} -> {hipsNow:0.00} m)");
                T.Check(foot < 0.15f, $"{kind}: bàn chân sát sàn, không lơ lửng (cổ chân cao {foot:0.00} m)");
            }
            if (holder != null) T.Check(!aimed && !fired, $"{kind}: không giơ súng / không bắn (ngắm {aimed}, bắn {fired})");
            if (anim != null) anim.cullingMode = cull0;
        }

        // ---------- Bãi thử ngoài bản đồ: người đứng chắn / tường chắn ----------
        Vector3 o = new Vector3(0f, -200f, 0f);
        var temp = new List<GameObject>();
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.transform.position = o - Vector3.up * 0.5f;
        floor.transform.localScale = new Vector3(40f, 1f, 40f);
        temp.Add(floor);
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(T.EnemyPrefabPath);
        NPC Spawn(Vector3 at, Vector3 face)
        {
            GameObject go = Object.Instantiate(prefab, at, Quaternion.LookRotation(face));
            go.SetActive(false);
            if (go.TryGetComponent(out UnityEngine.AI.NavMeshAgent ag)) ag.enabled = false;
            if (go.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent g)) g.enabled = false;
            go.SetActive(true);
            temp.Add(go);
            return go.GetComponent<NPC>();
        }

        // a. Người đứng chắn giữa: Enemy sau lưng một Enemy khác, flash nổ dưới sàn phía trước cả hai.
        NPC back = Spawn(o, Vector3.forward);
        NPC front = Spawn(o + Vector3.forward * 1.2f, Vector3.forward);
        Vector3 floorFlash = o + Vector3.forward * 3.2f + Vector3.up * 0.04f;
        // Thêm một cái bàn thấp chắn tia ở sát sàn (như bàn trà / sofa).
        GameObject table = GameObject.CreatePrimitive(PrimitiveType.Cube);
        table.transform.position = o + Vector3.forward * 2.6f + Vector3.up * 0.25f;
        table.transform.localScale = new Vector3(1.2f, 0.5f, 0.3f);
        temp.Add(table);
        yield return 0.5f;
        Physics.SyncTransforms();
        bool oldBlocked = !NPCConditionUtils.ClearPath(floorFlash, NPCConditionUtils.EyeOf(back.gameObject), back.transform);
        T.DetonateFlashbang(floorFlash);
        T.Check(NPCStun.IsStunnedObject(front.gameObject), "người đứng trước (flash dưới sàn sau bàn thấp): bị choáng");
        T.Check(NPCStun.IsStunnedObject(back.gameObject), $"người đứng sau lưng người khác: vẫn bị choáng (cách kiểm tra cũ: bị chắn = {oldBlocked})");
        yield return 0.5f;

        // b. Tường thật chắn giữa (xa hơn 1.5 m): không choáng.
        Vector3 o2 = o + Vector3.right * 10f;
        NPC hidden = Spawn(o2, Vector3.forward);
        GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.transform.position = o2 + Vector3.forward * 1.5f + Vector3.up * 1.5f;
        wall.transform.localScale = new Vector3(6f, 3f, 0.2f);
        temp.Add(wall);
        yield return 0.5f;
        Physics.SyncTransforms();
        T.DetonateFlashbang(o2 + Vector3.forward * 3f + Vector3.up * 0.04f);
        T.Check(!NPCStun.IsStunnedObject(hidden.gameObject), "sau tường kín (cách 3 m): không bị choáng");

        yield return 0.3f;
        foreach (GameObject g in temp) if (g != null) Object.Destroy(g);
    }
}
