using System.Collections;
using System.Text;
using TMPro;
using UnityEngine.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace VRSwat.Mission
{
    [AddComponentMenu("VR SWAT/Game Over Menu")]
    [DisallowMultipleComponent]
    public class GameOverMenu : MonoBehaviour
    {
        // Lớp phủ tối lúc chết của SwatPlayerHealth ở 1000: bảng và tia tay phải vẽ sau nó.
        public const int SortingOrder = 1100;

        [Header("UI")]
        [SerializeField] GameObject panel;           // Canvas World Space, tắt sẵn trong scene
        [SerializeField] TMP_Text reasonText;
        [SerializeField] TMP_Text statusText;

        [Header("Scene")]
        [SerializeField] string hubScene = "Hub";

        [Header("Thời gian chờ trước khi hiện bảng (giây)")]
        [Tooltip("Người chơi chết: chờ màn hình tối xong (SwatPlayerHealth mất 2.5 s).")]
        [SerializeField, Min(0f)] float playerDeathDelay = 2.8f;
        [Tooltip("Đồng đội / con tin chết: chờ để người chơi kịp thấy chuyện gì xảy ra.")]
        [SerializeField, Min(0f)] float allyDeathDelay = 2f;

        [SerializeField] ResultsAnchor anchor;
        [SerializeField] TMP_Text titleText;
        bool loading;
        bool finished;
        public bool IsFailed { get; private set; }

        public void ShowResult(MissionOutcome outcome, int score, double seconds, MissionLeaderboard board, int rank)
        {
            if (finished) return;
            finished = true;
            IsFailed = outcome != MissionOutcome.Won;
            string playTime = FormatTime(seconds);
            titleText.text = IsFailed
                ? $"MISSION FAILED\n<size=28>PLAY TIME  {playTime}</size>"
                : "MISSION COMPLETE";
            if (!IsFailed) titleText.color = new Color(0.42f, 1f, 0.54f);
            titleText.enableAutoSizing = true;
            titleText.fontSizeMin = 44;
            titleText.fontSizeMax = 72;
            reasonText.text = ReasonOf(outcome);
            statusText.color = Color.white;
            statusText.text = IsFailed
                ? $"TOTAL SCORE  {score}"
                : $"TOTAL SCORE  {score}     TIME  {playTime}";
            StartCoroutine(ShowAfter(DelayOf(outcome), board, rank));
        }

        /// <summary>Thua trong tutorial: chỉ có lý do và các nút, không có điểm, thời gian, bảng xếp hạng.</summary>
        public void ShowTrainingFailed(MissionOutcome outcome)
        {
            if (finished) return;
            finished = true;
            IsFailed = true;
            titleText.text = "TRAINING FAILED";
            titleText.enableAutoSizing = true;
            titleText.fontSizeMin = 44;
            titleText.fontSizeMax = 72;
            reasonText.text = ReasonOf(outcome);
            statusText.text = "";
            StartCoroutine(ShowAfter(DelayOf(outcome), null, -1));
        }

        static string ReasonOf(MissionOutcome outcome) => outcome switch
        {
            MissionOutcome.PlayerDied => "YOU WERE KILLED IN ACTION",
            MissionOutcome.HostageDied => "A HOSTAGE WAS KILLED",
            MissionOutcome.OfficerDied => "OFFICER DOWN  //  TEAMMATE KILLED",
            _ => "ALL OBJECTIVES COMPLETE"
        };

        float DelayOf(MissionOutcome outcome) => outcome switch
        {
            MissionOutcome.PlayerDied => playerDeathDelay,
            MissionOutcome.Won => 0f,
            _ => allyDeathDelay
        };

        IEnumerator ShowAfter(float delay, MissionLeaderboard board, int rank)
        {
            if (delay > 0f) yield return new WaitForSecondsRealtime(delay);
            Camera eye = Camera.main;
            while (!eye)
            {
                yield return null;
                eye = Camera.main;
            }

            var leaderboard = board != null ? BuildLeaderboard(board, rank) : null;   // tutorial không có xếp hạng
            anchor.Follow(eye.transform, panel.transform, leaderboard);
            ResultsOverlay.Show(eye, anchor);
            panel.SetActive(true);
            Pause(true);
        }

        // Dừng game khi bảng kết quả hiện (sau khi màn hình chết đã tối xong): NPC, vật lý, đạn và âm thanh
        // đứng yên. Bảng bám đầu và tia tay dùng thời gian thực nên vẫn bấm được nút.
        static void Pause(bool paused)
        {
            Time.timeScale = paused ? 0f : 1f;
            AudioListener.pause = paused;
        }

        // Rời scene bằng cách nào cũng phải trả lại thời gian, nếu không scene sau sẽ bị đứng.
        void OnDestroy()
        {
            if (finished) Pause(false);
        }

        RectTransform BuildLeaderboard(MissionLeaderboard board, int rank)
        {
            var go = new GameObject("Top 5", typeof(RectTransform), typeof(Canvas), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(410f, 320f);
            rect.localScale = Vector3.one * 0.0012f;
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = SortingOrder;
            var background = go.GetComponent<Image>();
            background.color = new Color(0.045f, 0.035f, 0.035f);
            background.raycastTarget = false;

            var label = new GameObject("Rankings", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.rectTransform.SetParent(rect, false);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = new Vector2(22f, 16f);
            label.rectTransform.offsetMax = new Vector2(-22f, -16f);
            label.raycastTarget = false;
            label.font = reasonText.font;
            label.fontSize = 28f;
            label.lineSpacing = 8f;
            var text = new StringBuilder("<b>TOP 5</b>\n<size=80%>RANK<pos=28%>SCORE<pos=63%>TIME</size>");
            for (int i = 0; i < board.Runs.Count; i++)
            {
                var run = board.Runs[i];
                text.Append('\n');
                if (i == rank) text.Append("<color=#6BFF8A><b>");
                text.Append($"{i + 1}<pos=28%>{run.score}<pos=63%>{FormatTime(run.seconds)}");
                if (i == rank) text.Append("</b></color>");
            }
            label.text = text.ToString();
            return rect;
        }

        static string FormatTime(double seconds)
        {
            long tenths = (long)System.Math.Round(seconds * 10d);
            return $"{tenths / 600}:{tenths / 10 % 60:00}.{tenths % 10}";
        }

        // ---------- Nút ----------

        public void TryAgain() => Load(SceneManager.GetActiveScene().name);
        public void ReturnHub() => Load(hubScene);

        public void Quit()
        {
            if (loading) return;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        void Load(string scene)
        {
            if (loading) return;

            if (!Application.CanStreamedLevelBeLoaded(scene))
            {
                Debug.LogError($"[GameOverMenu] Scene '{scene}' không có trong Build Settings.", this);
                if (statusText) statusText.text = $"ERROR // SCENE NOT FOUND: {scene.ToUpperInvariant()}";
                return;
            }

            loading = true;
            if (statusText) statusText.text = "LOADING...";
            SceneManager.LoadSceneAsync(scene);
        }
    }
}
