using UnityEngine;

namespace VRSwat.Audio
{
    /// <summary>
    /// Nhạc nền của scene: đặt 1 cái vào mỗi scene (Tutorial, Main Scene), gán 1 file nhạc.
    /// Nhạc phát lặp liên tục từ khi vào scene đến khi rời scene.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class SceneMusic : MonoBehaviour
    {
        [Tooltip("File nhạc nền duy nhất của scene này, phát lặp.")]
        [SerializeField] AudioClip music;

        [Range(0f, 1f)]
        [SerializeField] float volume = 0.4f;

        AudioSource source;

        void Awake()
        {
            source = GetComponent<AudioSource>();
            source.clip = music;
            source.volume = volume;
            source.loop = true;
            source.playOnAwake = false;
            source.spatialBlend = 0f; // 2D: nghe như nhau ở mọi vị trí đầu VR
            source.priority = 0;      // không bị SFX chiếm kênh
            if (music) source.Play();
        }

        /// <summary>
        /// Tắt nhạc nền đang phát và thay bằng <paramref name="clip"/>, phát 1 lần (không lặp).
        /// Vẫn nghe được khi game pause (AudioListener.pause), vd. lúc hiện bảng kết quả.
        /// </summary>
        public void PlayOnce(AudioClip clip, float clipVolume = 1f)
        {
            source.Stop();
            if (!clip) return;
            source.clip = clip;
            source.loop = false;
            source.volume = clipVolume;
            source.ignoreListenerPause = true;
            source.Play();
        }
    }
}
