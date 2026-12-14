using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VRSwat.Doors;

namespace VRSwat.Tutorial
{
    public enum DoorGoal { OpenedPastAngle, Rattled, Breached, Unlocked }

    // Lớp cha của 10 script phòng. Phòng con chỉ cần viết Script().
    public abstract class TutorialRoomBase : MonoBehaviour
    {
        [Header("Chung cho mọi phòng")]
        public string title = "Room 1: Movement";   // tiêu đề trên bảng, không đọc
        public Transform spawnPoint;                   // nằm trong entryArea, hướng về bảng
        public TutorialArea entryArea;                 // bước vào đây thì phòng bắt đầu
        public TutorialBoard board;
        [Tooltip("Cửa ra, Start Locked. Mở khóa khi Script() chạy xong. Có thể trống.")]
        public DoorController exitDoor;
        [Tooltip("Bia, NPC, súng... Manager tắt cụm này khi người chơi ở xa")]
        public GameObject content;
        [SerializeField] float remindAfter = 15f;

        public event Action<TutorialRoomBase> Completed;
        public bool IsComplete { get; private set; }

        // Mỗi phần tử hủy đăng ký đúng một handler đã Register vào ObserverManager
        readonly List<Action> releasers = new List<Action>();
        string lastKey;
        GameObject highlighted;
        bool skipWait;
        bool running;

        // ===== Mũi tên dẫn đường (TutorialPathGuide), phòng con override khi cần =====
        public virtual TutorialArea GuideStartArea => null;   // mới vào phòng thì chỉ tới vùng này
        public virtual bool GuideDoorOnEnter => false;        // mới vào phòng thì chỉ tới exitDoor
        public virtual bool GuideHideNearDoor => false;       // mũi tên đầu phòng tắt khi tới gần cửa

        // Kịch bản của phòng, viết trong từng script con
        protected abstract IEnumerator Script();

        // ObserverManager là static: handler còn sót sẽ sống tiếp khi phòng bị tắt hoặc đổi scene
        void OnDisable() => ReleaseListeners();

        // Đăng ký handler vào ObserverManager, trả về hàm hủy đúng delegate đã đăng ký
        Action Listen(string id, Delegate handler)
        {
            ObserverManager.Register(id, handler);
            bool released = false;
            Action release = null;
            release = () =>
            {
                if (released) return;
                released = true;
                ObserverManager.Unregister(id, handler);
                releasers.Remove(release);
            };
            releasers.Add(release);
            return release;
        }

        void ReleaseListeners()
        {
            foreach (var release in releasers.ToArray()) release();
        }

        // ===== Manager gọi =====
        public void StartRoom()
        {
            if (running || IsComplete) return;
            running = true;
            if (board) board.SetTitle(title);
            StartCoroutine(Run());
        }

        public void CompleteInstantly()     // test: bắt đầu từ phòng sau
        {
            StopAllCoroutines();
            Finish(false);
        }

        public void SkipCurrentWait() => skipWait = true;   // phím N

        IEnumerator Run()
        {
            yield return Script();
            Finish(true);
        }

        void Finish(bool announce)
        {
            running = false;
            IsComplete = true;
            ReleaseListeners();
            Highlight(null);
            ClearOutlines();
            if (exitDoor) exitDoor.Unlock();   // DoorLockLight tự đổi đèn xanh + phát tiếng mở khóa
            if (announce) Say(CONST.TutorialLine.COMMON_ROOM_DONE);
            if (announce && OutlineExitDoor && exitDoor) StartCoroutine(OutlineDoorUntilTouched(exitDoor));
            Completed?.Invoke(this);
        }

        void ClearOutlines()
        {
            foreach (var g in outlined) TutorialOutline.Set(g, false);
            outlined.Clear();
        }

        // Phòng con bật true để cửa ra có outline sau khi phòng xong, tắt khi người chơi nắm/mở cửa
        protected virtual bool OutlineExitDoor => false;

        IEnumerator OutlineDoorUntilTouched(DoorController door)
        {
            TutorialOutline.Set(door.gameObject, true);
            yield return new WaitUntil(() => !door || door.IsGrabbed || Mathf.Abs(door.Angle) > 2f);
            if (door) TutorialOutline.Set(door.gameObject, false);
        }

        // ===== Lời nói =====
        protected void Say(string key)
        {
            lastKey = key;
            Narrator.Instance.Say(key, board);
        }

        // Lời giới thiệu: đọc trọn nhưng không chặn. Script chạy tiếp ngay, người chơi hành động được luôn,
        // câu hướng dẫn kế tiếp hiện lên bảng ngay và giọng đọc sau khi giới thiệu xong.
        protected void SayIntro(string key)
        {
            lastKey = key;
            Narrator.Instance.SayIntro(key, board);
        }

        protected void Note(string key) => Narrator.Instance.Interject(key, board);

        // ===== Gợi ý =====
        protected void Highlight(GameObject go)
        {
            if (highlighted) highlighted.SetActive(false);
            highlighted = go;
            if (go) go.SetActive(true);
        }

        // Outline (layer "Outline"), tự tắt khi phòng xong
        readonly List<GameObject> outlined = new List<GameObject>();

        protected void Outline(GameObject go, bool on, bool xray = false)
        {
            if (!go) return;
            TutorialOutline.Set(go, on, xray);
            if (on) { if (!outlined.Contains(go)) outlined.Add(go); }
            else outlined.Remove(go);
        }

        protected void Outline(Component c, bool on) { if (c) Outline(c.gameObject, on); }

        // Gọi mỗi frame trong WaitFor: phòng con override để cập nhật outline theo trạng thái người chơi
        protected virtual void OnWaitTick() { }

        // ===== Chờ =====
        // Chờ tới khi done() đúng. count + goal để hiện "label: 3/8" trên bảng.
        protected IEnumerator WaitFor(Func<bool> done, Func<int> count = null, int goal = 0, string label = "Progress")
        {
            float idle = 0f;
            int shown = -1;
            skipWait = false;
            while (!done())
            {
                if (skipWait) { skipWait = false; break; }
                OnWaitTick();
                if (count != null)
                {
                    int c = Mathf.Min(count(), goal);
                    if (c != shown)
                    {
                        shown = c;
                        idle = 0f;
                        if (board) board.SetProgress(label, c, goal);
                    }
                }
                idle += Time.deltaTime;
                if (remindAfter > 0f && idle >= remindAfter && !Narrator.Instance.IsSpeaking)
                {
                    idle = 0f;
                    if (lastKey != null) Say(lastKey);
                }
                yield return null;
            }
            if (board) board.SetProgress(null);
            Narrator.Instance.PlayStepDone();
            yield return new WaitForSeconds(0.5f);
        }

        // Chờ signal không tham số (xem chữ ký của từng id trong CONST)
        protected IEnumerator WaitSignal(string id, int count = 1, string label = "Progress")
        {
            int got = 0;
            Action h = () => got++;
            var release = Listen(id, h);
            yield return WaitFor(() => got >= count, count > 1 ? () => got : (Func<int>)null, count, label);
            release();
        }

        // Chờ signal có 1 tham số kiểu T; match lọc (null = nhận hết), ví dụ d => IsFrom(d, door.gameObject)
        protected IEnumerator WaitSignal<T>(string id, Func<T, bool> match = null, int count = 1,
                                            string label = "Progress")
        {
            int got = 0;
            Action<T> h = v => { if (match == null || match(v)) got++; };
            var release = Listen(id, h);
            yield return WaitFor(() => got >= count, count > 1 ? () => got : (Func<int>)null, count, label);
            release();
        }
        

        protected IEnumerator WaitDoor(DoorController door, DoorGoal goal, float minAngle = 45f)
        {
            bool rattled = false;
            Action<DoorController> onRattle = d => rattled = true;
            door.LockedRattle += onRattle;
            yield return WaitFor(() => goal switch
            {
                DoorGoal.OpenedPastAngle => Mathf.Abs(door.Angle) >= minAngle,   // cửa mở được cả 2 chiều (Angle âm)
                DoorGoal.Rattled         => rattled,
                DoorGoal.Breached        => door.State == DoorState.Breached,
                _                        => door.State != DoorState.Locked
            });
            door.LockedRattle -= onRattle;
        }

        protected IEnumerator WaitZone(TutorialArea area)
        {
            Transform head = TutorialManager.Instance.PlayerHead;
            yield return WaitFor(() => area.Contains(head.position));
            Debug.Log("Player go to the zone: " + area.name);
        }
        

        // Giống OnSignal nhưng nhận tham số của signal (vị trí nổ, NPC...); gọi kiểu OnSignal<Vector3>(...)
        protected void OnSignal<T>(string id, Action<T> action) => Listen(id, action);
        

        protected static bool IsFrom(UnityEngine.Object o, GameObject expected)
        {
            GameObject go = o is Component c ? c.gameObject : o as GameObject;
            return go && (go == expected || go.transform.IsChildOf(expected.transform));
        }
    }
}