using System.Collections.Generic;
using UnityEngine;

namespace VRSwat.Tutorial
{
    // Bật/tắt outline bằng cách chuyển renderer sang layer "Outline" (SelectionOutlineURPRenderFeature vẽ layer này).
    // Nhớ layer gốc của từng renderer để trả lại khi tắt.
    public static class TutorialOutline
    {
        const string LayerName = "Outline";
        const string XRayLayerName = "OutlineXRay";   // outline nhìn xuyên tường
        static readonly Dictionary<Renderer, int> original = new Dictionary<Renderer, int>();
        static int layer = -2, xrayLayer = -2;

        static int OutlineLayer
        {
            get
            {
                if (layer == -2) layer = LayerMask.NameToLayer(LayerName);
                return layer;
            }
        }

        static int XRayLayer
        {
            get
            {
                if (xrayLayer == -2) xrayLayer = LayerMask.NameToLayer(XRayLayerName);
                return xrayLayer;
            }
        }

        public static bool IsOn(GameObject go)
        {
            if (!go) return false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                if (original.ContainsKey(r)) return true;
            return false;
        }

        public static void Set(GameObject go, bool on, bool xray = false)
        {
            // Chưa có layer xuyên tường thì rơi về outline thường
            int target = xray && XRayLayer >= 0 ? XRayLayer : OutlineLayer;
            if (!go || target < 0) return;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                if (on)
                {
                    if (original.ContainsKey(r)) continue;
                    int cur = r.gameObject.layer;
                    original[r] = cur == OutlineLayer || cur == XRayLayer ? 0 : cur;   // vật nằm sẵn layer Outline coi như tắt = Default
                    r.gameObject.layer = target;
                }
                else if (original.TryGetValue(r, out int l))
                {
                    if (r) r.gameObject.layer = l;
                    original.Remove(r);
                }
                else if (r.gameObject.layer == OutlineLayer || r.gameObject.layer == XRayLayer) r.gameObject.layer = 0;   // layer Outline có sẵn trong scene
            }
        }

        public static void Set(IEnumerable<GameObject> gos, bool on)
        {
            if (gos == null) return;
            foreach (var g in gos) Set(g, on);
        }

        public static void ClearAll()
        {
            foreach (var kv in original)
                if (kv.Key) kv.Key.gameObject.layer = kv.Value;
            original.Clear();
        }
    }
}
