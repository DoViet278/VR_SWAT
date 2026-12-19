using System.Collections;
using UnityEngine;

namespace VRSwat
{
    /// <summary>
    /// Chờ qua frame đầu tiên của scene vừa nạp.
    ///
    /// Frame đầu sau LoadSceneAsync rất nặng (gỡ scene cũ, dọn asset, biên dịch shader lần đầu),
    /// trong lúc đó kính VR vẫn hiện hình cũ. Âm thanh chạy trên thread riêng nên không bị chặn:
    /// phát tiếng ngay trong Awake/Start thì người chơi nghe trước khi thấy scene.
    /// Dùng <c>yield return SceneStartDelay.WaitForFirstFrame();</c> trước khi phát nhạc / lời dẫn.
    /// </summary>
    public static class SceneStartDelay
    {
        public static IEnumerator WaitForFirstFrame()
        {
            // Start chạy trước khi frame đầu được vẽ. Qua 2 lần yield là frame đó đã vẽ xong và gửi lên kính.
            yield return null;
            yield return null;
        }
    }
}
