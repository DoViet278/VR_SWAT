using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using VRSwat.Doors;
using VRSwat.Tutorial;

/// <summary>Nút trên tay cầm VR dùng để hô hàng.</summary>
public enum ShoutButton
{
    [InspectorName("Secondary Button (B / Y)")] SecondaryButton,
    [InspectorName("Primary Button (A / X)")] PrimaryButton,
    [InspectorName("Thumbstick Click")] ThumbstickClick,
    Trigger,
    Grip,
    [InspectorName("Không dùng nút tay cầm")] None,
}

/// <summary>Tay nào bấm được nút hô.</summary>
public enum ShoutHand
{
    [InspectorName("Tay phải (B)")] Right,
    [InspectorName("Tay trái (Y)")] Left,
    [InspectorName("Cả hai tay (B / Y)")] Both,
}

/// <summary>
/// Người chơi hô hàng ("Police! Drop your weapon!") giống phím F trong SWAT 4.
/// Gắn lên XR Origin (hoặc Main Camera). Mỗi lần hô: NPC nghe được sẽ tụt morale và xét đầu hàng
/// (xem NPCMorale.ReceiveComplianceOrder). NPC chưa đủ sợ thì phớt lờ và giao chiến.
///
/// Quy ước nút trong game: <b>B (nút phụ TAY PHẢI) = hô hàng</b>, còn Y (nút phụ tay trái) = menu mở cửa
/// (<see cref="DoorActionMenuInput"/>). Hai nút tách hẳn nhau nên không ai phải nhường ai.
///
/// Đầu vào, theo thứ tự ưu tiên:
/// - Nút tay cầm: mặc định <b>B (nút phụ tay phải)</b>, không cần bind gì thêm — tự tạo binding
///   <c>&lt;XRController&gt;{RightHand}/secondaryButton</c>. Đổi nút / đổi tay bằng hai ô Shout Button, Shout Hand.
/// - Action riêng (ô Shout Action): gán vào thì dùng action đó thay cho binding mặc định.
/// - Phím F khi test trong Editor.
///
/// Có thể gọi Shout() từ script khác (vd. nhận diện giọng nói).
///
/// Scene chưa có component này thì vào Play sẽ tự gắn vào XR Origin / Main Camera, nên nút B hô được ngay.
/// Muốn chỉnh thông số thì Add Component vào XR Origin (bản tự gắn sẽ không sinh ra nữa).
/// </summary>
[AddComponentMenu("VR SWAT/Player Shout")]
[DisallowMultipleComponent]
public class PlayerShout : MonoBehaviour
{
    [Header("Input")]
    [Tooltip("Nút trên tay cầm để hô hàng. Mặc định B (nút phụ).")]
    [SerializeField] private ShoutButton _shoutButton = ShoutButton.SecondaryButton;
    [Tooltip("Tay nào bấm được nút hô. Mặc định CHỈ tay phải (nút B) — nút Y tay trái để dành cho menu mở cửa.")]
    [SerializeField] private ShoutHand _shoutHand = ShoutHand.Right;
    [Tooltip("Action nút bấm để hô. Gán vào thì dùng thay cho nút mặc định ở trên.")]
    [SerializeField] private InputActionProperty _shoutAction;
    [Tooltip("Cho phép bấm phím F để hô (test không cần kính).")]
    [SerializeField] private bool _keyboardF = true;
    [Tooltip("Chỉ cần bật khi đặt nút hô trùng nút menu mở cửa (vd. cho hô bằng cả hai tay): lúc đó đang mở " +
             "hoặc đang trỏ vào menu cửa thì không hô. Giữ đúng quy ước B phải / Y trái thì để tắt.")]
    [SerializeField] private bool _skipWhileDoorMenu;

    [Header("Shout")]
    [Tooltip("Điểm phát tiếng hô (đầu người chơi). Trống: Main Camera, không có thì transform này.")]
    [SerializeField] private Transform _mouth;
    [Tooltip("NPC trong bán kính này và không bị chắn thì nghe thấy.")]
    [SerializeField] private float _radius = 15f;
    [Tooltip("Trong bán kính này nghe thấy kể cả qua tường / cửa.")]
    [SerializeField] private float _throughWallsRadius = 5f;
    [Tooltip("Giây giữa hai lần hô. Bằng độ dài clip câu hô (1.5 s) để lần hô nào được tính cũng có tiếng.")]
    [SerializeField] private float _cooldown = 1.5f;

    [Header("Phản hồi")]
    [Tooltip("Rung tay cầm mỗi lần hô. 0 = tắt.")]
    [SerializeField, Range(0f, 1f)] private float _haptic = 0.25f;
    [SerializeField] private float _hapticDuration = 0.06f;

    private float _nextShout;
    private InputAction _fallbackLeft, _fallbackRight;

    /// <summary>
    /// Mỗi lần hô: (vị trí miệng, bán kính nghe, bán kính nghe xuyên tường). Dành cho script ngoài (HUD, tutorial...);
    /// Enemy và Hostage nhận lệnh hô qua Compliance.Order chứ không nghe event này, để không bị tính hai lần.
    /// </summary>
    public static event System.Action<Vector3, float, float> Shouted;

    /// <summary>Nút tay cầm đang dùng để hô (Editor chỉnh được lúc chạy, vd. SimulatorTestHelper).</summary>
    public ShoutButton Button { get => _shoutButton; set { _shoutButton = value; RebuildFallbacks(); } }

    /// <summary>Tay nào bấm được nút hô.</summary>
    public ShoutHand Hand { get => _shoutHand; set { _shoutHand = value; RebuildFallbacks(); } }

    private void OnEnable()
    {
        _shoutAction.action?.Enable();
        RebuildFallbacks();
    }

    private void OnDisable()
    {
        DisposeFallbacks();
    }

    private void Update()
    {
        bool pressed = _shoutAction.action != null && _shoutAction.action.WasPressedThisFrame();
        XRNode hand = XRNode.RightHand;

        if (!pressed && _fallbackRight != null && _fallbackRight.WasPressedThisFrame()) pressed = true;
        if (!pressed && _fallbackLeft != null && _fallbackLeft.WasPressedThisFrame())
        {
            pressed = true;
            hand = XRNode.LeftHand;
        }
        if (!pressed && _keyboardF && Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame) pressed = true;

        if (!pressed) return;
        if (_skipWhileDoorMenu && DoorMenuBusy()) return; // nút B lúc này là của menu mở cửa
        if (Shout() >= 0 && _haptic > 0f) PlayerCuffInput.Haptic(hand, _haptic, _hapticDuration);
    }

    /// <summary>Hô hàng. Trả số NPC đầu hàng (-1 nếu đang cooldown).</summary>
    public int Shout()
    {
        if (Time.time < _nextShout) return -1;
        _nextShout = Time.time + _cooldown;

        Transform mouth = _mouth != null ? _mouth : Camera.main != null ? Camera.main.transform : transform;
        PlayerVoice.Say(ArmedSuspectNear(mouth.position) ? VoiceLine.ShoutArmed : VoiceLine.ShoutCompliance);

        ObserverManager.InvokeEvent(CONST.PLAYER_SHOUT, mouth.position);
        Shouted?.Invoke(mouth.position, _radius, _throughWallsRadius);
        NPCHearing.Report(mouth.position, _radius, NoiseType.Shout, PlayerRig.Player);
        return Compliance.Order(mouth.position, _radius, _throughWallsRadius,
            issuer: GameObject.FindWithTag(NPCTags.Player)); // nghi phạm + con tin
    }

    /// <summary>Có nghi phạm đang cầm súng trong tầm hô: hô "bỏ súng" thay vì "giơ tay".</summary>
    private bool ArmedSuspectNear(Vector3 from)
    {
        foreach (NPC npc in NPC.Active)
            if (npc != null && npc.Team == Team.Suspect && (npc.transform.position - from).sqrMagnitude <= _radius * _radius &&
                npc.TryGetComponent(out NPCWeaponHolder holder) && holder.HasWeapon)
                return true;
        return false;
    }

    // ---------- Nút mặc định trên tay cầm ----------

    /// <summary>
    /// Ô Shout Action trống thì tự tạo binding tới nút đã chọn (mặc định B tay phải), để đeo kính vào là hô được
    /// mà không phải bind gì trong Input Actions.
    /// </summary>
    private void RebuildFallbacks()
    {
        DisposeFallbacks();
        if (_shoutButton == ShoutButton.None || HasBinding(_shoutAction)) return;

        string control = ControlOf(_shoutButton);
        if (_shoutHand != ShoutHand.Left)
            _fallbackRight = MakeFallback("ShoutRight", $"<XRController>{{RightHand}}/{control}");
        if (_shoutHand != ShoutHand.Right)
            _fallbackLeft = MakeFallback("ShoutLeft", $"<XRController>{{LeftHand}}/{control}");
    }

    private void DisposeFallbacks()
    {
        _fallbackRight?.Disable();
        _fallbackRight?.Dispose();
        _fallbackRight = null;

        _fallbackLeft?.Disable();
        _fallbackLeft?.Dispose();
        _fallbackLeft = null;
    }

    private static InputAction MakeFallback(string name, string path)
    {
        InputAction action = new InputAction(name, InputActionType.Button, path);
        action.Enable();
        return action;
    }

    private static bool HasBinding(InputActionProperty property)
    {
        InputAction action = property.action;
        return action != null && (action.bindings.Count > 0 || property.reference != null);
    }

    private static string ControlOf(ShoutButton button) => button switch
    {
        ShoutButton.PrimaryButton => "primaryButton",
        ShoutButton.ThumbstickClick => "primary2DAxisClick",
        ShoutButton.Trigger => "triggerPressed",
        ShoutButton.Grip => "gripPressed",
        _ => "secondaryButton",
    };

    private static bool DoorMenuBusy() => DoorActionMenu.Open != null || DoorActionMenuInput.PromptedDoor != null;

    // ---------- Tự gắn vào rig ----------

    /// <summary>
    /// Scene chưa có PlayerShout thì gắn một cái vào XR Origin (hoặc Main Camera) lúc vào Play, để nút B hô được
    /// ngay mà không phải sửa scene. Trong scene đã có sẵn component thì hàm này không làm gì.
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void EnsureInScene()
    {
        if (FindAnyObjectByType<PlayerShout>(FindObjectsInactive.Include) != null) return;

        XROrigin origin = FindAnyObjectByType<XROrigin>();
        GameObject host = origin != null ? origin.gameObject : Camera.main != null ? Camera.main.gameObject : null;
        if (host == null) return;

        host.AddComponent<PlayerShout>();
    }
}
