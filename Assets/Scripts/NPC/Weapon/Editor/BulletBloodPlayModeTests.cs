using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode:
/// Bullet.Blood: đạn thật của súng NPC (NPCBullet) và hiệu ứng máu (NPCBlood):
///  1. Bắn vào tường: đạn bay (có viên đang bay), trúng đúng tường, để lại lỗ đạn.
///  2. Vật cản (hộp có Rigidbody) giữa người bắn và mục tiêu: đạn bị chặn, mục tiêu không mất máu, hộp bị đẩy.
///  3. Bắn trúng NPC: mất máu theo viên đạn, có vết thương nhỏ giọt máu (NPCBleeding + BloodDrip).
///  4. NPC chết: vũng máu xuất hiện dưới vết thương rồi loang rộng dần.
/// </summary>
[InitializeOnLoad]
public static class BulletBloodPlayModeTests
{
    private const string EnemyPrefab = "Assets/Prefabs/NPC/Enemy.prefab";

    static BulletBloodPlayModeTests()
    {
        T.Register("Bullet.Blood", BulletBlood, 120f, true);
    }

    [MenuItem("Tools/VR SWAT/Tests/Bullet - Physics and Blood")]
    private static void Run() => T.Run("Bullet.Blood");

    private static IEnumerator<float> BulletBlood()
    {
        T.Check(NPCBulletFX.Instance != null && NPCBulletFX.Instance.BloodPoolMaterial != null, "có Resources/NPCBulletFX (material máu)");
        List<Teammate> mates = T.ShowTeammates();
        Vector3 anchor = mates.Count > 0 ? mates[0].transform.position : Camera.main.transform.position;
        foreach (Teammate m in mates) m.gameObject.SetActive(false);
        T.MovePlayerAway(anchor, 40f);

        // Chỗ đứng: hai Enemy cách nhau ~5 m, thấy nhau ở tầm ngực.
        if (!T.Check(FindPair(anchor, out Vector3 pa, out Vector3 pb), "tìm được 2 chỗ đứng thấy nhau")) yield break;
        NPC shooter = Spawn(pa);
        NPC target = Spawn(pb);
        if (!T.Check(shooter != null && target != null, "sinh 2 Enemy")) yield break;
        yield return 1.5f;
        foreach (NPC n in new[] { shooter, target })
        {
            if (n.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent g)) g.enabled = false;
            if (NPCMorale.Of(n) != null) NPCMorale.Of(n).enabled = false;
            if (n.TryGetComponent(out NavMeshAgent a) && a.enabled) a.isStopped = true;
        }
        target.SetMaxHealth(1000f);
        Face(shooter.gameObject, target.transform.position);
        Face(target.gameObject, shooter.transform.position);
        yield return 0.5f;
        NPCWeaponHolder holder = shooter.GetComponentInChildren<NPCWeaponHolder>();
        if (!T.Check(holder != null && holder.HasWeapon, "Enemy bắn có súng")) yield break;
        Vector3 chest = shooter.transform.position + Vector3.up * 1.4f;

        // 1. Tường.
        if (FindWall(chest, shooter.transform, out RaycastHit wall))
        {
            int before = CountImpacts(wall.point);
            NPCBullet.Fire(chest, (wall.point - chest).normalized, NPCBullet.DefaultSpeed, NPCBullet.DefaultMass, NPCBullet.DefaultDrag,
                Physics.DefaultRaycastLayers, shooter.transform, new BulletPayload { Shooter = shooter.gameObject });
            T.Check(NPCBullet.ActiveCount > 0, "tường: viên đạn đang bay (không phải raycast tức thời)");
            yield return 0.15f;
            T.Check(NPCBullet.LastHitCollider == wall.collider, $"tường: đạn trúng {Name(NPCBullet.LastHitCollider)} (mong đợi {wall.collider.name}), cách {wall.distance:0.0} m");
            T.Check(Object.FindAnyObjectByType<BulletDecalManager>() != null || CountImpacts(wall.point) > before, "tường: có lỗ đạn tại chỗ trúng");
        }
        else T.Log("   (bỏ qua test tường: không thấy tường trong 20 m)");
        Vector3 bd = NPCBullet.BallisticDirection(Vector3.zero, new Vector3(0f, 0f, 300f), NPCBullet.DefaultSpeed);
        T.Check(bd.y > 0f, $"đạn đạo: bắn xa 300 m thì ngắm cao lên bù trọng lực ({Mathf.Asin(bd.y) * Mathf.Rad2Deg * 60f:0.0} phút góc)");

        // 2. Vật cản có Rigidbody giữa 2 người.
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = "NPCTest_Cover";
        box.transform.position = Vector3.Lerp(shooter.transform.position, target.transform.position, 0.5f) + Vector3.up * 1.2f;
        box.transform.rotation = Quaternion.LookRotation(target.transform.position - shooter.transform.position);
        box.transform.localScale = new Vector3(1.6f, 1.4f, 0.2f);
        Rigidbody boxBody = box.AddComponent<Rigidbody>();
        boxBody.useGravity = false;
        boxBody.mass = 0.5f;
        // Giơ súng ngắm vào mục tiêu trước (như EnemyAttackAction): đạn bay theo nòng.
        for (float t = 0f; t < 0.8f; t += 0.05f)
        {
            holder.KeepAiming(target.gameObject);
            yield return 0.05f;
        }
        T.Log($"   (thông tin) đường bắn: {holder.LineOfFireBlock} {holder.LineOfFireBlocker}");
        float hp0 = target.Health;
        bool fired = holder.Fire(target.gameObject, true, new BulletPayload { Damage = 10f, Accuracy = 1f, Shooter = shooter.gameObject });
        yield return 0.2f;
        T.Check(fired, "vật cản: bắn được");
        T.Check(Mathf.Approximately(target.Health, hp0), $"vật cản: mục tiêu sau hộp không mất máu ({hp0:0} -> {target.Health:0})");
        T.Check(NPCBullet.LastHitCollider == box.GetComponent<Collider>(), $"vật cản: đạn trúng hộp ({Name(NPCBullet.LastHitCollider)})");
        T.Check(boxBody.linearVelocity.magnitude > 0.5f, $"vật cản: hộp bị đạn đẩy (v = {boxBody.linearVelocity.magnitude:0.00} m/s)");
        Object.Destroy(box);
        yield return 0.3f;

        // 3. Trúng người.
        int personHits = 0;
        int splats0 = NPCBlood.SplatCount;
        for (int i = 0; i < 3; i++)
        {
            Face(shooter.gameObject, target.transform.position);
            // Bóp cò theo đúng điều kiện của AI. Không camera nào thấy (người chơi đã dời đi) thì nòng vẫn phải chĩa đúng.
            for (float t = 0f; t < 1.5f && !holder.IsAimSettledOn(target.gameObject); t += 0.05f)
            {
                holder.KeepAiming(target.gameObject);
                yield return 0.05f;
            }
            T.Log($"   (thông tin) phát {i + 1}: camera thấy = {shooter.GetComponentsInChildren<SkinnedMeshRenderer>().Any(r => r.isVisible)}, nòng lệch {holder.AimError:0.0}°");
            holder.Fire(target.gameObject, true, new BulletPayload
            {
                Damage = 10f, Accuracy = 1f, Shooter = shooter.gameObject, OnHitPerson = _ => personHits++,
            });
            yield return 0.4f;
        }
        NPCBleeding bleed = target.GetComponent<NPCBleeding>();
        T.Check(target.Health < hp0, $"trúng người: mất máu do viên đạn ({hp0:0} -> {target.Health:0}), {personHits}/3 viên trúng");
        T.Check(bleed != null && bleed.WoundCount > 0, $"trúng người: có vết thương ({(bleed != null ? bleed.WoundCount : 0)})");
        int drips = target.GetComponentsInChildren<ParticleSystem>().Count(p => p.name == "BloodDrip" && p.isPlaying);
        T.Check(drips > 0, $"trúng người: vết thương đang nhỏ giọt máu ({drips} chỗ)");
        yield return 2.5f;
        T.Log($"   (thông tin) vết máu trên tường / sàn: {splats0} -> {NPCBlood.SplatCount}");
        T.Check(NPCBlood.SplatCount > splats0, "trúng người: máu văng / nhỏ xuống để lại vết trên sàn / tường");

        // 4. Chết: vũng máu dưới vết thương, loang dần.
        Face(shooter.gameObject, target.transform.position);
        holder.Fire(target.gameObject, true, new BulletPayload { Damage = 100000f, Accuracy = 1f, Shooter = shooter.gameObject });
        for (float t = 0f; t < 1f && !target.IsDead; t += 0.1f) yield return 0.1f;
        if (!target.IsDead) target.ApplyDamage(DamageInfo.Bullet(100000f, shooter.transform.position, shooter.gameObject).WithZone(HitZone.Head));
        T.Check(target.IsDead, "chết: mục tiêu chết");
        NPCBloodPool pool = null;
        for (float t = 0f; t < 12f && pool == null; t += 0.25f)
        {
            pool = Object.FindObjectsByType<NPCBloodPool>(FindObjectsSortMode.None)
                .Where(p => Vector3.Distance(Flat(p.transform.position), Flat(target.transform.position)) < 2.5f)
                .OrderByDescending(p => p.TargetSize).FirstOrDefault(); // vũng chính (to nhất, loang ngay)
            yield return 0.25f;
        }
        if (!T.Check(pool != null, "chết: có vũng máu dưới xác")) yield break;
        float s0 = pool.CurrentSize;
        float floorY = pool.transform.position.y;
        yield return 5f;
        float s1 = pool.CurrentSize;
        T.Check(s1 > s0 + 0.05f, $"chết: vũng máu loang rộng dần ({s0:0.00} -> {s1:0.00} m, đích {pool.TargetSize:0.00} m)");
        T.Check(Mathf.Abs(floorY - target.transform.position.y) < 0.4f, $"chết: vũng máu nằm trên sàn (y {floorY:0.00}, xác y {target.transform.position.y:0.00})");
        T.Log($"   (thông tin) số vũng máu: {target.GetComponent<NPCBleeding>().PoolCount}");

        // Ảnh chụp kiểm tra bằng mắt: nhìn chéo xuống xác (vũng máu, vết máu trên sàn / tường).
        yield return 8f;
        Vector3 look = pool.transform.position;
        Vector3 eye = look + (shooter.transform.position - look).normalized * 1.6f + Vector3.up * 1.7f;
        Capture(eye, look, "Library/BulletBlood_pool.png");
        T.Log($"   (thông tin) ảnh: Library/BulletBlood_pool.png, vũng chính {pool.CurrentSize:0.00} m");

        Object.Destroy(shooter.gameObject);
        Object.Destroy(target.gameObject);
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    private static void Capture(Vector3 eye, Vector3 look, string path)
    {
        var go = new GameObject("NPCTest_Cam");
        Camera cam = go.AddComponent<Camera>();
        cam.fieldOfView = 60f;
        cam.nearClipPlane = 0.05f;
        cam.stereoTargetEye = StereoTargetEyeMask.None;
        go.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye));
        var rt = new RenderTexture(960, 640, 24);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        cam.targetTexture = null;
        Object.Destroy(tex);
        Object.Destroy(rt);
        Object.Destroy(go);
    }

    private static string Name(Collider c) => c != null ? c.name : "null";

    private static int CountImpacts(Vector3 near) =>
        Object.FindObjectsByType<Transform>(FindObjectsSortMode.None)
            .Count(t => t.name.StartsWith("HitEffect") && Vector3.Distance(t.position, near) < 0.2f);

    private static bool FindWall(Vector3 from, Transform ignore, out RaycastHit wall)
    {
        wall = default;
        float best = float.MaxValue;
        for (int i = 0; i < 16; i++)
        {
            Vector3 d = Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward;
            if (NPCBlood.RaycastWorld(from, d, 20f, ignore, out RaycastHit h) && h.distance > 1.5f && h.distance < best
                && h.rigidbody == null && Mathf.Abs(h.normal.y) < 0.3f)
            {
                best = h.distance;
                wall = h;
            }
        }
        return best < float.MaxValue;
    }

    private static bool FindPair(Vector3 anchor, out Vector3 a, out Vector3 b)
    {
        a = b = default;
        for (int r = 0; r < 6; r++)
        {
            if (!NavMesh.SamplePosition(anchor + Random.insideUnitSphere * r * 2f, out NavMeshHit ha, 4f, NavMesh.AllAreas)) continue;
            for (int i = 0; i < 12; i++)
            {
                Vector3 d = Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward;
                if (!NavMesh.SamplePosition(ha.position + d * 5f, out NavMeshHit hb, 0.6f, NavMesh.AllAreas)) continue;
                if (Mathf.Abs(hb.position.y - ha.position.y) > 0.3f || Vector3.Distance(ha.position, hb.position) < 4f) continue;
                Vector3 ca = ha.position + Vector3.up * 1.3f, cb = hb.position + Vector3.up * 1.3f;
                if (Physics.Linecast(ca, cb, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                // Đường bắn từ ngực / nòng (lệch khỏi trục giữa vài chục cm) cũng phải trống: NPC không chĩa súng xuyên vật chắn.
                Vector3 side = Vector3.Cross(Vector3.up, (cb - ca).normalized) * 0.25f;
                if (Physics.SphereCast(ca - (cb - ca).normalized * 0.1f, 0.25f, (cb - ca).normalized, out _, Vector3.Distance(ca, cb) - 0.4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    || Physics.Linecast(ca + side, cb + side, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    || Physics.Linecast(ca - side, cb - side, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                // Phía sau mục tiêu có tường trong 2.5 m thì càng tốt (thấy máu bắn lên tường), không bắt buộc.
                a = ha.position;
                b = hb.position;
                return true;
            }
        }
        return false;
    }

    private static NPC Spawn(Vector3 pos)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefab);
        if (prefab == null) return null;
        GameObject go = Object.Instantiate(prefab, pos, Quaternion.identity);
        go.name = "NPCTest_" + prefab.name;
        return go.GetComponent<NPC>();
    }

    private static void Face(GameObject go, Vector3 point)
    {
        Vector3 d = point - go.transform.position;
        d.y = 0f;
        if (d.sqrMagnitude > 0.0001f) go.transform.rotation = Quaternion.LookRotation(d);
    }
}
