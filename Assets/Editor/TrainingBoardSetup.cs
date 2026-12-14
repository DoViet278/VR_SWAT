using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRSwat.Tutorial;

/// <summary>
/// Dựng prefab bảng hướng dẫn phòng tập (theme quân đội) cho <see cref="TutorialBoard"/>.
///
/// Gồm HAI canvas World Space độc lập, cùng nằm dưới gốc "TrainingBoard":
///  - BoardCanvas    (1200 x 700 px = 1.2 x 0.7 m): tiêu đề, nhiệm vụ, dải ghi chú.
///  - ProgressCanvas (1200 x 150 px, đặt ngay dưới bảng): chữ tiến độ + thanh đầy dần.
/// Tiến độ đổi số liên tục nên để canvas riêng, chỉ canvas nhỏ rebuild, bảng chữ dài không bị
/// rebuild theo. Hai canvas là anh em (không lồng nhau) nên kéo ProgressCanvas đi chỗ khác
/// (cạnh bên, mặt bàn...) cũng được.
///
/// Bảng màu: nền xanh rêu đen, khung oliu, điểm nhấn vàng hổ phách, chữ trắng ngà. Chữ to
/// (tiêu đề 54, nội dung 44) để đọc được từ 2–3 m trong kính VR.
///
/// Menu:
///  - Tools > VR SWAT > Create Training Board Prefab: dựng và lưu Assets/Prefabs/TrainingBoard.prefab.
///  - Tools > VR SWAT > Swap Selected Board With Training Board: chọn bảng cũ trong scene rồi chạy,
///    bảng mới đặt đúng chỗ bảng cũ, mọi phòng tập đang trỏ tới bảng cũ được trỏ sang bảng mới.
/// </summary>
public static class TrainingBoardSetup
{
    private const string PrefabPath = "Assets/Prefabs/TrainingBoard.prefab";
    private const string FontPath = "Assets/Fonts/VRSwat UI SDF.asset";

    private const float PixelToMeter = 0.001f;
    private static readonly Vector2 BoardSize = new Vector2(1200f, 700f);
    private static readonly Vector2 ProgressSize = new Vector2(1200f, 150f);
    private const float ProgressGap = 24f;

    // ===== Bảng màu quân đội =====
    private static readonly Color BgColor = Hex("14170F", 0.96f);     // xanh rêu gần đen
    private static readonly Color HeaderColor = Hex("38431F");        // oliu
    private static readonly Color FrameColor = Hex("5B6B2E");         // viền oliu sáng
    private static readonly Color AmberColor = Hex("E0A93A");         // vàng hổ phách
    private static readonly Color BoneColor = Hex("ECE7D4");          // trắng ngà
    private static readonly Color KhakiDim = Hex("9AA07A");           // kaki mờ
    private static readonly Color DarkInk = Hex("16180F");            // chữ tối trên nền vàng
    private static readonly Color TrackColor = Hex("262D16");         // rãnh thanh tiến độ

    private static TMP_FontAsset font;

    [MenuItem("Tools/VR SWAT/Create Training Board Prefab")]
    private static void CreatePrefab()
    {
        GameObject root = Build();
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool ok);
        Object.DestroyImmediate(root);

        if (!ok)
        {
            Debug.LogError($"Không lưu được prefab {PrefabPath}.");
            return;
        }

        EditorGUIUtility.PingObject(prefab);
        Selection.activeObject = prefab;
        Debug.Log($"Đã dựng {PrefabPath}: BoardCanvas + ProgressCanvas riêng. Kéo vào scene, hoặc " +
                  "chọn bảng cũ rồi chạy Tools > VR SWAT > Swap Selected Board With Training Board.",
                  prefab);
    }

    [MenuItem("Tools/VR SWAT/Swap Selected Board With Training Board")]
    private static void SwapSelected()
    {
        GameObject sel = Selection.activeGameObject;
        TutorialBoard old = sel ? sel.GetComponentInParent<TutorialBoard>() : null;
        if (old == null || EditorUtility.IsPersistent(old))
        {
            EditorUtility.DisplayDialog("Swap Training Board",
                "Chọn một TutorialBoard đang nằm trong scene (bảng cũ) rồi chạy lại.", "OK");
            return;
        }

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
        {
            CreatePrefab();
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) return;
        }

        Transform oldT = old.transform;
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, oldT.gameObject.scene);
        Undo.RegisterCreatedObjectUndo(inst, "Swap Training Board");
        inst.transform.SetParent(oldT.parent, false);
        inst.transform.SetPositionAndRotation(oldT.position, oldT.rotation);
        inst.transform.SetSiblingIndex(oldT.GetSiblingIndex() + 1);
        TutorialBoard fresh = inst.GetComponent<TutorialBoard>();

        int rewired = 0;
        foreach (var room in Object.FindObjectsByType<TutorialRoomBase>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (room.board != old) continue;
            Undo.RecordObject(room, "Swap Training Board");
            room.board = fresh;
            EditorUtility.SetDirty(room);
            rewired++;
        }

        Undo.SetCurrentGroupName("Swap Training Board");
        Undo.DestroyObjectImmediate(oldT.gameObject);
        Selection.activeGameObject = inst;
        Debug.Log($"Đã thay bảng cũ bằng TrainingBoard, trỏ lại {rewired} phòng tập. Ctrl+Z để hoàn tác.",
                  inst);
    }

    // ===================================================================================

    private static GameObject Build()
    {
        font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null) font = TMP_Settings.defaultFontAsset;

        var root = new GameObject("TrainingBoard");
        TutorialBoard board = root.AddComponent<TutorialBoard>();

        // ---------- BoardCanvas ----------
        RectTransform main = AddCanvas(root.transform, "BoardCanvas", BoardSize, Vector3.zero);

        Stretch(AddImage(main, "Background", BgColor).rectTransform, 0f);
        AddFrame(main, 10f, 3f, FrameColor);

        // Thanh tiêu đề
        RectTransform header = AddImage(main, "Header", HeaderColor).rectTransform;
        TopBand(header, 10f, 110f, 10f);

        Image tag = AddImage(header, "TitleTag", AmberColor);
        Place(tag.rectTransform, new Vector2(0f, 0.5f), new Vector2(28f, 0f), new Vector2(14f, 70f),
            new Vector2(0f, 0.5f));

        TMP_Text title = AddText(header, "Title", "ROOM 1 · WEAPON HANDLING", 54f,
            TextAlignmentOptions.MidlineLeft, BoneColor);
        title.fontStyle = FontStyles.Bold | FontStyles.UpperCase;
        title.characterSpacing = 4f;
        title.enableAutoSizing = true;
        title.fontSizeMin = 34f;
        title.fontSizeMax = 54f;
        SetOffsets(title.rectTransform, new Vector2(60f, 0f), new Vector2(-330f, 0f));

        TMP_Text unit = AddText(header, "UnitTag", "SWAT // TRAINING", 22f,
            TextAlignmentOptions.MidlineRight, KhakiDim);
        unit.characterSpacing = 8f;
        unit.fontStyle = FontStyles.Bold;
        Place(unit.rectTransform, new Vector2(1f, 0.5f), new Vector2(-30f, 0f), new Vector2(300f, 60f),
            new Vector2(1f, 0.5f));

        // Dải sọc cảnh báo ngay dưới tiêu đề
        RectTransform hazard = AddHazardStripe(main, "HazardStripe", 14f);
        TopBand(hazard, 120f, 14f, 10f);

        // Section label "OBJECTIVE"
        TMP_Text section = AddText(main, "SectionLabel", "// OBJECTIVE", 26f,
            TextAlignmentOptions.MidlineLeft, AmberColor);
        section.fontStyle = FontStyles.Bold;
        section.characterSpacing = 10f;
        TopBand(section.rectTransform, 152f, 40f, 60f);

        Image rule = AddImage(main, "SectionRule", new Color(FrameColor.r, FrameColor.g, FrameColor.b, 0.6f));
        TopBand(rule.rectTransform, 196f, 2f, 60f);

        // Nội dung hướng dẫn: chữ to, tự co khi dài
        TMP_Text instruction = AddText(main, "Instruction",
            "Pick up the weapon from the table with the Grip button, then shoot the targets ahead.", 44f,
            TextAlignmentOptions.TopLeft, BoneColor);
        instruction.textWrappingMode = TextWrappingModes.Normal;
        instruction.enableAutoSizing = true;
        instruction.fontSizeMin = 30f;
        instruction.fontSizeMax = 46f;
        instruction.lineSpacing = 12f;
        var instRect = instruction.rectTransform;
        instRect.anchorMin = Vector2.zero;
        instRect.anchorMax = Vector2.one;
        instRect.offsetMin = new Vector2(60f, 160f);     // chừa chỗ dải ghi chú
        instRect.offsetMax = new Vector2(-60f, -218f);

        // Dải ghi chú: nền hổ phách, ô "!" tối bên trái
        Image notePanel = AddImage(main, "NotePanel", AmberColor);
        var noteRect = notePanel.rectTransform;
        noteRect.anchorMin = new Vector2(0f, 0f);
        noteRect.anchorMax = new Vector2(1f, 0f);
        noteRect.pivot = new Vector2(0.5f, 0f);
        noteRect.offsetMin = new Vector2(40f, 40f);
        noteRect.offsetMax = new Vector2(-40f, 140f);

        Image noteIconBg = AddImage(noteRect, "NoteIcon", DarkInk);
        var iconRect = noteIconBg.rectTransform;
        iconRect.anchorMin = new Vector2(0f, 0f);
        iconRect.anchorMax = new Vector2(0f, 1f);
        iconRect.pivot = new Vector2(0f, 0.5f);
        iconRect.offsetMin = new Vector2(0f, 0f);
        iconRect.offsetMax = new Vector2(100f, 0f);
        TMP_Text bang = AddText(iconRect, "Mark", "!", 64f, TextAlignmentOptions.Center, AmberColor);
        bang.fontStyle = FontStyles.Bold;
        Stretch(bang.rectTransform, 0f);

        TMP_Text note = AddText(noteRect, "Note", "Note: keep your finger off the trigger until you are aiming.", 34f,
            TextAlignmentOptions.MidlineLeft, DarkInk);
        note.fontStyle = FontStyles.Bold;
        note.textWrappingMode = TextWrappingModes.Normal;
        note.enableAutoSizing = true;
        note.fontSizeMin = 22f;
        note.fontSizeMax = 34f;
        Stretch(note.rectTransform, 0f);
        SetOffsets(note.rectTransform, new Vector2(124f, 8f), new Vector2(-24f, -8f));

        AddCornerBrackets(main, 70f, 8f, AmberColor);

        // ---------- ProgressCanvas (canvas riêng) ----------
        float y = -(BoardSize.y + ProgressSize.y) * 0.5f - ProgressGap;
        RectTransform prog = AddCanvas(root.transform, "ProgressCanvas", ProgressSize,
            new Vector3(0f, y * PixelToMeter, 0f));

        Stretch(AddImage(prog, "Background", BgColor).rectTransform, 0f);
        AddFrame(prog, 8f, 3f, FrameColor);

        Image label = AddImage(prog, "LabelBlock", HeaderColor);
        var labelRect = label.rectTransform;
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(0f, 1f);
        labelRect.pivot = new Vector2(0f, 0.5f);
        labelRect.offsetMin = new Vector2(8f, 8f);
        labelRect.offsetMax = new Vector2(248f, -8f);
        TMP_Text labelText = AddText(labelRect, "Label", "PROGRESS", 30f, TextAlignmentOptions.Center,
            AmberColor);
        labelText.fontStyle = FontStyles.Bold;
        labelText.characterSpacing = 8f;
        Stretch(labelText.rectTransform, 0f);

        TMP_Text progress = AddText(prog, "Progress", "Targets hit  <color=#E0A93A>3</color><color=#9AA07A>/5</color>",
            44f, TextAlignmentOptions.MidlineLeft, BoneColor);
        progress.fontStyle = FontStyles.Bold;
        progress.enableAutoSizing = true;
        progress.fontSizeMin = 28f;
        progress.fontSizeMax = 44f;
        var progRect = progress.rectTransform;
        progRect.anchorMin = new Vector2(0f, 0.38f);
        progRect.anchorMax = new Vector2(1f, 1f);
        progRect.offsetMin = new Vector2(280f, 0f);
        progRect.offsetMax = new Vector2(-40f, -10f);

        // Thanh tiến độ có vạch chia kiểu thước ngắm
        Image track = AddImage(prog, "Track", TrackColor);
        var trackRect = track.rectTransform;
        trackRect.anchorMin = new Vector2(0f, 0f);
        trackRect.anchorMax = new Vector2(1f, 0f);
        trackRect.pivot = new Vector2(0.5f, 0f);
        trackRect.offsetMin = new Vector2(280f, 26f);
        trackRect.offsetMax = new Vector2(-40f, 48f);

        Image fill = AddImage(trackRect, "Fill", AmberColor);
        var fillRect = fill.rectTransform;
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = new Vector2(0.6f, 1f);
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;

        // Vạch chia: số ô = goal, TutorialBoard tự sinh thêm/ẩn bớt vạch lúc chạy.
        // Dựng sẵn 4 vạch (5 ô) để xem trước; vạch đầu tiên làm mẫu để nhân bản.
        var ticksGo = new GameObject("Ticks", typeof(RectTransform));
        ticksGo.layer = trackRect.gameObject.layer;
        ticksGo.transform.SetParent(trackRect, false);
        var ticksRect = (RectTransform)ticksGo.transform;
        Stretch(ticksRect, 0f);
        const int previewCells = 5;
        for (int i = 1; i < previewCells; i++)
        {
            Image tick = AddImage(ticksRect, "Tick", BgColor);
            var t = tick.rectTransform;
            t.anchorMin = new Vector2((float)i / previewCells, 0f);
            t.anchorMax = new Vector2((float)i / previewCells, 1f);
            t.sizeDelta = new Vector2(4f, 0f);
            t.anchoredPosition = Vector2.zero;
        }

        AddCornerBrackets(prog, 36f, 6f, AmberColor);

        // ---------- Nối vào TutorialBoard ----------
        var so = new SerializedObject(board);
        so.FindProperty("titleText").objectReferenceValue = title;
        so.FindProperty("instructionText").objectReferenceValue = instruction;
        so.FindProperty("progressText").objectReferenceValue = progress;
        so.FindProperty("noteText").objectReferenceValue = note;
        so.FindProperty("progressPanel").objectReferenceValue = prog.gameObject;
        so.FindProperty("progressFill").objectReferenceValue = fillRect;
        so.FindProperty("progressTicks").objectReferenceValue = ticksRect;
        so.FindProperty("notePanel").objectReferenceValue = notePanel.gameObject;
        so.FindProperty("progressCountColor").colorValue = AmberColor;
        so.FindProperty("progressGoalColor").colorValue = KhakiDim;
        so.ApplyModifiedPropertiesWithoutUndo();

        return root;
    }

    // ===== Helpers =====

    private static RectTransform AddCanvas(Transform parent, string name, Vector2 size, Vector3 localPos)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        go.layer = LayerMask.NameToLayer("UI");
        go.transform.SetParent(parent, false);

        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 |
                                          AdditionalCanvasShaderChannels.Normal |
                                          AdditionalCanvasShaderChannels.Tangent;

        var rect = (RectTransform)go.transform;
        rect.sizeDelta = size;
        rect.localPosition = localPos;
        rect.localScale = Vector3.one * PixelToMeter;
        return rect;
    }

    private static Image AddImage(Transform parent, string name, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static TMP_Text AddText(Transform parent, string name, string content, float size,
        TextAlignmentOptions alignment, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);

        var text = go.GetComponent<TextMeshProUGUI>();
        if (font) text.font = font;
        text.text = content;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = color;
        text.raycastTarget = false;
        text.richText = true;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return text;
    }

    // Viền mảnh 4 cạnh, thụt vào "inset" px.
    private static void AddFrame(RectTransform parent, float inset, float thickness, Color color)
    {
        var frame = new GameObject("Frame", typeof(RectTransform));
        frame.layer = parent.gameObject.layer;
        frame.transform.SetParent(parent, false);
        var f = (RectTransform)frame.transform;
        Stretch(f, inset);

        Edge(f, "Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, thickness), color);
        Edge(f, "Bottom", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, thickness), color);
        Edge(f, "Left", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(thickness, 0f), color);
        Edge(f, "Right", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(thickness, 0f), color);
    }

    private static void Edge(RectTransform parent, string name, Vector2 min, Vector2 max, Vector2 size, Color c)
    {
        RectTransform r = AddImage(parent, name, c).rectTransform;
        r.anchorMin = min;
        r.anchorMax = max;
        r.pivot = new Vector2(Mathf.Lerp(min.x, max.x, 0.5f), Mathf.Lerp(min.y, max.y, 0.5f));
        r.sizeDelta = size;
        r.anchoredPosition = Vector2.zero;
    }

    // Góc chữ L kiểu khung ngắm ở 4 góc.
    private static void AddCornerBrackets(RectTransform parent, float length, float thickness, Color color)
    {
        var holder = new GameObject("CornerBrackets", typeof(RectTransform));
        holder.layer = parent.gameObject.layer;
        holder.transform.SetParent(parent, false);
        var h = (RectTransform)holder.transform;
        Stretch(h, 0f);

        Vector2[] corners = { new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, 0), new Vector2(1, 0) };
        foreach (Vector2 c in corners)
        {
            string n = (c.y > 0 ? "Top" : "Bottom") + (c.x > 0 ? "Right" : "Left");
            RectTransform hor = AddImage(h, n + "_H", color).rectTransform;
            hor.anchorMin = hor.anchorMax = hor.pivot = c;
            hor.sizeDelta = new Vector2(length, thickness);
            hor.anchoredPosition = Vector2.zero;

            RectTransform ver = AddImage(h, n + "_V", color).rectTransform;
            ver.anchorMin = ver.anchorMax = ver.pivot = c;
            ver.sizeDelta = new Vector2(thickness, length);
            ver.anchoredPosition = Vector2.zero;
        }
    }

    // Dải sọc chéo vàng/đen, cắt gọn bằng RectMask2D.
    private static RectTransform AddHazardStripe(RectTransform parent, string name, float height)
    {
        Image bg = AddImage(parent, name, DarkInk);
        bg.gameObject.AddComponent<RectMask2D>();
        RectTransform r = bg.rectTransform;

        const float step = 44f;
        float width = BoardSize.x;
        for (float x = -height; x < width + height; x += step)
        {
            RectTransform s = AddImage(r, "Stripe", AmberColor).rectTransform;
            s.anchorMin = s.anchorMax = new Vector2(0f, 0.5f);
            s.pivot = new Vector2(0.5f, 0.5f);
            s.sizeDelta = new Vector2(step * 0.5f, height * 3f);
            s.anchoredPosition = new Vector2(x, 0f);
            s.localRotation = Quaternion.Euler(0f, 0f, -40f);
        }
        return r;
    }

    // Dải ngang bám mép trên, cách mép trên "top" px, thụt hai bên "side" px.
    private static void TopBand(RectTransform r, float top, float height, float side)
    {
        r.anchorMin = new Vector2(0f, 1f);
        r.anchorMax = new Vector2(1f, 1f);
        r.pivot = new Vector2(0.5f, 1f);
        r.offsetMin = new Vector2(side, -top - height);
        r.offsetMax = new Vector2(-side, -top);
    }

    private static void Place(RectTransform r, Vector2 anchor, Vector2 pos, Vector2 size, Vector2 pivot)
    {
        r.anchorMin = r.anchorMax = anchor;
        r.pivot = pivot;
        r.sizeDelta = size;
        r.anchoredPosition = pos;
    }

    private static void Stretch(RectTransform r, float inset)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(inset, inset);
        r.offsetMax = new Vector2(-inset, -inset);
    }

    private static void SetOffsets(RectTransform r, Vector2 min, Vector2 max)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = min;
        r.offsetMax = max;
    }

    private static Color Hex(string hex, float a = 1f)
    {
        ColorUtility.TryParseHtmlString("#" + hex, out Color c);
        c.a = a;
        return c;
    }
}
