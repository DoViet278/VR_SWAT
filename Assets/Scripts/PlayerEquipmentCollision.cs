using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Cho CharacterController của người chơi bỏ qua hoàn toàn đồ trang bị (súng, băng đạn, lựu đạn,
/// thuốc nổ, vỏ đạn...), dù nó nằm trong túi, đang cầm hay đang thả sát người.
///
/// Vì sao cần: capsule CharacterController (bán kính 0.2) bao trọn vùng hông, nơi túi đồ đeo. Collider
/// của đồ lún vào vách capsule, mà CharacterController.Move() mỗi frame đẩy capsule ra khỏi mọi thứ
/// đang chồng lên nó. Đồ lại đi theo người chơi nên overlap không bao giờ hết -> người chơi bị đẩy
/// lùi liên tục. Physics.IgnoreCollision không chặn được cái đẩy này (và bị Unity xoá khi collider
/// tắt/bật lại), còn loại collider từng món một thì hở lúc collider mới sinh ra.
///
/// Cách làm: tất cả đồ trang bị được đưa sang layer <see cref="LayerName"/>, và layer đó được thêm
/// vào excludeLayers của chính CharacterController. Đồ vẫn va chạm bình thường với sàn, tường, bàn
/// tay, nhau; chỉ riêng cặp "đồ trang bị - capsule người chơi" là bị bỏ.
///
/// Tự khởi tạo lúc vào scene, không cần gắn vào đâu. Cần layer "Equipment" trong Tags and Layers.
/// </summary>
public class PlayerEquipmentCollision : MonoBehaviour
{
    public const string LayerName = "Equipment";

    // Chu kỳ quét lại collider của đồ đã đăng ký, để bắt collider sinh ra / bật lên lúc chạy
    // (băng đạn trong súng, chốt lựu đạn...).
    private const float SweepInterval = 0.2f;

    private static PlayerEquipmentCollision instance;

    private int equipmentLayer = -1;
    private CharacterController player;
    private float nextSweep;

    private readonly List<Transform> items = new List<Transform>();
    private readonly HashSet<Transform> known = new HashSet<Transform>();
    private readonly List<XRInteractionManager> managers = new List<XRInteractionManager>();
    private readonly List<Collider> scratch = new List<Collider>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (instance != null)
            return;

        var go = new GameObject(nameof(PlayerEquipmentCollision));
        DontDestroyOnLoad(go);
        instance = go.AddComponent<PlayerEquipmentCollision>();
    }

    private void Awake()
    {
        equipmentLayer = LayerMask.NameToLayer(LayerName);

        if (equipmentLayer < 0)
        {
            Debug.LogWarning($"{nameof(PlayerEquipmentCollision)}: chua co layer \"{LayerName}\" trong " +
                             "Project Settings > Tags and Layers, tinh nang tu tat.", this);
            enabled = false;
        }
    }

    private void OnDisable()
    {
        foreach (XRInteractionManager manager in managers)
        {
            if (manager != null)
                manager.interactableRegistered -= OnInteractableRegistered;
        }

        managers.Clear();
    }

    private void Update()
    {
        if (player == null)
        {
            // Chỉ lấy CharacterController của XR Origin, không đụng NPC hay controller khác.
            XROrigin origin = FindFirstObjectByType<XROrigin>();

            if (origin != null)
                player = origin.GetComponent<CharacterController>();
        }

        if (player != null && (player.excludeLayers.value & (1 << equipmentLayer)) == 0)
            player.excludeLayers |= 1 << equipmentLayer;

        if (Time.unscaledTime < nextSweep)
            return;

        nextSweep = Time.unscaledTime + SweepInterval;

        HookManagers();
        Sweep();
    }

    private void HookManagers()
    {
        foreach (XRInteractionManager manager in FindObjectsByType<XRInteractionManager>(FindObjectsSortMode.None))
        {
            if (managers.Contains(manager))
                continue;

            managers.Add(manager);
            manager.interactableRegistered += OnInteractableRegistered;

            // Đồ đã đăng ký từ trước khi ta gắn event.
            foreach (Component interactable in FindObjectsByType<XRBaseInteractable>(FindObjectsSortMode.None))
                Track(interactable.transform);
        }
    }

    private void OnInteractableRegistered(InteractableRegisteredEventArgs args)
    {
        if (args.interactableObject is Component component && component != null)
        {
            Track(component.transform);
            Apply(component.transform);
        }
    }

    private void Track(Transform item)
    {
        if (item == null || known.Contains(item) || !IsEquipment(item))
            return;

        known.Add(item);
        items.Add(item);
        Apply(item);
    }

    private static bool IsEquipment(Transform item)
    {
        return item.GetComponentInChildren<Gun>(true) != null
            || item.GetComponentInChildren<Magazine>(true) != null
            || item.GetComponentInChildren<VRGrenade>(true) != null
            || item.GetComponentInChildren<VRSwat.Doors.BreachCharge>(true) != null
            || item.GetComponentInChildren<ShotgunShell>(true) != null
            || item.GetComponentInChildren<PouchItem>(true) != null;
    }

    private void Sweep()
    {
        for (int i = items.Count - 1; i >= 0; i--)
        {
            Transform item = items[i];

            if (item == null)
            {
                items.RemoveAt(i);
                continue;
            }

            Apply(item);
        }

        known.RemoveWhere(t => t == null);
    }

    private void Apply(Transform item)
    {
        item.GetComponentsInChildren<Collider>(true, scratch);

        foreach (Collider collider in scratch)
        {
            if (collider == null || collider.isTrigger || collider is CharacterController)
                continue;

            GameObject go = collider.gameObject;

            // Chỉ đổi layer Default. Layer khác là do script khác chủ ý đặt (Outline của tutorial
            // đổi layer tạm thời; trả về Default thì lần quét sau sẽ bắt lại).
            if (go.layer == 0)
                go.layer = equipmentLayer;
        }
    }
}
