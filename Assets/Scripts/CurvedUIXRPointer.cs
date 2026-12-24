using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using CurvedUI;
using Unity.XR.CoreUtils;

namespace VRSwat.UI
{
    /// <summary>
    /// Cầu nối giữa tay cầm XR và CurvedUI, dùng được CẢ HAI TAY.
    ///
    /// CurvedUI ở chế độ <c>CUSTOM_RAY</c> chỉ có MỘT tia và MỘT nút bấm dùng chung, nên mỗi frame script
    /// này chọn ra một "tay đang hoạt động" rồi đẩy tia + nút của tay đó vào
    /// <see cref="CurvedUIInputModule.CustomControllerRay"/> / <see cref="CurvedUIInputModule.CustomControllerButtonState"/>.
    ///
    /// Cách chọn tay (chế độ Both):
    ///   1. Tay đang giữ nút bấm thì GIỮ NGUYÊN tay đó cho tới khi nhả (không bị giật sang tay kia giữa lúc bấm).
    ///   2. Chỉ một tay bấm thì tay đó.
    ///   3. Không tay nào bấm: tay nào đang chĩa trúng panel CurvedUI thì tay đó; cả hai cùng trúng
    ///      hoặc không tay nào trúng thì giữ tay đang dùng.
    ///
    /// Tự tạo khi scene có CurvedUI (xem <see cref="Bootstrap"/>), không cần gắn tay.
    /// </summary>
    // PHẢI chạy trước EventSystem (order -1000). CurvedUI so sánh "đang bấm" với "frame trước bấm" để ra
    // sự kiện Pressed/Released; nếu nút được ghi SAU khi EventSystem.Process đã chạy thì hai giá trị luôn
    // bằng nhau, cạnh bấm bị nuốt mất: tia vẫn trỏ trúng (hover) nhưng bấm không ăn.
    [DefaultExecutionOrder(-2000)]
    [AddComponentMenu("VR SWAT/CurvedUI XR Pointer")]
    [DisallowMultipleComponent]
    public class CurvedUIXRPointer : MonoBehaviour
    {
        public enum HandMode
        {
            Both,
            Left,
            Right,
        }

        /// <summary>Dữ liệu của một tay.</summary>
        private class Side
        {
            public readonly InteractorHandedness Handedness;
            public XRBaseInteractor Interactor;
            public InputAction Fallback;

            // Mức "đang di chuyển" của tay (trung bình trượt), dùng để biết người chơi đang cầm tay nào.
            public Ray LastRay;
            public bool HasLastRay;
            public float Motion;

            public Side(InteractorHandedness handedness)
            {
                Handedness = handedness;
            }
        }

        [Header("Tay")]
        [Tooltip("Both = dùng được cả hai tay. Left / Right = chỉ một tay.")]
        [SerializeField] private HandMode hands = HandMode.Both;

        [Tooltip("Interactor tay trái. Để trống sẽ tự tìm (NearFarInteractor / Ray Interactor).")]
        [SerializeField] private XRBaseInteractor leftInteractor;

        [Tooltip("Interactor tay phải. Để trống sẽ tự tìm (NearFarInteractor / Ray Interactor).")]
        [SerializeField] private XRBaseInteractor rightInteractor;

        [Header("Nút bấm")]
        [Tooltip("Để trống thì đọc nút UI Press của chính interactor (chạy cả với XR Device Simulator), " +
                 "cộng trigger của tay làm dự phòng.")]
        [SerializeField] private InputActionProperty leftPressAction;

        [SerializeField] private InputActionProperty rightPressAction;

        [Header("Camera")]
        [Tooltip("Camera dùng để đổi điểm tia chạm panel sang toạ độ UI (Input Camera / World Camera của Canvas). " +
                 "Để trống sẽ lấy camera của XR Origin, không có thì Camera.main. " +
                 "Theo tài liệu CurvedUI, camera sai là nguyên nhân chính khiến bấm lệch chỗ.")]
        [SerializeField] private Camera eventCamera;

        [Header("Khác")]
        [Tooltip("Tự đặt CurvedUI về CUSTOM_RAY lúc Start, khỏi phải nhớ chỉnh trong Inspector.")]
        [SerializeField] private bool forceCustomRayMode = true;

        [Tooltip("In trạng thái ra Console mỗi 3 giây (module, tay đang dùng, nút bấm, vật bị tia chạm).")]
        [SerializeField] private bool debugLog = true;

        [Tooltip("Vẽ hai quả cầu: ĐỎ = chỗ tia chạm collider của panel; XANH = chỗ CurvedUI tính ra rồi ánh xạ ngược " +
                 "lên panel cong. Hai quả không trùng nhau nghĩa là phép ánh xạ của CurvedUI đang lệch.")]
        [SerializeField] private bool showHitMarker = true;

        private Side left;
        private Side right;
        private Side active;

        private int canvasLayerMask;
        private float nextMaskRefresh;
        private float nextReport;
        private float noInteractorSince = -1f;
        private Transform marker;
        private Transform markerMapped;
        private float lastMappingError = -1f;

        /// <summary>
        /// Scene có CurvedUI mà chưa ai thêm script này thì tự tạo một cái, khỏi phải nhớ gắn tay.
        /// Scene không có CurvedUIInputModule thì không làm gì.
        ///
        /// RuntimeInitializeOnLoadMethod chỉ chạy MỘT lần khi bấm Play, còn pointer bị huỷ theo scene cũ, nên phải
        /// nghe thêm sceneLoaded để tạo lại sau khi restart, chết rồi chơi lại hoặc chuyển scene.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            // Project tắt Reload Domain nên event static còn sống qua các lần Play: gỡ trước để không đăng ký trùng.
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            EnsurePointer();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => EnsurePointer();

        private static void EnsurePointer()
        {
            if (FindFirstObjectByType<CurvedUIInputModule>(FindObjectsInactive.Include) == null)
                return;

            if (FindFirstObjectByType<CurvedUIXRPointer>(FindObjectsInactive.Include) != null)
                return;

            new GameObject("CurvedUI XR Pointer (auto)").AddComponent<CurvedUIXRPointer>();
        }

        private void Awake()
        {
            left = new Side(InteractorHandedness.Left) { Interactor = leftInteractor };
            right = new Side(InteractorHandedness.Right) { Interactor = rightInteractor };
            active = hands == HandMode.Left ? left : right;
        }

        private void OnEnable()
        {
            if (left == null)
                Awake();

            SetupFallback(left, leftPressAction, "LeftHand");
            SetupFallback(right, rightPressAction, "RightHand");
        }

        private void OnDisable()
        {
            TearDownFallback(left);
            TearDownFallback(right);

            // Nhả nút để canvas không bị kẹt ở trạng thái đang bấm khi script tắt.
            if (Application.isPlaying && EventSystem.current != null)
            {
                CurvedUIInputModule module = EventSystem.current.GetComponent<CurvedUIInputModule>();

                if (module != null)
                    CurvedUIInputModule.CustomControllerButtonState = false;
            }

            if (marker != null)
                marker.gameObject.SetActive(false);

            if (markerMapped != null)
                markerMapped.gameObject.SetActive(false);
        }

        private void Start()
        {
            if (forceCustomRayMode)
                CurvedUIInputModule.ControlMethod = CurvedUIInputModule.CUIControlMethod.CUSTOM_RAY;

            ForceModuleActive();
            AssignEventCamera();

            Debug.Log("[CurvedUIXRPointer] Đã chạy. Control method = " + CurvedUIInputModule.ControlMethod +
                      ", hands = " + hands + ".", this);
        }

        private void Update()
        {
            Ray leftRay = default;
            Ray rightRay = default;
            bool haveLeft = hands != HandMode.Right && Resolve(left, out leftRay);
            bool haveRight = hands != HandMode.Left && Resolve(right, out rightRay);

            if (!haveLeft && !haveRight)
            {
                WarnNoInteractor();
                return;
            }

            noInteractorSince = -1f;

            TrackMotion(left, haveLeft, leftRay);
            TrackMotion(right, haveRight, rightRay);

            bool leftPressed = haveLeft && IsPressed(left);
            bool rightPressed = haveRight && IsPressed(right);

            ChooseActive(haveLeft, leftRay, leftPressed, haveRight, rightRay, rightPressed);

            Ray ray = active == left ? leftRay : rightRay;
            bool pressed = active == left ? leftPressed : rightPressed;

            CurvedUIInputModule.CustomControllerRay = ray;
            CurvedUIInputModule.CustomControllerButtonState = pressed;

            UpdateMarker(ray);

            if (debugLog && Time.unscaledTime >= nextReport)
                Report(ray, pressed);
        }

        /// <summary>
        /// CurvedUIInputModule kế thừa StandaloneInputModule, nên ShouldActivateModule() của nó chỉ trả về true
        /// khi có chuột di chuyển / chạm màn hình / trục Horizontal-Vertical khác 0. Trên kính thì không có cái nào,
        /// nên module chỉ còn sống nhờ nhánh dự phòng "chưa có module nào" của EventSystem - hễ có thêm một input
        /// module khác được bật (ví dụ XRUIInputModule) là CurvedUI mất quyền xử lý và menu lại chết.
        /// Bật Force Module Active để module luôn được chọn.
        /// </summary>
        private static void ForceModuleActive()
        {
            CurvedUIInputModule module = CurvedUIInputModule.Instance;

            if (module != null && !module.forceModuleActive)
                module.forceModuleActive = true;
        }

        // ===== camera =====

        /// <summary>
        /// CurvedUI đổi điểm tia chạm panel thành toạ độ màn hình của World Camera rồi mới dò nút bấm
        /// (CurvedUIRaycaster.RaycastToCyllinderCanvas). Nếu Canvas dùng nhầm camera (ví dụ có nhiều camera
        /// gắn tag MainCamera) thì tia thấy trúng panel nhưng bấm lệch sang chỗ khác. Gán thẳng camera XR vào
        /// mọi Canvas CurvedUI cho chắc.
        /// </summary>
        private void AssignEventCamera()
        {
            Camera cam = eventCamera;

            if (cam == null)
            {
                XROrigin origin = FindFirstObjectByType<XROrigin>();
                cam = origin != null ? origin.Camera : null;
            }

            if (cam == null)
                cam = Camera.main;

            if (cam == null)
            {
                Debug.LogWarning("[CurvedUIXRPointer] Không tìm thấy camera nào để làm World Camera cho canvas CurvedUI.", this);
                return;
            }

            int tagged = 0;
            foreach (Camera c in Camera.allCameras)
            {
                if (c.CompareTag("MainCamera"))
                    tagged++;
            }

            if (tagged > 1)
            {
                Debug.LogWarning("[CurvedUIXRPointer] Có " + tagged + " camera đang bật gắn tag MainCamera. " +
                                 "Chỉ nên có một (camera của XR Origin), nếu không Camera.main có thể là camera sai.", this);
            }

            foreach (CurvedUISettings settings in FindObjectsByType<CurvedUISettings>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Canvas canvas = settings.GetComponent<Canvas>();

                if (canvas != null && canvas.worldCamera != cam)
                    canvas.worldCamera = cam;
            }

            Debug.Log("[CurvedUIXRPointer] World Camera của canvas CurvedUI = " + cam.name + ".", cam);
        }

        // ===== chọn tay =====

        private void ChooseActive(bool haveLeft, Ray leftRay, bool leftPressed,
                                  bool haveRight, Ray rightRay, bool rightPressed)
        {
            if (hands == HandMode.Left) { active = left; return; }
            if (hands == HandMode.Right) { active = right; return; }

            // Chỉ còn một tay dùng được.
            if (!haveLeft) { active = right; return; }
            if (!haveRight) { active = left; return; }

            bool activePressed = active == left ? leftPressed : rightPressed;

            // 1. Đang giữ nút thì khoá tay đó tới khi nhả.
            if (activePressed)
                return;

            // 2. Tay còn lại vừa bấm.
            if (leftPressed != rightPressed)
            {
                active = leftPressed ? left : right;
                return;
            }

            // 3. Không ai bấm: chỉ xét tay đang chĩa trúng panel.
            bool leftHits = HitsCanvas(leftRay);
            bool rightHits = HitsCanvas(rightRay);

            if (leftHits != rightHits)
            {
                active = leftHits ? left : right;
                return;
            }

            // 4. Cả hai cùng trúng (hoặc cùng trượt): theo tay đang được cử động nhiều hơn. Phải nhỉnh hơn rõ
            //    rệt mới đổi, để hai bàn tay run nhẹ khi đeo kính thật không làm tia nhảy qua lại. Với XR Device
            //    Simulator chỉ tay đang điều khiển mới di chuyển nên đổi tay ngay khi bạn bắt đầu rê chuột.
            Side other = active == left ? right : left;

            if (other.Motion > MotionSwitchMin && other.Motion > active.Motion * MotionSwitchRatio)
                active = other;
        }

        private const float MotionSwitchMin = 0.4f;   // độ/frame (đã quy đổi), dưới mức này coi như đứng yên
        private const float MotionSwitchRatio = 2f;

        private static void TrackMotion(Side side, bool have, Ray ray)
        {
            if (!have)
            {
                side.HasLastRay = false;
                side.Motion *= 0.9f;
                return;
            }

            if (side.HasLastRay)
            {
                float angle = Vector3.Angle(side.LastRay.direction, ray.direction);
                float move = Vector3.Distance(side.LastRay.origin, ray.origin) * 100f; // 1 cm ~ 1 điểm
                side.Motion = Mathf.Lerp(side.Motion, angle + move, 0.25f);
            }

            side.LastRay = ray;
            side.HasLastRay = true;
        }

        private bool HitsCanvas(Ray ray)
        {
            RefreshCanvasMask();
            return canvasLayerMask != 0 && Physics.Raycast(ray, out _, 100f, canvasLayerMask, QueryTriggerInteraction.Ignore);
        }

        /// <summary>Layer của mọi canvas CurvedUI (panel được CurvedUI chuyển sang layer UI lúc chạy).</summary>
        private void RefreshCanvasMask()
        {
            if (Time.unscaledTime < nextMaskRefresh)
                return;

            nextMaskRefresh = Time.unscaledTime + 1f;
            int mask = 0;

            foreach (CurvedUISettings settings in FindObjectsByType<CurvedUISettings>(FindObjectsSortMode.None))
                mask |= 1 << settings.gameObject.layer;

            canvasLayerMask = mask;
        }

        // ===== tia + nút =====

        private bool Resolve(Side side, out Ray ray)
        {
            ray = default;
            XRBaseInteractor interactor = side.Interactor;

            if (interactor == null || !interactor.isActiveAndEnabled)
            {
                interactor = FindInteractor(side.Handedness);
                side.Interactor = interactor;
            }

            if (interactor == null)
                return false;

            if (interactor is IXRRayProvider provider)
            {
                Transform origin = provider.GetOrCreateRayOrigin();

                if (origin != null)
                {
                    ray = new Ray(origin.position, origin.forward);
                    return true;
                }
            }

            Transform attach = interactor.GetAttachTransform(null);
            Transform t = attach != null ? attach : interactor.transform;
            ray = new Ray(t.position, t.forward);
            return true;
        }

        private bool IsPressed(Side side)
        {
            InputActionProperty property = side == left ? leftPressAction : rightPressAction;

            if (HasBinding(property))
                return property.action.IsPressed();

            // Mặc định: đọc đúng nút UI Press mà chính interactor đang dùng (chạy cả với XR Device Simulator),
            // cộng thêm trigger của tay làm dự phòng.
            return ReadInteractorUIPress(side.Interactor) || (side.Fallback != null && side.Fallback.IsPressed());
        }

        private static bool ReadInteractorUIPress(XRBaseInteractor interactor)
        {
            if (interactor is NearFarInteractor nearFar)
                return nearFar.uiPressInput != null && nearFar.uiPressInput.ReadIsPerformed();

            if (interactor is XRRayInteractor ray)
                return ray.uiPressInput != null && ray.uiPressInput.ReadIsPerformed();

            return false;
        }

        private static XRBaseInteractor FindInteractor(InteractorHandedness handedness)
        {
            XRBaseInteractor[] all = FindObjectsByType<XRBaseInteractor>(FindObjectsSortMode.None);
            XRBaseInteractor fallback = null;

            for (int i = 0; i < all.Length; i++)
            {
                XRBaseInteractor candidate = all[i];

                if (candidate == null || !candidate.isActiveAndEnabled || candidate.handedness != handedness)
                    continue;

                // Ưu tiên interactor có tia thật (NearFarInteractor, XRRayInteractor), bỏ qua Direct/Poke
                // vì attach point của chúng nằm ở lòng bàn tay, hướng không đáng tin.
                if (candidate is IXRRayProvider)
                    return candidate;

                if (fallback == null)
                    fallback = candidate;
            }

            return fallback;
        }

        private static void SetupFallback(Side side, InputActionProperty custom, string hand)
        {
            if (HasBinding(custom))
            {
                custom.action.Enable();
                return;
            }

            side.Fallback = new InputAction("CurvedUI Press " + hand, InputActionType.Button,
                "<XRController>{" + hand + "}/triggerPressed");
            side.Fallback.Enable();
        }

        private static void TearDownFallback(Side side)
        {
            if (side == null || side.Fallback == null)
                return;

            side.Fallback.Disable();
            side.Fallback.Dispose();
            side.Fallback = null;
        }

        /// <summary>
        /// InputActionProperty để trống trong Inspector vẫn trả về action rỗng chứ không phải null,
        /// nên phải xét số binding mới biết có gán gì không.
        /// </summary>
        private static bool HasBinding(InputActionProperty property)
        {
            return property.action != null && property.action.bindings.Count > 0;
        }

        // ===== debug =====

        private void WarnNoInteractor()
        {
            if (noInteractorSince < 0f)
            {
                noInteractorSince = Time.unscaledTime;
                return;
            }

            if (Time.unscaledTime - noInteractorSince > 2f && Time.unscaledTime >= nextReport)
            {
                nextReport = Time.unscaledTime + 5f;
                Debug.LogWarning("[CurvedUIXRPointer] Không tìm thấy interactor nào (hands = " + hands +
                                 "). Kéo NearFarInteractor / Ray Interactor của tay vào ô Left / Right Interactor.", this);
            }
        }

        private void UpdateMarker(Ray ray)
        {
            lastMappingError = -1f;

            if (!showHitMarker)
            {
                if (marker != null) marker.gameObject.SetActive(false);
                if (markerMapped != null) markerMapped.gameObject.SetActive(false);
                return;
            }

            if (marker == null) marker = CreateMarker("CurvedUI Hit Marker (đỏ = collider)", Color.red, 0.03f);
            if (markerMapped == null) markerMapped = CreateMarker("CurvedUI Mapped Marker (xanh = CurvedUI tính)", Color.green, 0.02f);

            RefreshCanvasMask();
            RaycastHit info = default;
            bool hit = canvasLayerMask != 0 &&
                       Physics.Raycast(ray, out info, 100f, canvasLayerMask, QueryTriggerInteraction.Ignore);

            marker.gameObject.SetActive(hit);
            markerMapped.gameObject.SetActive(false);

            if (!hit)
                return;

            marker.position = info.point;

            // Round-trip: tia -> toạ độ trên canvas phẳng (cách CurvedUI dò nút) -> điểm tương ứng trên panel cong.
            CurvedUISettings settings = info.collider.GetComponentInParent<CurvedUISettings>();

            if (settings != null &&
                settings.GetComponent<CurvedUIRaycaster>() != null &&
                settings.RaycastToCanvasSpace(ray, out Vector2 onCanvas))
            {
                Vector3 mapped = settings.CanvasToCurvedCanvas(new Vector3(onCanvas.x, onCanvas.y, 0f));
                markerMapped.position = mapped;
                markerMapped.gameObject.SetActive(true);
                lastMappingError = Vector3.Distance(mapped, info.point);
            }
        }

        private static Transform CreateMarker(string name, Color color, float size)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.transform.localScale = Vector3.one * size;
            Destroy(go.GetComponent<Collider>());

            Renderer r = go.GetComponent<Renderer>();
            Shader unlit = Shader.Find("Sprites/Default");
            if (unlit != null)
                r.material = new Material(unlit);
            r.material.color = color;
            return go.transform;
        }

        private void Report(Ray ray, bool pressed)
        {
            nextReport = Time.unscaledTime + 3f;
            EventSystem es = EventSystem.current;
            string module = es != null && es.currentInputModule != null
                ? es.currentInputModule.GetType().Name
                : "(không có)";

            string hover = "-";
            if (es != null && es.currentInputModule is PointerInputModule pim)
            {
                // GetLastPointerEventData là protected; chỉ dùng cho log debug nên gọi qua reflection.
                MethodInfo getLast = typeof(PointerInputModule).GetMethod("GetLastPointerEventData",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                PointerEventData data = getLast?.Invoke(pim, new object[] { PointerInputModule.kMouseLeftId }) as PointerEventData;

                if (data != null && data.pointerCurrentRaycast.gameObject != null)
                    hover = data.pointerCurrentRaycast.gameObject.name;
            }

            string physical = "-";
            string camName = "-";
            RefreshCanvasMask();
            if (canvasLayerMask != 0 && Physics.Raycast(ray, out RaycastHit info, 100f, canvasLayerMask))
            {
                physical = info.collider.name + " @ " + info.point;
                Canvas hitCanvas = info.collider.GetComponentInParent<Canvas>();
                if (hitCanvas != null && hitCanvas.worldCamera != null)
                    camName = hitCanvas.worldCamera.name;
            }

            string mapping = lastMappingError < 0f ? "-" : (lastMappingError * 100f).ToString("0.0") + " cm";
            string hand = active == left ? "Left" : "Right";

            Debug.Log("[CurvedUIXRPointer] module = " + module + ", tay = " + hand + ", bấm = " + pressed +
                      ", UI dưới tia = " + hover + ", collider chạm = " + physical +
                      ", event camera = " + camName + ", lệch ánh xạ = " + mapping + ".", this);
        }
    }
}
