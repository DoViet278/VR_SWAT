using UnityEngine;

/// <summary>
/// Tài nguyên hiệu ứng của đạn NPC (vệt đạn, máu, vũng máu). Đặt trong Resources để code tĩnh (NPCBullet, NPCBlood)
/// lấy được mà không cần kéo tham chiếu vào từng prefab. Sinh lại bằng menu Tools > VR SWAT > Build Bullet / Blood FX.
/// Thiếu asset hoặc thiếu một material thì phần hiệu ứng đó tự bỏ qua (đạn vẫn bay, vẫn gây sát thương).
/// </summary>
[CreateAssetMenu(menuName = "VR SWAT/NPC Bullet FX", fileName = "NPCBulletFX")]
public class NPCBulletFX : ScriptableObject
{
    public const string ResourcePath = "NPCBulletFX";

    [Header("Đạn")]
    [Tooltip("Vệt sáng mờ theo đường đạn (LineRenderer). Trống = không vẽ vệt.")]
    public Material TracerMaterial;
    [Tooltip("Xác suất một viên đạn có vệt (đạn thường gần như không thấy, chỉ thỉnh thoảng loé lên).")]
    [Range(0f, 1f)] public float TracerChance = 0.5f;

    [Header("Máu")]
    [Tooltip("Giọt máu văng ra (particle, alpha cutout).")]
    public Material BloodDropletMaterial;
    [Tooltip("Sương máu mờ ở chỗ trúng (particle trong suốt).")]
    public Material BloodMistMaterial;
    [Tooltip("Vết máu bắn lên tường / sàn (decal quad, alpha cutout).")]
    public Material BloodSplatMaterial;
    [Tooltip("Vũng máu loang trên sàn dưới xác (decal quad, alpha cutout, bóng ướt).")]
    public Material BloodPoolMaterial;

    [Header("Vết đạn dự phòng")]
    [Tooltip("Lỗ đạn khi scene không có BulletDecalManager và súng không gán Hit Effect.")]
    public GameObject FallbackImpactPrefab;

    private static NPCBulletFX s_Instance;
    private static bool s_Loaded;

    public static NPCBulletFX Instance
    {
        get
        {
            if (!s_Loaded)
            {
                s_Instance = Resources.Load<NPCBulletFX>(ResourcePath);
                s_Loaded = true;
            }
            return s_Instance;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        s_Instance = null;
        s_Loaded = false;
    }
}
