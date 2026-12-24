using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Behavior;
using UnityEditor;
using UnityEngine;
using T = NPCPlayModeTests;

/// <summary>
/// NPC.Gear: tay trái đỡ súng (lòng bàn tay ngửa lên, ngón ôm ốp súng) và đồ đeo áp sát thân của Teammate / Enemy;
/// Teammate dùng model flashbang (trên hông, trong tay), còng và súng sau lưng sát người lúc còng tay.
/// Ảnh chụp ở Library/NPCTest_Gear_*.png.
/// </summary>
public static class NPCGearPlayModeTests
{
    private const string TeammatePath = "Assets/Prefabs/NPC/Teammate.prefab";
    private const float MaxGap = 0.012f;

    [InitializeOnLoadMethod]
    private static void Init() => T.Register("NPC.Gear", Test, 90f);

    [MenuItem("Tools/VR SWAT/Tests/NPC Gear")]
    private static void Run() => T.Run("NPC.Gear");

    private static IEnumerator<float> Test()
    {
        var anchors = new List<Vector3> { T.DefaultAnchor };
        anchors.AddRange(NPC.Active.Select(n => n.transform.position));
        anchors.AddRange(Hostage.Active.Select(h => h.transform.position));
        foreach (NPC n in NPC.Active.ToList()) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        T.MovePlayerAway(anchors[0], 40f);
        GameObject mate = null, enemy = null;
        foreach (Vector3 at in anchors) // chỗ trống được chọn ngẫu nhiên: chỗ này không có thì thử quanh chỗ khác
        {
            if (mate == null) mate = T.SpawnTemp(TeammatePath, at);
            if (mate != null && enemy == null) enemy = T.SpawnTemp(T.EnemyPrefabPath, at);
        }
        if (!T.Check(mate != null && enemy != null, "sinh được Teammate và Enemy")) yield break;
        foreach (GameObject go in new[] { mate, enemy })
        {
            go.GetComponent<BehaviorGraphAgent>().enabled = false; // đứng yên để đo
            go.GetComponentInChildren<Animator>().cullingMode = AnimatorCullingMode.AlwaysAnimate;
            go.transform.rotation = Quaternion.LookRotation(OpenDirection(go.transform.position, out _, out _));
        }
        yield return 1.5f;

        // ---------- 1. Tay trái + đồ trên hông, súng hạ rồi giơ ngắm ----------
        foreach (bool aim in new[] { false, true })
        {
            for (float t = 0f; t < 1.5f; t += 0.1f)
            {
                if (aim)
                    foreach (GameObject go in new[] { mate, enemy }) go.GetComponentInChildren<NPCWeaponHolder>().KeepAiming();
                yield return 0.1f;
            }
            foreach (GameObject go in new[] { mate, enemy }) CheckLeftHand(go, aim);
        }

        // Ngắm sát tường: súng hạ / kéo lại (NPCWeaponWallAvoid), tay trái vẫn phải bám được súng.
        Quaternion open = mate.transform.rotation;
        Vector3 spot = mate.transform.position;
        OpenDirection(spot, out Vector3 toWall, out float wallDistance);
        mate.transform.rotation = Quaternion.LookRotation(toWall);
        mate.GetComponent<UnityEngine.AI.NavMeshAgent>().Warp(spot + toWall * Mathf.Max(0f, wallDistance - 0.5f));
        for (float t = 0f; t < 1.5f; t += 0.1f) { mate.GetComponentInChildren<NPCWeaponHolder>().KeepAiming(); yield return 0.1f; }
        NPCWeapon mateGun = mate.GetComponentInChildren<NPCWeapon>();
        // Được trượt lùi dọc ốp súng, nên đo tới đoạn cầm được chứ không tới đúng điểm LeftHandGrip.
        Vector3 off = Bone(mate, HumanBodyBones.LeftHand).position - mateGun.LeftHandGrip.position, gunBack = -mateGun.transform.forward;
        float slide = Mathf.Clamp(Vector3.Dot(off, gunBack), 0f, NPCWeaponHolder.MaxGripSlide), wallGap = (off - gunBack * slide).magnitude;
        T.Check(wallGap < 0.02f, $"Teammate ngắm sát tường: tay trái vẫn tới súng (hở {wallGap * 1000f:0} mm, trượt lùi {slide * 1000f:0} mm, đang tránh tường {mate.GetComponentInChildren<NPCWeaponWallAvoid>().Lowering})");
        Capture("Teammate_Wall", mateGun.transform.position, -mate.transform.right + mate.transform.forward * 0.2f, 1.2f);
        mate.GetComponent<UnityEngine.AI.NavMeshAgent>().Warp(spot);
        mate.transform.rotation = open;
        yield return 1.2f;

        foreach (GameObject go in new[] { mate, enemy })
        {
            Transform hips = Bone(go, HumanBodyBones.Hips);
            CheckTouching(go, hips.Find("HipMagazine"), "băng đạn");
            CheckTouching(go, hips.Find("HipGrenade"), go == mate ? "flashbang" : "bom");
            string name = go == mate ? "Teammate" : "Enemy";
            Capture(name + "_HipLeft", hips.position, -hips.right + hips.forward * 0.3f, 0.9f);
            Capture(name + "_HipRight", hips.position, hips.right + hips.forward * 0.3f, 0.9f);
        }

        Transform mateHips = Bone(mate, HumanBodyBones.Hips);
        var flashMeshes = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/FlashGrenade.prefab").GetComponentsInChildren<MeshFilter>().Select(m => m.sharedMesh).ToList();
        MeshFilter[] onHip = mateHips.Find("HipGrenade").GetComponentsInChildren<MeshFilter>();
        T.Check(onHip.Length == flashMeshes.Count && onHip.All(m => flashMeshes.Contains(m.sharedMesh)), "Teammate: model trên hông là flashbang");
        NPCGrenadeThrower thrower = mate.GetComponentInChildren<NPCGrenadeThrower>();
        T.Check(!thrower.HasGrenade && thrower.CanThrowFlashbang, "Teammate: không có bom nổ, có flashbang");
        CheckTouching(mate, mateHips.Find("BackHandcuff"), "còng");
        Capture("Teammate_Back", mateHips.position + Vector3.up * 0.2f, -mateHips.forward, 1.3f);

        // ---------- 2. Còng tay: súng đeo lưng, còng duỗi phẳng ----------
        NPCWeaponHolder holder = mate.GetComponentInChildren<NPCWeaponHolder>();
        Transform weapon = holder.Weapon.transform, inHand = weapon.parent;
        enemy.GetComponent<NPC>().Surrender();
        yield return 3f;
        enemy.transform.SetPositionAndRotation(mate.transform.position + mate.transform.forward * 0.75f, mate.transform.rotation);
        mate.GetComponent<NPC>().CrouchInPlace();
        yield return 0.8f;
        TeammateCuffingMotion motion = TeammateCuffingMotion.Of(holder);
        Transform cuffs = mateHips.Find("BackHandcuff");
        Vector3 cuffHome = cuffs.localPosition;
        List<Vector3> folded = Parts(cuffs);
        motion.Begin(enemy.GetComponent<NPCCuffable>());
        yield return 0.9f;
        T.Check(holder.IsStowed && weapon.parent == Bone(mate, HumanBodyBones.Chest), "còng tay: súng đeo sau lưng");
        CheckTouching(mate, weapon, "súng sau lưng");
        Transform chest = Bone(mate, HumanBodyBones.Chest);
        Capture("Teammate_BackRifle", chest.position, -mate.transform.forward, 1.6f);
        Capture("Teammate_BackRifleSide", chest.position, -mate.transform.right - mate.transform.forward * 0.3f, 1.6f);
        yield return 1.4f;
        T.Check(motion.HoldingCuffs && Parts(cuffs).All(p => p.magnitude < 1f), "còng tay: hai vòng còng duỗi phẳng khi tới cổ tay");
        motion.Release();
        yield return 0.8f;
        T.Check(!holder.IsStowed && weapon.parent == inHand, "xong: súng về tay phải");
        T.Check(Vector3.Distance(cuffs.localPosition, cuffHome) < 0.001f && Parts(cuffs).Zip(folded, Vector3.Distance).All(d => d < 0.5f), "xong: còng về thắt lưng, gập lại như cũ");
        mate.GetComponent<NPC>().StandUp();
        enemy.SetActive(false);
        yield return 1.5f;

        // ---------- 3. Ném flashbang ----------
        if (!T.Check(thrower.BeginThrowFlashbangAt(mate.transform.position + mate.transform.forward * 5f), "bắt đầu ném flashbang")) yield break;
        Transform grip = Bone(mate, HumanBodyBones.RightHand).Find("GrenadeGrip");
        VRGrenade held = null;
        for (float t = 0f; t < 2.5f && held == null; t += 0.05f) { yield return 0.05f; held = grip.GetComponentInChildren<VRGrenade>(); }
        T.Check(held != null, "flashbang trong tay phải");
        T.Check(!mateHips.Find("HipGrenade").gameObject.activeSelf, "flashbang trên hông đã được lấy đi");
        yield return 0.6f;
        if (held != null) Capture("Teammate_FlashInHand", grip.position, grip.parent.forward - grip.parent.right * 0.5f, 0.45f, false);
    }

    private static void CheckLeftHand(GameObject go, bool aim)
    {
        string who = $"{(go.GetComponent<Teammate>() != null ? "Teammate" : "Enemy")} {(aim ? "ngắm" : "súng hạ")}";
        NPCWeapon weapon = go.GetComponentInChildren<NPCWeapon>();
        Transform gun = weapon.transform, hand = Bone(go, HumanBodyBones.LeftHand);
        float gap = Vector3.Distance(hand.position, weapon.LeftHandGrip.position), palm = Vector3.Dot(hand.forward, gun.up);
        T.Check(gap < 0.01f, $"{who}: tay trái tới súng (hở {gap * 1000f:0} mm)");
        T.Check(palm > 0.9f && gun.InverseTransformPoint(hand.position).y < 0.17f, $"{who}: lòng bàn tay ngửa lên, nằm dưới ốp súng (cos {palm:0.00})");
        // Đầu ngón (trỏ -> út) vòng qua bên phải ốp súng, ngón cái ở bên trái.
        float minRight = float.PositiveInfinity, maxRight = 0f;
        for (HumanBodyBones b = HumanBodyBones.LeftIndexDistal; b <= HumanBodyBones.LeftLittleDistal; b += 3)
        {
            float x = gun.InverseTransformPoint(Bone(go, b).GetChild(0).position).x;
            minRight = Mathf.Min(minRight, x);
            maxRight = Mathf.Max(maxRight, x);
        }
        float thumb = gun.InverseTransformPoint(Bone(go, HumanBodyBones.LeftThumbDistal).GetChild(0).position).x;
        T.Check(minRight > 0.015f && maxRight < 0.07f && thumb < -0.01f,
            $"{who}: ngón ôm ốp súng (đầu ngón bên phải {minRight * 100f:0.0}..{maxRight * 100f:0.0} cm, ngón cái {thumb * 100f:0.0} cm)");
        Vector3 at = gun.TransformPoint(new Vector3(0f, 0.17f, 0.28f));
        string file = who.Replace(" ngắm", "_Aim").Replace(" súng hạ", "_Low");
        Capture(file + "_HandRight", at, gun.right - gun.up * 0.6f, 0.55f, false);
        Capture(file + "_HandLeft", at, -gun.right - gun.up * 0.1f, 0.4f, false);
    }

    /// <summary>Đồ đeo chạm mặt thân: khoảng cách nhỏ nhất giữa đỉnh của món đồ và mặt da (đã nướng theo tư thế).</summary>
    private static void CheckTouching(GameObject go, Transform item, string what)
    {
        string who = go.GetComponent<Teammate>() != null ? "Teammate" : "Enemy";
        if (!T.Check(item != null && item.gameObject.activeInHierarchy, $"{who}: có {what}")) return;
        var skin = new List<Vector3>();
        var baked = new UnityEngine.Mesh();
        foreach (SkinnedMeshRenderer s in go.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            s.BakeMesh(baked, true);
            Vector3[] v = baked.vertices;
            int[] tris = baked.triangles;
            Matrix4x4 m = s.transform.localToWorldMatrix;
            for (int i = 0; i < tris.Length; i += 3) // đỉnh và tâm tam giác: lưới da thưa
            {
                Vector3 a = m.MultiplyPoint3x4(v[tris[i]]), b = m.MultiplyPoint3x4(v[tris[i + 1]]), c = m.MultiplyPoint3x4(v[tris[i + 2]]);
                if ((a - item.position).sqrMagnitude > 1f) continue;
                skin.Add(a);
                skin.Add((a + b + c) / 3f);
            }
        }
        Object.Destroy(baked);
        float best = float.PositiveInfinity;
        foreach (MeshFilter f in item.GetComponentsInChildren<MeshFilter>())
        {
            Vector3[] v = f.sharedMesh.vertices;
            for (int i = 0; i < v.Length; i += Mathf.Max(1, v.Length / 150))
            {
                Vector3 p = f.transform.TransformPoint(v[i]);
                foreach (Vector3 q in skin) best = Mathf.Min(best, (p - q).sqrMagnitude);
            }
        }
        best = Mathf.Sqrt(best);
        T.Check(best < MaxGap, $"{who}: {what} áp sát thân (hở {best * 1000f:0} mm)");
    }

    /// <summary>Hướng thoáng nhất quanh pos (tia ngang ngực); kèm hướng và khoảng cách tới tường gần nhất.</summary>
    private static Vector3 OpenDirection(Vector3 pos, out Vector3 toWall, out float wallDistance)
    {
        Vector3 best = Vector3.forward;
        toWall = Vector3.back;
        float far = -1f;
        wallDistance = float.PositiveInfinity;
        for (int a = 0; a < 360; a += 15)
        {
            Vector3 dir = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
            float d = 20f;
            foreach (RaycastHit h in Physics.RaycastAll(pos + Vector3.up * 1.3f, dir, 20f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (h.collider.GetComponentInParent<NPCAgentBase>() == null) d = Mathf.Min(d, h.distance);
            if (d > far) { far = d; best = dir; }
            if (d < wallDistance) { wallDistance = d; toWall = dir; }
        }
        return best;
    }

    private static List<Vector3> Parts(Transform cuffs) => cuffs.GetComponentsInChildren<MeshFilter>().Select(m => m.transform.localPosition).ToList();

    private static Transform Bone(GameObject go, HumanBodyBones b) => go.GetComponentInChildren<Animator>().GetBoneTransform(b);

    internal static void Capture(string name, Vector3 point, Vector3 direction, float distance, bool fromAbove = true)
    {
        var go = new GameObject("NPCTest_Camera");
        var camera = go.AddComponent<Camera>();
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.range = 4f;
        light.intensity = 1.5f;
        var texture = new RenderTexture(700, 700, 24);
        go.transform.position = point + (direction.normalized + (fromAbove ? Vector3.up * 0.25f : Vector3.zero)).normalized * distance;
        go.transform.LookAt(point);
        camera.fieldOfView = 45f;
        camera.nearClipPlane = 0.05f;
        camera.targetTexture = texture;
        camera.Render();
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = texture;
        var image = new Texture2D(700, 700, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, 700, 700), 0, 0);
        RenderTexture.active = previous;
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? "", "Library", $"NPCTest_Gear_{name}.png"), image.EncodeToPNG());
        camera.targetTexture = null;
        Object.Destroy(go);
        Object.Destroy(texture);
        Object.Destroy(image);
    }
}
