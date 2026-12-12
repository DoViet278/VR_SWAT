using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEditor.TestTools;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;
using UnityEngine.XR.Interaction.Toolkit.UI;
using VRSwat.Mission;

public class MainMissionTests
{
    const string BoardKey = "VRSwat.MainMission.Top5.v1";

    [Test]
    public void LeaderboardRetainsFivePairedRunsAndKeepsOlderExactTies()
    {
        string previous = PlayerPrefs.GetString(BoardKey, "");
        try
        {
            var board = new MissionLeaderboard();
            foreach (var seconds in new[] { 61d, 51d, 51d, 42d, 19d })
                board.RecordWin(100, seconds);
            Assert.That(board.RecordWin(100, 51d), Is.EqualTo(4));
            Assert.That(board.RecordWin(100, 51d), Is.EqualTo(-1));
            Assert.That(board.RecordWin(101, 90d), Is.Zero);
            Assert.That(board.RecordWin(99, 1d), Is.EqualTo(-1));

            var saved = MissionLeaderboard.Load().Runs;
            CollectionAssert.AreEqual(new[] { 101, 100, 100, 100, 100 }, saved.Select(r => r.score));
            CollectionAssert.AreEqual(new[] { 90d, 19d, 42d, 51d, 51d }, saved.Select(r => r.seconds));
        }
        finally { RestoreBoard(previous); }
    }

    [UnityTest]
    public IEnumerator LastObjectiveAndHostageDeathInSameFrame()
    {
        yield return new EnterPlayMode();
        PrepareSimulatorInput();
        var load = SceneManager.LoadSceneAsync("Main Scene");
        while (!load.isDone) yield return null;
        yield return null;
        var player = SwatPlayerHealth.Instance;
        var officer = Teammate.Active.First();
        var enemies = NPC.Active.Where(n => n.Team == Team.Suspect).ToArray();
        var hostages = Hostage.Active.ToArray();
        var controller = Object.FindAnyObjectByType<MainMissionController>();
        Assert.That(enemies.Length, Is.EqualTo(5));
        Assert.That(hostages.Length, Is.EqualTo(3));
        var points = controller.GetComponentsInChildren<MissionSpawnPoint>();
        Assert.That(points.Count(p => p.Group == SpawnGroup.Enemy && p.TryGetPosition(out _)), Is.EqualTo(8));
        Assert.That(points.Count(p => p.Group == SpawnGroup.Hostage && p.TryGetPosition(out _)), Is.EqualTo(5));

        string previous = PlayerPrefs.GetString(BoardKey, "");
        var lethal = DamageInfo.Bullet(10000f, player.transform.position, player.gameObject).WithZone(HitZone.Torso);
        enemies[0].Surrender();
        Assert.IsTrue(enemies[0].GetComponent<NPCCuffable>().CuffNow());
        enemies[0].ApplyDamage(lethal); // +150 -150
        enemies[1].ApplyDamage(lethal); // +50
        enemies[2].Surrender();
        enemies[2].ApplyDamage(lethal); // -150
        enemies[3].Surrender();
        enemies[3].Restrain();
        var officerHit = lethal;
        officerHit.Source = officer.gameObject;
        enemies[4].ApplyDamage(officerHit);
        foreach (var hostage in hostages) hostage.Surrender();
        hostages[0].Restrain(); // +100
        var cuffs = hostages[1].GetComponent<HostageCuffable>();
        Assert.IsTrue(cuffs.BeginAICuff(officer));
        Assert.IsTrue(cuffs.TickAICuff(officer, 1f, 1f));
        hostages[2].Restrain();
        hostages[0].ApplyDamage(officerHit);

        yield return null;
        double deadline = Time.realtimeSinceStartupAsDouble + 5d;
        while (!GameObject.Find("Top 5") && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
        var anchor = Object.FindAnyObjectByType<ResultsAnchor>();
        Assert.That(anchor.GetComponentsInChildren<Canvas>().Length, Is.EqualTo(2));
        var labels = anchor.GetComponentsInChildren<TMP_Text>().Select(t => t.text).ToArray();
        Assert.That(labels, Does.Contain("A HOSTAGE WAS KILLED"));
        Assert.That(labels, Does.Contain("TOTAL SCORE  350"));
        var title = anchor.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Title");
        title.ForceMeshUpdate();
        Assert.That(title.GetParsedText(), Does.Match(@"^MISSION FAILED\nPLAY TIME  \d+:\d{2}\.\d$"));
        Assert.That(PlayerPrefs.GetString(BoardKey, ""), Is.EqualTo(previous));
        var overlay = Camera.main.GetUniversalAdditionalCameraData().cameraStack.Last();
        Assert.That(overlay.GetUniversalAdditionalCameraData().clearDepth, Is.True);
        Assert.That(overlay.cullingMask, Is.EqualTo(LayerMask.GetMask("Mission Results")));
        anchor.GetComponentsInChildren<Button>().Single(b => b.name == "ReturnHubButton").onClick.Invoke();
        deadline = Time.realtimeSinceStartupAsDouble + 60d;
        while (SceneManager.GetActiveScene().name != "Hub" && Time.realtimeSinceStartupAsDouble < deadline)
            yield return null;
        Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("Hub"));
    }

    [UnityTest]
    public IEnumerator PausedWinThenRetryWithTooFewEnemyPoints()
    {
        yield return new EnterPlayMode();
        PrepareSimulatorInput();
        string previous = PlayerPrefs.GetString(BoardKey, "");
        PlayerPrefs.DeleteKey(BoardKey);
        try
        {
            Time.timeScale = 0f;
            var load = SceneManager.LoadSceneAsync("Main Scene");
            while (!load.isDone) yield return null;
            yield return null;
            double until = Time.realtimeSinceStartupAsDouble + 0.3d;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
            foreach (var enemy in NPC.Active.Where(n => n.Team == Team.Suspect).ToArray())
            {
                enemy.Surrender();
                Assert.IsTrue(enemy.Restrain());
            }
            foreach (var hostage in Hostage.Active.ToArray())
            {
                hostage.Surrender();
                Assert.IsTrue(hostage.Restrain());
            }

            until = Time.realtimeSinceStartupAsDouble + 3d;
            while (!GameObject.Find("Top 5") && Time.realtimeSinceStartupAsDouble < until) yield return null;
            var run = MissionLeaderboard.Load().Runs.Single();
            Assert.That(run.score, Is.EqualTo(1150));
            Assert.That(run.seconds, Is.EqualTo(0d).Within(0.001d));
            var anchor = Object.FindAnyObjectByType<ResultsAnchor>();
            Assert.That(anchor.GetComponentsInChildren<TMP_Text>().Any(label =>
                label.text.Contains("<color=#6BFF8A>") && label.text.Contains("1150")), Is.True);
            Time.timeScale = 1f;
            LogAssert.Expect(LogType.Error,
                "Mission preparation needs at least 6 distinct Enemy spawn points on the correct NavMesh floor. Found 5.");
            SceneManager.sceneLoaded += LeaveFiveEnemyPoints;
            anchor.GetComponentsInChildren<Button>().Single(b => b.name == "TryAgainButton").onClick.Invoke();
            until = Time.realtimeSinceStartupAsDouble + 60d;
            while (anchor && Time.realtimeSinceStartupAsDouble < until) yield return null;
            yield return null;
            Assert.That(Object.FindAnyObjectByType<MainMissionController>(), Is.Not.Null);
            Assert.That(NPC.Active, Is.Empty);
            Assert.That(Hostage.Active, Is.Empty);
        }
        finally
        {
            SceneManager.sceneLoaded -= LeaveFiveEnemyPoints;
            Time.timeScale = 1f;
            RestoreBoard(previous);
        }
    }

    static void LeaveFiveEnemyPoints(Scene scene, LoadSceneMode mode)
    {
        var points = Object.FindObjectsByType<MissionSpawnPoint>(FindObjectsSortMode.None);
        foreach (var point in points.Where(p => p.Group == SpawnGroup.Enemy).Skip(5)) point.enabled = false;
    }

    [UnityTest]
    public IEnumerator PlayerDeathKeepsAllButtonsTargetableThroughWall()
    {
        yield return new EnterPlayMode();
        PrepareSimulatorInput();
        var load = SceneManager.LoadSceneAsync("Main Scene");
        while (!load.isDone) yield return null;
        yield return null;
        var eye = Camera.main;
        SwatPlayerHealth.Instance.TakeDamage(10000);
        double until = Time.realtimeSinceStartupAsDouble + 6d;
        while (!GameObject.Find("Top 5") && Time.realtimeSinceStartupAsDouble < until) yield return null;
        var anchor = Object.FindAnyObjectByType<ResultsAnchor>();
        var raycaster = anchor.GetComponentInChildren<TrackedDeviceGraphicRaycaster>();
        Assert.That(raycaster, Is.Not.Null);
        Assert.That(anchor.GetComponentsInChildren<TMP_Text>().Select(t => t.text), Does.Contain("YOU WERE KILLED IN ACTION"));
        Assert.That(Vector3.Distance(eye.transform.position, anchor.transform.position), Is.EqualTo(1.6f).Within(0.01f));

        var wall = new GameObject("Test wall").AddComponent<BoxCollider>();
        wall.transform.SetPositionAndRotation(eye.transform.position + anchor.transform.forward * 0.3f, anchor.transform.rotation);
        wall.size = new Vector3(4f, 4f, 0.1f);
        Physics.SyncTransforms();
        Canvas.ForceUpdateCanvases();
        int mask = LayerMask.GetMask("Mission Results");
        var casters = eye.transform.root.GetComponentsInChildren<NearFarInteractor>()
            .Select(hand => hand.farInteractionCaster).OfType<CurveInteractionCaster>().ToArray();
        Assert.That(casters, Is.Not.Empty);
        Assert.That(casters.All(caster => caster.raycastMask.value == mask), Is.True);
        var buttons = anchor.GetComponentsInChildren<Button>();
        Assert.That(buttons.Length, Is.EqualTo(3));
        foreach (var button in buttons)
        {
            Vector3 from = eye.transform.position;
            var rect = (RectTransform)button.transform;
            Vector3 direction = (rect.TransformPoint(rect.rect.center) - from).normalized;
            Assert.IsTrue(wall.Raycast(new Ray(from, direction), out _, 1f));
            var data = new TrackedDeviceEventData(EventSystem.current)
            {
                layerMask = mask,
                rayPoints = new List<Vector3> { from, from + direction * 3f }
            };
            var hits = new List<RaycastResult>();
            raycaster.Raycast(data, hits);
            Assert.That(hits.FirstOrDefault().gameObject?.GetComponentInParent<Button>(), Is.EqualTo(button), button.name);
        }
    }

    static void PrepareSimulatorInput()
    {
        // The desktop simulator resolves its help labels against these devices during Start.
        if (Keyboard.current == null) InputSystem.AddDevice<Keyboard>();
        if (Mouse.current == null) InputSystem.AddDevice<Mouse>();
    }

    [UnityTearDown]
    public IEnumerator LeavePlayMode()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    static void RestoreBoard(string previous)
    {
        if (previous.Length == 0) PlayerPrefs.DeleteKey(BoardKey);
        else PlayerPrefs.SetString(BoardKey, previous);
        PlayerPrefs.Save();
    }
}
