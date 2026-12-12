using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Chụp ảnh toàn bộ Behavior Graph của NPC (Enemy/Hostage/Teammate) để đưa vào báo cáo.
/// Mở từng graph trong cửa sổ Behavior, ẩn các panel nổi, pan canvas theo từng ô rồi ghép lại.
/// Graph quá dài (tỉ lệ ngang lớn) được chia đôi bằng nhau và xếp chồng trong một ảnh chung.
/// </summary>
public static class BehaviorGraphCaptureTool
{
    static readonly string[] k_Graphs =
    {
        "Assets/Behaviour Graphs/NPC/Enemy.asset",
        "Assets/Behaviour Graphs/NPC/Hostage.asset",
        "Assets/Behaviour Graphs/NPC/Teammate.asset",
    };

    const float k_Zoom = 1f;
    const float k_Margin = 40f;
    const float k_SplitAspect = 2.2f;
    const double k_Wait = 0.45;

    public static string OutputDir => Path.GetFullPath(Path.Combine(Application.dataPath, "../BaoCao_BehaviorGraphs"));

    static List<Action> s_Steps;
    static double s_NextTime;

    [MenuItem("Tools/NPC/Capture Behavior Graphs")]
    public static void CaptureAll()
    {
        Directory.CreateDirectory(OutputDir);
        s_Steps = new List<Action>();
        foreach (var path in k_Graphs) EnqueueGraph(path);
        s_Steps.Add(() => Debug.Log("[GraphCapture] Done -> " + OutputDir));
        s_NextTime = EditorApplication.timeSinceStartup + 0.2;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        if (EditorApplication.timeSinceStartup < s_NextTime) return;
        if (s_Steps == null || s_Steps.Count == 0) { EditorApplication.update -= Tick; return; }
        try { var a = s_Steps[0]; s_Steps.RemoveAt(0); a(); }
        catch (Exception e) { Debug.LogException(e); s_Steps.Clear(); EditorApplication.update -= Tick; }
        s_NextTime = EditorApplication.timeSinceStartup + k_Wait;
    }

    // ---------- per graph ----------
    class Ctx
    {
        public string path;
        public EditorWindow window;
        public VisualElement canvas;
        public Rect content;      // content bounds in panel coords at capture zoom
        public Rect view;         // canvas viewport rect in panel coords
        public int cols, rows, tileW, tileH;
        public Texture2D full;
        public float ppp;
    }

    static void EnqueueGraph(string path)
    {
        var c = new Ctx { path = path };
        s_Steps.Add(() => OpenWindow(c));
        s_Steps.Add(() => { });
        s_Steps.Add(() => Prepare(c));
        s_Steps.Add(() => { });
        s_Steps.Add(() => Measure(c));
    }

    static Type T(string name)
    {
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            var t = a.GetType(name);
            if (t != null) return t;
        }
        throw new Exception("Type not found " + name);
    }

    static void OpenWindow(Ctx c)
    {
        var winType = T("Unity.Behavior.BehaviorWindow");
        foreach (var w in Resources.FindObjectsOfTypeAll(winType)) ((EditorWindow)w).Close();

        var graphType = T("Unity.Behavior.BehaviorAuthoringGraph");
        var asset = AssetDatabase.LoadAssetAtPath(c.path, graphType);
        winType.GetMethod("Open", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { asset });

        c.window = (EditorWindow)Resources.FindObjectsOfTypeAll(winType)[0];
        c.window.position = new Rect(60, 60, 1400, 740);
        c.window.Focus();
        c.window.Repaint();
    }

    static void Prepare(Ctx c)
    {
        var root = c.window.rootVisualElement;
        // ẩn các panel nổi (Blackboard, Inspector) để không che graph
        root.Query<VisualElement>().ForEach(e =>
        {
            var tn = e.GetType().Name;
            if (tn == "FloatingPanel") e.style.display = DisplayStyle.None;
        });
        c.canvas = root.Q<VisualElement>(null, "appui-canvas") ?? FindByType(root, "Canvas");
        if (c.canvas == null) throw new Exception("Canvas not found");
        SetProp(c.canvas, "zoom", k_Zoom);
        c.window.Repaint();
    }

    static VisualElement FindByType(VisualElement root, string typeName)
    {
        VisualElement found = null;
        root.Query<VisualElement>().ForEach(e => { if (found == null && e.GetType().Name == typeName) found = e; });
        return found;
    }

    static void SetProp(object o, string name, object v) => o.GetType().GetProperty(name).SetValue(o, v);
    static object GetProp(object o, string name) => o.GetType().GetProperty(name).GetValue(o);

    static Rect ContentBounds(Ctx c)
    {
        bool any = false;
        Rect r = default;
        foreach (var child in c.canvas.contentContainer.Children())
        {
            Collect(child, ref r, ref any, 0);
        }
        return r;
    }

    static void Collect(VisualElement e, ref Rect r, ref bool any, int depth)
    {
        if (e.resolvedStyle.display == DisplayStyle.None) return;
        var tn = e.GetType().Name;
        bool isNodeLike = tn.EndsWith("UI") || tn.Contains("Node") || tn.Contains("Edge");
        if (isNodeLike && e.worldBound.width > 1 && e.worldBound.height > 1 && !float.IsNaN(e.worldBound.x))
        {
            var b = e.worldBound;
            if (!any) { r = b; any = true; }
            else r = Rect.MinMaxRect(Mathf.Min(r.xMin, b.xMin), Mathf.Min(r.yMin, b.yMin), Mathf.Max(r.xMax, b.xMax), Mathf.Max(r.yMax, b.yMax));
            return;
        }
        if (depth < 4)
            foreach (var ch in e.Children()) Collect(ch, ref r, ref any, depth + 1);
    }

    static void Measure(Ctx c)
    {
        c.ppp = EditorGUIUtility.pixelsPerPoint;
        c.view = c.canvas.worldBound;
        var b = ContentBounds(c);
        b = Rect.MinMaxRect(b.xMin - k_Margin, b.yMin - k_Margin, b.xMax + k_Margin, b.yMax + k_Margin);
        c.content = b;
        c.tileW = Mathf.FloorToInt(c.view.width);
        c.tileH = Mathf.FloorToInt(c.view.height);
        c.cols = Mathf.CeilToInt(b.width / c.tileW);
        c.rows = Mathf.CeilToInt(b.height / c.tileH);
        Debug.Log($"[GraphCapture] {Path.GetFileNameWithoutExtension(c.path)} content={b} view={c.view} ppp={c.ppp} tiles={c.cols}x{c.rows} win={c.window.position}");

        int fw = Mathf.RoundToInt(b.width * c.ppp), fh = Mathf.RoundToInt(b.height * c.ppp);
        c.full = new Texture2D(fw, fh, TextureFormat.RGB24, false);

        var tiles = new List<Action>();
        // bring first content point to viewport origin, then step tiles
        Vector2 origin = c.content.position;
        for (int ty = 0; ty < c.rows; ty++)
        for (int tx = 0; tx < c.cols; tx++)
        {
            int x = tx, y = ty;
            tiles.Add(() => PanTo(c, origin + new Vector2(x * c.tileW, y * c.tileH)));
            tiles.Add(() => Grab(c, x, y));
        }
        tiles.Add(() => Save(c)); s_Steps.InsertRange(0, tiles);
    }

    // Vị trí (theo panel) hiện tại của điểm content đã chọn, dịch nó tới góc trên-trái viewport
    static Vector2 s_Target;
    static void PanTo(Ctx c, Vector2 panelPointAtMeasure)
    {
        // Tính lại offset tương đối so với lần đo: dùng tổng dịch chuyển đã áp dụng
        var cur = ContentBounds(c);
        var delta0 = cur.position - (c.content.position + new Vector2(k_Margin, k_Margin)); // content đã dịch bao nhiêu kể từ lúc đo
        var p = panelPointAtMeasure + delta0;
        var so = (Vector2)GetProp(c.canvas, "scrollOffset");
        SetProp(c.canvas, "scrollOffset", so + (p - c.view.position));
        c.window.Repaint();
    }

    static void Grab(Ctx c, int tx, int ty)
    {
        var winPos = c.window.position; // points, screen
        var screen = new Vector2((winPos.x + c.view.x) * c.ppp, (winPos.y + c.view.y) * c.ppp);
        int w = Mathf.FloorToInt(c.tileW * c.ppp), h = Mathf.FloorToInt(c.tileH * c.ppp);
        var px = InternalEditorUtility.ReadScreenPixel(screen, w, h);

        int dx = Mathf.RoundToInt(tx * c.tileW * c.ppp);
        int dyTop = Mathf.RoundToInt(ty * c.tileH * c.ppp);
        // px rows are bottom-up; full texture rows are bottom-up too
        for (int row = 0; row < h; row++)
        {
            int yFromTop = dyTop + (h - 1 - row);
            int fy = c.full.height - 1 - yFromTop;
            if (fy < 0 || fy >= c.full.height) continue;
            for (int col = 0; col < w; col++)
            {
                int fx = dx + col;
                if (fx >= c.full.width) break;
                c.full.SetPixel(fx, fy, px[row * w + col]);
            }
        }
    }

    static void Save(Ctx c)
    {
        c.full.Apply();
        var name = Path.GetFileNameWithoutExtension(c.path);
        File.WriteAllBytes(Path.Combine(OutputDir, name + "_full.png"), c.full.EncodeToPNG());

        float aspect = (float)c.full.width / c.full.height;
        if (aspect > k_SplitAspect)
        {
            int half = Mathf.CeilToInt(c.full.width / 2f);
            int gap = Mathf.RoundToInt(16 * c.ppp);
            var outTex = new Texture2D(half, c.full.height * 2 + gap, TextureFormat.RGB24, false);
            var bg = new Color32(255, 255, 255, 255);
            var fill = new Color32[outTex.width * outTex.height];
            for (int i = 0; i < fill.Length; i++) fill[i] = bg;
            outTex.SetPixels32(fill);
            int H = c.full.height;
            for (int y = 0; y < H; y++)
            for (int x = 0; x < half; x++)
            {
                // nửa trái ở trên, nửa phải ở dưới
                outTex.SetPixel(x, y + H + gap, c.full.GetPixel(x, y));
                int rx = x + half;
                outTex.SetPixel(x, y, rx < c.full.width ? c.full.GetPixel(rx, y) : c.full.GetPixel(c.full.width - 1, 0));
            }
            outTex.Apply();
            File.WriteAllBytes(Path.Combine(OutputDir, name + "_split.png"), outTex.EncodeToPNG());
            Debug.Log($"[GraphCapture] {name}: split {c.full.width}x{c.full.height} -> {outTex.width}x{outTex.height}");
        }
        else Debug.Log($"[GraphCapture] {name}: {c.full.width}x{c.full.height}");
    }
}
