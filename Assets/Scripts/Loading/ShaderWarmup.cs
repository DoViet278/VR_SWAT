using System.Collections;
using System.IO;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace VRSwat
{
    /// <summary>
    /// Biên dịch trước shader/PSO để lần đầu thấy một vật không bị giật.
    ///
    /// Dữ liệu là file Assets/Resources/GraphicsStates/{nền tảng}.graphicsstate (Quest: Android.graphicsstate),
    /// ghi lại từ chính thiết bị. Chưa có file thì bỏ qua warmup, game vẫn chạy bình thường.
    ///
    /// Cách ghi: khi chưa có file, Development Build tự ghi trong lúc chơi và lưu vào
    /// persistentDataPath mỗi khi app bị tạm dừng (bấm nút Meta). Chơi hết các scene, kéo file về
    /// thư mục trên rồi build lại. Muốn ghi lại (đổi shader, material, thiết lập URP) thì xoá file đó trước.
    /// </summary>
    public static class ShaderWarmup
    {
        static string FileName => Application.platform.ToString();
        internal static string ResourcePath => "GraphicsStates/" + FileName;
        internal static string TracePath => Path.Combine(Application.persistentDataPath, FileName + ".graphicsstate");

        static GraphicsStateCollection collection;   // giữ tham chiếu để không bị dỡ khi đổi scene
        static JobHandle job;
        static bool started;

        public static bool IsDone
        {
            get
            {
                if (!job.IsCompleted) return false;
                job.Complete();
                return true;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetState()
        {
            collection = null;
            job = default;
            started = false;
        }

        /// <summary>Nạp dữ liệu rồi bắt đầu warmup trên job thread. Chỉ làm một lần mỗi lần mở game.</summary>
        public static IEnumerator Begin()
        {
            if (started) yield break;
            started = true;

            var request = Resources.LoadAsync<GraphicsStateCollection>(ResourcePath);
            yield return request;
            collection = request.asset as GraphicsStateCollection;
            if (!collection) yield break;

            // PSO của Vulkan không dùng được cho API khác
            if (collection.graphicsDeviceType != SystemInfo.graphicsDeviceType)
            {
                Debug.LogWarning($"[ShaderWarmup] File ghi bằng {collection.graphicsDeviceType}, máy đang chạy {SystemInfo.graphicsDeviceType}: bỏ qua.");
                yield break;
            }

            Debug.Log($"[ShaderWarmup] Warmup {collection.totalGraphicsStateCount} graphics state.");
            job = collection.WarmUp();
        }
    }

#if DEVELOPMENT_BUILD && !UNITY_EDITOR
    /// <summary>Ghi graphics state khi chơi Development Build mà chưa có file warmup. Xem <see cref="ShaderWarmup"/>.</summary>
    class ShaderWarmupRecorder : MonoBehaviour
    {
        GraphicsStateCollection trace;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Init()
        {
            if (Resources.Load<GraphicsStateCollection>(ShaderWarmup.ResourcePath)) return;
            var go = new GameObject("Shader Warmup Recorder");
            DontDestroyOnLoad(go);
            go.AddComponent<ShaderWarmupRecorder>();
        }

        void Awake()
        {
            trace = new GraphicsStateCollection();
            if (trace.BeginTrace()) Debug.Log($"[ShaderWarmup] Đang ghi graphics state vào {ShaderWarmup.TracePath}");
            else Debug.LogWarning("[ShaderWarmup] Nền tảng này không ghi được graphics state.");
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) Save();
        }

        void OnApplicationQuit()
        {
            Save();
            if (trace.isTracing) trace.EndTrace();
        }

        void Save()
        {
            if (!trace.isTracing) return;
            bool ok = trace.SaveToFile(ShaderWarmup.TracePath);
            Debug.Log($"[ShaderWarmup] {(ok ? "Đã lưu" : "KHÔNG lưu được")} {trace.totalGraphicsStateCount} graphics state: {ShaderWarmup.TracePath}");
        }
    }
#endif
}
