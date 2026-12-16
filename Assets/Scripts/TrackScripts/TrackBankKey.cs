using UnityEngine;

// Gắn lên MỘT WAYPOINT để nghiêng mặt đường quanh vị trí đó.
// degrees dương: mép PHẢI (theo chiều chạy) cao hơn. Âm: mép TRÁI cao hơn.
public class TrackBankKey : MonoBehaviour
{
    [Range(-25f, 25f)] public float degrees = 8f;
    public float holdDistance = 40f;     // giữ nguyên góc nghiêng trong khoảng này, mỗi phía của waypoint (m)
    public float blendDistance = 60f;    // sau đó thoải dần về 0 trong khoảng này (m)
}