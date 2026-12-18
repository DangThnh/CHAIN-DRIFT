using UnityEngine;

// Chỉ vẽ các tile địa hình gần camera, và chỉ vẽ cây trong tầm gần hơn. Gắn vào một object bất kỳ trong scene.
public class TerrainChunkCuller : MonoBehaviour
{
    public float drawDistance = 650f;
    public float treeDistance = 320f;
    public float interval = 0.25f;

    TerrainChunk[] chunks;
    Vector3[] centers;
    float[] radii;
    GameObject[] treeObjs;
    float next;

    void Start()
    {
        chunks = FindObjectsByType<TerrainChunk>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        centers = new Vector3[chunks.Length];
        radii = new float[chunks.Length];
        treeObjs = new GameObject[chunks.Length];
        for (int i = 0; i < chunks.Length; i++)
        {
            Renderer[] rs = chunks[i].GetComponentsInChildren<Renderer>(true);
            if (rs.Length > 0)
            {
                Bounds b = rs[0].bounds;
                for (int k = 1; k < rs.Length; k++) b.Encapsulate(rs[k].bounds);
                centers[i] = b.center;
                radii[i] = b.extents.magnitude;
            }
            Transform tr = chunks[i].transform.Find("Trees");
            treeObjs[i] = tr != null ? tr.gameObject : null;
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
            float dist = Vector3.Distance(p, centers[i]);
            bool on = dist <= drawDistance + radii[i];
            if (chunks[i].gameObject.activeSelf != on) chunks[i].gameObject.SetActive(on);
            if (on && treeObjs[i] != null)
            {
                bool treesOn = dist <= treeDistance + radii[i];
                if (treeObjs[i].activeSelf != treesOn) treeObjs[i].SetActive(treesOn);
            }
        }
    }
}