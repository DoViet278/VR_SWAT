using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Sinh tài nguyên hiệu ứng đạn / máu của NPC bằng code: texture vết máu (atlas 2x2), vũng máu, giọt máu; material URP
/// (Lit alpha-cutout cho vết máu / vũng máu, Particles Unlit cho giọt máu / sương máu / vệt đạn) và asset
/// Resources/NPCBulletFX. Chạy qua menu Tools > VR SWAT > Build Bullet / Blood FX (chạy lại sẽ ghi đè).
/// </summary>
public static class NPCBulletFXBuilder
{
    private const string Folder = "Assets/Prefabs/NPC/FX";
    private const string ResourcesFolder = "Assets/Resources";
    private const string AssetPath = ResourcesFolder + "/" + NPCBulletFX.ResourcePath + ".asset";
    private const string HitEffectPath = "Assets/Knife.PlayerController/Prefabs/HitEffect.prefab";

    [MenuItem("Tools/VR SWAT/Build Bullet - Blood FX")]
    public static void Build()
    {
        Directory.CreateDirectory(Folder);
        Directory.CreateDirectory(ResourcesFolder);

        Texture2D splatTex = SaveTexture("BloodSplatAtlas", BuildSplatAtlas(512), true);
        Texture2D poolTex = SaveTexture("BloodPool", BuildPool(512, 7), true);
        Texture2D dropTex = SaveTexture("BloodDroplet", BuildDroplet(64), false);

        Material splat = LitCutout("BloodSplat", splatTex, new Color(0.42f, 0.03f, 0.022f), 0.7f, 0.45f);
        Material pool = LitCutout("BloodPool", poolTex, new Color(0.34f, 0.018f, 0.012f), 0.82f, 0.5f);
        Material droplet = Particle("BloodDroplet", dropTex, Mode.Cutout);
        Material mist = Particle("BloodMist", dropTex, Mode.Alpha);
        Material tracer = Particle("BulletTracer", null, Mode.Additive);

        NPCBulletFX fx = AssetDatabase.LoadAssetAtPath<NPCBulletFX>(AssetPath);
        if (fx == null)
        {
            fx = ScriptableObject.CreateInstance<NPCBulletFX>();
            AssetDatabase.CreateAsset(fx, AssetPath);
        }
        fx.BloodSplatMaterial = splat;
        fx.BloodPoolMaterial = pool;
        fx.BloodDropletMaterial = droplet;
        fx.BloodMistMaterial = mist;
        fx.TracerMaterial = tracer;
        fx.FallbackImpactPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HitEffectPath);
        EditorUtility.SetDirty(fx);
        AssetDatabase.SaveAssets();
        Debug.Log($"[NPCBulletFX] Đã tạo {AssetPath} + texture / material trong {Folder}");
    }

    // ---------- Texture ----------

    private static Texture2D SaveTexture(string name, Texture2D tex, bool mips)
    {
        string path = $"{Folder}/{name}.png";
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.textureType = TextureImporterType.Default;
        imp.alphaSource = TextureImporterAlphaSource.FromInput;
        imp.alphaIsTransparency = true;
        imp.mipmapEnabled = mips;
        imp.mipMapsPreserveCoverage = true;   // giữ độ phủ alpha-cutout khi ở xa (vết máu không mỏng dần)
        imp.alphaTestReferenceValue = 0.5f;
        imp.wrapMode = TextureWrapMode.Clamp;
        imp.sRGBTexture = true;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static Texture2D NewTex(int size) =>
        new(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };

    /// <summary>2x2 vết máu bắn tóe: mảng chính viền răng cưa + tia văng một phía + giọt vệ tinh.</summary>
    private static Texture2D BuildSplatAtlas(int size)
    {
        Texture2D tex = NewTex(size);
        var px = new Color32[size * size];
        int cell = size / 2;
        var rng = new System.Random(1234);
        for (int c = 0; c < 4; c++)
        {
            int ox = (c % 2) * cell, oy = (c / 2) * cell;
            float[] mask = new float[cell * cell];
            float baseR = 0.22f + (float)rng.NextDouble() * 0.06f;
            float[] harm = RandomHarmonics(rng, 8, 0.12f);
            // Mảng chính.
            Stamp(mask, cell, 0.5f, 0.5f, baseR, harm);
            // Tia văng theo một hướng chính (máu bị đạn đẩy đi).
            float mainAngle = (float)(rng.NextDouble() * Mathf.PI * 2f);
            int streaks = 5 + rng.Next(6);
            for (int s = 0; s < streaks; s++)
            {
                float a = mainAngle + ((float)rng.NextDouble() - 0.5f) * 1.6f;
                float len = baseR + 0.05f + (float)rng.NextDouble() * 0.2f;
                float w = 0.012f + (float)rng.NextDouble() * 0.025f;
                int steps = 24;
                for (int k = 0; k <= steps; k++)
                {
                    float t = k / (float)steps;
                    float r = Mathf.Lerp(baseR * 0.6f, len, t);
                    float rad = Mathf.Lerp(w, w * 0.35f, t);
                    Stamp(mask, cell, 0.5f + Mathf.Cos(a) * r, 0.5f + Mathf.Sin(a) * r, rad, null);
                }
                Stamp(mask, cell, 0.5f + Mathf.Cos(a) * (len + 0.02f), 0.5f + Mathf.Sin(a) * (len + 0.02f), w * 0.9f, null);
            }
            // Giọt vệ tinh.
            int drops = 10 + rng.Next(12);
            for (int d = 0; d < drops; d++)
            {
                float a = mainAngle + ((float)rng.NextDouble() - 0.5f) * 3.2f;
                float r = baseR + 0.04f + (float)rng.NextDouble() * 0.2f;
                Stamp(mask, cell, 0.5f + Mathf.Cos(a) * r, 0.5f + Mathf.Sin(a) * r, 0.006f + (float)rng.NextDouble() * 0.016f, null);
            }
            for (int y = 0; y < cell; y++)
                for (int x = 0; x < cell; x++)
                {
                    float m = Mathf.Clamp01(mask[y * cell + x]);
                    float dx = x / (float)cell - 0.5f, dy = y / (float)cell - 0.5f;
                    float center = 1f - Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy) / 0.35f);
                    float noise = Mathf.PerlinNoise(x * 0.08f + c * 31f, y * 0.08f) * 0.25f;
                    float v = Mathf.Clamp01(0.75f + noise - center * 0.3f); // giữa đặc / sẫm hơn, mép nhạt hơn
                    byte b = (byte)(v * 255f);
                    px[(oy + y) * size + ox + x] = new Color32(b, b, b, (byte)(m * 255f));
                }
        }
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    /// <summary>Vũng máu: khối loang mép lượn sóng (vài hài bậc thấp) + vài thùy nhỏ, mép trong sẫm hơn.</summary>
    private static Texture2D BuildPool(int size, int seed)
    {
        Texture2D tex = NewTex(size);
        var px = new Color32[size * size];
        var rng = new System.Random(seed);
        float[] mask = new float[size * size];
        float[] harm = RandomHarmonics(rng, 5, 0.16f);
        Stamp(mask, size, 0.5f, 0.5f, 0.34f, harm);
        int lobes = 4 + rng.Next(3);
        for (int i = 0; i < lobes; i++)
        {
            float a = (float)(rng.NextDouble() * Mathf.PI * 2f);
            float r = 0.25f + (float)rng.NextDouble() * 0.1f;
            Stamp(mask, size, 0.5f + Mathf.Cos(a) * r, 0.5f + Mathf.Sin(a) * r, 0.08f + (float)rng.NextDouble() * 0.07f,
                RandomHarmonics(rng, 4, 0.12f));
        }
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float m = Mathf.Clamp01(mask[y * size + x]);
                float noise = Mathf.PerlinNoise(x * 0.03f, y * 0.03f) * 0.2f;
                float v = Mathf.Clamp01(0.8f + noise - (m > 0.5f && m < 0.75f ? 0.15f : 0f)); // viền sẫm (máu khô ở mép)
                byte b = (byte)(v * 255f);
                px[y * size + x] = new Color32(b, b, b, (byte)(m * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    private static Texture2D BuildDroplet(int size)
    {
        Texture2D tex = NewTex(size);
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size - 0.5f, dy = (y + 0.5f) / size - 0.5f;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / 0.5f;
                float a = Mathf.Clamp01((1f - d) * 3f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    private static float[] RandomHarmonics(System.Random rng, int count, float amp)
    {
        // [biên độ, pha] cho các tần số 2..count+1.
        float[] h = new float[count * 2];
        for (int i = 0; i < count; i++)
        {
            h[i * 2] = amp * (float)rng.NextDouble() / (1f + i * 0.5f);
            h[i * 2 + 1] = (float)(rng.NextDouble() * Mathf.PI * 2f);
        }
        return h;
    }

    /// <summary>Vẽ (max) một hình tròn biến dạng theo hài (r(θ) = R·(1 + Σ a·sin(kθ + φ))) vào mask, mép mềm 1.5 px.</summary>
    private static void Stamp(float[] mask, int size, float cx, float cy, float radius, float[] harm)
    {
        float maxR = radius * (1f + (harm != null ? 0.6f : 0f));
        int x0 = Mathf.Max(0, (int)((cx - maxR) * size) - 2), x1 = Mathf.Min(size - 1, (int)((cx + maxR) * size) + 2);
        int y0 = Mathf.Max(0, (int)((cy - maxR) * size) - 2), y1 = Mathf.Min(size - 1, (int)((cy + maxR) * size) + 2);
        float edge = 1.5f / size;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float dx = (x + 0.5f) / size - cx, dy = (y + 0.5f) / size - cy;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float r = radius;
                if (harm != null)
                {
                    float th = Mathf.Atan2(dy, dx), sum = 0f;
                    for (int i = 0; i < harm.Length / 2; i++) sum += harm[i * 2] * Mathf.Sin((i + 2) * th + harm[i * 2 + 1]);
                    r *= 1f + sum;
                }
                float v = Mathf.Clamp01((r - d) / edge + 0.5f);
                int idx = y * size + x;
                if (v > mask[idx]) mask[idx] = v;
            }
    }

    // ---------- Material ----------

    private enum Mode { Cutout, Alpha, Additive }

    private static Material LoadOrCreate(string name, string shaderName)
    {
        string path = $"{Folder}/{name}.mat";
        Shader shader = Shader.Find(shaderName);
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader) { name = name };
            AssetDatabase.CreateAsset(mat, path);
        }
        else if (mat.shader != shader) mat.shader = shader;
        mat.shaderKeywords = new string[0];
        return mat;
    }

    private static Material LitCutout(string name, Texture2D tex, Color color, float smoothness, float cutoff)
    {
        Material m = LoadOrCreate(name, "Universal Render Pipeline/Lit");
        m.SetTexture("_BaseMap", tex);
        m.SetTexture("_MainTex", tex);
        m.SetColor("_BaseColor", color);
        m.SetColor("_Color", color);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Glossiness", smoothness);
        m.SetFloat("_Metallic", 0f);
        m.SetFloat("_SpecularHighlights", 1f);
        m.SetFloat("_EnvironmentReflections", 1f);
        m.SetFloat("_Surface", 0f);
        m.SetFloat("_AlphaClip", 1f);
        m.SetFloat("_Cutoff", cutoff);
        m.SetFloat("_SrcBlend", 1f);
        m.SetFloat("_DstBlend", 0f);
        m.SetFloat("_ZWrite", 1f);
        m.SetFloat("_Cull", 2f);
        m.SetFloat("_ReceiveShadows", 1f);
        m.EnableKeyword("_ALPHATEST_ON");
        m.SetOverrideTag("RenderType", "TransparentCutout");
        m.renderQueue = 2450;
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    private static Material Particle(string name, Texture2D tex, Mode mode)
    {
        Material m = LoadOrCreate(name, "Universal Render Pipeline/Particles/Unlit");
        if (tex != null)
        {
            m.SetTexture("_BaseMap", tex);
            m.SetTexture("_MainTex", tex);
        }
        m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_ColorMode", 0f);
        m.SetFloat("_Cull", 0f);
        switch (mode)
        {
            case Mode.Cutout:
                m.SetFloat("_Surface", 0f);
                m.SetFloat("_AlphaClip", 1f);
                m.SetFloat("_Cutoff", 0.5f);
                m.SetFloat("_SrcBlend", 1f);
                m.SetFloat("_DstBlend", 0f);
                m.SetFloat("_ZWrite", 1f);
                m.EnableKeyword("_ALPHATEST_ON");
                m.SetOverrideTag("RenderType", "TransparentCutout");
                m.renderQueue = 2450;
                break;
            case Mode.Alpha:
            case Mode.Additive:
                bool add = mode == Mode.Additive;
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", add ? 2f : 0f);
                m.SetFloat("_AlphaClip", 0f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)(add ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
                m.SetFloat("_SrcBlendAlpha", 1f);
                m.SetFloat("_DstBlendAlpha", (float)(add ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
                m.SetFloat("_ZWrite", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
                m.renderQueue = 3000;
                break;
        }
        EditorUtility.SetDirty(m);
        return m;
    }
}
