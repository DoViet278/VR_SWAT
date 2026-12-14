using TMPro;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;
using VRSwat.Hub;

/// <summary>
/// Dựng menu chính cho scene Hub: tiêu đề VR SWAT và ba nút Training, Practice, Quit, phong cách
/// HUD quân sự công nghệ (nền xanh đen, nhấn xanh radar, khung góc, vạch quét).
///
/// Dựng tay thì phải nhớ: Canvas World Space + thu nhỏ 0.002, TrackedDeviceGraphicRaycaster thay
/// cho GraphicRaycaster, EventSystem dùng XRUIInputModule, và scene phải nằm trong Build Settings.
/// Menu này làm hết. Chạy lại được: nó xoá HubMenu cũ rồi dựng lại.
///
/// Chạy qua Tools &gt; VR SWAT &gt; Create Hub Menu.
/// </summary>
public static class HubMenuSetup
{
    const string HubScene = "Assets/Scenes/Hub.unity";
    const string TrainingScene = "Assets/Scenes/Duong's Scene.unity";
    const string PracticeScene = "Assets/HQ Shooting Range/Shooting Range.unity";
    const string RigPrefab = "Assets/Prefabs/XR Origin (XR Rig).prefab";
    const string FontPath = "Assets/Fonts/VRSwat UI SDF.asset";

    static readonly Vector2 CanvasSize = new Vector2(1000f, 640f);
    const float CanvasScale = 0.002f;                       // 1000 đơn vị = 2 m
    static readonly Vector3 MenuPosition = new Vector3(0f, 1.45f, 2.5f);

    static readonly Color Backdrop = new Color(0.025f, 0.045f, 0.035f, 0.93f);
    static readonly Color Green = new Color(0.42f, 1f, 0.54f);
    static readonly Color Red = new Color(1f, 0.36f, 0.26f);
    static readonly Color Dim = new Color(0.50f, 0.64f, 0.54f);
    static readonly Color TextMain = new Color(0.86f, 0.96f, 0.88f);
    static readonly Color ButtonInner = new Color(0.02f, 0.04f, 0.03f, 0.92f);

    internal static TMP_FontAsset font;

    [MenuItem("Tools/VR SWAT/Create Hub Menu")]
    public static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene(HubScene);

        font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (!font) Debug.LogWarning($"[HubMenuSetup] Không thấy {FontPath}, dùng font TMP mặc định.");

        var old = GameObject.Find("HubMenu");
        if (old) Object.DestroyImmediate(old);

        EnsureRig();
        EnsureEventSystem();
        BuildMenu();
        AddToBuildSettings();

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("[HubMenuSetup] Xong. Chọn HubMenu trong Hierarchy để chỉnh vị trí cho khớp phòng.");
    }

    // ---------- Scene ----------

    static void EnsureRig()
    {
        if (Object.FindFirstObjectByType<XROrigin>()) return;

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RigPrefab);
        if (!prefab)
        {
            Debug.LogWarning($"[HubMenuSetup] Không thấy {RigPrefab}, bạn tự thêm XR Origin vào Hub.");
            return;
        }

        var rig = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        rig.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

        // Main Camera mặc định của scene trống sẽ tranh với camera của rig
        var defaultCam = GameObject.Find("Main Camera");
        if (defaultCam && !defaultCam.transform.IsChildOf(rig.transform))
            Object.DestroyImmediate(defaultCam);
    }

    internal static void EnsureEventSystem()
    {
        var es = Object.FindFirstObjectByType<EventSystem>();
        if (!es) es = new GameObject("EventSystem", typeof(EventSystem)).GetComponent<EventSystem>();

        // Module cũ tranh quyền với XRUIInputModule
        foreach (var m in es.GetComponents<BaseInputModule>())
            if (!(m is XRUIInputModule)) Object.DestroyImmediate(m);
        if (!es.GetComponent<XRUIInputModule>()) es.gameObject.AddComponent<XRUIInputModule>();
    }

    static void AddToBuildSettings()
    {
        var list = new System.Collections.Generic.List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);

        void Ensure(string path, int index)
        {
            var i = list.FindIndex(s => s.path == path);
            if (i >= 0) { list[i].enabled = true; return; }
            var entry = new EditorBuildSettingsScene(path, true);
            if (index >= 0 && index <= list.Count) list.Insert(index, entry); else list.Add(entry);
        }

        Ensure(HubScene, 0);          // Hub là scene mở đầu
        Ensure(TrainingScene, -1);
        Ensure(PracticeScene, -1);
        EditorBuildSettings.scenes = list.ToArray();
    }

    // ---------- Menu ----------

    static void BuildMenu()
    {
        var root = new GameObject("HubMenu", typeof(RectTransform));
        var rt = (RectTransform)root.transform;
        rt.sizeDelta = CanvasSize;
        rt.localScale = Vector3.one * CanvasScale;
        rt.position = MenuPosition;     // xoay 0 độ: mặt đọc được của Canvas là mặt -Z, nhìn từ rig ở gốc tọa độ

        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        var cam = Camera.main;
        if (cam) canvas.worldCamera = cam;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.dynamicPixelsPerUnit = 3f;      // chữ nhỏ trong VR cần mật độ điểm ảnh cao
        root.AddComponent<TrackedDeviceGraphicRaycaster>();
        var menu = root.AddComponent<HubMenu>();
        var fx = root.AddComponent<HubMenuFx>();

        // Nền + khung
        Stretch("Backdrop", rt, Backdrop, 0f);
        Frame("Frame", rt, 8f, 2f, new Color(Green.r, Green.g, Green.b, 0.35f));
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
                Corner(rt, sx, sy, 8f, 64f, 5f, Green);

        // Thanh trên cùng
        Text("TopLeft", rt, "// SWAT-NET  ::  SECURE LINK", 20, Dim, TextAlignmentOptions.MidlineLeft,
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(44f, -44f), new Vector2(520f, 28f), 3f);
        var dot = Img("StatusDot", rt, Green,
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), new Vector2(-190f, -44f), new Vector2(12f, 12f));
        Text("TopRight", rt, "SYS ONLINE", 20, Green, TextAlignmentOptions.MidlineRight,
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), new Vector2(-44f, -44f), new Vector2(140f, 28f), 3f);

        // Tiêu đề
        var title = Text("Title", rt, $"VR <color=#{ColorUtility.ToHtmlStringRGB(Green)}>SWAT</color>", 128, TextMain,
            TextAlignmentOptions.Center, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, -135f), new Vector2(900f, 150f), 14f);
        title.fontStyle = FontStyles.Bold;
        Text("Subtitle", rt, "TACTICAL  TRAINING  SIMULATOR", 26, Dim, TextAlignmentOptions.Center,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -222f), new Vector2(800f, 36f), 10f);

        // Vạch phân cách
        Img("Divider", rt, new Color(Green.r, Green.g, Green.b, 0.55f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -258f), new Vector2(620f, 2f));
        Img("DividerMark", rt, Green,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -258f), new Vector2(60f, 6f));

        // Ba nút
        var list = new GameObject("Buttons", typeof(RectTransform));
        list.transform.SetParent(rt, false);
        Place((RectTransform)list.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -284f), new Vector2(560f, 262f));
        var vlg = list.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 14f;
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = false;
        vlg.childForceExpandHeight = false;

        var training = MakeButton(list.transform, "TrainingButton", "01", "TRAINING", "BASIC CQB DRILLS", Green);
        var practice = MakeButton(list.transform, "PracticeButton", "02", "PRACTICE", "LIVE-FIRE RANGE", Green);
        var quit = MakeButton(list.transform, "QuitButton", "03", "QUIT", "EXIT TO DESKTOP", Red);

        UnityEventTools.AddPersistentListener(training.onClick, menu.LoadTraining);
        UnityEventTools.AddPersistentListener(practice.onClick, menu.LoadPractice);
        UnityEventTools.AddPersistentListener(quit.onClick, menu.Quit);

        // Dòng trạng thái lỗi + chân trang
        var status = Text("Status", rt, "", 20, Red, TextAlignmentOptions.Center,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), new Vector2(0f, 70f), new Vector2(800f, 28f), 3f);
        var cursor = Text("Cursor", rt, "> AWAITING OPERATOR INPUT_", 18, Dim, TextAlignmentOptions.MidlineLeft,
            new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0.5f), new Vector2(44f, 36f), new Vector2(520f, 26f), 3f);
        Text("Build", rt, "BUILD 0.1  //  RESTRICTED", 18, Dim, TextAlignmentOptions.MidlineRight,
            new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0.5f), new Vector2(-44f, 36f), new Vector2(420f, 26f), 3f);

        // Vạch quét nằm trên cùng, không chặn tia
        var scan = Img("ScanLine", rt, new Color(Green.r, Green.g, Green.b, 0.06f),
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 14f));

        Set(menu, "statusText", status);
        Set(fx, "scanLine", scan.rectTransform);
        Set(fx, "statusDot", dot);
        Set(fx, "title", title);
        Set(fx, "cursorText", cursor);

        Undo.RegisterCreatedObjectUndo(root, "Create Hub Menu");
    }

    internal static Button MakeButton(Transform parent, string name, string index, string labelText, string descText, Color accent)
    {
        var idleBorder = new Color(accent.r, accent.g, accent.b, 0.35f);

        // Image gốc làm viền (Inner phủ lên chừa 2 đơn vị), cũng là Graphic nhận tia
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement), typeof(HubButtonFx));
        go.transform.SetParent(parent, false);
        var border = go.GetComponent<Image>();
        border.color = idleBorder;
        var le = go.GetComponent<LayoutElement>();
        le.preferredWidth = 560f;
        le.preferredHeight = 78f;
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = border;
        btn.transition = Selectable.Transition.None;      // HubButtonFx tự lo màu

        var rect = (RectTransform)go.transform;
        Stretch("Inner", rect, ButtonInner, 2f);

        var fill = Stretch("Fill", rect, accent, 2f);
        fill.rectTransform.pivot = new Vector2(0f, 0.5f);
        fill.rectTransform.localScale = new Vector3(0.0001f, 1f, 1f);

        Img("Tick", rect, accent, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(0f, 0f), new Vector2(6f, 78f));

        var idx = Text("Index", rect, index, 20, Dim, TextAlignmentOptions.MidlineLeft,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(26f, 0f), new Vector2(50f, 30f), 2f);
        var label = Text("Label", rect, labelText, 34, TextMain, TextAlignmentOptions.MidlineLeft,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(80f, 0f), new Vector2(230f, 50f), 6f);
        label.fontStyle = FontStyles.Bold;
        var desc = Text("Description", rect, descText, 17, Dim, TextAlignmentOptions.MidlineRight,
            new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-24f, 0f), new Vector2(220f, 26f), 2f);

        var fx = go.GetComponent<HubButtonFx>();
        Set(fx, "border", border);
        Set(fx, "fill", fill);
        Set(fx, "label", label);
        Set(fx, "description", desc);
        var so = new SerializedObject(fx);
        so.FindProperty("accent").colorValue = accent;
        so.FindProperty("idleBorder").colorValue = idleBorder;
        so.ApplyModifiedPropertiesWithoutUndo();

        idx.raycastTarget = false;
        return btn;
    }

    // ---------- Helper dựng uGUI ----------

    internal static void Place(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = aMin;
        rt.anchorMax = aMax;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    internal static Image Img(string name, Transform parent, Color color,
        Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        Place((RectTransform)go.transform, aMin, aMax, pivot, pos, size);
        return img;
    }

    // Phủ kín parent, thụt vào inset ở cả bốn cạnh
    internal static Image Stretch(string name, Transform parent, Color color, float inset)
    {
        return Img(name, parent, color, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, new Vector2(-2f * inset, -2f * inset));
    }

    internal static void Frame(string name, Transform parent, float inset, float thick, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        Place(rt, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

        var h = new Vector2(-2f * inset, thick);
        var v = new Vector2(thick, -2f * inset);
        Img("Top", rt, color, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -inset), h);
        Img("Bottom", rt, color, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, inset), h);
        Img("Left", rt, color, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(inset, 0f), v);
        Img("Right", rt, color, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), new Vector2(-inset, 0f), v);
    }

    // Khung góc chữ L ở một góc: sx, sy = +-1 là góc phải/trái, trên/dưới
    internal static void Corner(Transform parent, int sx, int sy, float inset, float length, float thick, Color color)
    {
        var a = new Vector2(sx > 0 ? 1f : 0f, sy > 0 ? 1f : 0f);
        var pos = new Vector2(-sx * inset, -sy * inset);
        Img("CornerH", parent, color, a, a, a, pos, new Vector2(length, thick));
        Img("CornerV", parent, color, a, a, a, pos, new Vector2(thick, length));
    }

    internal static TextMeshProUGUI Text(string name, Transform parent, string text, float size, Color color,
        TextAlignmentOptions align, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 box, float spacing)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Place((RectTransform)go.transform, aMin, aMax, pivot, pos, box);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (font) t.font = font;
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.characterSpacing = spacing;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.raycastTarget = false;
        return t;
    }

    internal static void Set(Object target, string field, Object value)
    {
        var so = new SerializedObject(target);
        so.FindProperty(field).objectReferenceValue = value;
        so.ApplyModifiedPropertiesWithoutUndo();
    }
}
