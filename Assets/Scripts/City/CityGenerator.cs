using System.Collections.Generic;
using UnityEngine;

// Máy sinh thành phố từ module (v2): nhiều lớp nhà, ngã tư dày, ảnh bìa, vỉa hè theo lớp.
// Chuột phải vào tiêu đề component: "Generate City", "Clear City", "Đo module".
// Kết quả nằm trong object con "CityGenerated" (chia đoạn bằng CityChunk). Sinh lại sẽ xóa sạch bản cũ.
// Hãy sinh cầu vượt (OverpassGenerator) TRƯỚC khi sinh thành phố. Object này nên đặt ở (0,0,0), xoay 0, scale 1.
public class CityGenerator : MonoBehaviour
{
    [Header("Đầu vào")]
    public TrackMeshBuilder track;
    public OverpassGenerator overpass;
    public Material asphaltMaterial;
    public Material sidewalkMaterial;
    public Material backdropMaterial;
    public int seed = 4242;

    [Header("Vùng thành phố (phần trăm chiều dài track)")]
    public CityZone[] zones = { new CityZone() };
    public AnimationCurve heightByZone = new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.5f, 1f), new Keyframe(1f, 0.4f));

    [Header("Module")]
    public HouseModule[] houses;
    public SignModule[] signs;
    public RoofModule[] roofs;
    public LocalAxis signOutwardAxis = LocalAxis.PlusZ;

    [Header("Lớp nhà dọc đường chính")]
    public int mainLayers = 2;
    public float setbackMin = 8f;                 // từ mép ngoài tường chắn tới mặt tiền lớp đầu
    public float setbackMax = 12f;
    public Vector2 layerGap = new Vector2(7f, 11f);   // ngõ giữa hai lớp (nên >= 2 x sidewalkWidth + 1)
    public int backLayerStackBonus = 1;           // mỗi lớp sau cao hơn lớp trước chừng này module

    [Header("Phố ngang và block")]
    public Vector2 crossStreetWidth = new Vector2(12f, 22f);
    public Vector2 rowLength = new Vector2(50f, 110f);
    [Range(0f, 1f)] public float standaloneChance = 0.15f;
    [Range(0f, 1f)] public float contactChance = 0.8f;
    public Vector2 looseGap = new Vector2(1.5f, 3.5f);
    [Range(0f, 1f)] public float themeChance = 0.7f;

    [Header("Ngã tư và cầu vượt: nhà dày")]
    public int crossLayers = 5;                   // tổng số lớp tính từ đường chính (gồm cả mainLayers)
    [Range(0f, 1f)] public float thickCrossChance = 0.3f;
    public bool thickAtOverpass = true;
    public float armSidewalk = 2.5f;

    [Header("Khoảng trống")]
    public float trackClearance = 1.5f;
    public float highwayMargin = 4f;
    public float curveMargin = 2f;

    [Header("Vỉa hè và đường nhựa")]
    public float sidewalkWidth = 2.5f;
    public float curbHeight = 0.18f;
    public float baseSink = 0.3f;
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

    [Header("Ảnh bìa (backdrop)")]
    public bool buildBackdrop = true;
    public float backdropGap = 6f;                // từ lưng lớp nhà cuối tới ảnh bìa
    public float backdropHeight = 55f;
    public float backdropTile = 60f;              // chiều dài (m) mỗi lần lặp ảnh
    public float backdropSink = 2f;
    public float backdropStep = 6f;

    [Header("Tối ưu")]
    public bool stripColliders = true;
    public bool batchingStatic = true;

    class Placed
    {
        public HouseModule def;
        public ModuleMetrics m;
        public int side, stack, layer;
        public float sc, w, d, tFront, radius, step, height;
        public Vector3 pos, fwd;
        public Box2 box;
        public bool arm;
    }

    class Street { public float s0, s1; public bool thick; }
    class ArmPlan { public int side, zi; public float s, half, zs, ze; }

    class ArmInfo
    {
        public int side, zi;
        public float s, half, u0, uEnd, flankDepth, tb, oCap;
        public Vector3 P, T, N;
    }

    struct Pad { public int side; public float s0, s1, t0, t1; }
    struct Slab { public Vector3 c, ax, az; public float hx, hz, y; public int chunk; }

    class MeshData
    {
        public List<Vector3> v = new List<Vector3>();
        public List<Vector2> uv = new List<Vector2>();
        public List<int> t = new List<int>();

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, float uvs)
        {
            QuadUV(a, b, c, d,
                   new Vector2(a.x, a.z) * uvs, new Vector2(b.x, b.z) * uvs,
                   new Vector2(c.x, c.z) * uvs, new Vector2(d.x, d.z) * uvs, outward);
        }

        public void QuadUV(Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                           Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Vector3 outward)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f)
            {
                Vector3 x = b; b = d; d = x;
                Vector2 xu = ub; ub = ud; ud = xu;
            }
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            uv.Add(ua); uv.Add(ub); uv.Add(uc); uv.Add(ud);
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
    List<Slab> slabs;
    List<ArmPlan> armPlans;
    List<ArmInfo> arms;
    float[] zoneBack;
    Transform root;
    Dictionary<int, Transform> chunks;
    long statTris;
    int statHouse, statSign, statRoof;

    // ------------------------------------------------------------ chính
    [ContextMenu("Generate City")]
    public void Generate()
    {
        if (track == null || track.waypointsParent == null) { Debug.LogError("[City] Cần gán Track (TrackMeshBuilder)."); return; }
        if (zones == null || zones.Length == 0) { Debug.LogError("[City] Chưa khai báo vùng thành phố."); return; }
        metrics.Clear();
        if (PickW(houses, WHouse) == null) { Debug.LogError("[City] Chưa có module nhà hợp lệ (cần gán prefab có mesh)."); return; }
        if (!BuildCache()) { Debug.LogError("[City] Track quá ngắn hoặc chưa có waypoint."); return; }

        ClearCity();
        WarnIfTransformOffset();
        rnd = new System.Random(seed);

        hwSamples.Clear();
        hwHalf = 0f;
        var crossPts = new List<Vector3>();
        var crossDirs = new List<Vector3>();
        if (overpass != null)
        {
            overpass.CollectCorridor(hwSamples, out hwHalf);
            overpass.CollectCrossings(crossPts, crossDirs);
        }

        placed = new List<Placed>();
        pads = new List<Pad>();
        slabs = new List<Slab>();
        armPlans = new List<ArmPlan>();
        arms = new List<ArmInfo>();
        zoneBack = new float[zones.Length * 2];
        chunks = new Dictionary<int, Transform>();
        statTris = 0; statHouse = 0; statSign = 0; statRoof = 0;
        root = new GameObject("CityGenerated").transform;
        root.SetParent(transform, false);

        // 1) block dọc đường chính
        for (int zi = 0; zi < zones.Length; zi++)
        {
            CityZone z = zones[zi];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            if (ze - zs < 10f) continue;
            List<Street> streets = PlanStreets(zs, ze);

            foreach (Street st in streets)
            {
                if (!st.thick) continue;
                for (int sd = 0; sd < 2; sd++)
                {
                    int side = sd == 0 ? -1 : 1;
                    if (!SideOn(z, side)) continue;
                    armPlans.Add(new ArmPlan { side = side, zi = zi, s = (st.s0 + st.s1) * 0.5f, half = (st.s1 - st.s0) * 0.5f, zs = zs, ze = ze });
                }
            }

            for (int sd = 0; sd < 2; sd++)
            {
                int side = sd == 0 ? -1 : 1;
                if (!SideOn(z, side)) continue;
                float cur = zs;
                for (int si = 0; si <= streets.Count; si++)
                {
                    float b0 = cur;
                    float b1 = si < streets.Count ? streets[si].s0 : ze;
                    if (b1 - b0 > 8f && rnd.NextDouble() <= z.density) PlaceBlock(zi, side, b0, b1, zs, ze);
                    if (si < streets.Count) cur = streets[si].s1;
                }
            }
        }

        // 2) ngã tư từ cầu vượt, rồi nhà ở các ngã tư dày
        AddOverpassArms(crossPts, crossDirs);
        PlaceArms();

        // 3) dựng nhà, biển, nóc
        foreach (Placed p in placed)
        {
            Transform parent = Chunk(Mathf.FloorToInt(p.sc / chunkLength));
            SpawnBuilding(p, parent);
            PlaceSigns(p, parent);
            PlaceRoof(p, parent);
        }

        // 4) vỉa hè, đường nhựa, ảnh bìa
        var sidewalk = new Dictionary<int, MeshData>();
        var asphalt = new Dictionary<int, MeshData>();
        var backdrop = new Dictionary<int, MeshData>();
        foreach (Pad pd in pads) AddPad(DataFor(sidewalk, Mathf.FloorToInt(0.5f * (pd.s0 + pd.s1) / chunkLength)), pd);
        foreach (Slab sl in slabs) AddSlab(DataFor(sidewalk, sl.chunk), sl);

        for (int zi = 0; zi < zones.Length; zi++)
        {
            CityZone z = zones[zi];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            if (ze - zs < 10f) continue;
            for (int sd = 0; sd < 2; sd++)
            {
                int side = sd == 0 ? -1 : 1;
                if (!SideOn(z, side)) continue;
                float reach = Mathf.Max(asphaltReach, zoneBack[zi * 2 + sd] + backdropGap + 6f);
                for (int ai = 0; ai < arms.Count; ai++)
                    if (arms[ai].side == side && arms[ai].zi == zi) reach = Mathf.Max(reach, arms[ai].uEnd + backdropGap + 6f);
                for (int c = Mathf.FloorToInt(zs / chunkLength); c <= Mathf.FloorToInt(ze / chunkLength); c++)
                {
                    float a = Mathf.Max(zs, c * chunkLength), b = Mathf.Min(ze, (c + 1) * chunkLength);
                    if (b - a < 2f) continue;
                    AddAsphalt(DataFor(asphalt, c), side, a, b, reach);
                }
            }
        }
        if (buildBackdrop) BuildBackdrops(backdrop);

        foreach (var kv in sidewalk) CreateMeshObject(Chunk(kv.Key), "Sidewalk", kv.Value, sidewalkMaterial);
        foreach (var kv in asphalt) CreateMeshObject(Chunk(kv.Key), "Asphalt", kv.Value, asphaltMaterial);
        foreach (var kv in backdrop) CreateMeshObject(Chunk(kv.Key), "Backdrop", kv.Value, backdropMaterial);

        Debug.Log("[City] Đã sinh " + placed.Count + " công trình (" + statHouse + " module nhà, " + statSign + " biển, " + statRoof
                  + " nóc), " + pads.Count + " vỉa hè dãy, " + arms.Count + " ngã tư dày, " + chunks.Count + " đoạn, khoảng "
                  + statTris + " tam giác module. Seed " + seed + ". Hành lang cầu vượt: " + hwSamples.Count + " điểm.");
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

    void WarnIfTransformOffset()
    {
        Transform t = transform;
        if (t.position.sqrMagnitude > 0.01f || t.rotation != Quaternion.identity || (t.lossyScale - Vector3.one).sqrMagnitude > 0.0001f)
            Debug.LogWarning("[City] Object '" + name + "' không nằm ở (0,0,0) hoặc có xoay/scale. Hãy đặt Position 0,0,0, Rotation 0,0,0, Scale 1,1,1 (kể cả object cha).");
    }

    static bool SideOn(CityZone z, int side) { return side < 0 ? z.left : z.right; }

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

    int NearestIndex(Vector3 p)
    {
        int best = 0;
        float bd = float.MaxValue;
        for (int i = 0; i < pts.Count; i++)
        {
            float dx = pts[i].x - p.x, dz = pts[i].z - p.z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bd) { bd = d2; best = i; }
        }
        return best;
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

    int StackFor(HouseModule def, int layer, float hf)
    {
        int bonus = layer * backLayerStackBonus;
        int smin = Mathf.Max(1, def.minStack + bonus);
        int smaxCfg = Mathf.Max(smin, def.maxStack + bonus);
        int smax = Mathf.Max(smin, Mathf.RoundToInt(Mathf.Lerp(smin, smaxCfg, hf)));
        return rnd.Next(smin, smax + 1);
    }

    // ------------------------------------------------------------ quy hoạch
    List<Street> PlanStreets(float zs, float ze)
    {
        var list = new List<Street>();
        float s = zs;
        int guard = 0;
        while (s < ze && guard++ < 2000)
        {
            s += R(rowLength);
            if (s >= ze - 8f) break;
            float W = R(crossStreetWidth);
            var st = new Street { s0 = s, s1 = Mathf.Min(ze, s + W), thick = rnd.NextDouble() < thickCrossChance };
            list.Add(st);
            s = st.s1;
        }
        return list;
    }

    void PlaceBlock(int zi, int side, float b0, float b1, float zs, float ze)
    {
        bool standalone = rnd.NextDouble() < standaloneChance;
        int layers = Mathf.Max(1, mainLayers);
        float tFront = wallOuter + R(new Vector2(setbackMin, setbackMax));
        float tBackPrev = 0f;

        for (int layer = 0; layer < layers; layer++)
        {
            if (layer > 0) tFront = tBackPrev + R(layerGap);
            HouseModule theme = PickW(houses, WHouse);
            if (theme == null) return;
            List<Placed> row = FillRow(side, layer, b0, b1, tFront, theme, standalone, zs, ze);
            if (row.Count == 0) { if (layer == 0) return; break; }

            float tBack = 0f;
            foreach (Placed p in row) tBack = Mathf.Max(tBack, p.tFront + p.d);
            tBackPrev = tBack;

            Placed first = row[0], last = row[row.Count - 1];
            float s0 = Mathf.Max(0f, first.sc - first.w * 0.5f - sidewalkWidth);
            float s1 = Mathf.Min(total, last.sc + last.w * 0.5f + sidewalkWidth);
            float t0 = layer == 0 ? wallOuter + 0.4f : tFront - sidewalkWidth;
            float t1 = Mathf.Min(tBack + sidewalkWidth, AllowedDepth(side, s0, s1));
            if (t1 > t0 + 0.5f) pads.Add(new Pad { side = side, s0 = s0, s1 = s1, t0 = t0, t1 = t1 });

            int zIdx = zi * 2 + (side > 0 ? 1 : 0);
            zoneBack[zIdx] = Mathf.Max(zoneBack[zIdx], tBack);
        }
    }

    List<Placed> FillRow(int side, int layer, float b0, float b1, float tFront, HouseModule theme, bool standalone, float zs, float ze)
    {
        var row = new List<Placed>();
        float cursor = b0 + (layer > 0 ? R(new Vector2(0f, 4f)) : 0f);
        int fails = 0, guard = 0;
        while (cursor < b1 && guard++ < 300)
        {
            if (standalone && row.Count >= 1) break;
            HouseModule def = rnd.NextDouble() < themeChance ? theme : PickW(houses, WHouse);
            if (def == null) break;
            ModuleMetrics m = Metrics(def.prefab);
            float w, d;
            Footprint(def, m, out w, out d);
            if (standalone && row.Count == 0) cursor = b0 + Mathf.Max(0f, (b1 - b0 - w) * 0.5f);
            if (cursor + w > b1 + 0.01f)
            {
                fails++;
                if (fails > 6 || row.Count > 0) break;
                continue;
            }
            float sc = cursor + w * 0.5f;
            float hf = Mathf.Clamp01(heightByZone.Evaluate(Mathf.InverseLerp(zs, ze, sc)));
            Placed p = MakePlaced(def, m, side, sc, w, d, tFront, StackFor(def, layer, hf), layer);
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
        return row;
    }

    Placed MakePlaced(HouseModule def, ModuleMetrics m, int side, float sc, float w, float d, float tFront, int stack, int layer)
    {
        Vector3 P, T;
        Frame(sc, out P, out T);
        Vector3 right = Vector3.Cross(Vector3.up, T);
        Vector3 N = right * side;
        Placed p = new Placed();
        p.def = def; p.m = m; p.side = side; p.sc = sc; p.w = w; p.d = d; p.tFront = tFront; p.stack = stack; p.layer = layer;
        p.step = def.stackStep > 0.01f ? def.stackStep : m.size.y;
        p.height = (stack - 1) * p.step + m.size.y;
        p.fwd = -N;
        p.pos = P + N * (tFront + d * 0.5f);
        p.pos.y = P.y + curbHeight;
        p.radius = 0.5f * Mathf.Sqrt(w * w + d * d);
        p.box = new Box2(new Vector2(p.pos.x, p.pos.z), new Vector2(T.x, T.z).normalized, new Vector2(N.x, N.z).normalized, w * 0.5f, d * 0.5f);
        return p;
    }

    Placed MakeArmPlaced(HouseModule def, ModuleMetrics m, ArmPlan ap, float w, float d, int stack, Vector3 pos,
                         Vector3 fwd, Vector3 widthAxis, Vector3 depthAxis, int layer)
    {
        Placed p = new Placed();
        p.def = def; p.m = m; p.side = ap.side; p.sc = ap.s; p.w = w; p.d = d; p.tFront = 0f; p.stack = stack; p.layer = layer; p.arm = true;
        p.step = def.stackStep > 0.01f ? def.stackStep : m.size.y;
        p.height = (stack - 1) * p.step + m.size.y;
        p.fwd = fwd;
        p.pos = pos;
        p.radius = 0.5f * Mathf.Sqrt(w * w + d * d);
        p.box = new Box2(new Vector2(pos.x, pos.z), new Vector2(widthAxis.x, widthAxis.z).normalized,
                         new Vector2(depthAxis.x, depthAxis.z).normalized, w * 0.5f, d * 0.5f);
        return p;
    }

    bool Fits(Placed p)
    {
        if (!p.arm && p.tFront + p.d > AllowedDepth(p.side, p.sc - p.w * 0.5f, p.sc + p.w * 0.5f)) return false;

        for (int i = 0; i < placed.Count; i++)
        {
            Placed q = placed[i];
            float rr = p.radius + q.radius;
            if ((q.box.c - p.box.c).sqrMagnitude > rr * rr) continue;
            if (CityUtil.Overlap(p.box, q.box, 0.2f)) return false;
        }

        float clear = wallOuter + trackClearance;
        float rc = p.radius + clear;
        float rc2 = rc * rc;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector2 v = new Vector2(pts[i].x, pts[i].z);
            if ((v - p.box.c).sqrMagnitude > rc2) continue;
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

    // ------------------------------------------------------------ ngã tư và cầu vượt dày
    bool HasArmNear(int side, float s, float dist)
    {
        for (int i = 0; i < armPlans.Count; i++)
            if (armPlans[i].side == side && Mathf.Abs(armPlans[i].s - s) < dist) return true;
        return false;
    }

    void AddOverpassArms(List<Vector3> cp, List<Vector3> cd)
    {
        if (!thickAtOverpass) return;
        for (int i = 0; i < cp.Count; i++)
        {
            int idx = NearestIndex(cp[i]);
            float s = cum[idx];
            Vector3 P, T;
            Frame(s, out P, out T);
            Vector3 right = Vector3.Cross(Vector3.up, T);
            Vector3 dir = cd[i];
            dir.y = 0f;
            float cosPhi = dir.sqrMagnitude > 1e-6f ? Mathf.Abs(Vector3.Dot(dir.normalized, right)) : 1f;
            float half = Mathf.Max(8f, Mathf.Min(40f, hwHalf / Mathf.Max(0.4f, cosPhi)));
            for (int zi = 0; zi < zones.Length; zi++)
            {
                CityZone z = zones[zi];
                float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
                if (s < zs || s > ze) continue;
                for (int sd = 0; sd < 2; sd++)
                {
                    int side = sd == 0 ? -1 : 1;
                    if (!SideOn(z, side)) continue;
                    if (HasArmNear(side, s, 60f)) continue;
                    armPlans.Add(new ArmPlan { side = side, zi = zi, s = s, half = half, zs = zs, ze = ze });
                }
            }
        }
    }

    void PlaceArms()
    {
        int want = Mathf.Max(0, crossLayers - Mathf.Max(1, mainLayers));
        if (want == 0) return;
        for (int pi = 0; pi < armPlans.Count; pi++)
        {
            ArmPlan ap = armPlans[pi];
            Vector3 P, T;
            Frame(ap.s, out P, out T);
            Vector3 N = Vector3.Cross(Vector3.up, T) * ap.side;

            // Hàng nhà ngang bắt đầu ngay sau lưng lớp nhà cuối của dãy chính
            float u0 = 0f;
            bool any = false;
            for (int i = 0; i < placed.Count; i++)
            {
                Placed q = placed[i];
                if (q.arm || q.side != ap.side) continue;
                if (Mathf.Abs(q.sc - ap.s) > ap.half + 45f) continue;
                u0 = Mathf.Max(u0, q.tFront + q.d);
                any = true;
            }
            if (!any) u0 = wallOuter + setbackMax + Mathf.Max(1, mainLayers) * (12f + layerGap.y);
            else u0 += R(layerGap);

            float limit = AllowedDepth(ap.side, ap.s - ap.half - 30f, ap.s + ap.half + 30f);
            float[] flankEnd = { u0, u0 };
            float[] flankDepth = { 0f, 0f };
            int[] flankCount = { 0, 0 };

            for (int fi = 0; fi < 2; fi++)
            {
                int flank = fi == 0 ? -1 : 1;
                HouseModule theme = PickW(houses, WHouse);
                if (theme == null) break;
                float u = u0;
                int made = 0, fails = 0;
                while (made < want && fails < 8)
                {
                    HouseModule def = rnd.NextDouble() < themeChance ? theme : PickW(houses, WHouse);
                    if (def == null) break;
                    ModuleMetrics m = Metrics(def.prefab);
                    float w, d;
                    Footprint(def, m, out w, out d);
                    if (u + w > limit) break;

                    Vector3 c = P + N * (u + w * 0.5f) + T * (flank * (ap.half + armSidewalk + d * 0.5f));
                    c.y = P.y + curbHeight;
                    int layer = Mathf.Max(1, mainLayers) + made;
                    float hf = Mathf.Clamp01(heightByZone.Evaluate(Mathf.InverseLerp(ap.zs, ap.ze, ap.s)));
                    Placed p = MakeArmPlaced(def, m, ap, w, d, StackFor(def, layer, hf), c, -T * flank, N, T, layer);
                    if (!Fits(p)) { fails++; u += 4f; continue; }
                    placed.Add(p);
                    made++;
                    flankCount[fi]++;
                    flankDepth[fi] = Mathf.Max(flankDepth[fi], d);
                    u += w + (rnd.NextDouble() < contactChance ? 0f : R(looseGap));
                    flankEnd[fi] = u;
                }
            }
            if (flankCount[0] + flankCount[1] == 0) continue;

            ArmInfo a = new ArmInfo();
            a.side = ap.side; a.zi = ap.zi; a.s = ap.s; a.half = ap.half; a.u0 = u0;
            a.uEnd = Mathf.Max(flankEnd[0], flankEnd[1]);
            a.flankDepth = Mathf.Max(flankDepth[0], flankDepth[1]);
            a.P = P; a.T = T; a.N = N;
            float back = zoneBack[ap.zi * 2 + (ap.side > 0 ? 1 : 0)];
            a.tb = back > 0f ? back + backdropGap : 0f;
            a.oCap = ap.half + armSidewalk * 2f + a.flankDepth + backdropGap;
            arms.Add(a);

            for (int fi = 0; fi < 2; fi++)
            {
                if (flankCount[fi] == 0) continue;
                int flank = fi == 0 ? -1 : 1;
                float oIn = ap.half, oOut = ap.half + armSidewalk * 2f + flankDepth[fi];
                Slab sl = new Slab();
                sl.c = P + N * ((u0 + flankEnd[fi]) * 0.5f) + T * (flank * (oIn + oOut) * 0.5f);
                sl.ax = N; sl.az = T;
                sl.hx = (flankEnd[fi] - u0) * 0.5f + 0.5f;
                sl.hz = (oOut - oIn) * 0.5f;
                sl.y = P.y;
                sl.chunk = Mathf.FloorToInt(ap.s / chunkLength);
                slabs.Add(sl);
            }
        }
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

    // ------------------------------------------------------------ vỉa hè, đường nhựa
    MeshData DataFor(Dictionary<int, MeshData> d, int ci)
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
            m.Quad(ga[k], ga[k + 1], ta[k + 1], ta[k], -rr, uvScale);
            m.Quad(gb[k], gb[k + 1], tb[k + 1], tb[k], rr, uvScale);
        }
        Vector3 t0 = (ta[1] - ta[0]).normalized, t1 = (ta[steps] - ta[steps - 1]).normalized;
        m.Quad(ga[0], gb[0], tb[0], ta[0], -t0, uvScale);
        m.Quad(ga[steps], gb[steps], tb[steps], ta[steps], t1, uvScale);
    }

    void AddSlab(MeshData m, Slab s)
    {
        Vector3 q0 = s.c - s.ax * s.hx - s.az * s.hz;
        Vector3 q1 = s.c + s.ax * s.hx - s.az * s.hz;
        Vector3 q2 = s.c + s.ax * s.hx + s.az * s.hz;
        Vector3 q3 = s.c - s.ax * s.hx + s.az * s.hz;
        float yt = s.y + curbHeight, yb = s.y - 0.05f;
        Vector3 t0 = new Vector3(q0.x, yt, q0.z), t1 = new Vector3(q1.x, yt, q1.z), t2 = new Vector3(q2.x, yt, q2.z), t3 = new Vector3(q3.x, yt, q3.z);
        Vector3 b0 = new Vector3(q0.x, yb, q0.z), b1 = new Vector3(q1.x, yb, q1.z), b2 = new Vector3(q2.x, yb, q2.z), b3 = new Vector3(q3.x, yb, q3.z);
        m.Quad(t0, t1, t2, t3, Vector3.up, uvScale);
        m.Quad(b0, b1, t1, t0, -s.az, uvScale);
        m.Quad(b1, b2, t2, t1, s.ax, uvScale);
        m.Quad(b2, b3, t3, t2, s.az, uvScale);
        m.Quad(b3, b0, t0, t3, -s.ax, uvScale);
    }

    void AddAsphalt(MeshData m, int side, float a, float b, float reach)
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
            float t1 = Mathf.Max(wallOuter + 0.5f, Mathf.Min(reach, lim));
            Vector3 n = P + Rr * wallOuter, f = P + Rr * t1;
            n.y = P.y - 0.03f; f.y = P.y - 0.03f;
            if (has) m.Quad(prevN, n, f, prevF, Vector3.up, uvScale);
            prevN = n; prevF = f; has = true;
        }
    }

    // ------------------------------------------------------------ ảnh bìa
    void BuildBackdrops(Dictionary<int, MeshData> bd)
    {
        for (int zi = 0; zi < zones.Length; zi++)
        {
            CityZone z = zones[zi];
            float zs = Mathf.Clamp01(z.start) * total, ze = Mathf.Clamp01(z.end) * total;
            if (ze - zs < 10f) continue;
            for (int sd = 0; sd < 2; sd++)
            {
                int side = sd == 0 ? -1 : 1;
                if (!SideOn(z, side)) continue;
                float back = zoneBack[zi * 2 + sd];
                if (back <= 0f) continue;
                float tb = back + backdropGap;
                var poly = new List<Vector3>();
                int polyChunk = -1;
                float step = Mathf.Max(2f, backdropStep);

                for (float s = zs; s <= ze + 0.01f; s += step)
                {
                    bool ok = true;
                    int idx = IndexAt(s);
                    if (turn[idx] == side && tb > radius[idx] - curveMargin) ok = false;
                    if (ok)
                        for (int ai = 0; ai < arms.Count; ai++)
                        {
                            ArmInfo a = arms[ai];
                            if (a.side == side && s > a.s - a.oCap && s < a.s + a.oCap) { ok = false; break; }
                        }
                    if (!ok)
                    {
                        FlushRibbon(bd, poly, polyChunk, side);
                        poly.Clear();
                        continue;
                    }
                    Vector3 P, T;
                    Frame(s, out P, out T);
                    Vector3 pt = P + Vector3.Cross(Vector3.up, T) * (side * tb);
                    pt.y = P.y;
                    int ci = Mathf.FloorToInt(s / chunkLength);
                    if (poly.Count > 0 && ci != polyChunk)
                    {
                        poly.Add(pt);
                        FlushRibbon(bd, poly, polyChunk, side);
                        poly.Clear();
                    }
                    poly.Add(pt);
                    polyChunk = ci;
                }
                FlushRibbon(bd, poly, polyChunk, side);
            }
        }

        // Ảnh bìa bọc quanh hàng nhà ngang ở ngã tư dày: hai bên lưng hàng nhà và cuối phố
        for (int ai = 0; ai < arms.Count; ai++)
        {
            ArmInfo a = arms[ai];
            MeshData m = DataFor(bd, Mathf.FloorToInt(a.s / chunkLength));
            float uStart = (a.tb > 0f ? a.tb : a.u0) - 3f;
            float uEndCap = a.uEnd + backdropGap;
            if (uEndCap <= uStart + 4f) continue;
            for (int f = -1; f <= 1; f += 2)
            {
                var line = new List<Vector3> { ArmPoint(a, uStart, f * a.oCap), ArmPoint(a, uEndCap, f * a.oCap) };
                AddRibbon(m, line, 0, -a.T * f);
            }
            var cap = new List<Vector3> { ArmPoint(a, uEndCap, -a.oCap), ArmPoint(a, uEndCap, a.oCap) };
            AddRibbon(m, cap, 0, -a.N);
        }
    }

    static Vector3 ArmPoint(ArmInfo a, float u, float o) { return a.P + a.N * u + a.T * o; }

    void FlushRibbon(Dictionary<int, MeshData> bd, List<Vector3> poly, int chunk, int side)
    {
        if (poly.Count < 2) return;
        AddRibbon(DataFor(bd, chunk), poly, side, Vector3.zero);
    }

    // sideSign != 0: mặt hướng về phía track theo bên 'side'. Ngược lại dùng fixedInward.
    void AddRibbon(MeshData m, List<Vector3> poly, int sideSign, Vector3 fixedInward)
    {
        float len = 0f;
        for (int i = 0; i < poly.Count - 1; i++)
        {
            Vector3 a = poly[i], b = poly[i + 1];
            float seg = new Vector2(b.x - a.x, b.z - a.z).magnitude;
            if (seg < 0.01f) continue;
            Vector3 inward = sideSign != 0
                ? (float)(-sideSign) * Vector3.Cross(Vector3.up, new Vector3(b.x - a.x, 0f, b.z - a.z))
                : fixedInward;
            float u0 = len / backdropTile, u1 = (len + seg) / backdropTile;
            Vector3 a0 = new Vector3(a.x, a.y - backdropSink, a.z), a1 = new Vector3(a.x, a.y + backdropHeight, a.z);
            Vector3 b0 = new Vector3(b.x, b.y - backdropSink, b.z), b1 = new Vector3(b.x, b.y + backdropHeight, b.z);
            m.QuadUV(a0, b0, b1, a1, new Vector2(u0, 0f), new Vector2(u1, 0f), new Vector2(u1, 1f), new Vector2(u0, 1f), inward);
            len += seg;
        }
    }

    void CreateMeshObject(Transform parent, string name, MeshData d, Material mat)
    {
        if (d.v.Count == 0) return;
        if (mat == null) Debug.LogWarning("[City] Chưa gán vật liệu cho " + name + ".");
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);

        // Đỉnh đang ở tọa độ thế giới: đổi sang tọa độ cục bộ của object này để không bị lệch khi 'City' không ở gốc
        Vector3[] local = new Vector3[d.v.Count];
        for (int i = 0; i < local.Length; i++) local[i] = transform.InverseTransformPoint(d.v[i]);

        Mesh mesh = new Mesh { name = "CityGen_" + name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.vertices = local;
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