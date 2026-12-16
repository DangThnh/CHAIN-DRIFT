using System.Collections.Generic;
using UnityEngine;

// Sinh cầu vượt cắt ngang track (v2): MỖI ĐẦU NHỊP đều có một trụ.
// Chuột phải vào tiêu đề component: "Generate Overpass", "Clear Overpass", "Đo module".
// Tuyến cầu: object 'Paths Parent' có các con là từng tuyến; mỗi tuyến có các Empty con làm waypoint (độ cao bị bỏ qua).
public class OverpassGenerator : MonoBehaviour
{
    [Header("Đầu vào")]
    public TrackMeshBuilder track;
    public Transform pathsParent;
    public GameObject pierPrefab;
    public GameObject spanPrefab;
    public LocalAxis spanLengthAxis = LocalAxis.PlusZ;   // trục dọc theo chiều dài nhịp (và trụ xoay theo cùng hướng)

    [Header("Cao độ và hành lang")]
    public float deckHeight = 12f;        // mặt sàn cao hơn mặt đất gần nhất (mặt đường track) bấy nhiêu
    public float minClearance = 8f;       // khoảng sáng tối thiểu dưới sàn khi vượt qua track
    public float pierMargin = 3f;         // không đặt trụ trong khoảng này tính từ tường chắn
    public float cityMargin = 6f;         // hành lang cấm nhà mỗi bên so với mép sàn
    public float fallbackGroundY = 0f;
    public float groundDrop = 0f;         // đặt BẰNG City Drop của CityGenerator: nền thành phố thấp hơn mặt đường chạy bấy nhiêu
    public float spanOverlap = 0f;

    [Header("Nhịp cầu")]
    public float maxSpanStretch = 1.8f;   // nhịp vắt qua track được kéo dài tối đa bấy nhiêu lần chiều dài module
    public float minSpanScale = 0.6f;     // nhịp ngắn nhất so với chiều dài module

    [Header("Tối ưu")]
    public bool stripColliders = true;
    public bool batchingStatic = true;

    const float groundSearch = 600f;
    List<Vector3> trackPts;
    float wallOuter;

    bool LoadTrack()
    {
        if (track == null || track.waypointsParent == null) return false;
        trackPts = track.SamplePath();
        wallOuter = track.roadWidth * 0.5f + (track.buildWalls ? track.wallThickness : 0f);
        return trackPts.Count > 1;
    }

    void Nearest(Vector3 p, out float dist, out float y)
    {
        float best = float.MaxValue;
        y = fallbackGroundY;
        for (int i = 0; i < trackPts.Count; i++)
        {
            float dx = trackPts[i].x - p.x, dz = trackPts[i].z - p.z;
            float d2 = dx * dx + dz * dz;
            if (d2 < best) { best = d2; y = trackPts[i].y; }
        }
        dist = Mathf.Sqrt(best);
    }

    static Vector3 CR(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    List<Vector3> Polyline(Transform path)
    {
        var wp = new List<Vector3>();
        for (int i = 0; i < path.childCount; i++) wp.Add(path.GetChild(i).position);
        var res = new List<Vector3>();
        if (wp.Count < 2) return res;
        for (int i = 0; i < wp.Count - 1; i++)
        {
            Vector3 p0 = wp[Mathf.Max(i - 1, 0)], p1 = wp[i], p2 = wp[i + 1], p3 = wp[Mathf.Min(i + 2, wp.Count - 1)];
            float dx = p2.x - p1.x, dz = p2.z - p1.z;
            int cnt = Mathf.Max(2, Mathf.CeilToInt(Mathf.Sqrt(dx * dx + dz * dz) / 2f));
            for (int s = 0; s < cnt; s++) res.Add(CR(p0, p1, p2, p3, s / (float)cnt));
        }
        res.Add(wp[wp.Count - 1]);
        return res;
    }

    float SpanLength(ModuleMetrics m) { return (spanLengthAxis == LocalAxis.PlusZ || spanLengthAxis == LocalAxis.MinusZ) ? m.size.z : m.size.x; }
    float SpanWidth(ModuleMetrics m) { return (spanLengthAxis == LocalAxis.PlusZ || spanLengthAxis == LocalAxis.MinusZ) ? m.size.x : m.size.z; }

    // CityGenerator gọi: các điểm dọc tuyến và nửa bề rộng hành lang cần giữ trống
    public void CollectCorridor(List<Vector3> into, out float halfWidth)
    {
        ModuleMetrics sm = CityUtil.Measure(spanPrefab);
        halfWidth = (sm.valid ? SpanWidth(sm) : 12f) * 0.5f + cityMargin;
        if (pathsParent == null) return;
        for (int pi = 0; pi < pathsParent.childCount; pi++)
        {
            List<Vector3> poly = Polyline(pathsParent.GetChild(pi));
            for (int i = 0; i < poly.Count; i += 2) into.Add(poly[i]);
        }
    }

    // CityGenerator gọi: các điểm cầu vượt đi qua gần track nhất (và hướng cầu tại đó)
    public void CollectCrossings(List<Vector3> points, List<Vector3> dirs)
    {
        if (pathsParent == null || !LoadTrack()) return;
        float thr = wallOuter + 2f;
        for (int pi = 0; pi < pathsParent.childCount; pi++)
        {
            List<Vector3> poly = Polyline(pathsParent.GetChild(pi));
            bool inside = false;
            float bestD = float.MaxValue;
            int bestI = -1;
            for (int i = 0; i <= poly.Count; i++)
            {
                float dist = float.MaxValue, y;
                if (i < poly.Count) Nearest(poly[i], out dist, out y);
                bool inn = i < poly.Count && dist < thr;
                if (inn)
                {
                    inside = true;
                    if (dist < bestD) { bestD = dist; bestI = i; }
                }
                else if (inside)
                {
                    Vector3 dir = poly[Mathf.Min(bestI + 1, poly.Count - 1)] - poly[Mathf.Max(bestI - 1, 0)];
                    dir.y = 0f;
                    points.Add(poly[bestI]);
                    dirs.Add(dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward);
                    inside = false;
                    bestD = float.MaxValue;
                    bestI = -1;
                }
            }
        }
    }

    [ContextMenu("Đo module")]
    public void MeasureModules()
    {
        Rep("Trụ cầu", pierPrefab);
        Rep("Nhịp cầu", spanPrefab);
    }

    void Rep(string label, GameObject prefab)
    {
        if (prefab == null) { Debug.LogWarning("[Overpass] " + label + ": chưa gán prefab."); return; }
        ModuleMetrics m = CityUtil.Measure(prefab);
        Debug.Log("[Overpass] " + label + ": X " + m.size.x.ToString("0.0") + " x Y " + m.size.y.ToString("0.0") + " x Z "
                  + m.size.z.ToString("0.0") + " m, " + m.triangles + " tam giác");
    }

    [ContextMenu("Clear Overpass")]
    public void Clear()
    {
        Transform t = transform.Find("OverpassGenerated");
        if (t != null) DestroyImmediate(t.gameObject);
    }

    [ContextMenu("Generate Overpass")]
    public void Generate()
    {
        if (!LoadTrack()) { Debug.LogError("[Overpass] Cần gán Track có waypoint."); return; }
        if (pathsParent == null || spanPrefab == null) { Debug.LogError("[Overpass] Cần gán Paths Parent và Span Prefab."); return; }
        ModuleMetrics sm = CityUtil.Measure(spanPrefab);
        if (!sm.valid) { Debug.LogError("[Overpass] Span Prefab không có mesh."); return; }
        ModuleMetrics pm = pierPrefab != null ? CityUtil.Measure(pierPrefab) : new ModuleMetrics();
        float L = SpanLength(sm);
        if (L < 1f) { Debug.LogError("[Overpass] Chiều dài nhịp quá nhỏ (" + L + " m), kiểm tra spanLengthAxis."); return; }

        Clear();
        Transform root = new GameObject("OverpassGenerated").transform;
        root.SetParent(transform, false);
        Quaternion fix = CityUtil.AxisFix(spanLengthAxis);
        bool lenZ = spanLengthAxis == LocalAxis.PlusZ || spanLengthAxis == LocalAxis.MinusZ;
        float corridor = wallOuter + pierMargin;
        int nSpan = 0, nPier = 0, warns = 0;

        for (int pi = 0; pi < pathsParent.childCount; pi++)
        {
            Transform path = pathsParent.GetChild(pi);
            List<Vector3> poly = Polyline(path);
            if (poly.Count < 2) { Debug.LogWarning("[Overpass] " + path.name + ": cần ít nhất 2 waypoint."); continue; }

            float[] cum = new float[poly.Count];
            for (int i = 1; i < poly.Count; i++)
            {
                float dx = poly[i].x - poly[i - 1].x, dz = poly[i].z - poly[i - 1].z;
                cum[i] = cum[i - 1] + Mathf.Sqrt(dx * dx + dz * dz);
            }
            float tot = cum[cum.Length - 1];
            if (tot < L * 0.5f) { Debug.LogWarning("[Overpass] " + path.name + ": tuyến ngắn hơn nửa nhịp cầu."); continue; }

            List<Vector2> forb = ForbiddenIntervals(poly, cum, tot, corridor);
            List<float> ds = PlaceNodes(path.name, tot, L, forb, ref warns);
            int nn = ds.Count;
            if (nn < 2) continue;

            var nodes = new List<Vector3>(nn);
            float[] y = new float[nn];
            for (int k = 0; k < nn; k++)
            {
                Vector3 p = PointAt(poly, cum, ds[k]);
                float dist, gy;
                Nearest(p, out dist, out gy);
                y[k] = (dist < groundSearch ? gy : fallbackGroundY) + deckHeight;
                nodes.Add(p);
            }
            for (int pass = 0; pass < 3; pass++)
                for (int k = 1; k < nn - 1; k++) y[k] = (y[k - 1] + y[k] + y[k + 1]) / 3f;
            for (int k = 0; k < nn; k++) nodes[k] = new Vector3(nodes[k].x, y[k], nodes[k].z);

            // nhịp cầu
            for (int k = 0; k < nn - 1; k++)
            {
                Vector3 a = nodes[k], b = nodes[k + 1], c = b - a;
                float len = c.magnitude;
                if (len < 0.5f) continue;
                Vector3 mid = (a + b) * 0.5f;
                Quaternion rot = Quaternion.LookRotation(c / len, Vector3.up) * fix;
                Vector3 scaleMul = lenZ ? new Vector3(1f, 1f, len / L) : new Vector3(len / L, 1f, 1f);
                Vector3 pos = CityUtil.PosFor(CityUtil.TopAnchor(sm), mid, rot, scaleMul);
                CityUtil.Spawn(spanPrefab, root, pos, rot, Vector3.Scale(spanPrefab.transform.localScale, scaleMul), stripColliders, batchingStatic);
                nSpan++;

                float minClr = float.MaxValue;
                for (int q = 0; q <= 6; q++)
                {
                    Vector3 pt = Vector3.Lerp(a, b, q / 6f);
                    float dist, ty;
                    Nearest(pt, out dist, out ty);
                    if (dist < wallOuter + 1f) minClr = Mathf.Min(minClr, (pt.y - sm.size.y) - ty);
                }
                if (minClr < minClearance)
                {
                    warns++;
                    Debug.LogWarning("[Overpass] " + path.name + ": khoảng sáng chỉ " + minClr.ToString("0.0") + " m tại " + mid + ". Tăng Deck Height.");
                }
            }

            // trụ cầu: MỖI đầu nhịp một trụ
            if (pierPrefab != null && pm.valid && pm.size.y > 0.1f)
            {
                for (int k = 0; k < nn; k++)
                {
                    Vector3 nd = nodes[k];
                    float dist, gy;
                    Nearest(nd, out dist, out gy);
                    if (dist < wallOuter + 1f)
                    {
                        warns++;
                        Debug.LogWarning("[Overpass] " + path.name + ": đầu nhịp " + k + " vẫn nằm trong hành lang track, không đặt được trụ.");
                        continue;
                    }
                    float ground = (dist < groundSearch ? gy : fallbackGroundY) - groundDrop;
                    float deckBottom = nd.y - sm.size.y;
                    float need = deckBottom - ground;
                    if (need < 0.5f) continue;
                    Vector3 dir = nodes[Mathf.Min(k + 1, nn - 1)] - nodes[Mathf.Max(k - 1, 0)];
                    dir.y = 0f;
                    if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
                    Quaternion rot = Quaternion.LookRotation(dir.normalized, Vector3.up) * fix;
                    Vector3 scaleMul = new Vector3(1f, need / pm.size.y, 1f);
                    Vector3 target = new Vector3(nd.x, deckBottom + 0.05f, nd.z);
                    Vector3 pos = CityUtil.PosFor(CityUtil.TopAnchor(pm), target, rot, scaleMul);
                    CityUtil.Spawn(pierPrefab, root, pos, rot, Vector3.Scale(pierPrefab.transform.localScale, scaleMul), stripColliders, batchingStatic);
                    nPier++;
                }
            }
        }
        Debug.Log("[Overpass] Đã sinh " + nSpan + " nhịp, " + nPier + " trụ, " + warns + " cảnh báo.");
    }

    static Vector3 PointAt(List<Vector3> poly, float[] cum, float d)
    {
        d = Mathf.Clamp(d, 0f, cum[cum.Length - 1]);
        int lo = 0, hi = poly.Count - 1;
        while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (cum[mid] <= d) lo = mid; else hi = mid; }
        float seg = cum[hi] - cum[lo];
        float u = seg > 1e-5f ? (d - cum[lo]) / seg : 0f;
        return Vector3.Lerp(poly[lo], poly[hi], u);
    }

    // Các đoạn của tuyến nằm trong hành lang track (không được đặt đầu nhịp hay trụ ở đây)
    List<Vector2> ForbiddenIntervals(List<Vector3> poly, float[] cum, float tot, float corridor)
    {
        var list = new List<Vector2>();
        bool inside = false;
        float a = 0f;
        for (float d = 0f; d <= tot + 0.01f; d += 1f)
        {
            Vector3 p = PointAt(poly, cum, d);
            float dist, y;
            Nearest(p, out dist, out y);
            bool inn = dist < corridor;
            if (inn && !inside) { inside = true; a = d; }
            else if (!inn && inside) { inside = false; list.Add(new Vector2(a, d)); }
        }
        if (inside) list.Add(new Vector2(a, tot));
        return list;
    }

    static bool InForb(List<Vector2> forb, float d, out Vector2 iv)
    {
        for (int i = 0; i < forb.Count; i++)
            if (d > forb[i].x + 0.01f && d < forb[i].y - 0.01f) { iv = forb[i]; return true; }
        iv = default(Vector2);
        return false;
    }

    // Đặt các đầu nhịp dọc tuyến sao cho KHÔNG đầu nhịp nào nằm trong hành lang track.
    // Nhịp vắt qua track được kéo dài (hoặc rút ngắn trước đó) cho vừa khoảng cách.
    List<float> PlaceNodes(string label, float tot, float L, List<Vector2> forb, ref int warns)
    {
        var nodes = new List<float>();
        float step = Mathf.Max(1f, L - spanOverlap);
        float maxLen = L * Mathf.Max(1f, maxSpanStretch);
        float minLen = L * Mathf.Clamp(minSpanScale, 0.2f, 1f);

        float cur = 0f;
        Vector2 iv;
        if (InForb(forb, cur, out iv))
        {
            warns++;
            Debug.LogWarning("[Overpass] " + label + ": điểm đầu tuyến nằm trong hành lang track, đã dời ra ngoài.");
            cur = iv.y;
        }
        nodes.Add(cur);

        int guard = 0;
        while (tot - cur > minLen * 0.5f && guard++ < 20000)
        {
            float next = Mathf.Min(cur + step, tot);
            if (InForb(forb, next, out iv))
            {
                float ext = iv.y - cur, shr = iv.x - cur;
                bool extOk = ext <= maxLen && iv.y <= tot + 0.01f;
                bool shrOk = shr >= minLen;
                if (extOk && (!shrOk || Mathf.Abs(ext - L) <= Mathf.Abs(shr - L))) next = iv.y;
                else if (shrOk) next = iv.x;
                else
                {
                    next = Mathf.Min(iv.y, tot);
                    warns++;
                    Debug.LogWarning("[Overpass] " + label + ": hành lang track dài " + (iv.y - iv.x).ToString("0") + " m, nhịp vượt qua bị kéo "
                                     + ((next - cur) / L).ToString("0.0") + " lần chiều dài module (quá mức). Hãy cho tuyến cắt track vuông góc hơn.");
                }
            }
            if (next - cur < 0.5f) break;
            nodes.Add(next);
            cur = next;
            if (next >= tot - 0.01f) break;
        }
        return nodes;
    }
}