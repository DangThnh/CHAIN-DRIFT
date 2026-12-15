using System.Collections.Generic;
using UnityEngine;

// Máy sinh thành phố từ module. Chuột phải vào tiêu đề component: "Generate City", "Clear City", "Đo module".
// Kết quả nằm trong object con "CityGenerated" (chia đoạn bằng CityChunk). Sinh lại sẽ xóa sạch bản cũ.
public class CityGenerator : MonoBehaviour
{
    [Header("Đầu vào")]
    public TrackMeshBuilder track;
    public OverpassGenerator overpass;          // tùy chọn: tránh hành lang cầu vượt
    public Material asphaltMaterial;
    public Material sidewalkMaterial;
    public int seed = 4242;

    [Header("Vùng thành phố (phần trăm chiều dài track)")]
    public CityZone[] zones = { new CityZone() };
    public AnimationCurve heightByZone = new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.5f, 1f), new Keyframe(1f, 0.4f));

    [Header("Module")]
    public HouseModule[] houses;
    public SignModule[] signs;
    public RoofModule[] roofs;
    public LocalAxis signOutwardAxis = LocalAxis.PlusZ;

    [Header("Quy hoạch")]
    public float setbackMin = 3f;                // từ mép ngoài tường chắn tới mặt tiền
    public float setbackMax = 6f;
    public Vector2 crossStreetWidth = new Vector2(12f, 22f);
    public Vector2 rowLength = new Vector2(50f, 110f);
    [Range(0f, 1f)] public float standaloneChance = 0.25f;
    [Range(0f, 1f)] public float contactChance = 0.8f;
    public Vector2 looseGap = new Vector2(1.5f, 3.5f);
    [Range(0f, 1f)] public float themeChance = 0.7f;
    public float trackClearance = 1.5f;
    public float highwayMargin = 4f;
    public float curveMargin = 2f;

    [Header("Vỉa hè và đường nhựa")]
    public float sidewalkWidth = 2.5f;
    public float curbHeight = 0.18f;
    public float baseSink = 0.3f;                // nhà lún xuống vỉa hè để không hở chân
    public float asphaltReach = 110f;
    public float padStep = 4f;
    public float uvScale = 0.2f;
    public float chunkLength = 150f;

    [Header("Biển quảng cáo và nóc")]
    [Range(0f, 1f)] public float signChance = 0.6f;
    public float signMinBuildingHeight = 8f;
    public float signMinHeightAboveGround = 3f;
    public float signMinGap = 3.5f;
    public float signInset = 0.03f;
    public bool signOnBack = false;
    [Range(0f, 1f)] public float roofChance = 0.7f;
    public float roofFit = 1f;

    [Header("Tối ưu")]
    public bool stripColliders = true;
    public bool batchingStatic = true;

    class Placed
    {
        public HouseModule def;
        public ModuleMetrics m;
        public int side, stack;
        public float sc, w, d, tFront, radius, step, height;
        public Vector3 pos, fwd;
        public Box2 box;
    }

    struct Pad { public int side; public float s0, s1, t0, t1; }

    class MeshData
    {
        public List<Vector3> v = new List<Vector3>();
        public List<Vector2> uv = new List<Vector2>();
        public List<int> t = new List<int>();

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, float uvs)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f) { Vector3 x = b; b = d; d = x; }
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            uv.Add(new Vector2(a.x, a.z) * uvs); uv.Add(new Vector2(b.x, b.z) * uvs);
            uv.Add(new Vector2(c.x, c.z) * uvs); uv.Add(new Vector2(d.x, d.z) * uvs);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
            t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }
    }

    List<Vector3> pts;
    float[] cum, radius;
    Vector3[] tans;
    int[] turn;
    float total, halfRoad, wallOuter, hwHalf;
    readonly List<Vector3> hwSamples = new List<Vector3>();
    readonly Dictionary<GameObject, ModuleMetrics> metrics = new Dictionary<GameObject, ModuleMetrics>();
    System.Random rnd;
    List<Placed> placed;
    List<Pad> pads;
    Transform root;
    Dictionary<int, Transform> chunks;
    long statTris;
    int statHouse, statSign, statRoof;

    // ------------------------------------------------------------ chính
    [ContextMenu("Generate City")]
    public void Generate()
    {
        if (track == null || track.waypointsParent == null) { Debug.LogError("[City] Cần gán Track (TrackMeshBuilder)."); return; }
        metrics.Clear();
        if (PickW(houses, WHouse) == null) { Debug.LogError("[City] Chưa có module nhà hợp lệ (cần gán prefab có mesh)."); return; }
        if (!BuildCache()) { Debug.LogError("[City] Track quá ngắn hoặc chưa có waypoint."); return; }

        ClearCity();
        rnd = new System.Random(seed);
        hwSamples.Clear(); hwHalf = 0f;
        if (overpass != null) overpass.CollectCorridor(hwSamples, out hwHalf);

        placed = new List<Placed>();
        pads = new List<Pad>();
        chunks = new Dictionary<int, Transform>();
        statTris = 0; statHouse = 0; statSign = 0; statRoof = 0;
        root = new GameObject("CityGenerated").transform;
        root.SetParent(transform, false);

        // 1) quy hoạch
        for (int zi = 0; zi < zones.Length; zi++)
        {
            CityZone z = zones[zi];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            for (int sd = 0; sd < 2; sd++)
            {
                int side = sd == 0 ? -1 : 1;
                if (side < 0 && !z.left) continue;
                if (side > 0 && !z.right) continue;
                float s = zs;
                int iter = 0;
                while (s < ze && iter++ < 3000)
                {
                    s += R(crossStreetWidth);
                    if (s >= ze) break;
                    if (rnd.NextDouble() > z.density) { s += R(rowLength) * 0.5f; continue; }
                    s = PlaceBlock(side, s, zs, ze);
                }
            }
        }

        // 2) dựng nhà, biển, nóc
        foreach (Placed p in placed)
        {
            Transform parent = Chunk(Mathf.FloorToInt(p.sc / chunkLength));
            SpawnBuilding(p, parent);
            PlaceSigns(p, parent);
            PlaceRoof(p, parent);
        }

        // 3) vỉa hè và đường nhựa
        var sidewalk = new Dictionary<int, MeshData>();
        var asphalt = new Dictionary<int, MeshData>();
        foreach (Pad pd in pads)
        {
            int ci = Mathf.FloorToInt(0.5f * (pd.s0 + pd.s1) / chunkLength);
            AddPad(Data(sidewalk, ci), pd);
        }
        for (int zi = 0; zi < zones.Length; zi++)
        {
            CityZone z = zones[zi];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            for (int sd = 0; sd < 2; sd++)
            {
                int side = sd == 0 ? -1 : 1;
                if (side < 0 && !z.left) continue;
                if (side > 0 && !z.right) continue;
                for (int c = Mathf.FloorToInt(zs / chunkLength); c <= Mathf.FloorToInt(ze / chunkLength); c++)
                {
                    float a = Mathf.Max(zs, c * chunkLength), b = Mathf.Min(ze, (c + 1) * chunkLength);
                    if (b - a < 2f) continue;
                    AddAsphalt(Data(asphalt, c), side, a, b);
                }
            }
        }
        foreach (var kv in sidewalk) CreateMeshObject(Chunk(kv.Key), "Sidewalk", kv.Value, sidewalkMaterial);
        foreach (var kv in asphalt) CreateMeshObject(Chunk(kv.Key), "Asphalt", kv.Value, asphaltMaterial);

        Debug.Log("[City] Đã sinh " + placed.Count + " công trình (" + statHouse + " module nhà, " + statSign + " biển, " + statRoof
                  + " nóc), " + pads.Count + " vỉa hè, " + chunks.Count + " đoạn, khoảng " + statTris
                  + " tam giác module. Seed " + seed + ". Hành lang cầu vượt: " + hwSamples.Count + " điểm.");
    }

    [ContextMenu("Clear City")]
    public void ClearCity()
    {
        Transform t = transform.Find("CityGenerated");
        if (t == null) return;
        foreach (MeshFilter mf in t.GetComponentsInChildren<MeshFilter>(true))
            if (mf.sharedMesh != null && mf.sharedMesh.name.StartsWith("CityGen_")) DestroyImmediate(mf.sharedMesh);
        DestroyImmediate(t.gameObject);
    }

    [ContextMenu("Đo module")]
    public void MeasureModules()
    {
        var mats = new HashSet<Material>();
        if (houses != null) foreach (HouseModule h in houses) Report("Nhà " + h.label, h.prefab, mats);
        if (signs != null) foreach (SignModule s in signs) Report("Biển " + s.label, s.prefab, mats);
        if (roofs != null) foreach (RoofModule r in roofs) Report("Nóc " + r.label, r.prefab, mats);
        Debug.Log("[City] Tổng số Material khác nhau của mọi module: " + mats.Count + " (càng ít càng nhẹ, nên dưới 8).");
    }

    void Report(string label, GameObject prefab, HashSet<Material> mats)
    {
        if (prefab == null) { Debug.LogWarning("[City] " + label + ": chưa gán prefab."); return; }
        ModuleMetrics m = CityUtil.Measure(prefab);
        int slots = 0;
        foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
            foreach (Material mt in r.sharedMaterials) if (mt != null) { mats.Add(mt); slots++; }
        Debug.Log("[City] " + label + ": X " + m.size.x.ToString("0.0") + " x Y " + m.size.y.ToString("0.0") + " x Z "
                  + m.size.z.ToString("0.0") + " m, " + m.triangles + " tam giác, " + slots + " ô material");
    }

    // ------------------------------------------------------------ dữ liệu track
    bool BuildCache()
    {
        pts = track.SamplePath();
        int n = pts.Count;
        if (n < 3) return false;
        cum = new float[n]; tans = new Vector3[n]; radius = new float[n]; turn = new int[n];
        for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + Vector3.Distance(pts[i - 1], pts[i]);
        total = cum[n - 1];
        for (int i = 0; i < n; i++)
        {
            Vector3 t = pts[Mathf.Min(i + 1, n - 1)] - pts[Mathf.Max(i - 1, 0)];
            t.y = 0f;
            tans[i] = t.sqrMagnitude < 1e-6f ? Vector3.forward : t.normalized;
            radius[i] = float.MaxValue;
        }
        for (int i = 1; i < n - 1; i++)
        {
            Vector3 a = pts[i] - pts[i - 1], b = pts[i + 1] - pts[i];
            a.y = 0f; b.y = 0f;
            if (a.magnitude < 1e-4f || b.magnitude < 1e-4f) continue;
            Vector3 cr = Vector3.Cross(a, b);
            float ang = Mathf.Atan2(Mathf.Abs(cr.y), Vector3.Dot(a, b));
            if (ang < 1e-4f) continue;
            radius[i] = (a.magnitude + b.magnitude) * 0.5f / ang;
            turn[i] = cr.y > 0f ? 1 : -1;     // +1: cua phải, phía trong là bên phải
        }
        halfRoad = track.roadWidth * 0.5f;
        wallOuter = halfRoad + (track.buildWalls ? track.wallThickness : 0f);
        return true;
    }

    int IndexAt(float s)
    {
        s = Mathf.Clamp(s, 0f, total);
        int lo = 0, hi = pts.Count - 1;
        while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (cum[mid] <= s) lo = mid; else hi = mid; }
        return lo;
    }

    void Frame(float s, out Vector3 pos, out Vector3 tn)
    {
        s = Mathf.Clamp(s, 0f, total);
        int lo = IndexAt(s), hi = Mathf.Min(lo + 1, pts.Count - 1);
        float seg = cum[hi] - cum[lo];
        float u = seg > 1e-5f ? (s - cum[lo]) / seg : 0f;
        pos = Vector3.Lerp(pts[lo], pts[hi], u);
        tn = Vector3.Lerp(tans[lo], tans[hi], u);
        tn.y = 0f;
        tn = tn.sqrMagnitude < 1e-6f ? Vector3.forward : tn.normalized;
    }

    // Độ sâu tối đa tính từ đường tim ở phía 'side' để không bị gập ở phía trong khúc cua
    float AllowedDepth(int side, float s0, float s1)
    {
        int i0 = Mathf.Max(0, IndexAt(s0) - 1), i1 = Mathf.Min(pts.Count - 1, IndexAt(s1) + 2);
        float lim = float.MaxValue;
        for (int i = i0; i <= i1; i++)
            if (turn[i] == side) lim = Mathf.Min(lim, radius[i] - curveMargin);
        return lim;
    }

    // ------------------------------------------------------------ chọn module
    ModuleMetrics Metrics(GameObject prefab)
    {
        ModuleMetrics m;
        if (!metrics.TryGetValue(prefab, out m)) { m = CityUtil.Measure(prefab); metrics[prefab] = m; }
        return m;
    }

    float WHouse(HouseModule h) { return (h != null && h.prefab != null && Metrics(h.prefab).valid) ? Mathf.Max(0.0001f, h.weight) : 0f; }
    float WSign(SignModule s) { return (s != null && s.prefab != null && Metrics(s.prefab).valid) ? Mathf.Max(0.0001f, s.weight) : 0f; }
    float WRoof(RoofModule r) { return (r != null && r.prefab != null && Metrics(r.prefab).valid) ? Mathf.Max(0.0001f, r.weight) : 0f; }

    T PickW<T>(T[] arr, System.Func<T, float> weight) where T : class
    {
        if (arr == null) return null;
        float tot = 0f;
        for (int i = 0; i < arr.Length; i++) tot += weight(arr[i]);
        if (tot <= 0f) return null;
        float r = rnd != null ? (float)rnd.NextDouble() * tot : 0f;
        T last = null;
        for (int i = 0; i < arr.Length; i++)
        {
            float w = weight(arr[i]);
            if (w <= 0f) continue;
            last = arr[i];
            r -= w;
            if (r <= 0f) return arr[i];
        }
        return last;
    }

    float R(Vector2 r) { return r.x + (float)rnd.NextDouble() * (r.y - r.x); }

    static void Footprint(HouseModule def, ModuleMetrics m, out float w, out float d)
    {
        bool x = def.frontAxis == LocalAxis.PlusX || def.frontAxis == LocalAxis.MinusX;
        w = x ? m.size.z : m.size.x;
        d = x ? m.size.x : m.size.z;
    }

    // ------------------------------------------------------------ quy hoạch block
    float PlaceBlock(int side, float s, float zs, float ze)
    {
        HouseModule theme = PickW(houses, WHouse);
        if (theme == null) return ze;
        bool standalone = rnd.NextDouble() < standaloneChance;
        float target = standalone ? 0f : R(rowLength);
        float tFront = wallOuter + R(new Vector2(setbackMin, setbackMax));
        float cursor = s;
        int fails = 0;
        var row = new List<Placed>();

        while (cursor < ze)
        {
            if (standalone && row.Count >= 1) break;
            if (!standalone && row.Count > 0 && cursor - s >= target) break;

            HouseModule def = rnd.NextDouble() < themeChance ? theme : PickW(houses, WHouse);
            ModuleMetrics m = Metrics(def.prefab);
            float w, d;
            Footprint(def, m, out w, out d);
            float sc = cursor + w * 0.5f;
            if (sc > ze) break;

            float hf = Mathf.Clamp01(heightByZone.Evaluate(Mathf.InverseLerp(zs, ze, sc)));
            int smin = Mathf.Max(1, def.minStack);
            int smax = Mathf.Max(smin, Mathf.RoundToInt(Mathf.Lerp(smin, Mathf.Max(smin, def.maxStack), hf)));
            int stack = rnd.Next(smin, smax + 1);

            Placed p = MakePlaced(def, m, side, sc, w, d, tFront, stack);
            if (!Fits(p))
            {
                fails++;
                if (row.Count > 0 || fails > 6) break;
                cursor += 5f;
                continue;
            }
            placed.Add(p);
            row.Add(p);
            cursor += w + (rnd.NextDouble() < contactChance ? 0f : R(looseGap));
        }

        if (row.Count > 0)
        {
            Placed first = row[0], last = row[row.Count - 1];
            float s0 = Mathf.Max(0f, first.sc - first.w * 0.5f - sidewalkWidth);
            float s1 = Mathf.Min(total, last.sc + last.w * 0.5f + sidewalkWidth);
            float tBack = 0f;
            foreach (Placed p in row) tBack = Mathf.Max(tBack, p.tFront + p.d);
            float t1 = Mathf.Min(tBack + sidewalkWidth, AllowedDepth(side, s0, s1));
            float t0 = wallOuter + 0.4f;
            if (t1 > t0 + 0.5f) pads.Add(new Pad { side = side, s0 = s0, s1 = s1, t0 = t0, t1 = t1 });
        }
        return Mathf.Max(cursor, s + 2f);
    }

    Placed MakePlaced(HouseModule def, ModuleMetrics m, int side, float sc, float w, float d, float tFront, int stack)
    {
        Vector3 P, T;
        Frame(sc, out P, out T);
        Vector3 right = Vector3.Cross(Vector3.up, T);
        Vector3 N = right * side;
        Placed p = new Placed();
        p.def = def; p.m = m; p.side = side; p.sc = sc; p.w = w; p.d = d; p.tFront = tFront; p.stack = stack;
        p.step = def.stackStep > 0.01f ? def.stackStep : m.size.y;
        p.height = (stack - 1) * p.step + m.size.y;
        p.fwd = -N;
        p.pos = P + N * (tFront + d * 0.5f);
        p.pos.y = P.y + curbHeight;
        p.radius = 0.5f * Mathf.Sqrt(w * w + d * d);
        p.box = new Box2(new Vector2(p.pos.x, p.pos.z), new Vector2(T.x, T.z).normalized, new Vector2(N.x, N.z).normalized, w * 0.5f, d * 0.5f);
        return p;
    }

    bool Fits(Placed p)
    {
        if (p.tFront + p.d > AllowedDepth(p.side, p.sc - p.w * 0.5f, p.sc + p.w * 0.5f)) return false;

        for (int i = 0; i < placed.Count; i++)
        {
            Placed q = placed[i];
            float rr = p.radius + q.radius;
            if ((q.box.c - p.box.c).sqrMagnitude > rr * rr) continue;
            if (CityUtil.Overlap(p.box, q.box, 0.2f)) return false;
        }

        float clear = wallOuter + trackClearance;
        float rc = p.radius + clear;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector2 v = new Vector2(pts[i].x, pts[i].z);
            if ((v - p.box.c).sqrMagnitude > rc * rc) continue;
            if (CityUtil.DistTo(p.box, v) < clear) return false;
        }

        if (hwSamples.Count > 0)
        {
            float hc = hwHalf + highwayMargin;
            float rh = p.radius + hc;
            for (int i = 0; i < hwSamples.Count; i++)
            {
                Vector2 v = new Vector2(hwSamples[i].x, hwSamples[i].z);
                if ((v - p.box.c).sqrMagnitude > rh * rh) continue;
                if (CityUtil.DistTo(p.box, v) < hc) return false;
            }
        }
        return true;
    }

    bool BlockedAt(Placed self, Vector3 pt)
    {
        Vector2 v = new Vector2(pt.x, pt.z);
        for (int i = 0; i < placed.Count; i++)
        {
            Placed q = placed[i];
            if (q == self) continue;
            if (CityUtil.Contains(q.box, v, 0f)) return true;
        }
        return false;
    }

    // ------------------------------------------------------------ dựng module
    Transform Chunk(int ci)
    {
        Transform t;
        if (chunks.TryGetValue(ci, out t)) return t;
        GameObject go = new GameObject("CityChunk_" + ci);
        go.transform.SetParent(root, false);
        CityChunk c = go.AddComponent<CityChunk>();
        c.startDist = ci * chunkLength;
        c.endDist = (ci + 1) * chunkLength;
        chunks[ci] = go.transform;
        return go.transform;
    }

    void SpawnBuilding(Placed p, Transform parent)
    {
        Quaternion rot = Quaternion.LookRotation(p.fwd, Vector3.up) * CityUtil.AxisFix(p.def.frontAxis);
        Vector3 anchor = CityUtil.BottomAnchor(p.m);
        Vector3 baseCenter = p.pos - Vector3.up * baseSink;
        for (int i = 0; i < p.stack; i++)
        {
            Vector3 target = baseCenter + Vector3.up * (i * p.step);
            Vector3 pos = CityUtil.PosFor(anchor, target, rot, Vector3.one);
            CityUtil.Spawn(p.def.prefab, parent, pos, rot, p.def.prefab.transform.localScale, stripColliders, batchingStatic);
            statHouse++; statTris += p.m.triangles;
        }
    }

    void PlaceSigns(Placed p, Transform parent)
    {
        if (!p.def.allowSigns || signs == null || signs.Length == 0) return;
        if (p.height < signMinBuildingHeight) return;
        Vector3 right = Vector3.Cross(Vector3.up, p.fwd);
        Vector3 baseCenter = p.pos - Vector3.up * baseSink;

        for (int f = 0; f < 4; f++)
        {
            Vector3 outw, lat;
            float fw, plane;
            if (f == 0) { outw = p.fwd; lat = right; fw = p.w; plane = p.d * 0.5f; }
            else if (f == 1) { outw = right; lat = p.fwd; fw = p.d; plane = p.w * 0.5f; }
            else if (f == 2) { outw = -right; lat = p.fwd; fw = p.d; plane = p.w * 0.5f; }
            else { if (!signOnBack) continue; outw = -p.fwd; lat = right; fw = p.w; plane = p.d * 0.5f; }

            if (rnd.NextDouble() > signChance) continue;
            Vector3 mid = baseCenter + outw * plane;
            if (BlockedAt(p, mid + outw * signMinGap)) continue;     // mặt tiếp xúc hoặc bị chắn

            SignModule sg = PickW(signs, WSign);
            if (sg == null) return;
            ModuleMetrics sm = Metrics(sg.prefab);
            bool outZ = signOutwardAxis == LocalAxis.PlusZ || signOutwardAxis == LocalAxis.MinusZ;
            float sW = outZ ? sm.size.x : sm.size.z;
            if (sW > fw * 0.9f) continue;
            float lo = signMinHeightAboveGround, hi = p.height - sm.size.y - 0.3f;
            if (hi < lo) continue;

            float y0 = Mathf.Lerp(lo, hi, (float)rnd.NextDouble());
            float lateral = ((float)rnd.NextDouble() * 2f - 1f) * (fw - sW) * 0.4f;
            Quaternion rot = Quaternion.LookRotation(outw, Vector3.up) * CityUtil.AxisFix(signOutwardAxis);
            Vector3 anchor = CityUtil.WallAnchor(sm, signOutwardAxis);
            Vector3 target = mid - outw * signInset + lat * lateral + Vector3.up * (y0 + sm.size.y * 0.5f);
            Vector3 pos = CityUtil.PosFor(anchor, target, rot, Vector3.one);
            CityUtil.Spawn(sg.prefab, parent, pos, rot, sg.prefab.transform.localScale, stripColliders, batchingStatic);
            statSign++; statTris += sm.triangles;
        }
    }

    void PlaceRoof(Placed p, Transform parent)
    {
        if (!p.def.allowRoof || roofs == null || roofs.Length == 0) return;
        if (rnd.NextDouble() > roofChance) return;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            RoofModule rf = PickW(roofs, WRoof);
            if (rf == null) return;
            ModuleMetrics rm = Metrics(rf.prefab);
            bool fx = rf.frontAxis == LocalAxis.PlusX || rf.frontAxis == LocalAxis.MinusX;
            float rw = fx ? rm.size.z : rm.size.x, rd = fx ? rm.size.x : rm.size.z;
            if (rw > p.w * roofFit || rd > p.d * roofFit) continue;

            Vector3 baseCenter = p.pos - Vector3.up * baseSink;
            Quaternion rot = Quaternion.LookRotation(p.fwd, Vector3.up) * CityUtil.AxisFix(rf.frontAxis);
            Vector3 target = baseCenter + Vector3.up * p.height + p.fwd * rf.frontOffset;
            Vector3 pos = CityUtil.PosFor(CityUtil.BottomAnchor(rm), target, rot, Vector3.one);
            CityUtil.Spawn(rf.prefab, parent, pos, rot, rf.prefab.transform.localScale, stripColliders, batchingStatic);
            statRoof++; statTris += rm.triangles;
            return;
        }
    }

    // ------------------------------------------------------------ vỉa hè và đường nhựa
    MeshData Data(Dictionary<int, MeshData> d, int ci)
    {
        MeshData m;
        if (!d.TryGetValue(ci, out m)) { m = new MeshData(); d[ci] = m; }
        return m;
    }

    void AddPad(MeshData m, Pad pd)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt((pd.s1 - pd.s0) / padStep));
        Vector3[] ta = new Vector3[steps + 1], tb = new Vector3[steps + 1], ga = new Vector3[steps + 1], gb = new Vector3[steps + 1];
        for (int k = 0; k <= steps; k++)
        {
            Vector3 P, T;
            Frame(Mathf.Lerp(pd.s0, pd.s1, k / (float)steps), out P, out T);
            Vector3 Rr = Vector3.Cross(Vector3.up, T) * pd.side;
            Vector3 a = P + Rr * pd.t0, b = P + Rr * pd.t1;
            ta[k] = new Vector3(a.x, P.y + curbHeight, a.z);
            tb[k] = new Vector3(b.x, P.y + curbHeight, b.z);
            ga[k] = new Vector3(a.x, P.y - 0.05f, a.z);
            gb[k] = new Vector3(b.x, P.y - 0.05f, b.z);
        }
        for (int k = 0; k < steps; k++)
        {
            Vector3 rr = (tb[k] - ta[k]).normalized;
            m.Quad(ta[k], ta[k + 1], tb[k + 1], tb[k], Vector3.up, uvScale);
            m.Quad(ga[k], ga[k + 1], ta[k + 1], ta[k], -rr, uvScale);      // bó vỉa phía track
            m.Quad(gb[k], gb[k + 1], tb[k + 1], tb[k], rr, uvScale);       // bó vỉa phía sau
        }
        Vector3 t0 = (ta[1] - ta[0]).normalized, t1 = (ta[steps] - ta[steps - 1]).normalized;
        m.Quad(ga[0], gb[0], tb[0], ta[0], -t0, uvScale);
        m.Quad(ga[steps], gb[steps], tb[steps], ta[steps], t1, uvScale);
    }

    void AddAsphalt(MeshData m, int side, float a, float b)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt((b - a) / padStep));
        Vector3 prevN = Vector3.zero, prevF = Vector3.zero;
        bool has = false;
        for (int k = 0; k <= steps; k++)
        {
            float s = Mathf.Lerp(a, b, k / (float)steps);
            Vector3 P, T;
            Frame(s, out P, out T);
            Vector3 Rr = Vector3.Cross(Vector3.up, T) * side;
            int idx = IndexAt(s);
            float lim = turn[idx] == side ? Mathf.Max(wallOuter + 0.5f, radius[idx] - curveMargin) : float.MaxValue;
            float t1 = Mathf.Max(wallOuter + 0.5f, Mathf.Min(asphaltReach, lim));
            Vector3 n = P + Rr * wallOuter, f = P + Rr * t1;
            n.y = P.y - 0.03f; f.y = P.y - 0.03f;
            if (has) m.Quad(prevN, n, f, prevF, Vector3.up, uvScale);
            prevN = n; prevF = f; has = true;
        }
    }

    void CreateMeshObject(Transform parent, string name, MeshData d, Material mat)
    {
        if (d.v.Count == 0) return;
        if (mat == null) Debug.LogWarning("[City] Chưa gán vật liệu cho " + name + ".");
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        Mesh mesh = new Mesh { name = "CityGen_" + name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(d.v);
        mesh.SetUVs(0, d.uv);
        mesh.SetTriangles(d.t, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        if (mat != null) mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
#if UNITY_EDITOR
        UnityEditor.GameObjectUtility.SetStaticEditorFlags(go, UnityEditor.StaticEditorFlags.BatchingStatic);
#endif
    }
}