using System.Collections.Generic;
using UnityEngine;

// Công cụ Editor: dựng mặt đường và tường chắn từ các waypoint. Chuột phải vào tiêu đề component, chọn Build Track.
// Đường chia thành đoạn ~200 m. Có UV (texture trải ngang qua đường, lặp theo quãng đường).
// Hỗ trợ NGHIÊNG mặt đường (bank): gắn TrackBankKey lên waypoint, và/hoặc bật Auto Bank.
public class TrackMeshBuilder : MonoBehaviour
{
    [Header("Input")]
    public Transform waypointsParent;

    [Header("Road")]
    public float roadWidth = 14f;
    public float sampleSpacing = 4f;
    public Material roadMaterial;

    [Header("Texture mặt đường (UV)")]
    public bool autoTileFromTexture = true;   // độ dài một lần lặp = bề rộng đường x tỉ lệ ảnh (điểm ảnh vuông, không méo)
    public float tileLength = 14f;            // dùng khi tắt auto: số mét dọc đường cho một lần lặp texture
    public bool flipU = false;                // lật trái phải
    public bool flipV = false;                // đảo chiều dọc
    public bool rotate90 = false;             // bật nếu texture vẽ đường chạy theo chiều NGANG của ảnh
    public Vector2 uvOffset = Vector2.zero;

    [Header("Walls")]
    public bool buildWalls = true;
    public float wallHeight = 2f;
    public float wallThickness = 0.8f;
    public Material wallMaterial;
    public PhysicsMaterial wallPhysicsMaterial;
    public float wallTileLength = 6f;         // số mét cho một lần lặp texture trên tường

    [Header("Chia đoạn")]
    public int samplesPerChunk = 50;

    [Header("Nghiêng mặt đường (bank)")]
    public bool useBank = true;
    public float maxBank = 25f;
    public bool autoBank = false;
    public float autoBankMax = 8f;
    public float autoBankRadiusFull = 40f;
    public float autoBankRadiusZero = 200f;

    [Header("Layer")]
    public string drivableLayerName = "Drivable";
    public string wallLayerName = "TrackWall";

    class MeshData
    {
        public List<Vector3> verts = new List<Vector3>();
        public List<Vector2> uvs = new List<Vector2>();
        public List<int> tris = new List<int>();

        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward,
                            Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f)
            {
                Vector3 t = b; b = d; d = t;
                Vector2 tu = ub; ub = ud; ud = tu;
            }
            int i = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            uvs.Add(ua); uvs.Add(ub); uvs.Add(uc); uvs.Add(ud);
            tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
        }
    }

    float ResolveTileLength()
    {
        if (autoTileFromTexture && roadMaterial != null)
        {
            Texture t = roadMaterial.HasProperty("_BaseMap") ? roadMaterial.GetTexture("_BaseMap") : roadMaterial.mainTexture;
            if (t != null && t.width > 0 && t.height > 0)
                return rotate90 ? roadWidth * t.width / t.height : roadWidth * t.height / t.width;
        }
        return Mathf.Max(1f, tileLength);
    }

    [ContextMenu("Build Track")]
    public void Build()
    {
        if (waypointsParent == null || waypointsParent.childCount < 2)
        {
            Debug.LogError("[TrackMeshBuilder] Cần gán waypointsParent có ít nhất 2 waypoint.");
            return;
        }
        int drivable = LayerMask.NameToLayer(drivableLayerName);
        if (drivable < 0)
        {
            Debug.LogError("[TrackMeshBuilder] Không tìm thấy layer '" + drivableLayerName + "'.");
            return;
        }
        int wallLayerIdx = LayerMask.NameToLayer(wallLayerName);
        if (wallLayerIdx < 0) wallLayerIdx = 0;

        ClearChild("Road");
        ClearChild("Walls");

        List<Vector3> pts = SamplePath();
        int n = pts.Count;
        float[] bank = ComputeBanks();
        if (bank.Length != n) bank = new float[n];

        float[] cum = new float[n];
        for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + Vector3.Distance(pts[i - 1], pts[i]);

        Vector3[] rights = new Vector3[n];
        float[] cosB = new float[n], sinB = new float[n];
        float maxAbs = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector3 tan = pts[Mathf.Min(i + 1, n - 1)] - pts[Mathf.Max(i - 1, 0)];
            tan.y = 0f;
            if (tan.sqrMagnitude < 1e-6f) tan = Vector3.forward;
            rights[i] = Vector3.Cross(Vector3.up, tan.normalized);
            float rad = bank[i] * Mathf.Deg2Rad;
            cosB[i] = Mathf.Cos(rad);
            sinB[i] = Mathf.Sin(rad);
            maxAbs = Mathf.Max(maxAbs, Mathf.Abs(bank[i]));
        }

        // Độ lệch ngang o (dương = bên phải) trên mặt cắt đã nghiêng
        Vector3 Off(int idx, float o) { return rights[idx] * (cosB[idx] * o) + Vector3.up * (sinB[idx] * o); }

        // UV mặt đường: across 0..1 từ mép trái sang phải, distM là quãng đường tính theo mét
        float tl = ResolveTileLength();
        Vector2 RoadUV(float across, float distM)
        {
            float a = flipU ? 1f - across : across;
            float l = distM / tl;
            if (flipV) l = -l;
            Vector2 uv = rotate90 ? new Vector2(l, a) : new Vector2(a, l);
            return uv + uvOffset;
        }

        int per = Mathf.Max(10, samplesPerChunk);
        int chunks = Mathf.Max(1, Mathf.CeilToInt((n - 1) / (float)per));
        var road = new MeshData[chunks];
        var walls = new MeshData[chunks];
        for (int c = 0; c < chunks; c++) { road[c] = new MeshData(); walls[c] = new MeshData(); }

        float hw = roadWidth * 0.5f;
        float wt = Mathf.Max(0.5f, wallTileLength);
        float hv = (wallHeight + 0.3f) / wt, tv = wallThickness / wt;

        for (int i = 0; i < n - 1; i++)
        {
            int c = Mathf.Min(i / per, chunks - 1);
            Vector3 La = pts[i] + Off(i, -hw), Ra = pts[i] + Off(i, hw);
            Vector3 Lb = pts[i + 1] + Off(i + 1, -hw), Rb = pts[i + 1] + Off(i + 1, hw);
            road[c].AddQuad(La, Lb, Rb, Ra, Vector3.up,
                            RoadUV(0f, cum[i]), RoadUV(0f, cum[i + 1]), RoadUV(1f, cum[i + 1]), RoadUV(1f, cum[i]));

            if (!buildWalls) continue;
            float u0 = cum[i] / wt, u1 = cum[i + 1] / wt;
            for (int s = -1; s <= 1; s += 2)
            {
                float inner = s * hw;
                float outer = s * (hw + wallThickness);
                Vector3 ib0 = pts[i] + Off(i, inner) + Vector3.down * 0.3f;
                Vector3 it0 = pts[i] + Off(i, inner) + Vector3.up * wallHeight;
                Vector3 ot0 = pts[i] + Off(i, outer) + Vector3.up * wallHeight;
                Vector3 ob0 = pts[i] + Off(i, outer) + Vector3.down * 0.3f;
                Vector3 ib1 = pts[i + 1] + Off(i + 1, inner) + Vector3.down * 0.3f;
                Vector3 it1 = pts[i + 1] + Off(i + 1, inner) + Vector3.up * wallHeight;
                Vector3 ot1 = pts[i + 1] + Off(i + 1, outer) + Vector3.up * wallHeight;
                Vector3 ob1 = pts[i + 1] + Off(i + 1, outer) + Vector3.down * 0.3f;

                walls[c].AddQuad(ib0, ib1, it1, it0, -rights[i] * s,
                                 new Vector2(u0, 0f), new Vector2(u1, 0f), new Vector2(u1, hv), new Vector2(u0, hv));
                walls[c].AddQuad(it0, it1, ot1, ot0, Vector3.up,
                                 new Vector2(u0, 0f), new Vector2(u1, 0f), new Vector2(u1, tv), new Vector2(u0, tv));
                walls[c].AddQuad(ot0, ot1, ob1, ob0, rights[i] * s,
                                 new Vector2(u0, hv), new Vector2(u1, hv), new Vector2(u1, 0f), new Vector2(u0, 0f));
            }
        }

        Transform roadRoot = MakeRoot("Road", drivable);
        Transform wallRoot = buildWalls ? MakeRoot("Walls", wallLayerIdx) : null;
        long tris = 0;
        for (int c = 0; c < chunks; c++)
        {
            CreateChild(roadRoot, "Road_" + c, road[c], roadMaterial, drivable, null);
            tris += road[c].tris.Count / 3;
            if (buildWalls)
            {
                CreateChild(wallRoot, "Walls_" + c, walls[c], wallMaterial, wallLayerIdx, wallPhysicsMaterial);
                tris += walls[c].tris.Count / 3;
            }
        }
        Debug.Log("[TrackMeshBuilder] Đã dựng đường: " + n + " mặt cắt, " + chunks + " đoạn, " + tris + " tam giác. Bank tối đa "
                  + maxAbs.ToString("0.0") + " độ. Texture lặp mỗi " + tl.ToString("0.0") + " m dọc đường.");
    }

    public List<Vector3> SamplePath()
    {
        int[] w;
        return SampleInternal(out w);
    }

    // wpIndex[i] = chỉ số mẫu bắt đầu tại waypoint thứ i
    List<Vector3> SampleInternal(out int[] wpIndex)
    {
        int n = waypointsParent.childCount;
        Vector3[] p = new Vector3[n];
        for (int i = 0; i < n; i++) p[i] = waypointsParent.GetChild(i).position;

        wpIndex = new int[n];
        List<Vector3> result = new List<Vector3>();
        for (int i = 0; i < n - 1; i++)
        {
            wpIndex[i] = result.Count;
            Vector3 p0 = p[Mathf.Max(i - 1, 0)], p1 = p[i], p2 = p[i + 1], p3 = p[Mathf.Min(i + 2, n - 1)];
            int count = Mathf.Max(2, Mathf.CeilToInt(Vector3.Distance(p1, p2) / sampleSpacing));
            for (int s = 0; s < count; s++)
                result.Add(CatmullRom(p0, p1, p2, p3, s / (float)count));
        }
        wpIndex[n - 1] = result.Count;
        result.Add(p[n - 1]);
        return result;
    }

    // Góc nghiêng (độ) tại từng mẫu của SamplePath(). Dương = mép phải cao hơn.
    public float[] ComputeBanks()
    {
        if (waypointsParent == null || waypointsParent.childCount < 2) return new float[0];
        int[] wpIdx;
        List<Vector3> pts = SampleInternal(out wpIdx);
        int n = pts.Count;
        float[] bank = new float[n];
        if (!useBank) return bank;

        float[] cum = new float[n];
        for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + Vector3.Distance(pts[i - 1], pts[i]);

        if (autoBank)
        {
            for (int i = 1; i < n - 1; i++)
            {
                Vector3 a = pts[i] - pts[i - 1], b = pts[i + 1] - pts[i];
                a.y = 0f; b.y = 0f;
                if (a.magnitude < 1e-4f || b.magnitude < 1e-4f) continue;
                Vector3 cr = Vector3.Cross(a, b);
                float ang = Mathf.Atan2(Mathf.Abs(cr.y), Vector3.Dot(a, b));
                if (ang < 1e-4f) continue;
                float r = (a.magnitude + b.magnitude) * 0.5f / ang;
                float k = Mathf.Clamp01((autoBankRadiusZero - r) / Mathf.Max(1f, autoBankRadiusZero - autoBankRadiusFull));
                bank[i] = -Mathf.Sign(cr.y) * autoBankMax * k;    // cua phải: nâng mép trái (mép ngoài)
            }
            SmoothArray(bank, 10, 3);
        }

        int wc = waypointsParent.childCount;
        for (int w = 0; w < wc; w++)
        {
            TrackBankKey key = waypointsParent.GetChild(w).GetComponent<TrackBankKey>();
            if (key == null) continue;
            float c = cum[Mathf.Clamp(wpIdx[w], 0, n - 1)];
            float hold = Mathf.Max(0f, key.holdDistance);
            float blend = Mathf.Max(1f, key.blendDistance);
            for (int i = 0; i < n; i++)
            {
                float d = Mathf.Abs(cum[i] - c);
                if (d >= hold + blend) continue;
                float f = d <= hold ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (d - hold) / blend);
                bank[i] += key.degrees * f;
            }
        }

        float mb = Mathf.Max(0f, maxBank);
        for (int i = 0; i < n; i++) bank[i] = Mathf.Clamp(bank[i], -mb, mb);
        return bank;
    }

    static void SmoothArray(float[] a, int radius, int passes)
    {
        int n = a.Length;
        float[] t = new float[n];
        for (int p = 0; p < passes; p++)
        {
            for (int i = 0; i < n; i++)
            {
                float sum = 0f; int cnt = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int j = i + k;
                    if (j < 0 || j >= n) continue;
                    sum += a[j]; cnt++;
                }
                t[i] = sum / Mathf.Max(1, cnt);
            }
            System.Array.Copy(t, a, n);
        }
    }

    static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * ((2f * p1) + (-p0 + p2) * t
            + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
            + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    void ClearChild(string childName)
    {
        Transform t = transform.Find(childName);
        if (t == null) return;
        foreach (var mf in t.GetComponentsInChildren<MeshFilter>())
            if (mf.sharedMesh != null) DestroyImmediate(mf.sharedMesh);
        DestroyImmediate(t.gameObject);
    }

    Transform MakeRoot(string rootName, int layer)
    {
        var go = new GameObject(rootName);
        go.transform.SetParent(transform, false);
        go.layer = layer;
        return go.transform;
    }

    void CreateChild(Transform parent, string childName, MeshData d, Material mat, int layer, PhysicsMaterial pm)
    {
        if (d.verts.Count == 0) return;
        GameObject go = new GameObject(childName);
        go.transform.SetParent(parent, false);
        go.layer = layer;

        List<Vector3> local = new List<Vector3>(d.verts.Count);
        for (int i = 0; i < d.verts.Count; i++) local.Add(transform.InverseTransformPoint(d.verts[i]));

        Mesh mesh = new Mesh { name = childName + "Mesh", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(local);
        mesh.SetUVs(0, d.uvs);
        mesh.SetTriangles(d.tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        if (mat != null) mr.sharedMaterial = mat;
        MeshCollider mc = go.AddComponent<MeshCollider>();
        mc.sharedMesh = mesh;
        if (pm != null) mc.sharedMaterial = pm;
    }

    void OnDrawGizmos()
    {
        if (waypointsParent == null) return;
        for (int i = 0; i < waypointsParent.childCount; i++)
        {
            Transform w = waypointsParent.GetChild(i);
            Gizmos.color = w.GetComponent<TrackBankKey>() != null ? Color.yellow : Color.cyan;
            Gizmos.DrawSphere(w.position, 1.5f);
            if (i + 1 < waypointsParent.childCount)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(w.position, waypointsParent.GetChild(i + 1).position);
            }
        }
    }
}