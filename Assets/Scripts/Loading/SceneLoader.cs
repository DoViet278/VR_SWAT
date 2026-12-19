using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace VRSwat
{
    /// <summary>
    /// Chỗ duy nhất để chuyển scene. Tự dựng khi gọi <see cref="Load"/>, không cần đặt vào scene nào.
    ///
    /// Trình tự: warmup shader + nạp nền tới 90% (scene cũ vẫn hiện) -> tối dần -> kích hoạt scene mới
    /// -> chờ các frame đầu nặng nề qua đi -> sáng dần. Bước kích hoạt chạy trên main thread nên kính
    /// chắc chắn đứng hình một lúc; lúc đó hình đứng là màu đen nên không gây chóng mặt.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public class SceneLoader : MonoBehaviour
    {
        const float FadeOutTime = 0.3f;
        const float FadeInTime = 0.5f;

        // Scene mới coi là chạy êm khi có 3 frame liền dưới 50 ms; quá 1.5 s thì sáng lên luôn.
        const float SmoothFrame = 0.05f;
        const int SmoothFramesNeeded = 3;
        const float MaxSettleTime = 1.5f;

        // Nửa cạnh hộp đen bao quanh đầu: phải lớn hơn near clip của camera.
        const float BoxHalfSize = 1f;

        static readonly int ColorId = Shader.PropertyToID("_Color");
        static SceneLoader instance;

        MeshRenderer box;
        Material boxMaterial;
        Mesh boxMesh;
        float alpha;
        bool loading;

        /// <summary>
        /// Chuyển sang <paramref name="scene"/>. Trả về false nếu scene không có trong Build Settings.
        /// Đang chuyển dở thì lời gọi sau bị bỏ qua.
        /// </summary>
        /// <param name="onProgress">Nhận tiến độ 0..1 mỗi frame, chỉ gọi khi scene cũ còn sống.</param>
        public static bool Load(string scene, Action<float> onProgress = null)
        {
            if (!Application.CanStreamedLevelBeLoaded(scene))
            {
                Debug.LogError($"[SceneLoader] Scene '{scene}' không có trong Build Settings.");
                return false;
            }

            if (!instance)
            {
                var go = new GameObject("Scene Loader");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<SceneLoader>();
            }

            if (instance.loading) return true;
            instance.StopAllCoroutines();   // có thể vẫn đang sáng dần từ lần chuyển trước
            instance.StartCoroutine(instance.LoadRoutine(scene, onProgress));
            return true;
        }

        void Awake()
        {
            var source = Resources.Load<Material>("SceneFade");
            if (!source)
            {
                Debug.LogError("[SceneLoader] Thiếu Resources/SceneFade.mat, chuyển scene sẽ không có fade.", this);
                return;
            }

            boxMaterial = new Material(source);
            boxMesh = BuildBox();
            var go = new GameObject("Fade Box", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = boxMesh;
            box = go.GetComponent<MeshRenderer>();
            box.sharedMaterial = boxMaterial;
            box.shadowCastingMode = ShadowCastingMode.Off;
            box.receiveShadows = false;
            box.allowOcclusionWhenDynamic = false;
            box.sortingOrder = short.MaxValue;   // trên màn chết (1000) và bảng kết quả (1100)
            box.enabled = false;
        }

        void OnDestroy()
        {
            if (boxMaterial) Destroy(boxMaterial);
            if (boxMesh) Destroy(boxMesh);
        }

        IEnumerator LoadRoutine(string scene, Action<float> onProgress)
        {
            loading = true;
            onProgress?.Invoke(0f);

            // Warmup phải nạp asset trước khi có scene chờ kích hoạt: allowSceneActivation = false
            // làm nghẽn mọi lệnh nạp bất đồng bộ khác xếp sau nó.
            yield return ShaderWarmup.Begin();

            // Mặc định là BelowNormal: Unity chỉ dành vài ms mỗi frame cho việc nạp nền nên scene lớn
            // nạp rất chậm. Lúc này người chơi chỉ đứng chờ nên cho High.
            var previousPriority = Application.backgroundLoadingPriority;
            Application.backgroundLoadingPriority = ThreadPriority.High;

            AsyncOperation op = SceneManager.LoadSceneAsync(scene);
            if (op != null)
            {
                op.allowSceneActivation = false;

                // progress dừng ở 0.9 cho tới khi được phép kích hoạt
                while (op.progress < 0.9f || !ShaderWarmup.IsDone)
                {
                    onProgress?.Invoke(Mathf.Clamp01(op.progress / 0.9f));
                    yield return null;
                }
                onProgress?.Invoke(1f);

                yield return Fade(1f, FadeOutTime);
                yield return null;   // chắc chắn frame đen hoàn toàn đã lên kính

                op.allowSceneActivation = true;
                while (!op.isDone) yield return null;
            }

            // Từ đây scene mới đã chạy: cho phép chuyển scene tiếp, kể cả khi chưa sáng lên xong.
            Application.backgroundLoadingPriority = previousPriority;
            loading = false;

            if (op != null)
            {
                yield return SceneStartDelay.WaitForFirstFrame();
                yield return WaitUntilSmooth();
            }

            yield return Fade(0f, FadeInTime);
        }

        static IEnumerator WaitUntilSmooth()
        {
            float deadline = Time.realtimeSinceStartup + MaxSettleTime;
            int smooth = 0;
            while (smooth < SmoothFramesNeeded && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                smooth = Time.unscaledDeltaTime < SmoothFrame ? smooth + 1 : 0;
            }
        }

        IEnumerator Fade(float target, float duration)
        {
            while (!Mathf.Approximately(alpha, target))
            {
                // Bảng kết quả dừng timeScale nên dùng thời gian thực. Chặn trên để một frame giật
                // không làm fade nhảy thẳng tới đích.
                float step = Mathf.Min(Time.unscaledDeltaTime, SmoothFrame) / duration;
                alpha = Mathf.MoveTowards(alpha, target, step);
                yield return null;
            }
        }

        // Chạy sau mọi script khác: scene mới vừa lên là hộp đen bám ngay camera mới trước khi frame đầu được vẽ.
        void LateUpdate()
        {
            if (!box) return;

            Camera eye = alpha > 0f ? Camera.main : null;
            box.enabled = eye;
            if (!eye) return;

            box.transform.position = eye.transform.position;
            box.gameObject.layer = FirstVisibleLayer(TopCamera(eye));
            boxMaterial.SetColor(ColorId, new Color(0f, 0f, 0f, alpha));
        }

        // Bảng kết quả vẽ bằng một overlay camera sau camera mắt: hộp đen phải nằm ở camera cuối mới che được nó.
        static Camera TopCamera(Camera eye)
        {
            if (!eye.TryGetComponent(out UniversalAdditionalCameraData data) || data.renderType != CameraRenderType.Base)
                return eye;

            var stack = data.cameraStack;
            for (int i = (stack?.Count ?? 0) - 1; i >= 0; i--)
                if (stack[i] && stack[i].isActiveAndEnabled) return stack[i];
            return eye;
        }

        static int FirstVisibleLayer(Camera cam)
        {
            for (int layer = 0; layer < 32; layer++)
                if ((cam.cullingMask & (1 << layer)) != 0) return layer;
            return 0;
        }

        // Shader tắt culling nên không cần để ý chiều tam giác.
        static Mesh BuildBox()
        {
            const float h = BoxHalfSize;
            var mesh = new Mesh { name = "Scene Fade Box" };
            mesh.vertices = new[]
            {
                new Vector3(-h, -h, -h), new Vector3(h, -h, -h), new Vector3(h, h, -h), new Vector3(-h, h, -h),
                new Vector3(-h, -h, h), new Vector3(h, -h, h), new Vector3(h, h, h), new Vector3(-h, h, h)
            };
            mesh.triangles = new[]
            {
                0, 1, 2, 0, 2, 3,   4, 5, 6, 4, 6, 7,
                0, 1, 5, 0, 5, 4,   3, 2, 6, 3, 6, 7,
                0, 3, 7, 0, 7, 4,   1, 2, 6, 1, 6, 5
            };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
