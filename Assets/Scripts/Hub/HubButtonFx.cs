using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VRSwat.Hub
{
    /// <summary>
    /// Hiệu ứng nút kiểu HUD: tia tay trỏ vào thì thanh nhấn chạy kín nút, viền và chữ sáng lên,
    /// bấm xuống thì nháy trắng một chút. Không dùng Animator, chỉ lerp màu theo thời gian thực.
    ///
    /// Pointer Enter/Exit do XRUIInputModule gửi tới, nên tia tay trỏ vào là chạy.
    /// </summary>
    [AddComponentMenu("VR SWAT/Hub Button Fx")]
    public class HubButtonFx : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        [SerializeField] Image border;
        [SerializeField] Image fill;          // thanh nhấn, pivot X = 0, co giãn theo localScale.x
        [SerializeField] TMP_Text label;
        [SerializeField] TMP_Text description;
        [SerializeField] Color accent = new Color(0.42f, 1f, 0.54f);
        [SerializeField] Color idleBorder = new Color(0.42f, 1f, 0.54f, 0.35f);
        [SerializeField] Color idleLabel = new Color(0.80f, 0.88f, 0.80f);
        [SerializeField] Color hoverLabel = new Color(0.03f, 0.06f, 0.04f);
        [SerializeField] float speed = 12f;

        float t;            // 0 = nghỉ, 1 = đang trỏ
        bool hover, pressed;

        void OnEnable() { Apply(0f); t = 0f; hover = pressed = false; }

        public void OnPointerEnter(PointerEventData e) => hover = true;
        public void OnPointerExit(PointerEventData e) { hover = false; pressed = false; }
        public void OnPointerDown(PointerEventData e) => pressed = true;
        public void OnPointerUp(PointerEventData e) => pressed = false;

        void Update()
        {
            float target = hover ? 1f : 0f;
            if (Mathf.Approximately(t, target) && !pressed) return;
            t = Mathf.MoveTowards(t, target, Time.unscaledDeltaTime * speed);
            Apply(t);
        }

        void Apply(float k)
        {
            float eased = 1f - (1f - k) * (1f - k);
            if (fill) fill.rectTransform.localScale = new Vector3(Mathf.Max(eased, 0.0001f), 1f, 1f);   // không để scale = 0 (gây Invalid AABB) // pivot trái, chạy kín nút
            if (border) border.color = Color.Lerp(idleBorder, accent, eased);
            if (label) label.color = Color.Lerp(idleLabel, hoverLabel, eased);
            if (description) description.color = Color.Lerp(idleBorder, hoverLabel, eased);
            if (pressed && fill) fill.color = Color.Lerp(accent, Color.white, 0.6f);
            else if (fill) fill.color = accent;
        }
    }
}
