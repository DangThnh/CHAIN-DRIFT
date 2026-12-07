using System.Collections.Generic;
using UnityEngine;

// Công cụ Editor: dựng mặt đường và tường chắn từ các waypoint. Chuột phải vào tiêu đề component, chọn Build Track.
// Đường được CHIA THÀNH ĐOẠN (mặc định khoảng 200 m) để Unity chỉ vẽ các đoạn trong tầm nhìn.
public class TrackMeshBuilder : MonoBehaviour
{
    [Header("Input")]
    public Transform waypointsParent;

    [Header("Road")]
    public float roadWidth = 14f;
    public float sampleSpacing = 4f;
    public Material roadMaterial;

    [Header("Walls")]
    public bool buildWalls = true;
    public float wallHeight = 2f;
    public float wallThickness = 0.8f;
    public Material wallMaterial;
    public PhysicsMaterial wallPhysicsMaterial;

    [Header("Chia đoạn")]
    public int samplesPerChunk = 50;     // 50 mẫu x 4 m = khoảng 200 m mỗi đoạn

    [Header("Layer")]
    public string drivableLayerName = "Drivable";
    public string wallLayerName = "TrackWall";

    class MeshData
    {
        public List<Vector3> verts = new List<Vector3>();
        public List<int> tris = new List<int>();

        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f)
            {
                Vector3 t = b; b = d; d = t;
            }
            int i = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
        }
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
        Vector3[] rights = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            Vector3 tan = pts[Mathf.Min(i + 1, n - 1)] - pts[Mathf.Max(i - 1, 0)];
            tan.y = 0f;
            if (tan.sqrMagnitude < 1e-6f) tan = Vector3.forward;
            rights[i] = Vector3.Cross(Vector3.up, tan.normalized);
        }

        int per = Mathf.Max(10, samplesPerChunk);
        int chunks = Mathf.Max(1, Mathf.CeilToInt((n - 1) / (float)per));
        var road = new MeshData[chunks];
        var walls = new MeshData[chunks];
        for (int c = 0; c < chunks; c++) { road[c] = new MeshData(); walls[c] = new MeshData(); }

        float hw = roadWidth * 0.5f;
        for (int i = 0; i < n - 1; i++)
        {
            int c = Mathf.Min(i / per, chunks - 1);
            Vector3 La = pts[i] - rights[i] * hw, Ra = pts[i] + rights[i] * hw;
            Vector3 Lb = pts[i + 1] - rights[i + 1] * hw, Rb = pts[i + 1] + rights[i + 1] * hw;
            road[c].AddQuad(La, Lb, Rb, Ra, Vector3.up);

            if (!buildWalls) continue;
            for (int s = -1; s <= 1; s += 2)
            {
                float inner = s * hw;
                float outer = s * (hw + wallThickness);
                Vector3 ib0 = pts[i] + rights[i] * inner + Vector3.down * 0.3f;
                Vector3 it0 = pts[i] + rights[i] * inner + Vector3.up * wallHeight;
                Vector3 ot0 = pts[i] + rights[i] * outer + Vector3.up * wallHeight;
                Vector3 ob0 = pts[i] + rights[i] * outer + Vector3.down * 0.3f;
                Vector3 ib1 = pts[i + 1] + rights[i + 1] * inner + Vector3.down * 0.3f;
                Vector3 it1 = pts[i + 1] + rights[i + 1] * inner + Vector3.up * wallHeight;
                Vector3 ot1 = pts[i + 1] + rights[i + 1] * outer + Vector3.up * wallHeight;
                Vector3 ob1 = pts[i + 1] + rights[i + 1] * outer + Vector3.down * 0.3f;

                walls[c].AddQuad(ib0, ib1, it1, it0, -rights[i] * s);
                walls[c].AddQuad(it0, it1, ot1, ot0, Vector3.up);
                walls[c].AddQuad(ot0, ot1, ob1, ob0, rights[i] * s);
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
        Debug.Log("[TrackMeshBuilder] Đã dựng đường: " + n + " mặt cắt, " + chunks + " đoạn, " + tris + " tam giác tổng.");
    }

    public List<Vector3> SamplePath()
    {
        int n = waypointsParent.childCount;
        Vector3[] p = new Vector3[n];
        for (int i = 0; i < n; i++) p[i] = waypointsParent.GetChild(i).position;

        List<Vector3> result = new List<Vector3>();
        for (int i = 0; i < n - 1; i++)
        {
            Vector3 p0 = p[Mathf.Max(i - 1, 0)], p1 = p[i], p2 = p[i + 1], p3 = p[Mathf.Min(i + 2, n - 1)];
            int count = Mathf.Max(2, Mathf.CeilToInt(Vector3.Distance(p1, p2) / sampleSpacing));
            for (int s = 0; s < count; s++)
                result.Add(CatmullRom(p0, p1, p2, p3, s / (float)count));
        }
        result.Add(p[n - 1]);
        return result;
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
        Gizmos.color = Color.cyan;
        for (int i = 0; i < waypointsParent.childCount; i++)
        {
            Vector3 a = waypointsParent.GetChild(i).position;
            Gizmos.DrawSphere(a, 1.5f);
            if (i + 1 < waypointsParent.childCount)
                Gizmos.DrawLine(a, waypointsParent.GetChild(i + 1).position);
        }
    }
}