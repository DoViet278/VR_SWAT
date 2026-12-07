#if UNITY_EDITOR || VRSWAT_SIM_TEST
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using Unity.XR.CoreUtils;
using VRSwat.Doors;
using VRSwat.Grenades;
using VRSwat.Restraints;
using VRSwat.Squad;
using Object = UnityEngine.Object;

/// <summary>
/// Công cụ test trên XR Device Simulator: phím tắt đưa đồ vào tay, ném lựu đạn, nạp đạn, còng,
/// hô hàng, menu lệnh đồng đội, xem thử dáng tay.
///
/// CHỈ có trong Editor (hoặc khi thêm define VRSWAT_SIM_TEST): cả file nằm trong
/// <c>#if UNITY_EDITOR || VRSWAT_SIM_TEST</c>, nên bản build thật không có dòng nào của nó.
/// Không cần đặt vào scene: vào Play là tự tạo. Muốn chỉnh phím / prefab thì Add Component vào một
/// GameObject trong scene (bản tự tạo sẽ không sinh ra nữa); muốn tắt hẳn thì để component đó disabled.
/// Khi trong scene không có XR Device Simulator đang chạy (đeo kính thật) thì helper đứng yên.
///
/// Mọi thao tác cầm / thả đi qua XRI thật (StartManualInteraction / SelectExit trên interactor của
/// tay), nên các sự kiện game vẫn chạy y như khi chơi bằng kính: CONST.WEAPON_GRABBED, cò (activated),
/// socket túi đồ, HandleReleased của lựu đạn...
///
/// Không dùng phím Shift: Shift trái là "điều khiển tay trái" của simulator.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("VR SWAT/Dev/Simulator Test Helper")]
public class SimulatorTestHelper : MonoBehaviour
{
    public enum ItemKind
    {
        Pistol,
        Rifle,
        Shotgun,
        FragGrenade,
        Flashbang,
        Lockpick,
        BreachCharge,
        Detonator,
        Handcuffs
    }

    public enum Hand
    {
        Left,
        Right
    }

    [Serializable]
    public class ItemBinding
    {
        public ItemKind kind;
        public Key key;
        [Tooltip("Prefab spawn ra khi trong scene không có sẵn vật này. Trống = tự lấy prefab mặc định trong Assets/Prefabs (chỉ Editor).")]
        public GameObject prefab;

        public ItemBinding(ItemKind kind, Key key)
        {
            this.kind = kind;
            this.key = key;
        }
    }

    [Header("Bật / tắt")]
    [Tooltip("Chỉ hoạt động khi trong scene có XR Device Simulator đang chạy. Tắt = luôn hoạt động.")]
    [SerializeField] private bool onlyWithDeviceSimulator = true;
    [SerializeField] private bool showHud = true;

    [Header("Đồ vào tay")]
    [SerializeField] private List<ItemBinding> items = new List<ItemBinding>
    {
        new ItemBinding(ItemKind.Pistol, Key.F1),
        new ItemBinding(ItemKind.Rifle, Key.F2),
        new ItemBinding(ItemKind.Shotgun, Key.F3),
        new ItemBinding(ItemKind.FragGrenade, Key.F4),
        new ItemBinding(ItemKind.Flashbang, Key.F5),
        new ItemBinding(ItemKind.Lockpick, Key.F6),
        new ItemBinding(ItemKind.BreachCharge, Key.F7),
        new ItemBinding(ItemKind.Detonator, Key.Insert),
        new ItemBinding(ItemKind.Handcuffs, Key.Delete),
    };

    [Tooltip("Bật: lấy vật có sẵn trong scene gần người chơi nhất trước (vd. 3 khẩu súng phòng 2), không có mới spawn. " +
             "Tắt: luôn spawn cái mới.")]
    [SerializeField] private bool preferSceneItems = true;
    [Tooltip("Chỉ lấy vật trong scene cách đầu người chơi tối đa bao nhiêu mét.")]
    [SerializeField] private float sceneSearchRadius = 20f;
    [Tooltip("Tầm với của phím cầm vật đang nhìn vào (m).")]
    [SerializeField] private float grabLookRange = 5f;

    [Header("Phím")]
    [SerializeField] private Key grabLookKey = Key.Numpad0;
    [SerializeField] private Key dropKey = Key.Backspace;
    [SerializeField] private Key throwKey = Key.F8;
    [SerializeField] private Key pullPinKey = Key.End;
    [SerializeField] private Key toggleHandKey = Key.F9;
    [SerializeField] private Key reloadKey = Key.F10;
    [SerializeField] private Key cycleKey = Key.F11;
    [SerializeField] private Key infiniteAmmoKey = Key.Home;
    [SerializeField] private Key hudKey = Key.F12;
    [SerializeField] private Key cuffKey = Key.NumpadEnter;
    [SerializeField] private Key sourceModeKey = Key.NumpadPeriod;
    [Tooltip("Mở / đóng cửa gần nhất. Cửa đang khóa thì lắc tay nắm (như người chơi kéo cửa khóa).")]
    [SerializeField] private Key doorKey = Key.PageUp;
    [Tooltip("Mở khóa / khóa lại cửa gần nhất (bỏ qua lockpick, chỉ để test).")]
    [SerializeField] private Key doorLockKey = Key.PageDown;

    [Header("Còng / hô hàng")]
    [Tooltip("Hô hàng (PlayerShout). Scene chưa có PlayerShout thì helper tự gắn vào XR Origin.")]
    [SerializeField] private Key shoutKey = Key.Comma;
    [Tooltip("Còng ngay người đang nhìn (đã đầu hàng), không cần đưa tay tới cổ tay.")]
    [SerializeField] private Key cuffTargetKey = Key.Period;
    [Tooltip("Ép người đang nhìn đầu hàng (bỏ qua morale, chỉ để test).")]
    [SerializeField] private Key forceSurrenderKey = Key.Slash;
    [Tooltip("Tầm chọn người để còng / ép đầu hàng (m).")]
    [SerializeField] private float npcTargetRange = 6f;
    [Tooltip("Người lệch tối đa bao nhiêu độ so với hướng nhìn thì được chọn.")]
    [SerializeField] private float npcTargetAngle = 30f;
    [Tooltip("Nới tầm của cặp còng lúc đang cầm (m), để không phải đưa sát cổ tay bằng simulator. 0 = giữ nguyên.")]
    [SerializeField] private float handcuffAssistRange = 2.5f;

    [Header("Menu lệnh đồng đội")]
    [Tooltip("Bấm để mở menu, mũi tên lên / xuống chọn dòng, bấm lại (hoặc Enter) để ra lệnh.")]
    [SerializeField] private Key squadMenuKey = Key.Semicolon;

    [Header("Dáng tay")]
    [Tooltip("Các dáng để xem thử. Trong Editor tự nạp mọi HandPose trong Assets/Hands/Poses.")]
    [SerializeField] private List<HandPose> handPoses = new List<HandPose>();
    [SerializeField] private Key previousPoseKey = Key.LeftBracket;
    [SerializeField] private Key nextPoseKey = Key.RightBracket;
    [Tooltip("Đổi giữa dáng cầm và dáng bóp cò của dáng đang xem.")]
    [SerializeField] private Key poseTriggerKey = Key.Quote;
    [Tooltip("Cầm đúng món đồ dùng dáng đang xem, để kiểm tra tay khớp vật.")]
    [SerializeField] private Key poseItemKey = Key.Equals;
    [Tooltip("Thôi xem dáng, cất món đồ đã lấy ra để xem.")]
    [SerializeField] private Key clearPoseKey = Key.Minus;

    [Header("Cửa")]
    [Tooltip("Chỉ tác động cửa có ổ khóa cách đầu người chơi tối đa bao nhiêu mét.")]
    [SerializeField] private float doorRange = 3f;
    [SerializeField] private float doorOpenAngle = 90f;
    [SerializeField] private float doorMoveTime = 0.6f;

    [Header("Chuột trái (dùng đồ đang cầm)")]
    [Tooltip("Chuột trái: cầm Lockpick thì giữ để phá khóa, cầm bom thì bấm để dán lên cửa gần nhất, " +
             "cầm kíp nổ thì bấm để nổ, cầm còng thì bấm để còng. Súng không bị ảnh hưởng (cò súng vẫn do simulator lo).")]
    [SerializeField] private bool leftMouseUsesItem = true;
    [Tooltip("Nới tầm với của Lockpick lúc đang cầm (m), để không phải đưa đầu kit sát ổ khóa bằng simulator. 0 = giữ nguyên.")]
    [SerializeField] private float lockpickAssistRange = 3f;

    [Header("Ném")]
    [Tooltip("Bấm nhả nhanh = tốc độ này (m/s).")]
    [SerializeField] private float minThrowSpeed = 6f;
    [Tooltip("Giữ đủ Full Charge Time = tốc độ này (m/s).")]
    [SerializeField] private float maxThrowSpeed = 18f;
    [SerializeField] private float fullChargeTime = 1f;
    [Tooltip("Ném chếch lên trên so với hướng nhìn (độ).")]
    [SerializeField] private float throwUpAngle = 10f;

    [Header("Súng")]
    [SerializeField] private GameObject pistolMagazinePrefab;
    [SerializeField] private GameObject rifleMagazinePrefab;
    [Tooltip("Băng / ống đạn của súng đang cầm luôn được nạp đầy lại.")]
    [SerializeField] private bool infiniteAmmo;

    private static readonly FieldInfo ManualFlagField =
        typeof(XRBaseInteractor).GetField("m_IsPerformingManualInteraction", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo ManualTargetField =
        typeof(XRBaseInteractor).GetField("m_ManualInteractionInteractable", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo BuiltInMagazineField =
        typeof(GunAmmoManager).GetField("builtInMagazine", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo MagazineSocketField =
        typeof(GunAmmoManager).GetField("magazineSocket", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo HandleLockedOpenField =
        typeof(ChargingHandle).GetField("lockedOpen", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo LockpickRangeField =
        typeof(LockpickKit).GetField("range", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo HandcuffRangeField =
        typeof(HandcuffTool).GetField("maxDistance", BindingFlags.Instance | BindingFlags.NonPublic);

    private XRGrabInteractable activatedItem;
    private XRBaseInputInteractor activatedBy;

    private readonly XRBaseInputInteractor[] handInteractors = new XRBaseInputInteractor[2];
    private Hand chosenHand = Hand.Right;
    private SquadCommandMenuInput squadMenu;
    private int poseIndex = -1;
    private bool poseTrigger;
    private HandPose triggerPreview;
    private HandPoseDriver previewDriver;
    private GameObject previewItem;
    private float throwChargeStart = -1f;
    private string message;
    private float messageUntil;
    private GUIStyle hudStyle;

    private bool IsActive
    {
        get
        {
            if (!onlyWithDeviceSimulator)
                return true;

            XRDeviceSimulator sim = XRDeviceSimulator.instance;
            return sim != null && sim.isActiveAndEnabled;
        }
    }

    // ---------- Tự tạo ----------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (FindAnyObjectByType<SimulatorTestHelper>(FindObjectsInactive.Include) != null)
            return;

        var go = new GameObject("SimulatorTestHelper (auto)");
        DontDestroyOnLoad(go);
        go.AddComponent<SimulatorTestHelper>();
    }

    private void Awake()
    {
        LoadDefaultPrefabs();
    }

    private void OnEnable()
    {
        PlayerCuffInput.SimulatedButtonHeld = IsCuffButtonHeld;
    }

    private void OnDisable()
    {
        if (PlayerCuffInput.SimulatedButtonHeld == (Func<int, bool>)IsCuffButtonHeld)
            PlayerCuffInput.SimulatedButtonHeld = null;
    }

    private void Reset()
    {
        LoadDefaultPrefabs();
    }

    private void LoadDefaultPrefabs()
    {
#if UNITY_EDITOR
        foreach (ItemBinding b in items)
        {
            if (b.prefab == null)
                b.prefab = LoadPrefab(DefaultPrefabPath(b.kind));
        }

        if (pistolMagazinePrefab == null)
            pistolMagazinePrefab = LoadPrefab("Assets/Prefabs/MagPistol.prefab");

        if (rifleMagazinePrefab == null)
            rifleMagazinePrefab = LoadPrefab("Assets/Prefabs/RifleMagazine.prefab");

        LoadHandPoses();
#endif
    }

#if UNITY_EDITOR
    private void LoadHandPoses()
    {
        foreach (string guid in UnityEditor.AssetDatabase.FindAssets("t:HandPose", new[] { "Assets/Hands/Poses" }))
        {
            var pose = UnityEditor.AssetDatabase.LoadAssetAtPath<HandPose>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
            if (pose != null && !handPoses.Contains(pose))
                handPoses.Add(pose);
        }

        handPoses.RemoveAll(p => p == null);
        handPoses.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
    }

    private static GameObject LoadPrefab(string path)
    {
        return string.IsNullOrEmpty(path) ? null : UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    private static string DefaultPrefabPath(ItemKind kind) => kind switch
    {
        ItemKind.Pistol => "Assets/Prefabs/Pistol.prefab",
        ItemKind.Rifle => "Assets/Prefabs/Rifle h .prefab",
        ItemKind.Shotgun => "Assets/Prefabs/Shotgun.prefab",
        ItemKind.FragGrenade => "Assets/Prefabs/VRGrenade.prefab",
        ItemKind.Flashbang => "Assets/Prefabs/FlashGrenade.prefab",
        ItemKind.Lockpick => "Assets/Prefabs/Lockpick.prefab",
        ItemKind.BreachCharge => "Assets/Prefabs/explosive.prefab",
        ItemKind.Detonator => "Assets/Prefabs/Detonator.prefab",
        ItemKind.Handcuffs => "Assets/Prefabs/Handcuff.prefab",
        _ => null
    };
#endif

    // ---------- Vòng lặp ----------

    private void Update()
    {
        CleanUpManualInteractions();

        if (!IsActive)
            return;

        Keyboard kb = Keyboard.current;
        if (kb == null)
            return;

        UpdateChosenHand();

        if (Pressed(kb, toggleHandKey))
        {
            chosenHand = chosenHand == Hand.Left ? Hand.Right : Hand.Left;
            Say("Tay: " + HandName(chosenHand));
        }

        if (Pressed(kb, hudKey))
            showHud = !showHud;

        if (Pressed(kb, sourceModeKey))
        {
            preferSceneItems = !preferSceneItems;
            Say(preferSceneItems ? "Prefer items already in scene" : "Always spawn new items");
        }

        if (Pressed(kb, infiniteAmmoKey))
        {
            infiniteAmmo = !infiniteAmmo;
            Say(infiniteAmmo ? "Infinite ammo: ON" : "Infinite ammo: OFF");
        }

        foreach (ItemBinding b in items)
        {
            if (Pressed(kb, b.key))
                Equip(b);
        }

        if (Pressed(kb, grabLookKey))
            GrabLookedAt();

        if (Pressed(kb, dropKey))
            Drop();

        if (Pressed(kb, pullPinKey))
            PullPinOnly();

        UpdateThrow(kb);

        if (Pressed(kb, reloadKey))
            Reload();

        if (Pressed(kb, cycleKey))
            CycleAction();

        if (Pressed(kb, doorKey))
            ToggleNearestDoor();

        if (Pressed(kb, doorLockKey))
            ToggleNearestDoorLock();

        if (Pressed(kb, shoutKey))
            Shout();

        if (Pressed(kb, forceSurrenderKey))
            ForceSurrenderTarget();

        if (Pressed(kb, cuffTargetKey))
            CuffLookedAt();

        UpdateSquadMenu(kb);
        UpdatePosePreview(kb);

        UpdateLeftMouse();
        AssistLockpickRange();
        AssistHandcuffRange();

        if (infiniteAmmo)
            KeepAmmoFull();
    }

    private static bool Pressed(Keyboard kb, Key key)
    {
        return key != Key.None && kb[key].wasPressedThisFrame;
    }

    // ---------- Tay ----------

    /// <summary>Simulator đang điều khiển đúng một tay (T / Y / Shift / Space) thì theo tay đó.</summary>
    private void UpdateChosenHand()
    {
        XRDeviceSimulator sim = XRDeviceSimulator.instance;
        if (sim == null)
            return;

        bool left = sim.manipulatingLeftDevice;
        bool right = sim.manipulatingRightDevice;

        if (left && !right)
            chosenHand = Hand.Left;
        else if (right && !left)
            chosenHand = Hand.Right;
    }

    private XRBaseInputInteractor GetInteractor(Hand hand)
    {
        int i = (int)hand;
        XRBaseInputInteractor cached = handInteractors[i];

        if (cached != null && cached.isActiveAndEnabled)
            return cached;

        InteractorHandedness wanted = hand == Hand.Left ? InteractorHandedness.Left : InteractorHandedness.Right;
        XRBaseInputInteractor best = null;
        int bestScore = -1;

        foreach (XRBaseInputInteractor it in FindObjectsByType<XRBaseInputInteractor>(FindObjectsSortMode.None))
        {
            if (!it.isActiveAndEnabled || it.handedness != wanted || it is XRSocketInteractor)
                continue;

            int score = it is NearFarInteractor ? 3 : it is XRDirectInteractor ? 2 : it is XRRayInteractor ? 1 : 0;
            if (score > bestScore)
            {
                best = it;
                bestScore = score;
            }
        }

        handInteractors[i] = best;
        return best;
    }

    private XRGrabInteractable GetHeld(Hand hand)
    {
        XRBaseInputInteractor it = GetInteractor(hand);
        if (it == null || !it.hasSelection)
            return null;

        return it.firstInteractableSelected as XRGrabInteractable;
    }

    /// <summary>
    /// Manual interaction của XRI giữ cờ "đang bóp grip" tới khi gọi EndManualInteraction. Nếu vật bị lấy
    /// mất kiểu khác (nổ, bị tay kia / socket giật), cờ vẫn còn và tay sẽ tự chộp vật kế tiếp nó chạm vào.
    /// Không gọi EndManualInteraction lúc đó được vì nó bắn selectExited giả, nên xoá cờ trực tiếp.
    /// </summary>
    private void CleanUpManualInteractions()
    {
        foreach (XRBaseInputInteractor it in handInteractors)
        {
            if (it == null || !it.isPerformingManualInteraction)
                continue;

            var target = ManualTargetField?.GetValue(it) as IXRSelectInteractable;
            bool lost = target == null || (target as Object) == null || !it.IsSelecting(target);

            if (lost)
            {
                ManualFlagField?.SetValue(it, false);
                ManualTargetField?.SetValue(it, null);
            }
        }
    }

    private IXRSelectInteractable Release(Hand hand)
    {
        XRBaseInputInteractor it = GetInteractor(hand);
        if (it == null || !it.hasSelection)
            return null;

        IXRSelectInteractable target = it.firstInteractableSelected;

        if (it.isPerformingManualInteraction && it.IsSelecting(ManualTargetField?.GetValue(it) as IXRSelectInteractable))
            it.EndManualInteraction();
        else
            it.interactionManager.SelectExit(it, target);

        return target;
    }

    // ---------- Đưa đồ vào tay ----------

    private void Equip(ItemBinding binding)
    {
        Hand hand = chosenHand;
        XRBaseInputInteractor it = GetInteractor(hand);
        if (it == null)
        {
            Say("No interactor found for hand " + HandName(hand));
            return;
        }

        XRGrabInteractable grab = preferSceneItems ? FindSceneItem(binding.kind) : null;

        if (grab != null)
        {
            EquipToHand(grab, hand);
            Say(binding.kind + " (from scene) -> hand " + HandName(hand));
            return;
        }

        if (binding.prefab == null)
        {
            Say("No prefab assigned for " + binding.kind);
            return;
        }

        Transform at = it.transform;
        GameObject go = Instantiate(binding.prefab, at.position + at.forward * 0.1f, at.rotation);
        grab = go.GetComponent<XRGrabInteractable>();
        if (grab == null)
            grab = go.GetComponentInChildren<XRGrabInteractable>();

        if (grab == null)
        {
            Say(binding.prefab.name + " has no XRGrabInteractable");
            return;
        }

        // Đợi 1 frame để vật mới đăng ký xong với XRInteractionManager và chạy Awake/Start.
        StartCoroutine(EquipNextFrame(grab, hand));
        Say(binding.kind + " (spawned) -> hand " + HandName(hand));
    }

    private IEnumerator EquipNextFrame(XRGrabInteractable grab, Hand hand)
    {
        yield return null;

        if (grab != null)
            EquipToHand(grab, hand);
    }

    private void EquipToHand(XRGrabInteractable grab, Hand hand)
    {
        XRBaseInputInteractor it = GetInteractor(hand);
        if (it == null || grab == null)
            return;

        if (it.IsSelecting(grab))
            return;

        Release(hand);

        // Đang nằm ở tay kia thì thả tay kia ra trước (socket túi đồ thì XRI tự nhả).
        Hand other = hand == Hand.Left ? Hand.Right : Hand.Left;
        XRBaseInputInteractor otherIt = GetInteractor(other);
        if (otherIt != null && otherIt.IsSelecting(grab))
            Release(other);

        // Dịch vật về sát tay trước, để velocity tracking không kéo nó xuyên tường bay về.
        grab.transform.SetPositionAndRotation(it.transform.position, it.transform.rotation);

        it.StartManualInteraction((IXRSelectInteractable)grab);
    }

    private XRGrabInteractable FindSceneItem(ItemKind kind)
    {
        Vector3 head = HeadPosition();
        XRGrabInteractable best = null;
        float bestDist = sceneSearchRadius;

        foreach (Component c in Candidates(kind))
        {
            if (c == null)
                continue;

            XRGrabInteractable grab = c.GetComponent<XRGrabInteractable>();
            if (grab == null || !grab.isActiveAndEnabled || IsHeldByHand(grab))
                continue;

            float d = Vector3.Distance(head, grab.transform.position);
            if (d <= bestDist)
            {
                best = grab;
                bestDist = d;
            }
        }

        return best;
    }

    private static IEnumerable<Component> Candidates(ItemKind kind)
    {
        switch (kind)
        {
            case ItemKind.Pistol:
            case ItemKind.Rifle:
            case ItemKind.Shotgun:
                WeaponType wanted = kind == ItemKind.Pistol ? WeaponType.Pistol
                    : kind == ItemKind.Rifle ? WeaponType.Rifle : WeaponType.Shotgun;
                foreach (Gun g in FindObjectsByType<Gun>(FindObjectsSortMode.None))
                    if (g.Type == wanted)
                        yield return g;
                break;

            case ItemKind.FragGrenade:
            case ItemKind.Flashbang:
                bool wantFlash = kind == ItemKind.Flashbang;
                foreach (VRGrenade g in FindObjectsByType<VRGrenade>(FindObjectsSortMode.None))
                    if (!g.PinPulled && (g.GetComponent<Flashbang>() != null) == wantFlash)
                        yield return g;
                break;

            case ItemKind.Lockpick:
                foreach (LockpickKit k in FindObjectsByType<LockpickKit>(FindObjectsSortMode.None))
                    yield return k;
                break;

            case ItemKind.BreachCharge:
                foreach (BreachCharge b in FindObjectsByType<BreachCharge>(FindObjectsSortMode.None))
                    if (!b.IsPlaced)
                        yield return b;
                break;

            case ItemKind.Detonator:
                foreach (Detonator d in FindObjectsByType<Detonator>(FindObjectsSortMode.None))
                    yield return d;
                break;

            case ItemKind.Handcuffs:
                // Còng đã khoá trên cổ tay NPC thì HandcuffTool bị tắt.
                foreach (HandcuffTool h in FindObjectsByType<HandcuffTool>(FindObjectsSortMode.None))
                    if (h.enabled)
                        yield return h;
                break;
        }
    }

    private static bool IsHeldByHand(XRGrabInteractable grab)
    {
        foreach (IXRSelectInteractor i in grab.interactorsSelecting)
            if (!(i is XRSocketInteractor))
                return true;

        return false;
    }

    private void GrabLookedAt()
    {
        Camera cam = Camera.main;
        if (cam == null)
            return;

        RaycastHit[] hits = Physics.RaycastAll(cam.transform.position, cam.transform.forward, grabLookRange, ~0, QueryTriggerInteraction.Collide);
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        foreach (RaycastHit hit in hits)
        {
            XRGrabInteractable grab = hit.collider.GetComponentInParent<XRGrabInteractable>();
            if (grab == null)
                continue;

            // Trúng chốt lựu đạn thì cầm cả quả.
            if (grab.GetComponent<GrenadePin>() != null && grab.transform.parent != null)
            {
                XRGrabInteractable parent = grab.transform.parent.GetComponentInParent<XRGrabInteractable>();
                if (parent != null)
                    grab = parent;
            }

            if (IsHeldByHand(grab))
                continue;

            EquipToHand(grab, chosenHand);
            Say(grab.name + " -> tay " + HandName(chosenHand));
            return;
        }

        Say("No grabbable object within " + grabLookRange + " m");
    }

    private void Drop()
    {
        IXRSelectInteractable dropped = Release(chosenHand);
        Say(dropped != null ? "Dropped " + dropped.transform.name : HandName(chosenHand) + " hand is empty");
    }

    // ---------- Lựu đạn / ném ----------

    private void PullPinOnly()
    {
        VRGrenade grenade = GetHeld(chosenHand)?.GetComponent<VRGrenade>();
        if (grenade == null)
        {
            Say(HandName(chosenHand) + " hand is not holding a grenade");
            return;
        }

        PullPin(grenade);
        Say("Pin pulled: drop (" + dropKey + ") or throw (" + throwKey + ") to start the fuse");
    }

    private static void PullPin(VRGrenade grenade)
    {
        if (grenade.PinPulled)
            return;

        GrenadePin pin = grenade.GetComponentInChildren<GrenadePin>();
        if (pin != null)
            pin.ForcePull();
        else
            grenade.OnPinPulled();
    }

    private void UpdateThrow(Keyboard kb)
    {
        if (throwKey == Key.None)
            return;

        if (kb[throwKey].wasPressedThisFrame)
        {
            if (GetHeld(chosenHand) == null)
                Say(HandName(chosenHand) + " hand has nothing to throw");
            else
                throwChargeStart = Time.unscaledTime;
        }

        if (throwChargeStart >= 0f && kb[throwKey].wasReleasedThisFrame)
        {
            float t = Mathf.Clamp01(ThrowCharge());
            throwChargeStart = -1f;
            ThrowHeld(chosenHand, Mathf.Lerp(minThrowSpeed, maxThrowSpeed, t));
        }
    }

    private float ThrowCharge()
    {
        return throwChargeStart < 0f ? 0f : (Time.unscaledTime - throwChargeStart) / Mathf.Max(0.01f, fullChargeTime);
    }

    private void ThrowHeld(Hand hand, float speed)
    {
        XRGrabInteractable grab = GetHeld(hand);
        if (grab == null)
            return;

        VRGrenade grenade = grab.GetComponent<VRGrenade>();
        if (grenade != null)
            PullPin(grenade);

        Camera cam = Camera.main;
        Transform aim = cam != null ? cam.transform : GetInteractor(hand).transform;
        Vector3 dir = Quaternion.AngleAxis(-throwUpAngle, aim.right) * aim.forward;

        // Tắt throw của XRI cho lần thả này: vận tốc tay trong simulator gần như bằng 0 và sẽ ghi đè lên.
        bool throwOnDetach = grab.throwOnDetach;
        grab.throwOnDetach = false;

        // Thả bằng đường XRI thật: VRGrenade.HandleReleased tự cháy ngòi vì chốt đã rút.
        Release(hand);
        StartCoroutine(ApplyThrow(grab, dir * speed, throwOnDetach));

        Say("Threw " + grab.name + " " + speed.ToString("0") + " m/s");
    }

    private static IEnumerator ApplyThrow(XRGrabInteractable grab, Vector3 velocity, bool restoreThrowOnDetach)
    {
        // XRI tách vật khỏi tay ở pha Late của frame thả; đợi qua đó rồi mới đặt vận tốc.
        yield return null;

        if (grab == null)
            yield break;

        grab.throwOnDetach = restoreThrowOnDetach;

        Rigidbody body = grab.GetComponent<Rigidbody>();
        if (body == null || body.isKinematic)
            yield break;

        body.linearVelocity = velocity;
        body.angularVelocity = UnityEngine.Random.insideUnitSphere * 5f;
    }

    // ---------- Súng ----------

    private bool TryGetHeldGun(out Gun gun, out GunAmmoManager ammo)
    {
        XRGrabInteractable grab = GetHeld(chosenHand);
        gun = grab != null ? grab.GetComponent<Gun>() : null;
        ammo = gun != null ? gun.GetComponent<GunAmmoManager>() : null;

        if (gun == null || ammo == null)
        {
            Say(HandName(chosenHand) + " hand is not holding a gun");
            return false;
        }

        return true;
    }

    private static Magazine CurrentMagazine(GunAmmoManager ammo, out XRSocketInteractor socket)
    {
        socket = null;

        if (BuiltInMagazineField?.GetValue(ammo) is Magazine builtIn && builtIn != null)
            return builtIn;

        socket = MagazineSocketField?.GetValue(ammo) as XRSocketInteractor;
        if (socket == null)
            socket = ammo.GetComponentInChildren<XRSocketInteractor>();

        if (socket != null && socket.hasSelection)
            return socket.firstInteractableSelected.transform.GetComponent<Magazine>();

        return null;
    }

    private void Reload()
    {
        if (!TryGetHeldGun(out Gun gun, out GunAmmoManager ammo))
            return;

        Magazine mag = CurrentMagazine(ammo, out XRSocketInteractor socket);

        if (mag != null)
        {
            mag.Refill();
            ChamberIfNeeded(gun, ammo);
            Say("Refilled " + gun.name + ": " + ammo.TotalAmmo + " rounds");
            return;
        }

        if (socket == null)
        {
            Say(gun.name + " has no magazine socket");
            return;
        }

        GameObject prefab = gun.Type == WeaponType.Pistol ? pistolMagazinePrefab : rifleMagazinePrefab;
        if (prefab == null)
        {
            Say("No magazine prefab assigned for " + gun.Type);
            return;
        }

        Transform at = socket.attachTransform != null ? socket.attachTransform : socket.transform;
        GameObject go = Instantiate(prefab, at.position, at.rotation);
        StartCoroutine(InsertMagazineNextFrame(go, socket, gun, ammo));
        Say("Inserted new magazine into " + gun.name);
    }

    private IEnumerator InsertMagazineNextFrame(GameObject magObject, XRSocketInteractor socket, Gun gun, GunAmmoManager ammo)
    {
        yield return null;

        if (magObject == null || socket == null)
            yield break;

        var grab = magObject.GetComponent<XRBaseInteractable>();
        if (grab == null || socket.interactionManager == null)
            yield break;

        socket.interactionManager.SelectEnter((IXRSelectInteractor)socket, (IXRSelectInteractable)grab);

        Magazine mag = magObject.GetComponent<Magazine>();
        if (mag != null)
            mag.Refill();

        ChamberIfNeeded(gun, ammo);
    }

    private static void ChamberIfNeeded(Gun gun, GunAmmoManager ammo)
    {
        if (!ammo.IsChambered)
        {
            if (ammo.HasSpentCase)
                ammo.ExtractChamber();

            ammo.Chamber();
        }

        UnlockSlide(gun);
        ammo.OnAmmoChanged?.Invoke();
    }

    /// <summary>Hết đạn thì tay cò / khóa nòng bị khóa mở; nạp xong thì nhả cho nó trượt về.</summary>
    private static void UnlockSlide(Gun gun)
    {
        ChargingHandle handle = gun.GetComponentInChildren<ChargingHandle>(true);
        if (handle != null && handle.IsLockedOpen)
            HandleLockedOpenField?.SetValue(handle, false);
    }

    private void CycleAction()
    {
        if (!TryGetHeldGun(out Gun gun, out GunAmmoManager ammo))
            return;

        UnlockSlide(gun);
        ammo.CycleAction();

        ChargingHandle handle = gun.GetComponentInChildren<ChargingHandle>(true);
        if (handle != null)
            handle.PlayCycle();

        Say(ammo.IsChambered ? "Chambered" : "Pumped but out of ammo");
    }

    private void KeepAmmoFull()
    {
        for (int h = 0; h < 2; h++)
        {
            XRGrabInteractable grab = GetHeld((Hand)h);
            GunAmmoManager ammo = grab != null ? grab.GetComponent<GunAmmoManager>() : null;
            if (ammo == null)
                continue;

            Magazine mag = CurrentMagazine(ammo, out _);
            if (mag != null && !mag.IsFull)
            {
                mag.Refill();
                ammo.OnAmmoChanged?.Invoke();
            }
        }
    }

    // ---------- Cửa ----------

    private DoorController FindNearestDoor()
    {
        Vector3 head = HeadPosition();
        DoorController best = null;
        float bestDist = doorRange;

        foreach (DoorController door in DoorController.All)
        {
            if (door == null || !door.isActiveAndEnabled)
                continue;

            float d = Vector3.Distance(head, door.LockPoint.position);
            if (d <= bestDist)
            {
                best = door;
                bestDist = d;
            }
        }

        if (best == null)
            Say("No door within " + doorRange + " m");

        return best;
    }

    private void ToggleNearestDoor()
    {
        DoorController door = FindNearestDoor();
        if (door == null)
            return;

        switch (door.State)
        {
            case DoorState.Breached:
                Say(door.name + " is already breached");
                return;

            case DoorState.Locked:
                // Đi đúng đường tay nắm: kéo cửa khóa thì cửa bắn LockedRattle (tutorial phòng 5, 6 chờ cái này).
                if (door.BeginGrab(this))
                {
                    door.ProposeAngle(this, 10f);
                    door.EndGrab(this);
                }
                Say(door.name + " is locked (" + doorLockKey + " to unlock)");
                return;

            case DoorState.Open:
                StartCoroutine(MoveDoorRoutine(door, 0f, false));
                Say("Closing " + door.name);
                return;

            default:
                // Mở ra phía xa người chơi.
                bool fromFront = door.transform.InverseTransformPoint(HeadPosition()).z >= 0f;
                StartCoroutine(MoveDoorRoutine(door, fromFront ? doorOpenAngle : -doorOpenAngle, true));
                Say("Opening " + door.name);
                return;
        }
    }

    /// <summary>
    /// Kéo cửa như tay nắm của người chơi (BeginGrab / ProposeAngle / EndGrab), nên cửa tự đổi
    /// trạng thái Closed / Open và báo StateChanged như thật.
    /// </summary>
    private IEnumerator MoveDoorRoutine(DoorController door, float target, bool tryOtherSideIfBlocked)
    {
        for (int pass = 0; pass < (tryOtherSideIfBlocked ? 2 : 1); pass++)
        {
            if (door == null || !door.BeginGrab(this))
            {
                Say("Door is busy (held by the player / AI)");
                yield break;
            }

            float start = door.Angle;
            float time = 0f;
            float duration = Mathf.Max(0.05f, doorMoveTime);

            while (time < duration && door != null)
            {
                time += Time.deltaTime;
                float t = Mathf.SmoothStep(0f, 1f, time / duration);
                if (!door.ProposeAngle(this, Mathf.Lerp(start, target, t)))
                    break;
                yield return null;
            }

            if (door == null)
                yield break;

            door.EndGrab(this);

            // Phía đó bị tường chặn (giới hạn góc = 0): thử mở về phía kia.
            if (Mathf.Abs(door.Angle) > 5f || !tryOtherSideIfBlocked)
                yield break;

            target = -target;
        }
    }

    private void ToggleNearestDoorLock()
    {
        DoorController door = FindNearestDoor();
        if (door == null)
            return;

        if (door.State == DoorState.Locked)
        {
            door.Unlock();
            Say("Unlocked " + door.name);
        }
        else if (door.State == DoorState.Closed)
        {
            door.Lock();
            Say("Locked " + door.name);
        }
        else
        {
            Say(door.name + " is " + door.State + ", can only lock a closed door");
        }
    }

    // ---------- Chuột trái: dùng đồ đang cầm ----------

    private void UpdateLeftMouse()
    {
        // Đồ đang "bóp cò" giả bị thả / đổi tay / nổ mất thì nhả cò.
        if (activatedItem != null && (activatedBy == null || !activatedBy.IsSelecting(activatedItem)))
            SendDeactivate();

        Mouse mouse = Mouse.current;
        if (!leftMouseUsesItem || mouse == null)
            return;

        if (mouse.leftButton.wasReleasedThisFrame)
            SendDeactivate();

        if (!mouse.leftButton.wasPressedThisFrame)
            return;

        XRGrabInteractable held = GetHeld(chosenHand);
        if (held == null)
            return;

        BreachCharge charge = held.GetComponent<BreachCharge>();
        if (charge != null)
        {
            PlaceChargeOnNearestDoor(held);
            return;
        }

        if (held.GetComponent<LockpickKit>() == null && held.GetComponent<Detonator>() == null
            && held.GetComponent<HandcuffTool>() == null)
            return;

        // Simulator đang điều khiển tay này thì chuột trái đã là cò thật rồi, không bóp thêm lần nữa.
        if (SimulatorDrivesHand(chosenHand))
            return;

        SendActivate(GetInteractor(chosenHand), held);
    }

    private static bool SimulatorDrivesHand(Hand hand)
    {
        XRDeviceSimulator sim = XRDeviceSimulator.instance;
        if (sim == null)
            return false;

        return hand == Hand.Left ? sim.manipulatingLeftDevice : sim.manipulatingRightDevice;
    }

    /// <summary>Bóp cò qua đúng đường XRI (IXRActivateInteractable.OnActivated), nên activated của vật chạy như thật.</summary>
    private void SendActivate(XRBaseInputInteractor it, XRGrabInteractable grab)
    {
        if (it == null || grab == null)
            return;

        SendDeactivate();

        var args = new ActivateEventArgs
        {
            interactorObject = it,
            interactableObject = grab
        };
        ((IXRActivateInteractable)grab).OnActivated(args);

        activatedItem = grab;
        activatedBy = it;
    }

    private void SendDeactivate()
    {
        if (activatedItem == null)
        {
            activatedBy = null;
            return;
        }

        XRGrabInteractable grab = activatedItem;
        XRBaseInputInteractor it = activatedBy;
        activatedItem = null;
        activatedBy = null;

        if (grab == null)
            return;

        var args = new DeactivateEventArgs
        {
            interactorObject = it,
            interactableObject = grab
        };
        ((IXRActivateInteractable)grab).OnDeactivated(args);
    }

    private void PlaceChargeOnNearestDoor(XRGrabInteractable chargeGrab)
    {
        Vector3 head = HeadPosition();
        ChargeMount best = null;
        float bestDist = doorRange;

        foreach (ChargeMount mount in FindObjectsByType<ChargeMount>(FindObjectsSortMode.None))
        {
            if (!mount.isActiveAndEnabled || mount.hasSelection || !mount.socketActive)
                continue;

            if (mount.Door != null && mount.Door.State == DoorState.Breached)
                continue;

            float d = Vector3.Distance(head, mount.transform.position);
            if (d <= bestDist)
            {
                best = mount;
                bestDist = d;
            }
        }

        if (best == null)
        {
            Say("No free charge mount (ChargeMount) within " + doorRange + " m");
            return;
        }

        // Thả khỏi tay trước (BreachCharge đã nhớ LastHeldBy lúc cầm, DetonatorSpawner sẽ đưa kíp nổ vào tay này),
        // rồi cho ổ trên cửa select quả bom như khi người chơi thả lại gần.
        Release(chosenHand);
        best.interactionManager.SelectEnter((IXRSelectInteractor)best, (IXRSelectInteractable)chargeGrab);

        Say("Placed charge on " + (best.Door != null ? best.Door.name : best.name));
    }

    private void AssistLockpickRange()
    {
        if (lockpickAssistRange <= 0f || LockpickRangeField == null)
            return;

        for (int h = 0; h < 2; h++)
        {
            XRGrabInteractable grab = GetHeld((Hand)h);
            LockpickKit kit = grab != null ? grab.GetComponent<LockpickKit>() : null;
            if (kit == null)
                continue;

            if (LockpickRangeField.GetValue(kit) is float range && range < lockpickAssistRange)
                LockpickRangeField.SetValue(kit, lockpickAssistRange);
        }
    }

    // ---------- Còng ----------

    private bool IsCuffButtonHeld(int hand)
    {
        if (!isActiveAndEnabled || !IsActive || cuffKey == Key.None)
            return false;

        Keyboard kb = Keyboard.current;
        return kb != null && kb[cuffKey].isPressed && hand == (int)chosenHand;
    }

    private void AssistHandcuffRange()
    {
        if (handcuffAssistRange <= 0f || HandcuffRangeField == null)
            return;

        for (int h = 0; h < 2; h++)
        {
            XRGrabInteractable grab = GetHeld((Hand)h);
            HandcuffTool tool = grab != null ? grab.GetComponent<HandcuffTool>() : null;
            if (tool == null)
                continue;

            if (HandcuffRangeField.GetValue(tool) is float range && range < handcuffAssistRange)
                HandcuffRangeField.SetValue(tool, handcuffAssistRange);
        }
    }

    /// <summary>
    /// Nghi phạm / con tin còn sống, chưa bị còng, gần hướng nhìn nhất (trong npcTargetRange và
    /// npcTargetAngle). Trả NPC hoặc Hostage, không có thì null.
    /// </summary>
    private Component FindLookedAtPerson()
    {
        Camera cam = Camera.main;
        if (cam == null)
            return null;

        Component best = null;
        float bestAngle = npcTargetAngle;

        void Consider(Component person)
        {
            Vector3 to = person.transform.position + Vector3.up - cam.transform.position;
            if (to.magnitude > npcTargetRange)
                return;

            float angle = Vector3.Angle(cam.transform.forward, to);
            if (angle <= bestAngle)
            {
                best = person;
                bestAngle = angle;
            }
        }

        foreach (NPC npc in NPC.Active)
            if (npc != null && !npc.IsPolice && !npc.IsDead && !npc.IsRestrained)
                Consider(npc);

        foreach (Hostage hostage in Hostage.Active)
            if (hostage != null && !hostage.IsDead && !hostage.IsRestrained)
                Consider(hostage);

        return best;
    }

    private void ForceSurrenderTarget()
    {
        Component person = FindLookedAtPerson();
        bool done = person is NPC npc ? npc.Surrender()
            : person is Hostage hostage && hostage.Surrender();

        if (person == null)
            Say("Not looking at any suspect / hostage within " + npcTargetRange + " m");
        else
            Say(done ? person.name + " surrendered" : person.name + " could not surrender (may have already surrendered)");
    }

    /// <summary>Còng qua CuffNow (đúng chỗ hạ cánh của còng tay trần và cặp còng), người chơi không phải đưa tay tới.</summary>
    private void CuffLookedAt()
    {
        Component person = FindLookedAtPerson();
        if (person == null)
        {
            Say("Not looking at any suspect / hostage within " + npcTargetRange + " m");
            return;
        }

        bool done = false;
        if (person.TryGetComponent(out NPCCuffable enemy))
            done = enemy.CuffNow();
        else if (person.TryGetComponent(out HostageCuffable hostage))
            done = hostage.CuffNow();

        Say(done ? "Cuffed " + person.name
            : person.name + " cannot be cuffed yet: must surrender first (" + shoutKey + " shout, " + forceSurrenderKey + " force)");
    }

    // ---------- Hô hàng ----------

    private void Shout()
    {
        PlayerShout shout = FindAnyObjectByType<PlayerShout>();
        if (shout == null)
        {
            XROrigin origin = FindAnyObjectByType<XROrigin>();
            GameObject host = origin != null ? origin.gameObject : Camera.main != null ? Camera.main.gameObject : null;
            if (host == null)
            {
                Say("No XR Origin / Main Camera to attach PlayerShout to");
                return;
            }

            shout = host.AddComponent<PlayerShout>();
            Debug.LogWarning("[SimTest] Scene chưa có PlayerShout, đã gắn tạm vào " + host.name +
                             ". Muốn hô được khi đeo kính thì phải Add Component và gán Shout Action.", host);
        }

        int complied = shout.Shout();
        Say(complied < 0 ? "On cooldown, cannot shout yet" : "Shout: " + complied + " surrendered");
    }

    // ---------- Menu lệnh đồng đội ----------

    private void UpdateSquadMenu(Keyboard kb)
    {
        if (squadMenu != null && squadMenu.IsSimOpen)
        {
            if (Pressed(kb, squadMenuKey) || kb.enterKey.wasPressedThisFrame)
            {
                squadMenu.SimConfirm();
                Say("Menu row selected");
            }

            return;
        }

        if (!Pressed(kb, squadMenuKey))
            return;

        if (squadMenu == null)
            squadMenu = FindAnyObjectByType<SquadCommandMenuInput>();

        if (squadMenu == null)
        {
            Say("Scene has no SquadCommandMenuInput (Tools > VR SWAT > Teammate > Create Squad Command Menu)");
            return;
        }

        Say(squadMenu.SimOpen()
            ? "Squad menu: Up / Down arrows, " + squadMenuKey + " or Enter to select"
            : "Could not open menu (see Console)");
    }

    // ---------- Dáng tay ----------

    private void UpdatePosePreview(Keyboard kb)
    {
        if (Pressed(kb, nextPoseKey))
            StepPose(1);

        if (Pressed(kb, previousPoseKey))
            StepPose(-1);

        if (Pressed(kb, poseTriggerKey))
            TogglePoseTrigger();

        if (Pressed(kb, poseItemKey))
            EquipPoseItem();

        if (Pressed(kb, clearPoseKey))
        {
            ClearPosePreview();
            poseIndex = -1;
            Say("Hand pose preview cleared");
        }
    }

    private HandPose PreviewPose => poseIndex >= 0 && poseIndex < handPoses.Count ? handPoses[poseIndex] : null;

    private void StepPose(int step)
    {
        if (handPoses.Count == 0)
        {
            Say("No HandPose assets found (Assets/Hands/Poses)");
            return;
        }

        ClearPosePreview();
        poseIndex = poseIndex < 0
            ? (step > 0 ? 0 : handPoses.Count - 1)
            : (poseIndex + step + handPoses.Count) % handPoses.Count;
        poseTrigger = false;
        ApplyPreview(PreviewPose);
    }

    /// <summary>Áp thẳng dáng lên bàn tay đúng bên của nó, không cần cầm gì.</summary>
    private void ApplyPreview(HandPose pose)
    {
        if (pose == null)
            return;

        HandPoseDriver driver = HandPoseDriver.Find(pose.Handedness);
        if (driver == null)
        {
            Say("This scene has no HandPoseDriver (needs an XR Origin whose hand models have one)");
            return;
        }

        // Chuyển luôn sang tay đó, để T / Y / Space của simulator và phím thả tác động đúng tay.
        chosenHand = pose.Handedness == HandSide.Left ? Hand.Left : Hand.Right;
        previewDriver = driver;
        driver.ApplyPose(pose);
        Say("Pose " + (poseIndex + 1) + "/" + handPoses.Count + ": " + pose.name);
    }

    private void TogglePoseTrigger()
    {
        HandPose pose = PreviewPose;
        if (pose == null || previewDriver == null)
        {
            Say("Pick a pose first (" + previousPoseKey + " / " + nextPoseKey + ")");
            return;
        }

        if (!pose.HasTriggerPose)
        {
            Say(pose.name + " has no trigger pose");
            return;
        }

        poseTrigger = !poseTrigger;
        DestroyTriggerPreview();

        if (poseTrigger)
        {
            // Bản sao tạm có ngón trỏ ở dáng bóp cò (không đụng vào asset gốc).
            triggerPreview = Instantiate(pose);
            for (int i = 0; i < HandJoints.IndexJoints.Length; i++)
                triggerPreview.SetJointRotation(HandJoints.IndexJoints[i], pose.GetTriggerIndexRotation(i));
        }

        previewDriver.ApplyPose(poseTrigger ? triggerPreview : pose);
        Say(pose.name + (poseTrigger ? ": TRIGGER PULLED" : ": grip"));
    }

    private void ClearPosePreview()
    {
        if (previewDriver != null)
        {
            previewDriver.ClearPose();
            previewDriver = null;
        }

        DestroyTriggerPreview();
        poseTrigger = false;

        if (previewItem != null)
        {
            XRGrabInteractable grab = previewItem.GetComponentInChildren<XRGrabInteractable>();
            for (int h = 0; h < 2; h++)
                if (grab != null && GetHeld((Hand)h) == grab)
                    Release((Hand)h);

            Destroy(previewItem);
            previewItem = null;
        }

        // Tay vẫn đang cầm đồ khác thì trả lại dáng của món đó.
        foreach (HandPoseProvider provider in FindObjectsByType<HandPoseProvider>(FindObjectsSortMode.None))
            provider.Refresh();
    }

    private void DestroyTriggerPreview()
    {
        if (triggerPreview != null)
            Destroy(triggerPreview);

        triggerPreview = null;
    }

    /// <summary>
    /// Lấy ra món đồ có HandPoseProvider dùng dáng đang xem và cho tay cầm qua XRI, nên dáng được áp
    /// đúng đường thật. Dáng tay đỡ thì tay kia cầm chính trước.
    /// </summary>
    private void EquipPoseItem()
    {
        HandPose pose = PreviewPose;
        if (pose == null)
        {
            Say("Pick a pose first (" + previousPoseKey + " / " + nextPoseKey + ")");
            return;
        }

        GameObject source = FindPoseItem(pose, out HandSide side, out bool support);
        if (source == null)
        {
            Say(pose.name + ": no prefab / object uses this pose");
            return;
        }

        ClearPosePreview();

        Hand hand = side == HandSide.Left ? Hand.Left : Hand.Right;
        XRBaseInputInteractor it = GetInteractor(hand);
        if (it == null)
        {
            Say("No interactor found for hand " + HandName(hand));
            return;
        }

        previewItem = Instantiate(source, it.transform.position, it.transform.rotation);
        previewItem.SetActive(true);
        XRGrabInteractable grab = previewItem.GetComponentInChildren<XRGrabInteractable>();
        if (grab == null)
        {
            Say(source.name + " has no XRGrabInteractable");
            return;
        }

        chosenHand = hand;
        StartCoroutine(EquipPoseItemRoutine(grab, hand, support));
        Say(pose.name + " on " + source.name + (support ? " (support hand)" : ""));
    }

    private IEnumerator EquipPoseItemRoutine(XRGrabInteractable grab, Hand hand, bool support)
    {
        yield return null;

        if (grab == null)
            yield break;

        if (!support)
        {
            EquipToHand(grab, hand);
            yield break;
        }

        EquipToHand(grab, hand == Hand.Left ? Hand.Right : Hand.Left);
        yield return null;

        XRBaseInputInteractor it = GetInteractor(hand);
        if (grab == null || it == null)
            yield break;

        Release(hand);
        it.StartManualInteraction((IXRSelectInteractable)grab);
    }

    /// <summary>Prefab trong Assets/Prefabs (chỉ Editor), không có thì vật trong scene, đang dùng dáng này.</summary>
    private static GameObject FindPoseItem(HandPose pose, out HandSide side, out bool support)
    {
#if UNITY_EDITOR
        foreach (string guid in UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs" }))
        {
            GameObject prefab = LoadPrefab(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
            if (prefab == null)
                continue;

            foreach (HandPoseProvider provider in prefab.GetComponentsInChildren<HandPoseProvider>(true))
                if (UsesPose(provider, pose, out side, out support))
                    return prefab;
        }
#endif

        foreach (HandPoseProvider provider in FindObjectsByType<HandPoseProvider>(FindObjectsSortMode.None))
            if (UsesPose(provider, pose, out side, out support))
                return provider.gameObject;

        side = pose.Handedness;
        support = false;
        return null;
    }

    private static bool UsesPose(HandPoseProvider provider, HandPose pose, out HandSide side, out bool support)
    {
        // Xét ô cầm chính trước: ô tay đỡ để trống thì GetPose trả lại dáng cầm chính.
        foreach (bool asSupport in new[] { false, true })
        {
            foreach (HandSide s in new[] { HandSide.Left, HandSide.Right })
            {
                if (provider.GetPose(s, asSupport) != pose)
                    continue;

                side = s;
                support = asSupport;
                return true;
            }
        }

        side = pose.Handedness;
        support = false;
        return false;
    }

    // ---------- HUD ----------

    private Vector3 HeadPosition()
    {
        Camera cam = Camera.main;
        return cam != null ? cam.transform.position : transform.position;
    }

    private static string HandName(Hand hand) => hand == Hand.Left ? "LEFT" : "RIGHT";

    private void Say(string text)
    {
        message = text;
        messageUntil = Time.unscaledTime + 3f;
        Debug.Log("[SimTest] " + text);
    }

    private void OnGUI()
    {
        if (!showHud || !IsActive)
            return;

        if (hudStyle == null)
        {
            hudStyle = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.UpperLeft,
                fontSize = 13,
                richText = true,
                wordWrap = false,
                padding = new RectOffset(8, 8, 6, 6)
            };
            hudStyle.normal.textColor = Color.white;
        }

        var sb = new StringBuilder();
        sb.Append("<b>SIM TEST</b>   hand: <b>").Append(HandName(chosenHand)).Append("</b> (").Append(toggleHandKey).Append(")\n");

        XRGrabInteractable held = GetHeld(chosenHand);
        sb.Append("Holding: ").Append(held != null ? held.name : "-").Append('\n');

        GunAmmoManager ammo = held != null ? held.GetComponent<GunAmmoManager>() : null;
        if (ammo != null)
            sb.Append("Ammo: ").Append(ammo.CurrentAmmo).Append('/').Append(ammo.Capacity)
              .Append(ammo.IsChambered ? " +1" : "").Append("   chamber: ").Append(ammo.ChamberStatus).Append('\n');

        VRGrenade grenade = held != null ? held.GetComponent<VRGrenade>() : null;
        if (grenade != null)
            sb.Append("Pin: ").Append(grenade.PinPulled ? "<color=#ff6060>PULLED</color>" : "in").Append('\n');

        if (throwChargeStart >= 0f)
        {
            int bars = Mathf.RoundToInt(Mathf.Clamp01(ThrowCharge()) * 20f);
            sb.Append("Throw power: [").Append(new string('|', bars)).Append(new string('.', 20 - bars)).Append("]\n");
        }

        Component person = FindLookedAtPerson();
        if (person != null)
        {
            bool surrendered = person is NPC n ? n.IsSurrendered : ((Hostage)person).IsSurrendered;
            sb.Append("Looking at: ").Append(person.name).Append(surrendered ? " (surrendered)" : " (not surrendered)");
            if (person.TryGetComponent(out NPCMorale morale))
                sb.Append("   morale ").Append(morale.Morale.ToString("0.00"));
            sb.Append('\n');
        }

        HandPose previewing = PreviewPose;
        if (previewing != null)
            sb.Append("Pose ").Append(poseIndex + 1).Append('/').Append(handPoses.Count).Append(": <b>")
              .Append(previewing.name).Append("</b>").Append(poseTrigger ? " (trigger pulled)" : "").Append('\n');

        sb.Append("Item source: ").Append(preferSceneItems ? "scene first" : "spawn new").Append(" (").Append(sourceModeKey).Append(")")
          .Append("   Infinite ammo: ").Append(infiniteAmmo ? "ON" : "off").Append(" (").Append(infiniteAmmoKey).Append(")\n");

        sb.Append("<color=#a0d0ff>");
        foreach (ItemBinding b in items)
            sb.Append(b.key).Append(' ').Append(b.kind).Append("  ");
        sb.Append('\n')
          .Append(grabLookKey).Append(" grab looked-at item  ").Append(dropKey).Append(" drop\n")
          .Append(throwKey).Append(" throw (hold = farther)  ").Append(pullPinKey).Append(" pull pin\n")
          .Append(reloadKey).Append(" reload  ").Append(cycleKey).Append(" chamber / pump\n")
          .Append("Left mouse: hold = pick lock, click = place charge / detonate / cuff\n")
          .Append(doorKey).Append(" open / close door  ").Append(doorLockKey).Append(" unlock / lock door\n")
          .Append(shoutKey).Append(" shout  ").Append(forceSurrenderKey).Append(" force surrender  ")
          .Append(cuffTargetKey).Append(" cuff looked-at person\n")
          .Append(squadMenuKey).Append(" squad menu (arrows to choose, press again to order)\n")
          .Append(previousPoseKey).Append(" / ").Append(nextPoseKey).Append(" change hand pose  ")
          .Append(poseTriggerKey).Append(" trigger  ").Append(poseItemKey).Append(" hold its item  ")
          .Append(clearPoseKey).Append(" clear\n")
          .Append(cuffKey).Append(" (hold) cuff button  ").Append(hudKey).Append(" hide HUD</color>");

        if (message != null && Time.unscaledTime < messageUntil)
            sb.Append("\n<color=#ffe080>").Append(message).Append("</color>");

        var content = new GUIContent(sb.ToString());
        Vector2 size = hudStyle.CalcSize(content);
        GUI.Box(new Rect(10f, 10f, size.x, size.y), content, hudStyle);
    }
}
#endif
