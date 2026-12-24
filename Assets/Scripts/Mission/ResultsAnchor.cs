using UnityEngine;

namespace VRSwat.Mission
{
    public sealed class ResultsAnchor : MonoBehaviour
    {
        [SerializeField, Min(0.5f)] float distance = 1.6f;
        [SerializeField] Vector3 mainOffset;
        [SerializeField] Vector3 leaderboardOffset = new(0.87f, 0f, 0f);
        [SerializeField, Range(0f, 60f)] float yawDeadZone = 15f;
        [SerializeField, Min(0.1f)] float followSpeed = 8f;

        Transform eye;
        float yaw;

        public void Follow(Transform head, Transform mainPanel, Transform leaderboard)
        {
            eye = head;
            mainPanel.SetParent(transform, false);
            mainPanel.localPosition = mainOffset;
            mainPanel.localRotation = Quaternion.identity;
            if (leaderboard)
            {
                leaderboard.SetParent(transform, false);
                leaderboard.localPosition = leaderboardOffset;
                leaderboard.localRotation = Quaternion.identity;
            }
            yaw = HeadYaw();
            Place();
        }

        float HeadYaw()
        {
            var forward = Vector3.ProjectOnPlane(eye.forward, Vector3.up);
            return forward.sqrMagnitude < 0.0001f ? yaw : Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        }

        void LateUpdate()
        {
            if (!eye) return;
            float delta = Mathf.DeltaAngle(yaw, HeadYaw());
            float excess = delta - Mathf.Clamp(delta, -yawDeadZone, yawDeadZone);
            yaw += excess * (1f - Mathf.Exp(-followSpeed * Time.unscaledDeltaTime));
            Place();
        }

        void Place()
        {
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            transform.SetPositionAndRotation(eye.position + rotation * Vector3.forward * distance, rotation);
        }
    }
}
