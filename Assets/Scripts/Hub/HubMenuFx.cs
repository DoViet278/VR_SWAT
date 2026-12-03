using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRSwat.Hub
{
    /// <summary>
    /// Hiệu ứng nền của menu Hub: vạch quét chạy từ trên xuống, chấm trạng thái nhấp nháy,
    /// tiêu đề thỉnh thoảng giật nhẹ như màn hình CRT. Chỉ trang trí, tắt đi menu vẫn dùng được.
    /// </summary>
    [AddComponentMenu("VR SWAT/Hub Menu Fx")]
    public class HubMenuFx : MonoBehaviour
    {
        [SerializeField] RectTransform scanLine;
        [SerializeField] float scanPeriod = 4.5f;
        [SerializeField] Graphic statusDot;
        [SerializeField] TMP_Text title;
        [SerializeField] TMP_Text cursorText;     // dòng có dấu "_" nhấp nháy
        [SerializeField] string cursorBase = "> AWAITING OPERATOR INPUT";

        RectTransform area;
        Vector2 titleHome;
        RectTransform titleRect;
        float nextGlitch;
        float glitchUntil;

        void Awake()
        {
            area = (RectTransform)transform;
            if (title) { titleRect = title.rectTransform; titleHome = titleRect.anchoredPosition; }
            nextGlitch = Time.unscaledTime + Random.Range(3f, 6f);
        }

        void Update()
        {
            float time = Time.unscaledTime;

            if (scanLine)
            {
                float h = area.rect.height;
                float k = Mathf.Repeat(time / scanPeriod, 1f);
                scanLine.anchoredPosition = new Vector2(0f, -k * h);
            }

            if (statusDot)
            {
                var c = statusDot.color;
                c.a = 0.45f + 0.55f * (0.5f + 0.5f * Mathf.Sin(time * 3f));
                statusDot.color = c;
            }

            if (cursorText)
                cursorText.text = cursorBase + (Mathf.FloorToInt(time * 2f) % 2 == 0 ? "_" : " ");

            if (titleRect)
            {
                if (time > nextGlitch)
                {
                    glitchUntil = time + 0.12f;
                    nextGlitch = time + Random.Range(4f, 8f);
                }
                titleRect.anchoredPosition = time < glitchUntil
                    ? titleHome + new Vector2(Random.Range(-6f, 6f), 0f)
                    : titleHome;
            }
        }
    }
}
