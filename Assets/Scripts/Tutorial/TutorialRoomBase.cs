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
        public string title = "Phòng 1: Di chuyển";   // tiêu đề trên bảng, không đọc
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

        readonly List<Action<TutorialSignal>> listeners = new List<Action<TutorialSignal>>();
        string lastKey;
        GameObject highlighted;
        bool skipWait;
        bool running;

        // Kịch bản của phòng, viết trong từng script con
        protected abstract IEnumerator Script();

        void OnEnable() => TutorialSignals.Raised += Dispatch;
        void OnDisable() => TutorialSignals.Raised -= Dispatch;

        void Dispatch(TutorialSignal s)
        {
            for (int i = listeners.Count - 1; i >= 0; i--) listeners[i](s);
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

        public void ResetRoom()
        {
            StopAllCoroutines();
            running = false;
            IsComplete = false;
            skipWait = false;
            lastKey = null;
            listeners.Clear();
            Highlight(null);
            ClearOutlines();
            if (exitDoor)
            {
                TutorialOutline.Set(exitDoor.gameObject, false);
                exitDoor.ResetDoor();
            }
            if (board)
            {
                board.SetProgress(null);
                board.SetNote(null);
            }
            OnReset();
        }

        protected virtual void OnReset() { }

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
            listeners.Clear();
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

        protected void Outline(GameObject go, bool on)
        {
            if (!go) return;
            TutorialOutline.Set(go, on);
            if (on) { if (!outlined.Contains(go)) outlined.Add(go); }
            else outlined.Remove(go);
        }

        protected void Outline(Component c, bool on) { if (c) Outline(c.gameObject, on); }

        // Gọi mỗi frame trong WaitFor: phòng con override để cập nhật outline theo trạng thái người chơi
        protected virtual void OnWaitTick() { }

        // ===== Chờ =====
        // Chờ tới khi done() đúng. count + goal để hiện "label: 3/8" trên bảng.
        protected IEnumerator WaitFor(Func<bool> done, Func<int> count = null, int goal = 0, string label = "Tiến độ")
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
                        if (board) board.SetProgress($"{label}: {c}/{goal}");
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

        protected IEnumerator WaitSignal(string id, int count = 1, GameObject source = null,
                                         TutorialArea inside = null, string label = "Tiến độ")
        {
            int got = 0;
            Action<TutorialSignal> h = s =>
            {
                if (s.id != id) return;
                if (source && !IsFrom(s.source, source)) return;
                if (inside && !inside.Contains(s.position)) return;
                got++;
            };
            listeners.Add(h);
            yield return WaitFor(() => got >= count, count > 1 ? () => got : (Func<int>)null, count, label);
            listeners.Remove(h);
        }

        protected IEnumerator WaitTargets(TargetGroup group, int required = 0)
        {
            int goal = required > 0 ? required : group.EnemyCount;
            yield return WaitFor(() => group.Hits >= goal, () => group.Hits, goal, "Bia");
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

        // ===== Phản hồi phụ, không chặn kịch bản (tự hủy khi xong phòng) =====
        protected void OnSignal(string id, Action action)
        {
            listeners.Add(s => { if (s.id == id) action(); });
        }

        // Giống OnSignal nhưng nhận cả tín hiệu (để đọc vị trí nổ, source...)
        protected void OnSignal(string id, Action<TutorialSignal> action)
        {
            listeners.Add(s => { if (s.id == id) action(s); });
        }

        protected void OnceOnSignal(string id, Action action)
        {
            Action<TutorialSignal> h = null;
            h = s =>
            {
                if (s.id != id) return;
                listeners.Remove(h);
                action();
            };
            listeners.Add(h);
        }

        static bool IsFrom(UnityEngine.Object o, GameObject expected)
        {
            GameObject go = o is Component c ? c.gameObject : o as GameObject;
            return go && (go == expected || go.transform.IsChildOf(expected.transform));
        }
    }
}