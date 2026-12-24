using System.Collections;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRSwat.Audio;
using VRSwat.Mission;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace VRSwat.Tutorial
{
    public class TutorialManager : MonoBehaviour
    {
        public static TutorialManager Instance { get; private set; }

        [SerializeField] TutorialRoomBase[] rooms;    // kéo đúng thứ tự 10 phòng
        [SerializeField] XROrigin xrOrigin;

        [Header("Test")]
        [Tooltip("Bắt đầu thẳng ở phòng này (0 = phòng đầu). Các phòng trước coi như đã xong.")]
        [SerializeField] int startRoom = 0;
        [Tooltip("Chỉ bật Content của phòng hiện tại và các phòng cách tối đa N phòng")]
        [SerializeField] int keepActiveRadius = 1;

        [Header("Thua: người chơi, con tin hoặc đồng đội chết")]
        [Tooltip("Bảng Game Over (Try Again, Return Hub). Để trống sẽ tự tìm trong scene.")]
        [SerializeField] GameOverMenu gameOver;
        [Tooltip("Nhạc nền của scene, tắt khi thua. Để trống sẽ tự tìm trong scene.")]
        [SerializeField] SceneMusic music;
        [SerializeField] AudioClip loseSound;
        [SerializeField, Range(0f, 1f)] float loseSoundVolume = 1f;

        public Transform PlayerHead => xrOrigin.Camera.transform;
        public TutorialRoomBase CurrentRoom => index >= 0 && index < rooms.Length ? rooms[index] : null;

        int index = -1;
        bool loading;
        bool failed;
        Coroutine waitEntryRoutine;

        void Awake()
        {
            Instance = this;
            // Ô XR Origin bị trống (ví dụ đổi XR Rig mới) thì PlayerHead lỗi NullReference,
            // mọi bước chờ người chơi vào vùng (WaitZone, vào phòng mới, vùng bắn phòng 3) đều đứng im.
            if (xrOrigin == null)
            {
                xrOrigin = FindFirstObjectByType<XROrigin>();
                if (xrOrigin) Debug.LogWarning($"[TutorialManager] Chưa gán XR Origin, tự lấy '{xrOrigin.name}'. Nên kéo vào Inspector.", this);
                else Debug.LogError("[TutorialManager] Không tìm thấy XR Origin trong scene", this);
            }
            if (!gameOver) gameOver = FindFirstObjectByType<GameOverMenu>(FindObjectsInactive.Include);
            if (!music) music = FindFirstObjectByType<SceneMusic>();
        }

        void OnEnable()
        {
            SwatPlayerHealth.Died += OnPlayerDied;
            Hostage.AnyDied += OnHostageDied;
            Teammate.Died += OnTeammateDied;
        }

        void OnDisable()
        {
            SwatPlayerHealth.Died -= OnPlayerDied;
            Hostage.AnyDied -= OnHostageDied;
            Teammate.Died -= OnTeammateDied;
        }

        void OnPlayerDied(SwatPlayerHealth player) => Fail(MissionOutcome.PlayerDied);

        // Con tin chết ở bất kỳ phòng nào cũng thua: phòng 7 cần con tin còn sống để đầu hàng và bị còng.
        void OnHostageDied(Hostage hostage) => Fail(MissionOutcome.HostageDied);

        // Phòng 8, 9 cần đồng đội còn sống để dọn phòng. Một người chết là thua, giống Main Scene.
        void OnTeammateDied(Teammate teammate) => Fail(MissionOutcome.OfficerDied);

        void Fail(MissionOutcome outcome)
        {
            if (failed) return;
            failed = true;
            Debug.Log($"[TutorialManager] Thua: {outcome}", this);
            if (!gameOver)
            {
                Debug.LogError("[TutorialManager] Scene chưa có bảng Game Over", this);
                return;
            }
            if (music) music.PlayOnce(loseSound, loseSoundVolume);
            gameOver.ShowTrainingFailed(outcome);
        }

        void Start()
        {
            if (rooms == null || rooms.Length == 0)
            {
                Debug.LogError("[TutorialManager] Chưa kéo phòng nào vào mảng Rooms", this);
                return;
            }
            startRoom = Mathf.Clamp(startRoom, 0, rooms.Length - 1);
            for (int i = 0; i < startRoom; i++) rooms[i].CompleteInstantly();
            if (startRoom > 0) Teleport(rooms[startRoom].spawnPoint);
            EnterRoom(startRoom);
        }

        void EnterRoom(int i)
        {
            index = i;
            Debug.Log($"[TutorialManager] Bắt đầu phòng {i + 1}: {rooms[i].name}", rooms[i]);
            RefreshActiveRooms();
            rooms[i].Completed += OnRoomCompleted;
            rooms[i].StartRoom();
        }

        void OnRoomCompleted(TutorialRoomBase room)
        {
            room.Completed -= OnRoomCompleted;
            Debug.Log($"[TutorialManager] Xong phòng {index + 1}: {room.name}", room);
            if (index + 1 < rooms.Length) waitEntryRoutine = StartCoroutine(WaitForEntry(index + 1));
        }

        IEnumerator WaitForEntry(int next)
        {
            var area = rooms[next].entryArea;
            Debug.Log($"[TutorialManager] Chờ người chơi bước vào Entry Area của phòng {next + 1}", area ? (Object)area : rooms[next]);
            while (area && !area.Contains(PlayerHead.position)) yield return null;
            waitEntryRoutine = null;
            EnterRoom(next);
        }
        
        public void RestartTutorial() => Load(SceneManager.GetActiveScene().name);   // về phòng 1

        void Load(string scene)
        {
            if (loading) return;
            loading = true;
            SceneManager.LoadSceneAsync(scene);
        }

        // Chỉ dùng khi test với startRoom > 0
        void Teleport(Transform target)
        {
            if (!target || !xrOrigin) return;
            var cc = xrOrigin.GetComponent<CharacterController>();
            if (cc) cc.enabled = false;
            xrOrigin.MatchOriginUpCameraForward(Vector3.up, target.forward);
            xrOrigin.MoveCameraToWorldLocation(target.position + Vector3.up * xrOrigin.CameraInOriginSpaceHeight);
            if (cc) cc.enabled = true;
        }

        void RefreshActiveRooms()
        {
            for (int i = 0; i < rooms.Length; i++)
                if (rooms[i].content)
                    rooms[i].content.SetActive(Mathf.Abs(i - index) <= keepActiveRadius);
        }

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
                void Update()
                {
        #if ENABLE_INPUT_SYSTEM
                    var kb = Keyboard.current;
                    if (kb == null) return;
                    if (kb.nKey.wasPressedThisFrame && CurrentRoom) CurrentRoom.SkipCurrentWait(); // N = bỏ qua đoạn đang chờ
        #endif
                }
        #endif
            }
}