using UnityEngine;
using System.Collections.Generic;

public enum LocalAxis { PlusZ, MinusZ, PlusX, MinusX }

[System.Serializable]
public class HouseModule
{
    public string label = "Nhà";
    public GameObject prefab;
    public float weight = 1f;
    public int minStack = 1;
    public int maxStack = 3;
    public bool allowSigns = true;       // nhà cư dân: bỏ tick
    public bool allowRoof = true;
    public LocalAxis frontAxis = LocalAxis.PlusZ;   // trục của prefab hướng ra đường
    public float stackStep = 0f;         // 0 = dùng chiều cao thật của mesh
}

[System.Serializable]
public class SignModule
{
    public string label = "Biển";
    public GameObject prefab;
    public float weight = 1f;
}

[System.Serializable]
public class RoofModule
{
    public string label = "Nóc";
    public GameObject prefab;
    public float weight = 1f;
    public LocalAxis frontAxis = LocalAxis.PlusZ;
    public float frontOffset = 0f;       // dịch về phía mặt tiền (m)
}

[System.Serializable]
public class CityZone
{
    [Range(0f, 1f)] public float start = 0f;   // phần trăm chiều dài track
    [Range(0f, 1f)] public float end = 0.2f;
    public bool left = true;                    // trái/phải theo chiều chạy
    public bool right = false;
    [Range(0f, 1f)] public float density = 0.9f;
}

public struct ModuleMetrics
{
    public bool valid;
    public Vector3 min, max, center, size;
    public int triangles;
}

// Khoảng cách từ tâm khung bao (theo mặt bằng) tới mặt phẳng TƯỜNG CHÍNH ở bốn hướng, tính theo hệ "mặt tiền".
public struct WallPlanes
{
    public bool valid;
    public float front, back, right, left;
}

public struct Box2
{
    public Vector2 c, ax, ay;
    public float hx, hy;
    public Box2(Vector2 c, Vector2 ax, Vector2 ay, float hx, float hy)
    { this.c = c; this.ax = ax; this.ay = ay; this.hx = hx; this.hy = hy; }
}

public static class CityUtil
{
    public static Quaternion AxisFix(LocalAxis a)
    {
        switch (a)
        {
            case LocalAxis.MinusZ: return Quaternion.Euler(0f, 180f, 0f);
            case LocalAxis.PlusX: return Quaternion.Euler(0f, -90f, 0f);
            case LocalAxis.MinusX: return Quaternion.Euler(0f, 90f, 0f);
            default: return Quaternion.identity;
        }
    }

    public static Vector3 BottomAnchor(ModuleMetrics m) { return new Vector3(m.center.x, m.min.y, m.center.z); }
    public static Vector3 TopAnchor(ModuleMetrics m) { return new Vector3(m.center.x, m.max.y, m.center.z); }

    // Điểm giữa của mặt phía tường (mặt ngược hướng 'outward')
    public static Vector3 WallAnchor(ModuleMetrics m, LocalAxis outward)
    {
        Vector3 c = m.center;
        switch (outward)
        {
            case LocalAxis.PlusZ: c.z = m.min.z; break;
            case LocalAxis.MinusZ: c.z = m.max.z; break;
            case LocalAxis.PlusX: c.x = m.min.x; break;
            default: c.x = m.max.x; break;
        }
        return c;
    }

    public static Vector3 PosFor(Vector3 anchor, Vector3 target, Quaternion rot, Vector3 scaleMul)
    {
        return target - rot * Vector3.Scale(anchor, scaleMul);
    }

    public static ModuleMetrics Measure(GameObject prefab)
    {
        ModuleMetrics m = new ModuleMetrics();
        if (prefab == null) return m;
        GameObject inst = Object.Instantiate(prefab);
        inst.transform.SetPositionAndRotation(Vector3.zero, prefab.transform.rotation);
        Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 mx = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        bool any = false;
        int tris = 0;
        foreach (MeshFilter mf in inst.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Encapsulate(mf.sharedMesh, mf.transform.localToWorldMatrix, ref mn, ref mx);
            tris += Triangles(mf.sharedMesh);
            any = true;
        }
        foreach (SkinnedMeshRenderer sk in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (sk.sharedMesh == null) continue;
            Encapsulate(sk.sharedMesh, sk.transform.localToWorldMatrix, ref mn, ref mx);
            tris += Triangles(sk.sharedMesh);
            any = true;
        }
        Object.DestroyImmediate(inst);
        if (!any) return m;
        m.valid = true;
        m.min = mn; m.max = mx;
        m.center = (mn + mx) * 0.5f;
        m.size = mx - mn;
        m.triangles = tris;
        return m;
    }

    static void Encapsulate(Mesh mesh, Matrix4x4 mtx, ref Vector3 mn, ref Vector3 mx)
    {
        Bounds b = mesh.bounds;
        Vector3 c = b.center, e = b.extents;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
            Vector3 w = mtx.MultiplyPoint3x4(corner);
            mn = Vector3.Min(mn, w);
            mx = Vector3.Max(mx, w);
        }
    }

    static int Triangles(Mesh mesh)
    {
        int t = 0;
        for (int s = 0; s < mesh.subMeshCount; s++)
            if (mesh.GetTopology(s) == MeshTopology.Triangles) t += (int)(mesh.GetIndexCount(s) / 3);
        return t;
    }

    public static GameObject Spawn(GameObject prefab, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale, bool stripColliders, bool batchStatic)
    {
        GameObject go = Object.Instantiate(prefab, parent);
        go.name = prefab.name;
        go.transform.SetPositionAndRotation(pos, rot * prefab.transform.rotation);
        go.transform.localScale = scale;
        if (stripColliders)
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
#if UNITY_EDITOR
        if (batchStatic)
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                UnityEditor.GameObjectUtility.SetStaticEditorFlags(r.gameObject, UnityEditor.StaticEditorFlags.BatchingStatic);
#endif
        return go;
    }

    // ---- hình hộp 2D (mặt phẳng XZ) ----
    static bool Sep(Vector2 axis, Box2 a, Box2 b, float eps)
    {
        float d = Mathf.Abs(Vector2.Dot(b.c - a.c, axis));
        float ra = a.hx * Mathf.Abs(Vector2.Dot(a.ax, axis)) + a.hy * Mathf.Abs(Vector2.Dot(a.ay, axis));
        float rb = b.hx * Mathf.Abs(Vector2.Dot(b.ax, axis)) + b.hy * Mathf.Abs(Vector2.Dot(b.ay, axis));
        return d > ra + rb - eps;
    }

    public static bool Overlap(Box2 a, Box2 b, float eps)
    {
        return !(Sep(a.ax, a, b, eps) || Sep(a.ay, a, b, eps) || Sep(b.ax, a, b, eps) || Sep(b.ay, a, b, eps));
    }

    public static bool Contains(Box2 b, Vector2 p, float pad)
    {
        Vector2 l = p - b.c;
        return Mathf.Abs(Vector2.Dot(l, b.ax)) <= b.hx + pad && Mathf.Abs(Vector2.Dot(l, b.ay)) <= b.hy + pad;
    }

    public static float DistTo(Box2 b, Vector2 p)
    {
        Vector2 l = p - b.c;
        float dx = Mathf.Max(Mathf.Abs(Vector2.Dot(l, b.ax)) - b.hx, 0f);
        float dy = Mathf.Max(Mathf.Abs(Vector2.Dot(l, b.ay)) - b.hy, 0f);
        return Mathf.Sqrt(dx * dx + dy * dy);
    }
    // Tìm mặt phẳng tường chính của module nhà, bỏ qua các chi tiết nhô ra nhỏ (ống nước, cục nóng...).
    public static WallPlanes MeasureWalls(GameObject prefab, LocalAxis frontAxis, ModuleMetrics m, float areaFraction, float bin)
    {
        WallPlanes res = new WallPlanes();
        if (prefab == null || !m.valid) return res;
        bin = Mathf.Max(0.02f, bin);
        Quaternion fix = AxisFix(frontAxis);
        Vector3 c = fix * m.center;                 // tâm khung bao trong hệ mặt tiền (+Z = ra đường, +X = bên phải)

        GameObject inst = Object.Instantiate(prefab);
        inst.transform.SetPositionAndRotation(Vector3.zero, prefab.transform.rotation);

        var cen = new List<Vector3>();
        var nor = new List<Vector3>();
        var area = new List<float>();
        bool unreadable = false;
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;

        foreach (MeshFilter mf in inst.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = mf.sharedMesh;
            if (mesh == null) continue;
            if (!mesh.isReadable) { unreadable = true; continue; }
            Vector3[] vs = mesh.vertices;
            int[] ts = mesh.triangles;
            Matrix4x4 mtx = mf.transform.localToWorldMatrix;
            Vector3[] w = new Vector3[vs.Length];
            for (int i = 0; i < vs.Length; i++)
            {
                w[i] = fix * mtx.MultiplyPoint3x4(vs[i]);
                minX = Mathf.Min(minX, w[i].x); maxX = Mathf.Max(maxX, w[i].x);
                minZ = Mathf.Min(minZ, w[i].z); maxZ = Mathf.Max(maxZ, w[i].z);
            }
            for (int t = 0; t + 2 < ts.Length; t += 3)
            {
                Vector3 a = w[ts[t]], b = w[ts[t + 1]], d = w[ts[t + 2]];
                Vector3 cr = Vector3.Cross(b - a, d - a);
                float len = cr.magnitude;
                if (len < 1e-8f) continue;
                cen.Add((a + b + d) / 3f);
                nor.Add(cr / len);
                area.Add(len * 0.5f);
            }
        }
        Object.DestroyImmediate(inst);

        if (unreadable)
            Debug.LogWarning("[City] Mesh của '" + prefab.name + "' chưa bật Read/Write nên không đo được tường thật, dùng khung bao. " +
                             "Chọn file FBX, tab Model, bật Read/Write rồi Apply.");
        if (cen.Count == 0) return res;

        float zMaxP, zMinP, xMaxP, xMinP;
        bool ok = WallPlane(cen, nor, area, true, true, minZ, maxZ, bin, areaFraction, out zMaxP);
        ok &= WallPlane(cen, nor, area, true, false, minZ, maxZ, bin, areaFraction, out zMinP);
        ok &= WallPlane(cen, nor, area, false, true, minX, maxX, bin, areaFraction, out xMaxP);
        ok &= WallPlane(cen, nor, area, false, false, minX, maxX, bin, areaFraction, out xMinP);
        if (!ok) return res;

        res.valid = true;
        res.front = Mathf.Max(0.1f, zMaxP - c.z);
        res.back = Mathf.Max(0.1f, c.z - zMinP);
        res.right = Mathf.Max(0.1f, xMaxP - c.x);
        res.left = Mathf.Max(0.1f, c.x - xMinP);
        return res;
    }

    static bool WallPlane(List<Vector3> cen, List<Vector3> nor, List<float> area, bool alongZ, bool positive,
                          float lo, float hi, float bin, float frac, out float plane)
    {
        plane = positive ? hi : lo;
        int nb = Mathf.Max(1, Mathf.CeilToInt((hi - lo) / bin) + 1);
        float[] bins = new float[nb];
        for (int i = 0; i < cen.Count; i++)
        {
            float al = alongZ ? Mathf.Abs(nor[i].z) : Mathf.Abs(nor[i].x);
            if (al < 0.9f) continue;                                  // chỉ lấy mặt gần như thẳng đứng, hướng theo trục này
            float coord = alongZ ? cen[i].z : cen[i].x;
            int bi = Mathf.Clamp(Mathf.FloorToInt((coord - lo) / bin), 0, nb - 1);
            bins[bi] += area[i];
        }
        float mx = 0f;
        for (int b = 0; b < nb; b++) mx = Mathf.Max(mx, bins[b]);
        if (mx <= 0f) return false;
        float thr = mx * Mathf.Clamp(frac, 0.05f, 1f);
        if (positive)
        {
            for (int b = nb - 1; b >= 0; b--)
                if (bins[b] >= thr) { plane = lo + (b + 0.5f) * bin; return true; }
        }
        else
        {
            for (int b = 0; b < nb; b++)
                if (bins[b] >= thr) { plane = lo + (b + 0.5f) * bin; return true; }
        }
        return false;
    }
}