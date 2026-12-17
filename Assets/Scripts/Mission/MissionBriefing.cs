using System.Collections;
using UnityEngine;

namespace VRSwat.Mission
{
    [DisallowMultipleComponent]
    public sealed class MissionBriefing : MonoBehaviour
    {
        [SerializeField] Canvas panel;
        [Tooltip("Minimum time the briefing stays open unless the player presses OK.")]
        [SerializeField, Min(1f)] float displaySeconds = 20f;
        [Tooltip("Optional voice-over. A longer clip keeps the briefing open until it finishes.")]
        [SerializeField] AudioClip narrationClip;

        IEnumerator Start()
        {
            // Let the XR rig apply its initial tracked pose before placing the world-space board.
            yield return null;
            Camera eye = Camera.main;
            while (!eye)
            {
                yield return null;
                eye = Camera.main;
            }
            
            panel.worldCamera = eye;
            panel.gameObject.SetActive(true);

            float duration = displaySeconds;
            if (narrationClip)
            {
                var voice = gameObject.AddComponent<AudioSource>();
                voice.playOnAwake = false;
                voice.clip = narrationClip;
                voice.Play();
                duration = Mathf.Max(duration, narrationClip.length);
            }

            yield return new WaitForSecondsRealtime(duration);
            Dismiss();
        }

        public void Dismiss() => gameObject.SetActive(false);
    }
}
