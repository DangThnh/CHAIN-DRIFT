using UnityEngine;

// Gờ tăng tốc. Gắn lên một object có BoxCollider (Is Trigger), đặt trên mặt đường.
// Chỉ Host quyết định; hiệu ứng tăng tốc đồng bộ qua TickTimer trên xe.
[RequireComponent(typeof(BoxCollider))]
public class BoostPad : MonoBehaviour
{
    public float duration = 1.6f;          // giây
    public float acceleration = 22f;       // m/s², cộng thêm vào gia tốc tiến
    public Material placeholderMaterial;   // chỉ cho hình mẫu

    void Reset()
    {
        BoxCollider c = GetComponent<BoxCollider>();
        c.isTrigger = true;
        c.size = new Vector3(8f, 1.2f, 8f);     // thấp để đạn không bị chặn ở trên cao
        c.center = new Vector3(0f, 0.6f, 0f);
    }

    void OnTriggerEnter(Collider other)
    {
        NetworkCarController car = other.GetComponentInParent<NetworkCarController>();
        if (car == null || !car.IsReady || car.Object == null || !car.Object.HasStateAuthority) return;
        car.ServerApplyBoostPad(duration, acceleration);
    }

    [ContextMenu("Tạo hình mẫu")]
    void BuildPlaceholder()
    {
        Transform old = transform.Find("Visual");
        if (old != null) DestroyImmediate(old.gameObject);
        BoxCollider bc = GetComponent<BoxCollider>();
        Vector3 size = bc != null ? bc.size : new Vector3(8f, 1.2f, 8f);

        Transform v = new GameObject("Visual").transform;
        v.SetParent(transform, false);
        Part(v, "Base", new Vector3(0f, 0.04f, 0f), new Vector3(size.x, 0.08f, size.z), 0f);
        float step = size.z / 4f;
        for (int i = 0; i < 3; i++)
        {
            float z = -size.z * 0.3f + i * step;
            Part(v, "ArrowL" + i, new Vector3(-size.x * 0.12f, 0.1f, z), new Vector3(size.x * 0.45f, 0.06f, 0.5f), 35f);
            Part(v, "ArrowR" + i, new Vector3(size.x * 0.12f, 0.1f, z), new Vector3(size.x * 0.45f, 0.06f, 0.5f), -35f);
        }
    }

    void Part(Transform parent, string name, Vector3 pos, Vector3 scale, float yaw)
    {
        GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = name;
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        g.transform.localScale = scale;
        Collider c = g.GetComponent<Collider>();
        if (c != null) DestroyImmediate(c);
        if (placeholderMaterial != null) g.GetComponent<MeshRenderer>().sharedMaterial = placeholderMaterial;
    }
}