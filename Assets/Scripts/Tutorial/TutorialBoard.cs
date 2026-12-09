using TMPro;
using UnityEngine;

namespace VRSwat.Tutorial
{
    // Canvas World Space gắn cố định trên tường, ngang tầm mắt. Không dính vào đầu.
    //
    // Tiến độ nằm trên một Canvas RIÊNG (progressPanel): số đếm đổi liên tục lúc người chơi làm
    // bài, để chung canvas thì mỗi lần đổi số là rebuild lại cả bảng chữ dài. Tách ra thì chỉ
    // canvas nhỏ kia rebuild. Dựng bằng Tools > VR SWAT > Create Training Board Prefab.
    public class TutorialBoard : MonoBehaviour
    {
        [SerializeField] TMP_Text titleText;
        [SerializeField] TMP_Text instructionText;
        [SerializeField] TMP_Text progressText;
        [SerializeField] TMP_Text noteText;
        [SerializeField] float noteSeconds = 4f;

        [Header("Tuỳ chọn (bỏ trống thì chỉ ẩn/hiện chữ)")]
        [Tooltip("Ẩn/hiện cả khối này thay vì chỉ ẩn chữ tiến độ. Thường là Canvas tiến độ.")]
        [SerializeField] GameObject progressPanel;
        [Tooltip("Thanh đầy dần theo tiến độ: anchorMax.x chạy từ 0 tới 1.")]
        [SerializeField] RectTransform progressFill;
        [Tooltip("Ẩn/hiện cả dải ghi chú thay vì chỉ ẩn chữ.")]
        [SerializeField] GameObject notePanel;

        [SerializeField] Color progressCountColor = new Color(0.88f, 0.66f, 0.23f);
        [SerializeField] Color progressGoalColor = new Color(0.55f, 0.58f, 0.44f);

        float noteUntil;
        string countHex, goalHex;

        void Awake()
        {
            countHex = ColorUtility.ToHtmlStringRGB(progressCountColor);
            goalHex = ColorUtility.ToHtmlStringRGB(progressGoalColor);
        }

        public void SetTitle(string s) => Set(titleText, s);
        public void SetInstruction(string s) => Set(instructionText, s);

        public void SetProgress(string s)
        {
            Set(progressText, s, progressPanel);
            SetFill(0f);
        }

        // "Bắn bia  3/8" với số đếm tô màu nhấn, kèm thanh đầy theo tỉ lệ.
        public void SetProgress(string label, int current, int goal)
        {
            if (countHex == null) Awake();
            Set(progressText,
                $"{label}  <color=#{countHex}>{current}</color><color=#{goalHex}>/{goal}</color>",
                progressPanel);
            SetFill(goal > 0 ? (float)current / goal : 0f);
        }

        public void SetNote(string s)
        {
            Set(noteText, s, notePanel);
            if (string.IsNullOrEmpty(s))
            {
                enabled = false;
                return;
            }
            noteUntil = Time.time + noteSeconds;
            enabled = true;
        }

        void Update()
        {
            if (Time.time < noteUntil) return;
            Set(noteText, null, notePanel);
            enabled = false;   // chỉ chạy Update khi đang hiện ghi chú
        }

        void SetFill(float t)
        {
            if (!progressFill) return;
            Vector2 max = progressFill.anchorMax;
            max.x = Mathf.Clamp01(t);
            if (progressFill.anchorMax != max) progressFill.anchorMax = max;
        }

        static void Set(TMP_Text t, string s, GameObject panel = null)
        {
            bool show = !string.IsNullOrEmpty(s);
            GameObject target = panel ? panel : (t ? t.gameObject : null);
            if (target && target.activeSelf != show) target.SetActive(show);
            if (t && show && t.text != s) t.text = s;   // chỉ đổi khi khác, tránh rebuild Canvas
        }
    }
}
