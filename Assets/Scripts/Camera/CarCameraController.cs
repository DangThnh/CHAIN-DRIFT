using UnityEngine;

[System.Serializable]
public struct CarCamPreset
{
    public string viewName;
    public float distance;
    public float height;
}

public class CarCameraController : MonoBehaviour
{
    [Header("Target Link")]
    public Transform carTarget;
    private Rigidbody carRb;
    private NetworkCarController carNetworkCtrl; // Lấy script mạng để biết xe có Súng không

    [Header("Camera Views")]
    public CarCamPreset[] cameraViews;
    public float viewTransitionSpeed = 10f;
    private int currentViewIndex = 0;
    private float currentTargetDistance;
    private float currentTargetHeight;

    [Header("View Settings")]
    public float lookAtHeightOffset = 1.0f;
    public float maxSpeedKmh = 120f;
    public float extraDistanceAtMaxSpeed = 2.0f;
    public float minFOV = 60f;
    public float maxFOV = 80f;

    [Header("Drift Swing (Dùng khi KHÔNG CÓ SÚNG)")]
    public float maxSwingAngle = 30f;
    public float swingMultiplier = 1.5f;
    public float swingSmoothSpeed = 5f;

    [Header("Mouse Aiming (Dùng KHI CÓ SÚNG)")]
    public float mouseSensitivity = 3f;
    private float currentMousePan = 0f;
    private float currentMouseTilt = 15f; // Góc nhìn xuống mặc định

    public float aimCameraHeight = 1.8f;   // Độ cao camera khi ngắm bắn (Tùy chỉnh)
    public float aimCameraDistance = 4.0f; // Khoảng cách camera khi ngắm bắn (Tùy chỉnh)

    [Header("Damping")]
    public float verticalDamp = 10f;
    private Camera mainCam;
    private float smoothedY;
    private float currentSwingAngle = 0f;
    private float smoothedSpeed = 0f;

    [Header("Rung camera")]
    public float shakeDecay = 1.8f;
    public float shakeFrequency = 22f;
    public float maxShakeOffset = 0.45f;
    public float maxShakeRoll = 3.5f;

    [Header("Camera điện ảnh khi xe nổ")]
    public bool cinematicOnDeath = true;
    public float deathCamHeight = 24f;
    public float deathCamDistance = 22f;
    public float deathCamOrbitSpeed = 14f;
    public float deathCamBlend = 3.5f;
    public float returnBlendTime = 0.6f;

    private bool deathCamActive;
    private Vector3 deathPoint, cinPos;
    private float deathAngle, returnBlend;
    private Quaternion cinRot;

    [Header("Gờ tăng tốc: hiệu ứng camera")]
    public float boostShakeLevel = 0.5f;     // mức rung (0..1) giữ suốt thời gian tăng tốc
    public float boostFovAdd = 8f;           // mở rộng FOV (độ)
    public float boostBlendSpeed = 5f;

    [Header("Vũng dầu: camera lệch trục")]
    public float oilSwayYaw = 16f;           // độ lệch quanh xe (độ)
    public float oilSwayRoll = 4f;           // nghiêng camera (độ)
    public float oilSwaySpeed = 2.3f;        // rad/giây
    public float oilBlendSpeed = 3.5f;

    float boostBlend, oilBlend;

    [Header("Camera không xuyên tường")]
    public bool avoidWalls = true;
    public LayerMask cameraCollisionMask;     // để trống = tự lấy TrackWall + Drivable
    public float cameraRadius = 0.35f;
    public float minCameraDistance = 1.2f;
    public float clipRecoverSpeed = 2.5f;
    float camClip = 1f;

    void Start()
    {
        mainCam = GetComponentInChildren<Camera>();
        mainCam.transform.localPosition = Vector3.zero;
        mainCam.transform.localRotation = Quaternion.identity;

        if (cameraViews != null && cameraViews.Length > 0)
        {
            currentTargetDistance = cameraViews[0].distance;
            currentTargetHeight = cameraViews[0].height;
        }

        if (cameraCollisionMask.value == 0) cameraCollisionMask = LayerMask.GetMask("TrackWall", "Drivable");

        // Ẩn chuột lúc đầu
        //Cursor.lockState = CursorLockMode.Locked;
        //Cursor.visible = false;
    }

    public void SetTarget(Transform newTarget)
    {
        carTarget = newTarget;
        carRb = newTarget.GetComponentInParent<Rigidbody>();
        carNetworkCtrl = newTarget.GetComponentInParent<NetworkCarController>();
        smoothedY = carTarget.position.y;
    }

    [HideInInspector] public bool isSpectating;

    public void SetSpectateTarget(Transform t)
    {
        SetTarget(t);
        isSpectating = true;
    }

    public void StopSpectating()
    {
        isSpectating = false;
        carTarget = null;
        carRb = null;
        carNetworkCtrl = null;
    }

    Vector3 ClipToWalls(Vector3 pivot, Vector3 desired)
    {
        if (!avoidWalls || cameraCollisionMask.value == 0) return desired;
        Vector3 dir = desired - pivot;
        float dist = dir.magnitude;
        if (dist < 0.5f) return desired;
        dir /= dist;
        float frac = 1f;
        RaycastHit hit;
        if (Physics.SphereCast(pivot, cameraRadius, dir, out hit, dist, cameraCollisionMask, QueryTriggerInteraction.Ignore))
            frac = Mathf.Clamp01(Mathf.Max(minCameraDistance, hit.distance) / dist);
        camClip = frac < camClip ? frac : Mathf.MoveTowards(camClip, frac, clipRecoverSpeed * Time.deltaTime);
        return pivot + dir * (dist * camClip);
    }

    void Update()
    {
        if (carNetworkCtrl != null && !carNetworkCtrl.IsReady) ReleaseTarget();

        if (Input.GetKeyDown(KeyCode.C))
        {
            if (cameraViews != null && cameraViews.Length > 1)
                currentViewIndex = (currentViewIndex + 1) % cameraViews.Length;
        }

        if (carTarget == null)
        {
            if (Cursor.lockState != CursorLockMode.None)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            return;
        }
        else
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else if (Input.GetMouseButtonDown(0))
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        // =======================================================
        // ĐIỀU KHIỂN CHUỘT (CHẾ ĐỘ TỰ DO BẮN SÚNG)
        // =======================================================
        if (!isSpectating && carNetworkCtrl != null && carNetworkCtrl.IsArmed && !carNetworkCtrl.IsDead)
        {
            if (Cursor.lockState == CursorLockMode.Locked)
            {
                currentMousePan += Input.GetAxis("Mouse X") * mouseSensitivity;
                currentMouseTilt -= Input.GetAxis("Mouse Y") * mouseSensitivity;

                // FIX LỖI KHÔNG NHÌN ĐƯỢC LÊN TRỜI:
                // Cho phép góc tilt âm (-60 độ) để ngước nhìn lên không trung thoải mái!
                currentMouseTilt = Mathf.Clamp(currentMouseTilt, -45f, 70f);
            }
        }
        else
        {
            // Khi không có súng: Giữ góc nhìn hơi chúi 15 độ mặc định
            currentMouseTilt = Mathf.Lerp(currentMouseTilt, 15f, 5f * Time.deltaTime);
        }
    }

    void LateUpdate()
    {
        if (carNetworkCtrl != null && !carNetworkCtrl.IsReady) ReleaseTarget();

        if (!carTarget || !carRb) return;

        bool dead = cinematicOnDeath && !isSpectating && carNetworkCtrl != null && carNetworkCtrl.IsReady && carNetworkCtrl.IsDead;
        if (dead)
        {
            if (!deathCamActive)
            {
                deathCamActive = true;
                deathPoint = carTarget.position;
                deathAngle = transform.eulerAngles.y;
            }
            deathAngle += deathCamOrbitSpeed * Time.deltaTime;
            Quaternion orbit = Quaternion.Euler(0f, deathAngle, 0f);
            Vector3 targetPos = deathPoint + orbit * (Vector3.back * deathCamDistance) + Vector3.up * deathCamHeight;
            float kb = 1f - Mathf.Exp(-deathCamBlend * Time.deltaTime);
            transform.position = Vector3.Lerp(transform.position, targetPos, kb);
            Vector3 lookDir = (deathPoint + Vector3.up * 1.5f) - transform.position;
            if (lookDir.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(lookDir, Vector3.up), kb);
            if (mainCam != null) mainCam.fieldOfView = Mathf.Lerp(mainCam.fieldOfView, minFOV, kb);
            cinPos = transform.position;
            cinRot = transform.rotation;
            returnBlend = returnBlendTime;
            ApplyShake();
            return;
        }
        deathCamActive = false;

        if (cameraViews != null && cameraViews.Length > 0)
        {
            currentTargetDistance = Mathf.Lerp(currentTargetDistance, cameraViews[currentViewIndex].distance, viewTransitionSpeed * Time.deltaTime);
            currentTargetHeight = Mathf.Lerp(currentTargetHeight, cameraViews[currentViewIndex].height, viewTransitionSpeed * Time.deltaTime);
        }

        float actualSpeed = carRb.linearVelocity.magnitude * 3.6f;
        smoothedSpeed = Mathf.Lerp(smoothedSpeed, actualSpeed, 3f * Time.deltaTime);
        float speedRatio = Mathf.Clamp01(smoothedSpeed / maxSpeedKmh);

        bool boosting = carNetworkCtrl != null && carNetworkCtrl.IsReady && !carNetworkCtrl.IsDead && carNetworkCtrl.IsPadBoosting;
        bool oiled = carNetworkCtrl != null && carNetworkCtrl.IsReady && !carNetworkCtrl.IsDead && carNetworkCtrl.IsOiled;
        boostBlend = Mathf.MoveTowards(boostBlend, boosting ? 1f : 0f, boostBlendSpeed * Time.deltaTime);
        oilBlend = Mathf.MoveTowards(oilBlend, oiled ? 1f : 0f, oilBlendSpeed * Time.deltaTime);
        if (boosting) CameraShake.Trauma = Mathf.Max(CameraShake.Trauma, boostShakeLevel);

        smoothedY = Mathf.Lerp(smoothedY, carTarget.position.y, verticalDamp * Time.deltaTime);
        Vector3 basePos = new Vector3(carTarget.position.x, smoothedY, carTarget.position.z);

        float finalDistance = currentTargetDistance + (speedRatio * extraDistanceAtMaxSpeed);
        float finalHeight = currentTargetHeight;

        bool isAiming = !isSpectating && carNetworkCtrl != null && carNetworkCtrl.IsArmed && !carNetworkCtrl.IsDead;

        // =======================================================
        // TOÁN HỌC ĐỊNH VỊ CAMERA MỚI (TRIỆT TIÊU LỖI LỘN 180 ĐỘ)
        // =======================================================
        if (isAiming)
        {
            finalHeight += 1.2f;
            if (finalDistance < 4f) finalDistance = 4f;

            // Góc xoay tự do của Camera theo chuột
            Quaternion aimRotation = Quaternion.Euler(currentMouseTilt, currentMousePan, 0);

            // Vị trí Camera: Đặt sau lưng xe dựa trên góc nhìn chuột (Dấu trừ để lùi ra sau)
            transform.position = basePos - (aimRotation * Vector3.forward * finalDistance) + (Vector3.up * finalHeight);
            transform.position = ClipToWalls(basePos + Vector3.up * lookAtHeightOffset, transform.position);

            // Camera nhìn thẳng tắp theo hướng chuột
            transform.rotation = aimRotation;
        }
        else
        {
            // KHI LÁI BÌNH THƯỜNG: Bám theo đuôi xe
            float targetSwingAngle = 0f;
            if (smoothedSpeed > 10f)
            {
                Vector3 flatVelocity = new Vector3(carRb.linearVelocity.x, 0, carRb.linearVelocity.z).normalized;
                Vector3 flatForward = new Vector3(carTarget.forward.x, 0, carTarget.forward.z).normalized;
                float slipAngle = Vector3.SignedAngle(flatForward, flatVelocity, Vector3.up);
                if (Vector3.Dot(carTarget.forward, carRb.linearVelocity) < -0.1f) slipAngle = 0f;
                targetSwingAngle = Mathf.Clamp(slipAngle * swingMultiplier, -maxSwingAngle, maxSwingAngle);
            }
            currentSwingAngle = Mathf.Lerp(currentSwingAngle, targetSwingAngle, swingSmoothSpeed * Time.deltaTime);

            float oilYaw = oilBlend > 0.001f
             ? (Mathf.Sin(Time.time * oilSwaySpeed) * 0.7f + Mathf.Sin(Time.time * oilSwaySpeed * 2.3f + 1.7f) * 0.3f) * oilSwayYaw * oilBlend
             : 0f;
            Quaternion driveRotation = Quaternion.Euler(currentMouseTilt, currentSwingAngle + carTarget.eulerAngles.y + oilYaw, 0);
            transform.position = basePos - (driveRotation * Vector3.forward * finalDistance) + (Vector3.up * finalHeight);
            transform.position = ClipToWalls(basePos + Vector3.up * lookAtHeightOffset, transform.position);

            Vector3 targetLookAt = basePos + (Vector3.up * lookAtHeightOffset);
            transform.LookAt(targetLookAt);
            if (oilBlend > 0.001f)
                transform.rotation *= Quaternion.Euler(0f, 0f, Mathf.Sin(Time.time * oilSwaySpeed * 0.8f + 0.9f) * oilSwayRoll * oilBlend);

            // ĐỒNG BỘ GÓC CHUỘT: Luôn bám sát hướng đầu xe đang chạy
            // Khi ăn súng, góc chuột lập tức nhìn về phía trước mượt mà, KHÔNG BỊ QUAY NGƯỢC!
            currentMousePan = carTarget.eulerAngles.y;
        }

        if (returnBlend > 0f)
        {
            returnBlend -= Time.deltaTime;
            float f = Mathf.Clamp01(returnBlend / Mathf.Max(0.05f, returnBlendTime));
            f = f * f * (3f - 2f * f);
            transform.position = Vector3.Lerp(transform.position, cinPos, f);
            transform.rotation = Quaternion.Slerp(transform.rotation, cinRot, f);
        }

        if (mainCam != null)
        {
            mainCam.fieldOfView = Mathf.Lerp(minFOV, maxFOV, speedRatio) + boostFovAdd * boostBlend;
        }

        ApplyShake();
    }

    void ReleaseTarget()
    {
        carTarget = null;
        carRb = null;
        carNetworkCtrl = null;
    }

    void ApplyShake()
    {
        CameraShake.Trauma = Mathf.Max(0f, CameraShake.Trauma - shakeDecay * Time.deltaTime);
        if (CameraShake.Trauma <= 0.001f) return;
        float s = CameraShake.Trauma * CameraShake.Trauma;
        float t = Time.time * shakeFrequency;
        Vector3 off = new Vector3(Mathf.PerlinNoise(t, 0.3f) - 0.5f, Mathf.PerlinNoise(t, 7.7f) - 0.5f, 0f) * (2f * maxShakeOffset * s);
        float roll = (Mathf.PerlinNoise(t, 13.1f) - 0.5f) * 2f * maxShakeRoll * s;
        transform.position += transform.rotation * off;
        transform.rotation *= Quaternion.Euler(0f, 0f, roll);
    }
}