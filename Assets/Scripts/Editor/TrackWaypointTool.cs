using UnityEditor;
using UnityEngine;

// Đặt waypoint bằng chuột trong Scene view. Bật/tắt bằng menu Tools > ChainDrift.
// Giữ Shift và bấm chuột trái để thêm waypoint ở cuối danh sách, trên mặt phẳng ngang cao bằng object Track.
public static class TrackWaypointTool
{
    const string MenuPath = "Tools/ChainDrift/Chế độ đặt waypoint (Shift + click)";
    static bool active;
    static TrackMeshBuilder builder;
    static int cachedCount = -1;
    static double cachedTime;
    static float cachedLength;

    [MenuItem(MenuPath)]
    static void Toggle()
    {
        SceneView.duringSceneGui -= OnScene;
        if (active)
        {
            active = false;
            Debug.Log("[Waypoint] Đã tắt chế độ đặt waypoint.");
            return;
        }
        builder = Object.FindFirstObjectByType<TrackMeshBuilder>();
        if (builder == null || builder.waypointsParent == null)
        {
            Debug.LogWarning("[Waypoint] Không tìm thấy TrackMeshBuilder có gán Waypoints Parent trong scene.");
            return;
        }
        active = true;
        SceneView.duringSceneGui += OnScene;
        Debug.Log("[Waypoint] Đã bật. Giữ Shift và bấm chuột trái trong Scene view để thêm waypoint. Ctrl+Z để hoàn tác.");
        SceneView.RepaintAll();
    }

    [MenuItem("Tools/ChainDrift/In chiều dài track")]
    static void PrintLength()
    {
        var b = Object.FindFirstObjectByType<TrackMeshBuilder>();
        if (b == null || b.waypointsParent == null || b.waypointsParent.childCount < 2) { Debug.LogWarning("[Waypoint] Chưa có đủ waypoint."); return; }
        Debug.Log("[Waypoint] " + b.waypointsParent.childCount + " waypoint, chiều dài ước tính " + Length(b).ToString("0") + " m");
    }

    static float Length(TrackMeshBuilder b)
    {
        var pts = b.SamplePath();
        float sum = 0f;
        for (int i = 1; i < pts.Count; i++) sum += Vector3.Distance(pts[i - 1], pts[i]);
        return sum;
    }

    static void OnScene(SceneView sv)
    {
        if (builder == null || builder.waypointsParent == null) return;
        Event e = Event.current;
        int id = GUIUtility.GetControlID(FocusType.Passive);
        if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(id);

        Transform parent = builder.waypointsParent;
        int count = parent.childCount;
        if (count != cachedCount || EditorApplication.timeSinceStartup - cachedTime > 2.0)
        {
            cachedCount = count;
            cachedTime = EditorApplication.timeSinceStartup;
            cachedLength = count >= 2 ? Length(builder) : 0f;
        }

        Handles.BeginGUI();
        GUI.Label(new Rect(10f, 10f, 700f, 22f),
            "Đặt waypoint: Shift + chuột trái  |  Số waypoint: " + count + "  |  Chiều dài ước tính: " + cachedLength.ToString("0") + " m");
        Handles.EndGUI();

        if (e.type == EventType.MouseDown && e.button == 0 && e.shift && !e.alt)
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            Plane plane = new Plane(Vector3.up, new Vector3(0f, builder.transform.position.y, 0f));
            float dist;
            if (plane.Raycast(ray, out dist))
            {
                var go = new GameObject("WP_" + count.ToString("000"));
                Undo.RegisterCreatedObjectUndo(go, "Thêm waypoint");
                Undo.SetTransformParent(go.transform, parent, "Thêm waypoint");
                go.transform.position = ray.GetPoint(dist);
                cachedCount = -1;
                e.Use();
            }
        }
    }
}