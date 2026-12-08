using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

namespace VRSwat.Mission
{
    /// <summary>
    /// Luồng thua của màn chơi: người chơi, đồng đội hoặc con tin chết (bất kể ai bắn / nổ) thì sau vài giây
    /// hiện bảng MISSION FAILED trước mặt với ba nút Try Again, Return Hub, Quit.
    ///
    /// Lúc bảng hiện: người chơi bất tử, hết di chuyển, buông đồ đang cầm (đang cầm súng thì tia tay không bấm
    /// được UI) và không nhặt lại được. Mọi thứ trở lại bình thường khi scene được tải lại.
    ///
    /// Dựng bằng Tools &gt; VR SWAT &gt; Main Scene &gt; Setup Game Over.
    /// </summary>
    [AddComponentMenu("VR SWAT/Game Over Menu")]
    [DisallowMultipleComponent]
    public class GameOverMenu : MonoBehaviour
    {
        // Lớp phủ tối lúc chết của SwatPlayerHealth ở 1000: bảng và tia tay phải vẽ sau nó.
        public const int SortingOrder = 1100;

        [Header("UI")]
        [SerializeField] GameObject panel;           // Canvas World Space, tắt sẵn trong scene
        [SerializeField] TMP_Text reasonText;
        [SerializeField] TMP_Text statusText;

        [Header("Scene")]
        [SerializeField] string hubScene = "Hub";

        [Header("Thời gian chờ trước khi hiện bảng (giây)")]
        [Tooltip("Người chơi chết: chờ màn hình tối xong (SwatPlayerHealth mất 2.5 s).")]
        [SerializeField, Min(0f)] float playerDeathDelay = 2.8f;
        [Tooltip("Đồng đội / con tin chết: chờ để người chơi kịp thấy chuyện gì xảy ra.")]
        [SerializeField, Min(0f)] float allyDeathDelay = 2f;

        [Header("Vị trí bảng")]
        [SerializeField, Min(0.5f)] float distance = 1.8f;

        bool loading;

        /// <summary>Màn đã thua (bảng đã hoặc sắp hiện).</summary>
        public bool IsFailed { get; private set; }

        void OnEnable()
        {
            SwatPlayerHealth.Died += OnPlayerDied;
            Teammate.Died += OnTeammateDied;
            Hostage.AnyDied += OnHostageDied;
        }

        void OnDisable()
        {
            SwatPlayerHealth.Died -= OnPlayerDied;
            Teammate.Died -= OnTeammateDied;
            Hostage.AnyDied -= OnHostageDied;
        }

        void OnPlayerDied(SwatPlayerHealth player) => Fail("YOU WERE KILLED IN ACTION", playerDeathDelay);
        void OnTeammateDied(Teammate teammate) => Fail("OFFICER DOWN  //  TEAMMATE KILLED", allyDeathDelay);
        void OnHostageDied(Hostage hostage) => Fail("A HOSTAGE WAS KILLED", allyDeathDelay);

        /// <summary>Thua màn. Chỉ lý do đầu tiên được tính.</summary>
        public void Fail(string reason, float delay = 0f)
        {
            if (IsFailed) return;
            IsFailed = true;
            if (reasonText) reasonText.text = reason;
            StartCoroutine(ShowAfter(delay));
        }

        IEnumerator ShowAfter(float delay)
        {
            yield return new WaitForSecondsRealtime(delay);
            LockPlayer();
            PlaceInFrontOfPlayer();
            panel.SetActive(true);
        }

        static void LockPlayer()
        {
            if (SwatPlayerHealth.Instance) SwatPlayerHealth.Instance.Invulnerable = true;

            foreach (var move in FindObjectsByType<LocomotionProvider>(FindObjectsSortMode.None))
                move.enabled = false;

            foreach (var interactor in FindObjectsByType<XRBaseInteractor>(FindObjectsSortMode.None))
            {
                if (interactor is XRSocketInteractor) continue;     // đồ đang cài trên người thì để yên
                if (interactor.interactionManager)
                    interactor.interactionManager.CancelInteractorSelection((IXRSelectInteractor)interactor);
                interactor.interactionLayers = 0;                   // không nhặt lại được, UI không bị ảnh hưởng
                if (interactor is NearFarInteractor nearFar)
                {
                    nearFar.enableFarCasting = true;
                    nearFar.enableUIInteraction = true;
                }
            }

            // Tia tay vẽ đè lên lớp phủ tối, không thì gần như không thấy
            var player = SwatPlayerHealth.Instance;
            if (!player) return;
            foreach (var line in player.transform.root.GetComponentsInChildren<LineRenderer>(true))
                line.sortingOrder = SortingOrder + 1;
        }

        // Ngang tầm mắt, thẳng hướng đang nhìn. Có tường chắn thì kéo lại gần và thu nhỏ theo.
        void PlaceInFrontOfPlayer()
        {
            var cam = Camera.main;
            if (!cam) return;

            Transform eye = cam.transform;
            Vector3 forward = Vector3.ProjectOnPlane(eye.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.ProjectOnPlane(eye.up, Vector3.up);
            forward.Normalize();

            float d = distance;
            Transform rig = eye.root;
            foreach (var hit in Physics.SphereCastAll(eye.position, 0.15f, forward, distance,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance <= 0f || hit.transform.IsChildOf(rig)) continue;
                d = Mathf.Min(d, hit.distance);
            }
            d = Mathf.Max(d, 0.6f);

            Transform t = panel.transform;
            t.SetPositionAndRotation(eye.position + forward * d, Quaternion.LookRotation(forward));
            t.localScale *= d / distance;

            var canvas = panel.GetComponent<Canvas>();
            if (canvas) canvas.worldCamera = cam;
        }

        // ---------- Nút ----------

        public void TryAgain() => Load(SceneManager.GetActiveScene().name);
        public void ReturnHub() => Load(hubScene);

        public void Quit()
        {
            if (loading) return;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        void Load(string scene)
        {
            if (loading) return;

            if (!Application.CanStreamedLevelBeLoaded(scene))
            {
                Debug.LogError($"[GameOverMenu] Scene '{scene}' không có trong Build Settings.", this);
                if (statusText) statusText.text = $"ERROR // SCENE NOT FOUND: {scene.ToUpperInvariant()}";
                return;
            }

            loading = true;
            if (statusText) statusText.text = "LOADING...";
            SceneManager.LoadSceneAsync(scene);
        }
    }
}
