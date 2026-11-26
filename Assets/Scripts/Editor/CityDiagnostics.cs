using UnityEditor;
using UnityEngine;

public static class CityDiagnostics
{
    [MenuItem("Tools/ChainDrift/Chẩn đoán thành phố")]
    public static void Run()
    {
        var gen = Object.FindFirstObjectByType<CityBuildingGenerator>();
        if (gen == null) { Debug.LogWarning("[CityDiag] Không tìm thấy CityBuildingGenerator trong scene."); return; }
        Transform root = gen.transform.Find("CityBuildings");
        if (root == null) { Debug.LogWarning("[CityDiag] Chưa có CityBuildings (chưa Generate)."); return; }

        int objects = 0, meshes = 0, missing = 0, badVerts = 0, nonStatic = 0, noMesh = 0;
        long verts = 0, indices = 0;
        float maxExtent = 0f;

        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            objects++;
            missing += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
            if (!t.gameObject.isStatic) nonStatic++;

            var mf = t.GetComponent<MeshFilter>();
            if (mf == null) continue;
            Mesh m = mf.sharedMesh;
            if (m == null) { noMesh++; continue; }

            meshes++;
            verts += m.vertexCount;
            for (int s = 0; s < m.subMeshCount; s++) indices += m.GetIndexCount(s);
            foreach (Vector3 v in m.vertices)
            {
                if (float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
                    float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z)) badVerts++;
                maxExtent = Mathf.Max(maxExtent, Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
            }
        }

        Debug.Log("[CityDiag] Objects=" + objects + " | Mesh=" + meshes + " (thiếu mesh: " + noMesh + ")"
                  + " | Đỉnh=" + verts + " | Tam giác=" + (indices / 3)
                  + " | Component mất script=" + missing + " | Đỉnh NaN/Inf=" + badVerts
                  + " | Không static=" + nonStatic + " | Tọa độ lớn nhất=" + maxExtent.ToString("0.0"));
    }
}