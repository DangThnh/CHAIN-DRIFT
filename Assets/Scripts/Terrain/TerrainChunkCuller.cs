using UnityEngine;

// Chỉ vẽ các đoạn địa hình gần camera (xa hơn bị tắt). Gắn vào một object bất kỳ trong scene.
public class TerrainChunkCuller : MonoBehaviour
{
    public float drawDistance = 700f;
    public float interval = 0.25f;

    TerrainChunk[] chunks;
    Vector3[] centers;
    float[] radii;
    float next;

    void Start()
    {
        chunks = FindObjectsByType<TerrainChunk>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        centers = new Vector3[chunks.Length];
        radii = new float[chunks.Length];
        for (int i = 0; i < chunks.Length; i++)
        {
            Renderer[] rs = chunks[i].GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) continue;
            Bounds b = rs[0].bounds;
            for (int k = 1; k < rs.Length; k++) b.Encapsulate(rs[k].bounds);
            centers[i] = b.center;
            radii[i] = b.extents.magnitude;
        }
    }

    void Update()
    {
        if (Time.time < next) return;
        next = Time.time + interval;
        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 p = cam.transform.position;
        for (int i = 0; i < chunks.Length; i++)
        {
            if (chunks[i] == null) continue;
            bool on = Vector3.Distance(p, centers[i]) <= drawDistance + radii[i];
            if (chunks[i].gameObject.activeSelf != on) chunks[i].gameObject.SetActive(on);
        }
    }
}