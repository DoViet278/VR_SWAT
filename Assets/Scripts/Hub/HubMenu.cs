using TMPro;
using UnityEngine;

namespace VRSwat.Hub
{
    /// <summary>
    /// Menu chính ở Hub: Training, Practice, Quit. Chỉ lo chuyện chuyển scene và thoát game.
    /// Hình dáng menu do <see cref="HubMenuFx"/> và <see cref="HubButtonFx"/> lo.
    ///
    /// Dựng menu bằng Tools &gt; VR SWAT &gt; Create Hub Menu, đừng dựng tay: Canvas phải World
    /// Space, thu nhỏ đúng cỡ, và EventSystem phải dùng XRUIInputModule thì tia tay mới bấm được.
    ///
    /// Scene muốn nạp phải có trong Build Settings. Menu dựng ở trên tự thêm giùm.
    /// </summary>
    [AddComponentMenu("VR SWAT/Hub Menu")]
    [DisallowMultipleComponent]
    public class HubMenu : MonoBehaviour
    {
        [Header("Scene")]
        [SerializeField] string trainingScene = "Duong's Scene";
        [SerializeField] string practiceScene = "Shooting Range";

        [Header("Thông báo lỗi (tuỳ chọn)")]
        [SerializeField] TMP_Text statusText;

        bool loading;

        public void LoadTraining() => Load(trainingScene);
        public void LoadPractice() => Load(practiceScene);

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
                Debug.LogError($"[HubMenu] Scene '{scene}' không có trong Build Settings.", this);
                SetStatus($"ERROR // SCENE NOT FOUND: {scene.ToUpperInvariant()}");
                return;
            }

            loading = true;
            SetStatus("LOADING MISSION...");
            SceneLoader.Load(scene, p => SetStatus($"LOADING MISSION... {Mathf.RoundToInt(p * 100f)}%"));
        }

        void SetStatus(string s)
        {
            if (statusText) statusText.text = s;
        }
    }
}
