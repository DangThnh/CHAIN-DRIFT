using UnityEngine;

// Đặt cổng đích tại đúng quãng đường mà Defender thắng. Kéo object cổng (không collider) và MatchManager vào.
public class FinishGatePlacer : MonoBehaviour
{
    public Transform gate;
    public MatchManager match;

    void Start() { Place(); }

    public void Place()
    {
        TrackPath tp = TrackPath.Instance;
        if (tp == null || gate == null || match == null) return;
        float at = tp.Length - Mathf.Min(match.finishDistance, tp.Length * 0.5f);
        if (match.demoFinishAtMeters > 0f) at = Mathf.Min(at, match.demoFinishAtMeters);
        Vector3 p = tp.GetPoint(at);
        Vector3 q = tp.GetPoint(at + 2f);
        gate.position = p;
        Vector3 d = q - p;
        d.y = 0f;
        if (d.sqrMagnitude > 0.01f) gate.rotation = Quaternion.LookRotation(d.normalized);
    }
}