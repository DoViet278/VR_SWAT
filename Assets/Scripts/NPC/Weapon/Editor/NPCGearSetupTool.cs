using UnityEditor;
using UnityEngine;

/// <summary>
/// Đặt lại đồ đeo và điểm cầm súng trong prefab Teammate / Enemy (menu Tools/VR SWAT/NPC/Place Gear). Chạy lại được nhiều lần.
/// - LeftHandGrip: lòng bàn tay trái ngửa, đỡ dưới ốp súng (ngón tay ở NPCWeaponHolder._leftGripFingers).
/// - Băng đạn dự phòng hông trái, bom hông phải: áp sát thân. Teammate đeo FlashGrenade, không mang bom nổ.
/// - Teammate: còng gập quanh bản lề ôm thắt lưng sau, BackRifle = chỗ đeo súng sau lưng lúc còng tay.
/// Số đo lấy trên mesh thân của từng model (toạ độ local của xương cha), đổi model thì phải đo lại.
/// </summary>
public static class NPCGearSetupTool
{
    private const string TeammatePath = "Assets/Prefabs/NPC/Teammate.prefab";
    private const string EnemyPath = "Assets/Prefabs/NPC/Enemy.prefab";
    private const string RiflePath = "Assets/Prefabs/NPC/Weapon/NPC_Rifle.prefab";
    private const string FlashPath = "Assets/Prefabs/FlashGrenade.prefab";
    private const float CuffFold = 27f; // độ, mỗi vòng còng gập về phía thân

    [MenuItem("Tools/VR SWAT/NPC/Place Gear")]
    public static void Apply()
    {
        Edit(RiflePath, root => SetGrip(root.transform));
        Edit(EnemyPath, root =>
        {
            Transform hips = Common(root);
            Set(hips.Find("HipMagazine"), new Vector3(-0.1810f, 0.1259f, 0.0002f), new Vector3(8f, 0f, 0f));
            Set(hips.Find("HipGrenade"), new Vector3(0.1865f, 0.0342f, 0.0044f), new Vector3(6f, 0f, 0f));
        });
        Edit(TeammatePath, root =>
        {
            Transform hips = Common(root);
            Animator animator = root.GetComponentInChildren<Animator>();
            Set(hips.Find("HipMagazine"), new Vector3(-0.1970f, 0.2212f, 0.0050f), new Vector3(6f, 0f, 0f));
            Transform flash = hips.Find("HipGrenade");
            Set(flash, new Vector3(0.1838f, 0.1071f, 0.0009f), new Vector3(6f, 0f, 0f));
            UseFlashModel(flash);
            SetFlashGrip(root);

            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            Transform back = chest.Find(TeammateCuffingMotion.BackRifleName);
            if (back == null)
            {
                back = new GameObject(TeammateCuffingMotion.BackRifleName) { layer = root.layer }.transform;
                back.SetParent(chest, false);
            }
            Set(back, new Vector3(0.1859f, 0.0034f, -0.0958f), new Vector3(54.4f, 285.1f, 25.2f));
            PlaceCuffs(hips.Find(TeammateSetupTool.BackHandcuffName), hips);

            var thrower = new SerializedObject(root.GetComponentInChildren<NPCGrenadeThrower>(true));
            thrower.FindProperty("_grenades").intValue = 0;
            thrower.FindProperty("_grenadePrefab").objectReferenceValue = null;
            thrower.ApplyModifiedPropertiesWithoutUndo();
        });
        Debug.Log("[NPC] Place Gear xong.");
    }

    /// <summary>Chỉ đặt lại tay cầm flashbang của Teammate, không đụng đồ đeo khác.</summary>
    [MenuItem("Tools/VR SWAT/NPC/Place Flash Grip")]
    public static void ApplyFlashGrip() => Edit(TeammatePath, SetFlashGrip);

    /// <summary>
    /// Tay phải nắm flashbang: thân nằm chéo lòng bàn tay (theo hàng khớp ngón), đầu ngòi + chốt nhô ra phía ngón trỏ, mỏ vịt
    /// quay về gốc ngón cái để ngón cái đè lên. Góc ngón tay tính cho các đốt chạm vừa mặt thân (bán kính 2.35 cm).
    /// </summary>
    private static void SetFlashGrip(GameObject root)
    {
        Transform hand = root.GetComponentInChildren<Animator>().GetBoneTransform(HumanBodyBones.RightHand);
        Set(hand.Find("GrenadeGrip"), new Vector3(-0.0272f, 0.1033f, 0.0372f), new Vector3(293.2f, 150.26f, 301.86f));
        Vector3[] fingers =
        {
            new(-58f, 89f, 70f), new(29f, 0f, 0f), new(55f, 0f, 0f),  // cái
            new(45f, 0f, 5f), new(45f, 0f, 0f), new(40f, 0f, 0f),     // trỏ
            new(70f, 0f, 1f), new(35f, 0f, 0f), new(25f, 0f, 0f),     // giữa
            new(85f, 0f, -4f), new(20f, 0f, 0f), new(10f, 0f, 0f),    // áp út
            new(45f, -1f, -10f), new(35f, 0f, 0f), new(30f, 0f, 0f),  // út
        };
        var thrower = new SerializedObject(root.GetComponentInChildren<NPCGrenadeThrower>(true));
        SerializedProperty list = thrower.FindProperty("_flashGripFingers");
        list.arraySize = fingers.Length;
        for (int i = 0; i < fingers.Length; i++) list.GetArrayElementAtIndex(i).vector3Value = fingers[i];
        thrower.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void Edit(string path, System.Action<GameObject> edit)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            edit(root);
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static Transform Common(GameObject root)
    {
        SetGrip(root.GetComponentInChildren<NPCWeapon>(true).transform);
        return root.GetComponentInChildren<Animator>().GetBoneTransform(HumanBodyBones.Hips);
    }

    private static void SetGrip(Transform rifle) =>
        Set(rifle.Find("LeftHandGrip"), new Vector3(-0.0833f, 0.1543f, 0.2489f), new Vector3(280f, 150f, 90f));

    private static void Set(Transform t, Vector3 position, Vector3 euler)
    {
        t.localPosition = position;
        t.localRotation = Quaternion.Euler(euler);
    }

    /// <summary>Thay model trên hông bằng mesh của FlashGrenade (chỉ mesh, không script / vật lý / tương tác).</summary>
    private static void UseFlashModel(Transform holder)
    {
        for (int i = holder.childCount - 1; i >= 0; i--) Object.DestroyImmediate(holder.GetChild(i).gameObject);
        CopyMeshes(AssetDatabase.LoadAssetAtPath<GameObject>(FlashPath).transform, holder);
    }

    private static void CopyMeshes(Transform from, Transform to)
    {
        foreach (Transform source in from)
        {
            if (source.GetComponentInChildren<MeshFilter>(true) == null) continue;
            var copy = new GameObject(source.name) { layer = to.gameObject.layer }.transform;
            copy.SetParent(to, false);
            copy.localPosition = source.localPosition;
            copy.localRotation = source.localRotation;
            copy.localScale = source.localScale;
            if (source.TryGetComponent(out MeshFilter mesh) && source.TryGetComponent(out MeshRenderer renderer))
            {
                copy.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
                copy.gameObject.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
            }
            CopyMeshes(source, copy);
        }
    }

    /// <summary>Áp còng vào thắt lưng sau, gập hai vòng quanh trục bản lề (giữa cặp còng) cho ôm theo lưng.</summary>
    private static void PlaceCuffs(Transform cuffs, Transform hips)
    {
        if (cuffs == null) return;
        Set(cuffs, new Vector3(0f, 0.085f, -0.139f), new Vector3(90f, 0f, 0f));
        MeshFilter[] parts = cuffs.GetComponentsInChildren<MeshFilter>(true);
        foreach (MeshFilter part in parts) Set(part.transform, Vector3.zero, Vector3.zero);
        foreach (MeshFilter part in parts)
        {
            float side = hips.InverseTransformPoint(part.GetComponent<Renderer>().bounds.center).x;
            if (Mathf.Abs(side) > 0.01f) part.transform.RotateAround(cuffs.position, hips.up, side > 0f ? -CuffFold : CuffFold);
        }
    }
}
