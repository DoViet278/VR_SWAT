using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;
using VRSwat.Mission;

/// <summary>
/// Dựng bảng thua cuộc (MISSION FAILED: Try Again, Return Hub, Quit) vào Main Scene, cùng phong cách với menu Hub,
/// thêm EventSystem cho XR và đưa Main Scene + Hub vào Build Settings. Chạy lại được (xóa bảng cũ rồi dựng lại).
///
/// Chạy qua Tools &gt; VR SWAT &gt; Main Scene &gt; Setup Game Over.
/// </summary>
public static class GameOverMenuSetup
{
    const string ScenePath = "Assets/Scenes/Main Scene.unity";
    const string HubScenePath = "Assets/Scenes/Hub.unity";
    const string FontPath = "Assets/Fonts/VRSwat UI SDF.asset";
    const string RootName = "Game Over";

    static readonly Vector2 CanvasSize = new Vector2(760f, 560f);
    const float CanvasScale = 0.0016f;                      // 760 đơn vị = 1.2 m

    static readonly Color Backdrop = new Color(0.045f, 0.025f, 0.025f, 1f);
    static readonly Color Green = new Color(0.42f, 1f, 0.54f);
    static readonly Color Red = new Color(1f, 0.36f, 0.26f);
    static readonly Color TextMain = new Color(0.96f, 0.90f, 0.88f);

    [MenuItem("Tools/VR SWAT/Main Scene/Setup Game Over")]
    public static void Setup()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError("[GameOverSetup] Thoát Play mode rồi chạy lại.");
            return;
        }
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            scene = EditorSceneManager.OpenScene(ScenePath);
        }

        HubMenuSetup.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        foreach (GameObject old in scene.GetRootGameObjects())
            if (old.name == RootName) Undo.DestroyObjectImmediate(old);

        HubMenuSetup.EnsureEventSystem();
        Build();
        AddToBuildSettings();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[GameOverSetup] Xong.");
    }

    static void Build()
    {
        var root = new GameObject(RootName);
        var menu = root.AddComponent<GameOverMenu>();

        var panel = new GameObject("Panel", typeof(RectTransform));
        panel.transform.SetParent(root.transform, false);
        var rt = (RectTransform)panel.transform;
        rt.sizeDelta = CanvasSize;
        rt.localScale = Vector3.one * CanvasScale;
        rt.position = new Vector3(0f, 1.5f, 0f);

        var canvas = panel.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = GameOverMenu.SortingOrder;
        panel.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;
        panel.AddComponent<TrackedDeviceGraphicRaycaster>();

        HubMenuSetup.Stretch("Backdrop", rt, Backdrop, 0f);
        HubMenuSetup.Frame("Frame", rt, 8f, 2f, new Color(Red.r, Red.g, Red.b, 0.4f));
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
                HubMenuSetup.Corner(rt, sx, sy, 8f, 56f, 5f, Red);

        var top = new Vector2(0.5f, 1f);
        var center = new Vector2(0.5f, 0.5f);
        var title = HubMenuSetup.Text("Title", rt, "MISSION FAILED", 72, Red, TextAlignmentOptions.Center,
            top, top, center, new Vector2(0f, -92f), new Vector2(720f, 90f), 8f);
        title.fontStyle = FontStyles.Bold;
        var reason = HubMenuSetup.Text("Reason", rt, "", 26, TextMain, TextAlignmentOptions.Center,
            top, top, center, new Vector2(0f, -166f), new Vector2(720f, 36f), 4f);
        HubMenuSetup.Img("Divider", rt, new Color(Red.r, Red.g, Red.b, 0.55f),
            top, top, center, new Vector2(0f, -204f), new Vector2(520f, 2f));

        var list = new GameObject("Buttons", typeof(RectTransform), typeof(VerticalLayoutGroup));
        list.transform.SetParent(rt, false);
        HubMenuSetup.Place((RectTransform)list.transform, top, top, top, new Vector2(0f, -232f), new Vector2(560f, 262f));
        var layout = list.GetComponent<VerticalLayoutGroup>();
        layout.spacing = 14f;
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        var retry = HubMenuSetup.MakeButton(list.transform, "TryAgainButton", "01", "TRY AGAIN", "", Green);
        var hub = HubMenuSetup.MakeButton(list.transform, "ReturnHubButton", "02", "RETURN HUB", "", Green);
        var quit = HubMenuSetup.MakeButton(list.transform, "QuitButton", "03", "QUIT", "", Red);

        UnityEventTools.AddPersistentListener(retry.onClick, menu.TryAgain);
        UnityEventTools.AddPersistentListener(hub.onClick, menu.ReturnHub);
        UnityEventTools.AddPersistentListener(quit.onClick, menu.Quit);

        var bottom = new Vector2(0.5f, 0f);
        var status = HubMenuSetup.Text("Status", rt, "", 20, Red, TextAlignmentOptions.Center,
            bottom, bottom, center, new Vector2(0f, 34f), new Vector2(720f, 28f), 3f);

        var anchor = new GameObject("ResultsAnchor").AddComponent<ResultsAnchor>();
        anchor.transform.SetParent(root.transform, false);
        panel.transform.SetParent(anchor.transform, false);
        HubMenuSetup.Set(menu, "anchor", anchor);
        HubMenuSetup.Set(menu, "titleText", title);
        HubMenuSetup.Set(menu, "panel", panel);
        HubMenuSetup.Set(menu, "reasonText", reason);
        HubMenuSetup.Set(menu, "statusText", status);
        panel.SetActive(false);

        Undo.RegisterCreatedObjectUndo(root, "Setup Game Over");
    }

    // Try Again và Return Hub chỉ nạp được scene có trong Build Settings
    static void AddToBuildSettings()
    {
        var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        foreach (string path in new[] { HubScenePath, ScenePath })
        {
            int i = list.FindIndex(s => s.path == path);
            if (i < 0) list.Add(new EditorBuildSettingsScene(path, true));
            else list[i].enabled = true;
        }
        EditorBuildSettings.scenes = list.ToArray();
    }
}
