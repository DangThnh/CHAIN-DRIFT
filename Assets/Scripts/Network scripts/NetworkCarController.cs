using UnityEngine;
using Fusion;
using System.Collections.Generic;
using UnityEngine.UI;

public class NetworkCarController : NetworkBehaviour
{
    // ... [GIỮ NGUYÊN TOÀN BỘ PHẦN KHAI BÁO BIẾN Ở HEADER NHƯ CŨ] ...
    [Header("References")]
    public Transform[] rayPoints;
    public Transform[] wheelMeshes;

    // Lưu tọa độ mặc định của 4 bánh xe trong hốc bánh
    private Vector3[] defaultWheelLocalPositions;

    public LayerMask drivableLayer;

    [Header("Engine & Speed")]
    public float acceleration = 2500f;
    public float maxSpeedKmh = 120f;
    public float reverseForce = 1500f;
    public float autoBrakeForce = 500f;

    [Header("Suspension (Phuộc nhún)")]
    public float suspensionRestDist = 0.6f;
    public float springStrength = 35000f;
    public float springDamper = 4500f;
    public float rayOriginOffset = 0.5f;
    public float wheelRadius = 0.3f;

    [Header("Steering")]
    public float turnStrength = 1500f;
    public float maxWheelTurnAngle = 35f;
    public AnimationCurve turnCurve;

    [Header("Traction & Drift")]
    [Range(0f, 1f)] public float normalGrip = 0.95f;
    [Range(0f, 1f)] public float driftGrip = 0.2f;

    [Header("Chassis Visuals (Body Roll & Pitch)")]
    public Transform chassisMesh;
    public float maxRollAngle = 10f;
    public float maxPitchAngle = 5f;
    public float chassisSmoothSpeed = 8f;
    public float rollBuildUpSpeed = 2.5f;
    public float pitchDecaySpeed = 3f;
    public float sustainedPitchRatio = 0.2f;

    [Header("Skid Marks (Chuyên nghiệp)")]
    public float skidThreshold = 2.5f;
    private int[] lastSkidmarkIndices;

    // Thêm 2 biến nội bộ này để làm mượt
    [Header("Network Smoothing")]
    public float clientInterpolationSpeed = 15f;

    private Rigidbody rb;
    private float moveInput;
    private float steerInput;
    private bool isDrifting;
    private int groundedWheels;
    private float currentSpeedKmh;

    // Biến theo dõi xem thân xe có đang cạ xuống đất không
    private bool isBodyTouchingGround = false;
    private float bodyTouchResetTimer = 0f;

    private float currentWheelSpin = 0f;
    private float currentRoll = 0f;
    private float currentPitch = 0f;
    private float visualSteerInput = 0f;
    private float pitchInertiaMultiplier = 0f;
    private float lastMoveInput = 0f;
    private DriftSmoke driftSmoke;

    // --- Bước 0: trạng thái sống/chết & material nhấp nháy ---
    private Collider bodyCollider;
    private RigidbodyConstraints originalConstraints;
    private bool aliveStateApplied = true;
    private Material blinkMat;      // 1 instance duy nhất, tạo lười khi cần
    private Material blinkSource;

    // false khi xe chưa Spawned hoặc đã bị despawn: lúc đó KHÔNG được đọc biến [Networked]
    public bool IsReady => Object != null && Object.IsValid;

    //POWER UP BOC GIAP!!!
    [Header("Power-Ups: ENHANCE (Juggernaut)")]
    public GameObject armorMesh;        // Kéo cái Armor_Mesh vừa tạo vào đây
    public float armorDuration = 8f;    // Thời gian tác dụng (8 giây)
    public float armoredMassMultiplier = 5f; // Gấp 5 lần trọng lượng
    public Material armorMaterial;

    // Biến mạng lưu trạng thái xem xe có đang Cường Hóa không
    [Networked] public NetworkBool IsArmored { get; set; }

    private float armorTimer = 0f;
    private float originalMass;

    //Drift Part
    [Header("Drift (thống kê & boost C4)")]
    public float driftMinSpeedKmh = 25f;   // Dưới tốc độ này, giữ Space không tính là drift

    [Header("Drift Boost (C4)")]
    public float driftSecondsToFull = 20f;   // Số giây drift thật để đầy thanh. Test: đặt tạm 5
    public bool boostDebugLog = true;        // TẠM: tắt sau khi test

    [Networked] public float DriftCharge { get; set; }   // 0..1

    static readonly PowerUpBox.PowerUpType[] boostPool =
    {
    PowerUpBox.PowerUpType.Armor, PowerUpBox.PowerUpType.Gun,
    PowerUpBox.PowerUpType.Drill, PowerUpBox.PowerUpType.Missile
};

    public bool HasAnyPowerUp => IsArmored || IsArmed || IsDrilling || HasMissile;
    public string PowerUpName => IsArmored ? "Giáp" : IsArmed ? "Súng" : IsDrilling ? "Mũi khoan" : HasMissile ? "Tên lửa" : "";

    // Drift thật: giữ Space, đánh lái, chạm đất, đủ tốc độ, còn sống
    public float driftMinSteer = 0.1f;   // Phải đánh lái ít nhất chừng này (0..1) mới tính là drift

    public bool IsRealDrifting =>
        isDrifting && Mathf.Abs(steerInput) >= driftMinSteer
        && groundedWheels > 0 && currentSpeedKmh >= driftMinSpeedKmh && !IsDead;

    [Header("Hiệu ứng chiến đấu")]
    public float gunRecoilDistance = 0.28f;
    public float gunRecoilRecover = 18f;
    public float shooterShake = 0.07f;
    public float deathExplosionScale = 1.6f;

    [Networked] public NetworkBool DrillContact { get; set; }

    private float gunKick, drillSparkTimer, lastHp;
    private Vector3 gunLastDir = Vector3.forward, gunBaseLocalPos;
    private bool gunBaseSaved, hpTrackInit, deathFxPlayed;

    [Header("Va chạm")]
    public float impactVfxMinSpeed = 8f;      // m/s tương đối tối thiểu để hiện hiệu ứng (khoảng 29 km/h)
    public float impactVfxMaxSpeed = 25f;     // tốc độ ứng với hiệu ứng lớn nhất
    public float impactVfxCooldown = 0.2f;    // giây giữa hai hiệu ứng của cùng một xe
    public float crashDamage = 10f;           // xe KHÔNG có Giáp/Khoan đâm xuyên vật thể phá được
    public float crashMinSpeedKmh = 15f;      // dưới tốc độ này không mất máu
    public float crashDamageCooldown = 0.6f;  // chống bị trừ máu nhiều lần khi đâm xuyên nhiều mảnh liền nhau
    public float crashFlashSeconds = 0.5f;
    public float crashSlowSeconds = 1.0f;
    [Range(0.2f, 1f)] public float crashSlowSpeedFactor = 0.65f;  // trần tốc độ khi bị giảm tốc (so với tốc độ tối đa)
    public float crashSlowResponse = 8f;      // tốc độ kéo xe về mức trần (1/giây)

    [Networked] private TickTimer HitFlashTimer { get; set; }
    [Networked] private TickTimer ImpactSlowTimer { get; set; }

    private float nextImpactFxTime, nextCrashTime, lastLocalFxTime;

    [Header("Bẫy (môi trường)")]
    public float oilGrip = 0.06f;
    public float padSpeedCapMul = 1.6f;      // gờ tăng tốc không đẩy xe vượt tốc độ tối đa nhân hệ số này
    public float overspeedBleed = 12f;       // m/s² giảm tốc khi xe vượt tốc độ tối đa mà không có gờ

    [Networked] private TickTimer PadBoostTimer { get; set; }
    [Networked] private float PadBoostPower { get; set; }
    [Networked] private TickTimer OilTimer { get; set; }

    [Header("Dầu trượt: lệch hướng ngẫu nhiên")]
    public float oilDriftSteer = 0.45f;
    public Vector2 oilFlipInterval = new Vector2(0.35f, 0.9f);
    [Networked] public int OilDir { get; set; }
    private float nextOilFlip;

    private float nextPadTime, padFxTimer;
    public float oilMaxSteerAngle = 20f;    // góc đánh lái tối đa khi trượt dầu (độ). Bình thường là maxWheelTurnAngle

    [Header("Rơi khỏi đường và hồi sinh")]
    public bool fallRespawn = true;
    public float fallDepth = 10f;
    public float fallOffTrackDepth = 4f;
    public float fallOffTrackDistance = 12f;    // đặt lớn hơn nửa bề rộng đường + tường
    public float fallPenaltyHealth = 20f;
    public float respawnBackDistance = 100f;
    public float respawnLateral = 4f;
    public float respawnLift = 2.5f;
    private int fallHint;

    //POWER UP SUNG!!!
    [Header("Power-Ups: GUNS")]
    public GameObject crosshairUI; // Kéo cục Image Crosshair ngoài Canvas vào đây
    public GameObject gunTurretObj;     // Kéo model 3D khẩu súng vào đây
    public Transform gunFirePoint;      // Điểm đầu nòng súng để bắn tia Hitscan ra
    public float gunDuration = 10f;     // Súng tồn tại 10s
    public float fireRate = 0.2f;       // Tốc độ xả đạn (0.2s/viên)
    public float gunDamage = 15f;       // Sát thương mỗi viên
    public LineRenderer bulletTracer;   // Kéo 1 LineRenderer vào đây để làm tia đạn
    public float tracerDisplayTime = 0.05f; // Đạn chỉ chớp 0.05s rồi tắt
    private float tracerTimer = 0f;

    [Tooltip("Góc bù trừ nếu model 3D bị ngược hướng (VD: set Y = 180)")]
    public Vector3 gunModelRotationOffset = new Vector3(0, 180f, 0);

    //POWER UP KHOAN!!!
    [Header("Power-Ups: DRILL")]
    public GameObject drillMesh;                       // Mesh mũi khoan (KHÔNG có Collider), để tắt sẵn
    public float drillDuration = 10f;
    public float drillDps = 35f;                       // Sát thương mỗi giây khi chạm
    public float drillTickInterval = 0.2f;             // Chu kỳ quét va chạm (server)
    public float drillRadius = 1.0f;                   // Bán kính vùng chạm ở đầu xe
    public Vector3 drillTipLocalOffset = new Vector3(0f, 0.5f, 2.2f); // Theo toạ độ local của root xe
    public float drillSpinSpeed = 720f;                // Độ/giây, chỉ là hiệu ứng

    [Networked] public NetworkBool IsDrilling { get; set; }
    [Networked] private TickTimer DrillTimer { get; set; }

    private float drillTickAccum = 0f;
    private readonly Collider[] drillHits = new Collider[16];
    private readonly HashSet<Component> drillAlreadyHit = new HashSet<Component>();

    //POWER UP TÊN LỬA!!!
    [Header("Power-Ups: MISSILE")]
    public NetworkPrefabRef missilePrefab;
    public GameObject missileLauncherMesh;   // tùy chọn, KHÔNG có Collider, tắt sẵn
    public GameObject missileReticle;        // đĩa phẳng, KHÔNG có Collider, tắt sẵn
    public float missileMinDistance = 25f;    // khoảng cách khi lực nhẹ nhất
    public float missileMaxDistance = 90f;    // khoảng cách khi lực mạnh nhất
    public float missileGaugePeriod = 1.6f;   // giây cho một vòng lên rồi xuống
    public GameObject missileGaugeUI;         // gốc của thanh lực, tắt sẵn
    public Image missileGaugeFill;            // Image kiểu Filled (dọc) để hiện mức lực

    public static byte LocalMissilePower;     // giá trị lực của người chơi trên máy này
    private float missilePowerInput;          // lực nhận từ input (server dùng)
    private bool missileGaugeWasActive;
    private float missileGaugeStartTime;

    public Vector3 missileLaunchLocalOffset = new Vector3(0f, 1.8f, 0f);

    [Networked] public NetworkBool HasMissile { get; set; }
    private bool fireInput, lastFireInput;
    private int trackHint;

   

    // BIẾN MẠNG: Lưu vị trí mà đầu nòng súng đang nhắm tới để mọi máy cùng thấy
    [Networked] public Vector3 NetGunLookTarget { get; set; }
    [Networked] public NetworkBool IsArmed { get; set; }
    private float gunTimer = 0f;
    private float nextFireTime = 0f;

    [System.NonSerialized] public NetworkTowController tow;

    // Biến để ngắm chuột
    private Camera mainCam;

    //biến tĩnh lưu danh sách tất cả xe trên scene để người trong chế độ inspector xem
    public static readonly List<NetworkCarController> All = new List<NetworkCarController>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { All.Clear(); }


    [Header("Anti-Rollover")]
    public float flipDelay = 2.0f;     // Lật ngửa 2 giây sẽ tự cứu
    public float flipForce = 15f;      // Lực búng xe lên không trung để lật lại
    private float rolloverTimer = 0f;

    [Header("Wall Repel (chống kẹt tường)")]
    public LayerMask wallLayer;            // Chọn layer TrackWall
    public float wallProbeLength = 2.2f;   // Tính từ giữa xe. Nên lớn hơn nửa bề ngang xe khoảng 0.7-1m
    public float wallRepelAccel = 25f;     // Gia tốc đẩy tối đa (m/s²), chỉnh theo cảm giác
    public float wallProbeHeight = 0.4f;   // Độ cao tia so với gốc xe

    public enum PlayerTeam { Defender, Hunter }

    [Header("PvP Settings")]
    [Networked] public PlayerTeam MyTeam { get; set; } // Lưu phe của xe
    [Networked] public NetworkBool IsTowingCargo { get; set; } // Đang kéo xe hàng?

    public MeshRenderer carBodyRenderer;
    public Material defenderMaterial; // Màu Xanh
    public Material hunterMaterial;   // Màu Đỏ 

    public Material normalMaterial;   // Màu gốc (không cường hóa)

    [Header("Health & Combat")]
    public float maxHealth = 100f;
    [Networked] public float CurrentHealth { get; set; }
    [Networked] public NetworkBool IsDead { get; set; }

    public float respawnDelay = 2.0f;
    private float respawnTimer = 0f;

    // Biến lưu trữ Material gốc để làm hiệu ứng nhấp nháy đỏ
    private Material currentBlinkColor;

    [Header("Guardian (thống kê)")]
    public float guardianCargoRadius = 3f;      // Đạn, khoan: độ lệch ngang tối đa so với đường đòn đánh
    public float guardianArmorRadius = 6f;      // Giáp: xe không chạy thẳng tắp nên cho rộng hơn
    public float guardianArmorLookahead = 25f;  // Giáp: Cargo phải nằm trong khoảng này phía sau xe bị húc
    public float guardianArmorScale = 1f;       // Giáp: nhân điểm, hạ xuống nếu giáp áp đảo cột này
    public float guardianDrillReach = 6f;       // Khoan: Cargo phải nằm trong khoảng này phía trước mũi khoan
    public bool guardianDebugLog = true;        // TẠM: tắt sau khi test

    public override void Spawned()
    {
        rb = GetComponent<Rigidbody>();
        originalMass = rb.mass; // LƯU LẠI KHỐI LƯỢNG GỐC

        bodyCollider = GetComponent<Collider>();
        originalConstraints = rb.constraints;

        rb.centerOfMass = new Vector3(0, -0.5f, 0);

        if (HasInputAuthority)
        {
            CarCameraController cam = FindObjectOfType<CarCameraController>();
            if (cam != null) cam.carTarget = transform;
        }

        // ==========================================================
        // ĐÃ XÓA ĐOẠN CODE BẮT CLIENT TẮT KINEMATIC Ở ĐÂY!
        // Bây giờ cả Host và Client đều là vật lý thật (isKinematic = false)
        // ==========================================================
        rb.isKinematic = false;

        if (rayPoints != null && rayPoints.Length >= 4)
        {
            lastSkidmarkIndices = new int[2] { -1, -1 };
        }

        // LƯU LẠI VỊ TRÍ GỐC CỦA 4 BÁNH XE TRONG CỤC VISUALS
        if (wheelMeshes != null && wheelMeshes.Length > 0)
        {
            defaultWheelLocalPositions = new Vector3[wheelMeshes.Length];
            for (int i = 0; i < wheelMeshes.Length; i++)
            {
                if (wheelMeshes[i] != null)
                {
                    defaultWheelLocalPositions[i] = wheelMeshes[i].localPosition;
                }
            }
        }

        if (Object.HasStateAuthority)
        {
            CurrentHealth = maxHealth;
            IsDead = false;
        }

        mainCam = Camera.main; // Lấy camera chính để phóng tia ngắm bắn

        if (!All.Contains(this)) All.Add(this);

        tow = GetComponent<NetworkTowController>();
        driftSmoke = GetComponent<DriftSmoke>();

        if (gunTurretObj != null) { gunBaseLocalPos = gunTurretObj.transform.localPosition; gunBaseSaved = true; }
    }

    void StatEnemyDamage(NetworkCarController victim, float dmg)
    {
        if (Object.HasStateAuthority) MatchStats.AddEnemyDamage(Object.InputAuthority, MyTeam, victim, dmg);
    }


    // Server: ghi điểm Guardian cho 'blocker' (Defender) nếu Cargo nằm sau nó trên hướng đòn đánh.
    // startDist/maxDist đo từ 'origin' dọc theo 'dir'. Cargo phải nằm trong khoảng đó.
    void CreditGuardianIfShielding(NetworkCarController blocker, Vector3 origin, Vector3 dir,
                                   float startDist, float maxDist, float radius, float amount, string tag)
    {
        if (!Object.HasStateAuthority) return;
        if (MyTeam != PlayerTeam.Hunter || blocker == null || blocker.MyTeam != PlayerTeam.Defender) return;
        if (amount <= 0f || dir.sqrMagnitude < 1e-6f) return;

        MatchManager mm = MatchManager.Instance;
        if (mm == null || mm.CargoObject == null || !mm.CargoObject.IsValid) return;

        dir.Normalize();
        Vector3 toCargo = mm.CargoObject.transform.position - origin;
        float along = Vector3.Dot(toCargo, dir);
        if (along <= startDist || along > maxDist) return;
        float side = (toCargo - dir * along).magnitude;
        if (side > radius) return;

        MatchStats.AddGuardian(blocker.Object.InputAuthority, amount);
        if (guardianDebugLog)
            Debug.Log($"[GUARDIAN-{tag}] Player {blocker.Object.InputAuthority.RawEncoded} chặn ~{amount:0} máu xe hàng");
    }

    void StatCargoDamage(float dmg)
    {
        if (Object.HasStateAuthority) MatchStats.AddCargoDamage(Object.InputAuthority, dmg);
    }
    public override void FixedUpdateNetwork()
    {
        ApplyAliveState(!IsDead);

        // === NẾU XE CHẾT: TẮT NÚT BẤM, ĐẾM NGƯỢC HỒI SINH ===
        if (IsDead)
        {
            if (Object.HasStateAuthority)
            {
                respawnTimer -= Runner.DeltaTime;
                if (respawnTimer <= 0) Respawn();
            }
            return; // NGẮT HÀM TẠI ĐÂY! Không chạy raycast, không lái xe!
        }

        bodyTouchResetTimer -= Runner.DeltaTime;
        if (Object.HasStateAuthority) ServerFallCheck();
        if (bodyTouchResetTimer <= 0) isBodyTouchingGround = false;

        // 1. ĐỌC DỮ LIỆU INPUT
        // Trên Host: GetInput lấy dữ liệu của Client gửi lên.
        // Trên Client: GetInput lấy dữ liệu phím cục bộ để chạy Client-Side Prediction!
        if (GetInput(out NetworkInputData data))
        {
            moveInput = data.moveInput;
            steerInput = data.steerInput;
            isDrifting = data.isDrifting;
            fireInput = data.isFirePressed;
            missilePowerInput = data.missilePower / 255f;
        }
        else
        {
            moveInput = 0; steerInput = 0; isDrifting = false; fireInput = false;
            missilePowerInput = 0f;
        }

        // ==========================================
        // QUẢN LÝ THỜI GIAN POWER-UP (CHỈ HOST LÀM)
        // ==========================================
        if (Object.HasStateAuthority)
        {
            if (IsArmored)
            {
                armorTimer -= Runner.DeltaTime;
                if (armorTimer <= 0) { IsArmored = false; rb.mass = originalMass; }
            }

            if (IsArmed)
            {
                gunTimer -= Runner.DeltaTime;
                if (gunTimer <= 0) { IsArmed = false; }
            }

            if (IsDrilling)
            {
                if (DrillTimer.Expired(Runner)) { IsDrilling = false; DrillTimer = default; }
                else ServerDrillTick();
            }

            if (HasMissile && fireInput && !lastFireInput) ServerFireMissile();
            lastFireInput = fireInput;
        }

        // ==========================================
        // CƠ CHẾ BẮN SÚNG HITSCAN (Chỉ người đang lái xe này mới được bắn)
        // ==========================================
        UpdateAimingTarget();


        // 2. TÍNH TOÁN VẬT LÝ (Chạy đồng thời trên cả Host và Client để đồng bộ dự đoán)
        currentSpeedKmh = rb.linearVelocity.magnitude * 3.6f;
        groundedWheels = 0;

        for (int i = 0; i < rayPoints.Length; i++)
        {
            // Bắn tia từ điểm gắn phuộc nhún
            Vector3 rayStartPoint = rayPoints[i].position + (transform.up * rayOriginOffset);
            float maxRayLength = suspensionRestDist + rayOriginOffset + 0.2f;

            RaycastHit hit;
            // Dùng LayerMask chuẩn mà cậu đã set
            if (Physics.Raycast(rayStartPoint, -transform.up, out hit, maxRayLength, drivableLayer))
            {
                groundedWheels++;
                float actualDist = hit.distance - rayOriginOffset;
                float offset = suspensionRestDist - actualDist;

                // Lấy vận tốc tại điểm tiếp xúc bánh xe
                float velAtPoint = Vector3.Dot(transform.up, rb.GetPointVelocity(rayPoints[i].position));
                float force = (offset * springStrength) - (velAtPoint * springDamper);

                // Áp dụng lực lò xo đẩy thân xe
                rb.AddForceAtPosition(transform.up * force, rayPoints[i].position);
            }
        }

        if (Object.HasStateAuthority)
        {
            bool realDrift = IsRealDrifting;
            if (realDrift) MatchStats.AddDrift(Object.InputAuthority, Runner.DeltaTime);
            ServerBoostTick(realDrift);
        }

        // Giảm tốc tạm thời sau khi đâm xuyên vật thể phá được. Chạy trên mọi máy theo biến mạng nên prediction khớp nhau.
        if ((ImpactSlowTimer.RemainingTime(Runner) ?? 0f) > 0f)
        {
            float cap = (maxSpeedKmh / 3.6f) * crashSlowSpeedFactor;
            Vector3 v = rb.linearVelocity;
            float sp = v.magnitude;
            if (sp > cap)
                rb.linearVelocity = v * Mathf.Lerp(1f, cap / sp, Mathf.Clamp01(crashSlowResponse * Runner.DeltaTime));
        }

        // Chỉ tác động lực lái khi xe đã tiếp đất
        if (groundedWheels > 0)
        {
            HandleMovement();
            HandleSteering();
            HandleTraction();
            HandleWallRepel();
            HandleBoostPad();
        }

        // ========================================================
        // HỆ THỐNG CHỐNG LẬT (CHUẨN VẬT LÝ CỦA CẬU)
        // ========================================================
        float rollAngle = transform.eulerAngles.z;
        float pitchAngle = transform.eulerAngles.x;

        if (rollAngle > 180) rollAngle -= 360;
        if (pitchAngle > 180) pitchAngle -= 360;

        bool isUpsideDown = Mathf.Abs(rollAngle) > 70f || Mathf.Abs(pitchAngle) > 70f;

        // ĐIỀU KIỆN KÍCH HOẠT VÀNG:
        // 1. Xe bị nghiêng ngửa
        // 2. Không có bánh nào chạm đất (để tránh chống lật khi đang leo vách núi nghiêng)
        // 3. THÂN XE ĐANG NẰM CẠ XUỐNG MẶT ĐẤT (isBodyTouchingGround = true)

        if (isUpsideDown && groundedWheels == 0 && isBodyTouchingGround)
        {
            rolloverTimer += Runner.DeltaTime;

            if (rolloverTimer >= flipDelay)
            {
                // BÚNG XE LÊN TRỜI VÀ LẬT LẠI!
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;

                transform.position += Vector3.up * 2.5f; // Búng cao lên chút để không vướng đất
                transform.rotation = Quaternion.Euler(0, transform.eulerAngles.y, 0);

                rolloverTimer = 0f;
                Debug.Log(">> LẬT XE THÀNH CÔNG NHỜ CHẠM ĐẤT! <<");
            }
        }
        else
        {
            // Nếu xe đang bay trên không, hoặc đã đứng thẳng, reset bộ đếm!
            rolloverTimer = 0f;
        }
    }

    //Hệ thống đẩy tường chống kẹt
    void HandleWallRepel()
    {
        if (wallLayer.value == 0) return;
        Vector3 origin = transform.position + transform.up * wallProbeHeight;
        ApplyWallProbe(origin, transform.right);
        ApplyWallProbe(origin, -transform.right);
    }

    void ApplyWallProbe(Vector3 origin, Vector3 dir)
    {
        if (Physics.Raycast(origin, dir, out RaycastHit hit, wallProbeLength, wallLayer, QueryTriggerInteraction.Ignore))
        {
            Vector3 push = hit.normal;
            push.y = 0f;
            if (push.sqrMagnitude < 1e-6f) return;
            push.Normalize();
            float t = 1f - hit.distance / wallProbeLength;   // càng gần tường càng mạnh
            rb.AddForce(push * (wallRepelAccel * t), ForceMode.Acceleration);
        }
    }

    // Server: xe vừa đâm xuyên một vật thể phá được (DestructibleObject gọi)
    public void ServerOnBreakThrough(Vector3 point, float damageMul = 1f, float slowMul = 1f)
    {
        if (!Object.HasStateAuthority || !IsReady || IsDead || rb == null) return;

        float speed = rb.linearVelocity.magnitude;
        bool shielded = IsArmored || IsDrilling;

        if (!shielded && speed * 3.6f >= crashMinSpeedKmh && Time.time >= nextCrashTime)
        {
            nextCrashTime = Time.time + crashDamageCooldown;
            HitFlashTimer = TickTimer.CreateFromSeconds(Runner, crashFlashSeconds);
            ImpactSlowTimer = TickTimer.CreateFromSeconds(Runner, crashSlowSeconds * slowMul);
            RPC_TakeDamage(crashDamage * damageMul);
        }

        if (speed >= impactVfxMinSpeed && Time.time >= nextImpactFxTime)
        {
            nextImpactFxTime = Time.time + impactVfxCooldown;
            Vector3 n = speed > 0.1f ? -rb.linearVelocity.normalized : Vector3.up;
            RPC_CollisionFx(point, n, Mathf.InverseLerp(impactVfxMinSpeed, impactVfxMaxSpeed, speed));
        }
    }

    // Server: hồi máu ngay. Trả về false nếu máu đã đầy hoặc xe không hợp lệ (hộp không bị tiêu thụ).
    public bool ServerHeal(float amount)
    {
        if (!Object.HasStateAuthority || IsDead) return false;
        if (CurrentHealth >= maxHealth - 0.01f) return false;
        CurrentHealth = Mathf.Min(maxHealth, CurrentHealth + amount);
        return true;
    }

    // Phát hiện va chạm để vẽ hiệu ứng. Server xử lý mọi xe; chủ xe trên Client tự vẽ ngay để không bị trễ.
    void CheckImpactVfx(Collision c)
    {
        if (!IsReady || IsDead) return;
        bool server = Object.HasStateAuthority;
        if (!server && !HasInputAuthority) return;                 // máy khác nhận qua RPC
        if (Time.time < nextImpactFxTime) return;
        if (((1 << c.gameObject.layer) & drivableLayer) != 0) return;   // chạm mặt đường: bỏ qua

        float speed = c.relativeVelocity.magnitude;
        if (speed < impactVfxMinSpeed) return;

        NetworkCarController other = c.gameObject.GetComponentInParent<NetworkCarController>();
        if (other != null && other.IsReady
     && other.Object.InputAuthority.RawEncoded < Object.InputAuthority.RawEncoded) return;   // xe đâm xe: chỉ một bên phát hiệu ứng

        nextImpactFxTime = Time.time + impactVfxCooldown;
        ContactPoint cp = c.GetContact(0);
        float k = Mathf.InverseLerp(impactVfxMinSpeed, impactVfxMaxSpeed, speed);
        if (IsArmored || IsDrilling) k = Mathf.Max(k, 0.85f);

        if (server)
        {
            RPC_CollisionFx(cp.point, cp.normal, k);
        }
        else
        {
            lastLocalFxTime = Time.time;
            var hub = DriftVFXHub.Instance;
            if (hub != null) hub.SpawnCollision(cp.point, cp.normal, k);
            CombatVFX.Sparks(cp.point, cp.normal, Mathf.RoundToInt(Mathf.Lerp(4f, 14f, k)));
            CameraShake.Impulse(cp.point, Mathf.Lerp(0.12f, 0.55f, k), 45f);
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_CollisionFx(Vector3 point, Vector3 normal, float intensity)
    {
        if (HasInputAuthority && !Object.HasStateAuthority && Time.time - lastLocalFxTime < 0.5f) return;
        var hub = DriftVFXHub.Instance;
        if (hub != null) hub.SpawnCollision(point, normal, intensity);
        CombatVFX.Sparks(point, normal, Mathf.RoundToInt(Mathf.Lerp(4f, 14f, intensity)));
        CameraShake.Impulse(point, Mathf.Lerp(0.12f, 0.55f, intensity), 45f);
    }

    //Hàm vẽ
    public override void Render()
    {
        ApplyAliveState(!IsDead);

        // --- Hiệu ứng chiến đấu (cục bộ) ---
        if (HasInputAuthority && hpTrackInit && CurrentHealth < lastHp - 0.01f)
            CameraShake.Add(Mathf.Clamp01(0.08f + (lastHp - CurrentHealth) / Mathf.Max(1f, maxHealth) * 2f));
        lastHp = CurrentHealth;
        hpTrackInit = true;

        if (IsDead)
        {
            if (!deathFxPlayed)
            {
                deathFxPlayed = true;
                CombatVFX.Explosion(transform.position + Vector3.up * 0.8f, deathExplosionScale);
            }
        }
        else deathFxPlayed = false;

        if (IsDrilling && DrillContact && !IsDead)
        {
            drillSparkTimer -= Time.deltaTime;
            if (drillSparkTimer <= 0f)
            {
                drillSparkTimer = 0.05f;
                CombatVFX.Sparks(transform.TransformPoint(drillTipLocalOffset), transform.forward, 4);
                if (HasInputAuthority) CameraShake.Add(0.05f);
            }
        }

        if (!IsDead && (PadBoostTimer.RemainingTime(Runner) ?? 0f) > 0f)
        {
            padFxTimer -= Time.deltaTime;
            if (padFxTimer <= 0f)
            {
                padFxTimer = 0.04f;
                CombatVFX.Sparks(transform.TransformPoint(0f, 0.4f, -2f), -transform.forward, 3);
                //if (HasInputAuthority) CameraShake.Add(0.025f);
            }
        }

        // NetworkRigidbody tự động lo việc làm mượt vị trí xe thông qua cục Interpolation Target.

        // 1. NẾU CHẾT: GIẤU HOÀN TOÀN CỤC VISUALS
        if (chassisMesh != null)
        {
            // Lấy cục Gốc của Visuals (Chứa cả vỏ lẫn bánh xe)
            GameObject visualsRoot = chassisMesh.parent.gameObject;
            visualsRoot.SetActive(!IsDead);
        }

        // tên lửa
        if (missileLauncherMesh != null && missileLauncherMesh.activeSelf != HasMissile)
            missileLauncherMesh.SetActive(HasMissile);

        //thanh lực tên lửa để căn lực bắn
        bool localHolding = HasMissile && HasInputAuthority && !IsDead;
        float gaugePower = 0f;

        if (localHolding)
        {
            if (!missileGaugeWasActive)
            {
                missileGaugeWasActive = true;
                missileGaugeStartTime = Time.time;
            }
            float period = Mathf.Max(0.2f, missileGaugePeriod);
            gaugePower = Mathf.PingPong((Time.time - missileGaugeStartTime) * 2f / period, 1f);
            LocalMissilePower = (byte)Mathf.RoundToInt(gaugePower * 255f);
        }
        else
        {
            missileGaugeWasActive = false;
            if (HasInputAuthority) LocalMissilePower = 0;
        }

        if (missileGaugeUI != null && missileGaugeUI.activeSelf != localHolding)
            missileGaugeUI.SetActive(localHolding);
        if (localHolding && missileGaugeFill != null)
            missileGaugeFill.fillAmount = gaugePower;

        //hồng tâm
        if (missileReticle != null)
        {
            if (missileReticle.activeSelf != localHolding) missileReticle.SetActive(localHolding);
            if (localHolding && TryGetMissileTarget(gaugePower, out Vector3 tgt))
            {
                missileReticle.transform.position = tgt + Vector3.up * 0.1f;
                missileReticle.transform.rotation = Quaternion.identity;
            }
        }

        // Nếu xe chết thì bỏ qua vẽ bánh xe và vệt lốp
        if (IsDead)
        {
            if (crosshairUI != null) crosshairUI.SetActive(false);
            return;
        }

        if (armorMesh != null)
        {
            if (armorMesh.activeSelf != IsArmored)
            {
                armorMesh.SetActive(IsArmored);
            }
        }

        if (drillMesh != null)
        {
            if (drillMesh.activeSelf != IsDrilling) drillMesh.SetActive(IsDrilling);
            if (IsDrilling) drillMesh.transform.Rotate(0f, drillSpinSpeed * Time.deltaTime, 0f, Space.Self);
        }

        if (gunTurretObj != null)
        {
            bool showGun = IsArmed && !IsDead;
            if (gunTurretObj.activeSelf != showGun) gunTurretObj.SetActive(showGun);

            // TẤT CẢ CÁC MÁY ĐỀU PHẢI XOAY SÚNG THEO BIẾN MẠNG NetGunLookTarget
            if (showGun && NetGunLookTarget != Vector3.zero)
            {
                Vector3 lookDir = NetGunLookTarget - gunTurretObj.transform.position;
                if (lookDir != Vector3.zero)
                {
                    // Luôn luôn nhân thêm góc gunModelRotationOffset trong mỗi frame
                    Quaternion targetRot = Quaternion.LookRotation(lookDir) * Quaternion.Euler(gunModelRotationOffset);
                    gunTurretObj.transform.rotation = Quaternion.Slerp(gunTurretObj.transform.rotation, targetRot, 20f * Time.deltaTime);
                }
            }

            if (gunBaseSaved && showGun)
            {
                gunKick = Mathf.MoveTowards(gunKick, 0f, gunRecoilRecover * Time.deltaTime);
                Transform gp = gunTurretObj.transform.parent;
                Vector3 basePos = gp != null ? gp.TransformPoint(gunBaseLocalPos) : gunBaseLocalPos;
                gunTurretObj.transform.position = basePos - gunLastDir * (gunKick * gunRecoilDistance);
            }

            if (crosshairUI != null) crosshairUI.SetActive(showGun && HasInputAuthority);
        }

        // TẮT TIA ĐẠN SAU VÀI MILI GIÂY
        if (bulletTracer != null && bulletTracer.enabled)
        {
            tracerTimer -= Time.deltaTime;
            if (tracerTimer <= 0) bulletTracer.enabled = false;
        }


        // 2. LOGIC MÀU SƠN VÀ NHẤP NHÁY ĐỎ KHI SẮP CHẾT (< 30% MÁU)
        if (carBodyRenderer != null)
        {
            Material targetMat = normalMaterial;
            if (IsArmored) targetMat = armorMaterial;
            else if (MyTeam == PlayerTeam.Defender) targetMat = defenderMaterial;
            else if (MyTeam == PlayerTeam.Hunter) targetMat = hunterMaterial;

            bool lowHealth = CurrentHealth > 0 && CurrentHealth <= (maxHealth * 0.3f);
            bool flashing = (HitFlashTimer.RemainingTime(Runner) ?? 0f) > 0f;

            if ((lowHealth || flashing) && targetMat != null)
            {
                if (blinkMat == null) blinkMat = new Material(targetMat);
                if (blinkSource != targetMat)
                {
                    blinkMat.CopyPropertiesFromMaterial(targetMat);
                    blinkSource = targetMat;
                }
                float blink = flashing ? Mathf.Max(0.5f, Mathf.PingPong(Time.time * 14f, 1f))
                                       : Mathf.PingPong(Time.time * 5f, 1f);
                blinkMat.color = Color.Lerp(targetMat.color, Color.red, blink);
                if (carBodyRenderer.sharedMaterial != blinkMat) carBodyRenderer.sharedMaterial = blinkMat;
            }
            else if (targetMat != null && carBodyRenderer.sharedMaterial != targetMat)
            {
                carBodyRenderer.sharedMaterial = targetMat;
            }
        }

        // Ở đây chúng ta CHỈ lo phần hiệu ứng hình ảnh:
        UpdateWheelVisuals();
        UpdateChassisVisuals();
        HandleSkidMarks();

        // BẢO HIỂM CAMERA: Đảm bảo Camera luôn tìm thấy xe chính chủ
        CheckAndAssignCamera();
    }

    // ... [GIỮ NGUYÊN TẤT CẢ CÁC HÀM CÒN LẠI: HandleMovement, HandleSteering, HandleTraction, UpdateWheelVisuals, UpdateChassisVisuals, HandleSkidMarks] ...

    void HandleMovement()
    {
        Vector3 forwardDir = transform.forward;
        float forwardSpeed = Vector3.Dot(forwardDir, rb.linearVelocity);

        if (moveInput > 0 && currentSpeedKmh < maxSpeedKmh)
            rb.AddForce(forwardDir * acceleration, ForceMode.Acceleration);
        else if (moveInput < 0)
        {
            if (forwardSpeed > 1f) rb.AddForce(-forwardDir * acceleration * 1.5f, ForceMode.Acceleration);
            else rb.AddForce(-forwardDir * reverseForce, ForceMode.Acceleration);
        }
        else if (moveInput == 0)
            rb.AddForce(-rb.linearVelocity.normalized * autoBrakeForce, ForceMode.Acceleration);
    }

    void HandleSteering()
    {
        float forwardSpeed = Vector3.Dot(transform.forward, rb.linearVelocity);
        if (Mathf.Abs(forwardSpeed) < 0.5f) return;

        float directionMultiplier = Mathf.Sign(forwardSpeed);
        float speedMultiplier = turnCurve != null && turnCurve.length > 0 ? turnCurve.Evaluate(currentSpeedKmh / maxSpeedKmh) : 1f;
        float steerEff = steerInput;
        if (IsOiled)
        {
            steerEff *= Mathf.Clamp01(oilMaxSteerAngle / Mathf.Max(1f, maxWheelTurnAngle));
            steerEff = Mathf.Clamp(steerEff + (OilDir == 0 ? 1 : OilDir) * oilDriftSteer, -1f, 1f);
        }
        rb.AddRelativeTorque(Vector3.up * steerEff * turnStrength * directionMultiplier * speedMultiplier, ForceMode.Acceleration);
    }

    //ma sát đường
    void HandleTraction()
    {
        Vector3 localVelocity = transform.InverseTransformDirection(rb.linearVelocity);
        float currentGrip = isDrifting ? driftGrip : normalGrip;
        if (IsOiled) currentGrip = Mathf.Min(currentGrip, oilGrip);
        Vector3 antiDriftForce = -transform.right * localVelocity.x * currentGrip * (rb.mass * 2f);
        rb.AddForce(antiDriftForce, ForceMode.Force);
    }

    void UpdateWheelVisuals()
    {
        if (wheelMeshes == null || defaultWheelLocalPositions == null) return;

        // 1. Tính toán góc quay lăn bánh xe
        float forwardSpeed = Vector3.Dot(transform.forward, rb.linearVelocity);
        float wheelSpinAmount = (forwardSpeed * 360f / (Mathf.PI * (wheelRadius * 2))) * Time.deltaTime;
        currentWheelSpin = (currentWheelSpin + wheelSpinAmount) % 360f;
        float maxSteerVis = IsOiled ? Mathf.Min(maxWheelTurnAngle, oilMaxSteerAngle) : maxWheelTurnAngle;

        for (int i = 0; i < wheelMeshes.Length; i++)
        {
            if (wheelMeshes[i] == null) continue;

            // Bắn tia raycast đo khoảng cách
            Vector3 rayStartPoint = rayPoints[i].position + (transform.up * rayOriginOffset);
            float maxRayLength = suspensionRestDist + rayOriginOffset + 0.2f;

            float targetLocalY = defaultWheelLocalPositions[i].y;

            RaycastHit hit;
            if (Physics.Raycast(rayStartPoint, -transform.up, out hit, maxRayLength, drivableLayer))
            {
                // Tính độ nén lò xo
                float actualDist = hit.distance - rayOriginOffset;
                float compression = suspensionRestDist - actualDist;

                // Nâng/Hạ bánh xe theo trục Y địa phương
                targetLocalY = defaultWheelLocalPositions[i].y + compression;
            }
            else
            {
                // Khi xe bay lên không trung: Bánh xệ xuống một chút
                targetLocalY = defaultWheelLocalPositions[i].y - (suspensionRestDist * 0.3f);
            }

            // ====================================================================
            // PHÉP THUẬT NẰM Ở ĐÂY:
            // Khóa chặt X và Z theo cục Visuals (Mượt 144Hz)!
            // Chỉ Lerp làm mượt trục Y (độ nhún) để bánh xe êm ái tuyệt đối!
            // ====================================================================
            Vector3 targetLocalPos = new Vector3(defaultWheelLocalPositions[i].x, targetLocalY, defaultWheelLocalPositions[i].z);
            wheelMeshes[i].localPosition = Vector3.Lerp(wheelMeshes[i].localPosition, targetLocalPos, 25f * Time.deltaTime);

            // Xoay bánh xe (Lăn và Rẽ)
            float targetSteerAngle = (i == 0 || i == 1) ? (steerInput * maxSteerVis) : 0f;
            wheelMeshes[i].localRotation = Quaternion.Euler(currentWheelSpin, targetSteerAngle, 0f);
        }
    }

    void UpdateChassisVisuals()
    {
        if (chassisMesh == null) return;
        float speedRatio = Mathf.Clamp01(currentSpeedKmh / maxSpeedKmh);

        if (steerInput != 0)
            visualSteerInput = Mathf.MoveTowards(visualSteerInput, steerInput, rollBuildUpSpeed * Time.deltaTime);
        else
            visualSteerInput = Mathf.MoveTowards(visualSteerInput, 0f, (rollBuildUpSpeed * 2f) * Time.deltaTime);

        float targetRoll = -visualSteerInput * maxRollAngle * speedRatio;

        if (moveInput != 0 && moveInput != lastMoveInput)
            pitchInertiaMultiplier = 1f;
        else if (moveInput != 0)
            pitchInertiaMultiplier = Mathf.Lerp(pitchInertiaMultiplier, sustainedPitchRatio, pitchDecaySpeed * Time.deltaTime);
        else
            pitchInertiaMultiplier = Mathf.Lerp(pitchInertiaMultiplier, 0f, (pitchDecaySpeed * 2f) * Time.deltaTime);

        lastMoveInput = moveInput;
        float targetPitch = -moveInput * maxPitchAngle * pitchInertiaMultiplier * (currentSpeedKmh > 1f ? 1f : 0f);

        currentRoll = Mathf.Lerp(currentRoll, targetRoll, chassisSmoothSpeed * Time.deltaTime);
        currentPitch = Mathf.Lerp(currentPitch, targetPitch, chassisSmoothSpeed * Time.deltaTime);

        chassisMesh.localRotation = Quaternion.Euler(currentPitch, 0f, currentRoll);
    }

    void HandleSkidMarks()
    {
        // Kiểm tra an toàn: Phải có SkidmarkManager và đủ 4 phuộc nhún
        if (SkidmarkManager.Instance == null || rayPoints == null || rayPoints.Length < 4) return;

        Vector3 localVelocity = transform.InverseTransformDirection(rb.linearVelocity);
        bool carIsSlipping = (currentSpeedKmh > 2f) && (isDrifting || Mathf.Abs(localVelocity.x) > skidThreshold);

        // Danh sách Index của 2 bánh sau: [2] là Sau Trái (RL), [3] là Sau Phải (RR)
        int[] rearIndices = new int[] { 2, 3 };

        for (int i = 0; i < rearIndices.Length; i++)
        {
            int wheelIndex = rearIndices[i];
            Transform rayPoint = rayPoints[wheelIndex];
            if (rayPoint == null) continue;

            // Bắn tia từ đúng phuộc nhún bánh sau xuống đất
            Vector3 rayStart = rayPoint.position + (transform.up * rayOriginOffset);
            float maxRayLength = suspensionRestDist + rayOriginOffset + 0.2f;

            RaycastHit hit;
            if (Physics.Raycast(rayStart, -transform.up, out hit, maxRayLength, drivableLayer))
            {
                if (carIsSlipping)
                {
                    float intensity = Mathf.Clamp01(Mathf.Abs(localVelocity.x) / 10f);
                    if (isDrifting) intensity = Mathf.Max(intensity, 0.8f);

                    // ĐÓNG DẤU CHÍNH XÁC TẠI ĐIỂM TIẾP XÚC CỦA BÁNH SAU
                    lastSkidmarkIndices[i] = SkidmarkManager.Instance.AddSkidMark(hit.point, hit.normal, intensity, lastSkidmarkIndices[i]);
                    if (driftSmoke != null) driftSmoke.Emit(i, hit.point, hit.normal, intensity);
                }
                else
                {
                    lastSkidmarkIndices[i] = -1;
                }
            }
            else
            {
                lastSkidmarkIndices[i] = -1;
            }
        }
    }

    // VẼ TIA RAYCAST RA MÀN HÌNH SCENE ĐỂ DỄ SETUP
    void OnDrawGizmos()
    {
        if (rayPoints == null || rayPoints.Length == 0) return;

        for (int i = 0; i < rayPoints.Length; i++)
        {
            if (rayPoints[i] != null)
            {
                // Điểm bắt đầu của tia (Nâng lên theo offset)
                Vector3 rayStartPoint = rayPoints[i].position + (transform.up * rayOriginOffset);
                float maxRayLength = suspensionRestDist + rayOriginOffset + 0.2f;

                Gizmos.color = Color.red;
                // Vẽ đường thẳng màu đỏ thể hiện hướng và độ dài của tia
                Gizmos.DrawLine(rayStartPoint, rayStartPoint - transform.up * maxRayLength);

                RaycastHit hit;
                // Nếu tia chạm trúng một thứ gì đó (mọi layer)
                if (Physics.Raycast(rayStartPoint, -transform.up, out hit, maxRayLength, -1))
                {
                    Gizmos.color = Color.green;
                    // Vẽ cục bi màu xanh lá cây tại điểm chạm
                    Gizmos.DrawSphere(hit.point, 0.05f);
                    Gizmos.DrawLine(rayStartPoint, hit.point);
                }
            }
        }
    }

    private bool cameraLocked = false;

    void CheckAndAssignCamera()
    {
        if (HasInputAuthority && !cameraLocked)
        {
            CarCameraController cam = FindObjectOfType<CarCameraController>();
            if (cam != null)
            {
                // ========================================================
                // THAY ĐỔI CỰC KỲ QUAN TRỌNG:
                // Không bám theo 'this.transform' (Cục gốc 60Hz) nữa!
                // BẮT CAMERA PHẢI BÁM THEO CỤC 'chassisMesh' HOẶC CỤC 'Visuals' (Đã được nội suy 144Hz)!
                // ========================================================
                Transform smoothTarget = chassisMesh != null ? chassisMesh.parent : this.transform;
                cam.SetTarget(smoothTarget);

                cameraLocked = true;
                Debug.Log("<color=green>CAMERA ĐÃ KHÓA VÀO CỤC NỘI SUY MƯỢT 144HZ!</color>");
            }
        }
    }


    // Hàm này chạy trên Server khi xe ăn được hộp
    public void GivePowerUp(PowerUpBox.PowerUpType type)
    {
        if (!Object.HasStateAuthority) return;
        ClearAllPowerUps();

        if (type == PowerUpBox.PowerUpType.Armor)
        {
            IsArmored = true;
            armorTimer = armorDuration;
            rb.mass = originalMass * armoredMassMultiplier;
        }
        else if (type == PowerUpBox.PowerUpType.Gun)
        {
            IsArmed = true;
            gunTimer = gunDuration;
        }
        else if (type == PowerUpBox.PowerUpType.Drill)
        {
            IsDrilling = true;
            DrillTimer = TickTimer.CreateFromSeconds(Runner, drillDuration);
            drillTickAccum = 0f;
        }
        else if (type == PowerUpBox.PowerUpType.Missile)
        {
            HasMissile = true;
        }
    }

    void OnCollisionEnter(Collision collision)
    {
        CheckImpactVfx(collision);

        if (!Object.HasStateAuthority) return;

        if (IsArmored)
        {
            // 1. Logic húc tường vụn (Giữ nguyên)
            DestructibleObject wall = collision.gameObject.GetComponent<DestructibleObject>();
            if (wall != null)
            {
                rb.AddForce(transform.forward * (acceleration * 2f), ForceMode.Impulse);
            }

            // ==========================================
            // 2. LOGIC HÚC KHỐI HÀNG (ĐÃ CẬP NHẬT FRIENDLY FIRE)
            // ==========================================
            CargoManager cargo = collision.gameObject.GetComponentInParent<CargoManager>();
            if (cargo != null)
            {
                float impactForce = collision.relativeVelocity.magnitude;

                if (impactForce > 10f)
                {
                    // KIỂM TRA THẺ CĂN CƯỚC:
                    // CHỈ CÓ PHE PHÁ ĐÁM (HUNTER) MỚI ĐƯỢC PHÉP RÚT MÁU KHỐI HÀNG!
                    if (MyTeam == PlayerTeam.Hunter)
                    {
                        float damage = impactForce * 10f;
                        cargo.RPC_TakeDamage(damage);
                        StatCargoDamage(damage);
                    }
                    else
                    {
                        // Nếu là Defender húc vào: Không trừ máu, chỉ báo Debug
                        Debug.Log(">> PHE BẢO VỆ VÔ TÌNH HÚC VÀO HÀNG! (Không mất máu) <<");
                    }

                    // Tạo lực nảy dội ra để xe (dù là phe nào) cũng không dính chặt vào Cargo
                    rb.AddForce(-transform.forward * 5000f, ForceMode.Impulse);
                }
            }
            // ==========================================
            // LOGIC HÚC XE ĐỐI PHƯƠNG
            // ==========================================
            NetworkCarController enemyCar = collision.gameObject.GetComponentInParent<NetworkCarController>();
            if (enemyCar != null)
            {
                // CHỈ TRỪ MÁU NẾU KHÁC PHE (Chống Friendly Fire)
                if (enemyCar.MyTeam != this.MyTeam)
                {
                    float impactForce = collision.relativeVelocity.magnitude;
                    if (impactForce > 10f)
                    {
                        // Gây sát thương nặng (Tốc độ x 2)
                        enemyCar.RPC_TakeDamage(impactForce * 2f);
                        StatEnemyDamage(enemyCar, impactForce * 2f);

                        Vector3 toBlocker = enemyCar.transform.position - transform.position;
                        float blockDist = toBlocker.magnitude;
                        CreditGuardianIfShielding(enemyCar, transform.position, toBlocker, blockDist,
                            blockDist + guardianArmorLookahead, guardianArmorRadius,
                            impactForce * 10f * guardianArmorScale, "ARMOR");

                        // Lực đẩy xe tăng xé gió
                        rb.AddForce(transform.forward * (acceleration * 2f), ForceMode.Impulse);
                        Debug.Log(">> BỌC THÉP HÚC VĂNG KẺ THÙ! <<");
                    }
                }
            }
        }
    }

    // Hàm này chạy liên tục chừng nào xe còn đang cạ vào vật khác
    void OnCollisionStay(Collision collision)
    {
        // Nếu cái thứ đang cạ vào có thuộc Layer mặt đường (DrivableLayer)
        if (((1 << collision.gameObject.layer) & drivableLayer) != 0)
        {
            isBodyTouchingGround = true;
            bodyTouchResetTimer = 0.1f; // Gia hạn thời gian chạm đất
        }
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    public void RPC_TakeDamage(float damage)
    {
        if (IsDead) return;

        CurrentHealth -= damage;
        Debug.Log($"[{MyTeam}] Xe bị húc! Máu còn: {CurrentHealth}");

        if (CurrentHealth <= 0)
        {
            CurrentHealth = 0;
            Die();
        }
    }

    void Die()
    {
        IsDead = true;
        respawnTimer = respawnDelay;

        ClearAllPowerUps();
        DriftCharge = 0f;
        PadBoostTimer = default;
        OilTimer = default;
        HitFlashTimer = default;
        ImpactSlowTimer = default;

        ApplyAliveState(false);

        // NẾU ĐANG KÉO HÀNG MÀ CHẾT -> ÉP ĐỨT DÂY XÍCH NGAY LẬP TỨC!
        NetworkTowController tow = GetComponent<NetworkTowController>();
        if (tow != null) tow.RPC_ForceDetach(); // (Lát nữa ta sẽ viết hàm này bên TowController)

        Debug.Log($"[{MyTeam}] XE ĐÃ NỔ TUNG! Chờ hồi sinh...");
    }

    void Respawn()
    {
        IsDead = false;
        CurrentHealth = maxHealth;
        ApplyAliveState(true);
        Vector3 pos; Quaternion rot;
        ComputeSafeSpawn(out pos, out rot);
        rb.position = pos;
        rb.rotation = rot;
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
    }

    void ComputeSafeSpawn(out Vector3 pos, out Quaternion rot)
    {
        TrackPath tp = TrackPath.Instance;
        Vector3 cargoPos = Vector3.zero;
        bool haveCargo = false;
        MatchManager mm = MatchManager.Instance;
        if (mm != null && mm.CargoObject != null && mm.CargoObject.IsValid) { cargoPos = mm.CargoObject.transform.position; haveCargo = true; }
        else
        {
            CargoManager cg = FindFirstObjectByType<CargoManager>();
            if (cg != null) { cargoPos = cg.transform.position; haveCargo = true; }
        }

        if (tp != null && tp.Length > 0f && haveCargo)
        {
            int hint = 0;
            float d = tp.ProjectDistance(cargoPos, ref hint);
            float s = Mathf.Max(12f, d - respawnBackDistance);
            Vector3 p = tp.GetPoint(s);
            Vector3 f = tp.GetPoint(s + 3f) - p;
            f.y = 0f;
            if (f.sqrMagnitude < 0.01f) f = transform.forward;
            f.Normalize();
            p += Vector3.Cross(Vector3.up, f) * UnityEngine.Random.Range(-respawnLateral, respawnLateral);
            pos = p + Vector3.up * respawnLift;
            rot = Quaternion.LookRotation(f, Vector3.up);
            return;
        }
        // dự phòng như cũ
        pos = haveCargo ? cargoPos - transform.forward * 100f + Vector3.up * 3f : new Vector3(0f, 3f, 0f);
        rot = transform.rotation;
    }

    void ServerFallCheck()
    {
        if (!fallRespawn || IsDead || (Runner.Tick.Raw % 3) != 0) return;
        MatchManager mm = MatchManager.Instance;
        if (mm == null || mm.State != MatchState.Playing) return;
        TrackPath tp = TrackPath.Instance;
        if (tp == null || tp.Length <= 0f) return;

        Vector3 p = transform.position;
        float d = tp.ProjectDistance(p, ref fallHint);
        Vector3 c = tp.GetPoint(d);
        float below = c.y - p.y;
        float dx = p.x - c.x, dz = p.z - c.z;
        float lat = Mathf.Sqrt(dx * dx + dz * dz);
        bool lost = below > fallDepth || (below > fallOffTrackDepth && lat > fallOffTrackDistance);
        if (!lost) return;

        Debug.Log("[FALL] Xe rơi khỏi đường (thấp hơn " + below.ToString("0.0") + " m, cách đường tim " + lat.ToString("0.0") + " m). Hồi sinh.");
        ServerFallRespawn();
    }

    void ServerFallRespawn()
    {
        ClearAllPowerUps();
        DriftCharge = 0f;
        HitFlashTimer = default; ImpactSlowTimer = default; PadBoostTimer = default; OilTimer = default;
        if (tow != null) tow.RPC_ForceDetach();
        CurrentHealth = Mathf.Max(1f, CurrentHealth - fallPenaltyHealth);

        Vector3 pos; Quaternion rot;
        ComputeSafeSpawn(out pos, out rot);
        rb.position = pos;
        rb.rotation = rot;
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
    }

    // ====================================================================
    // CƠ CHẾ BẮN SÚNG & ĐỒNG BỘ GÓC NGẮM HOÀN CHỈNH
    // ====================================================================

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    public void RPC_SyncAimPoint(Vector3 point)
    {
        NetGunLookTarget = point; // Server nhận và đồng bộ cho tất cả các máy
    }

    // 1. CẬP NHẬT GÓC NGẮM LIÊN TỤC TRONG FIXED UPDATE (KHÔNG CHỜ BẤM BẮN MỚI GỬI)
    void UpdateAimingTarget()
    {
        if (!IsArmed || !HasInputAuthority || mainCam == null) return;

        Ray ray = mainCam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        Vector3 targetPoint = ray.GetPoint(200f);

        // Bắn tia từ Camera để tìm điểm trúng đạn
        if (Physics.Raycast(ray, out RaycastHit hitInfo, 300f, ~0, QueryTriggerInteraction.Ignore))
        {
            // Bỏ qua nếu tia vô tình chạm vào chính cái xe của người đang bắn
            if (hitInfo.collider.transform.root != this.transform.root)
            {
                targetPoint = hitInfo.point;
            }
        }

        NetGunLookTarget = targetPoint;
        RPC_SyncAimPoint(targetPoint); // Gửi liên tục để máy bạn thấy súng quay mượt mà!

        // Xử lý bắn khi đè chuột trái
        if (Input.GetMouseButton(0) && Time.time >= nextFireTime)
        {
            nextFireTime = Time.time + fireRate;
            FireHitscanWeapon(targetPoint);
        }
    }

    void FireHitscanWeapon(Vector3 targetPoint)
    {
        Debug.Log("[TRACER] 1. Máy bắn gọi RPC_FireGun | Host? " + Runner.IsServer);

        Vector3 fireDirection = (targetPoint - gunFirePoint.position).normalized;
        RPC_FireGun(gunFirePoint.position, fireDirection);
    }

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    public void RPC_FireGun(Vector3 firePos, Vector3 direction)
    {
        Debug.Log("[TRACER] 2. Host nhận RPC_FireGun");

        // BÍ QUYẾT BẮT TRÚNG: Đẩy điểm bắt đầu của tia ra phía trước 2 mét
        // để đạn không bao giờ va chạm vào chính chiếc xe của mình!
        Vector3 rayStart = firePos + (direction * 2.0f);

        Vector3 endPt = firePos + direction * 150f; byte kind = 0;

        // Quét một ống trụ bán kính 0.8m quét TẤT CẢ MỌI LAYER (Mask = -1)
        if (Physics.SphereCast(rayStart, 0.8f, direction, out RaycastHit hit, 200f, -1, QueryTriggerInteraction.Ignore))
        {
            // IN LOG KIỂM TRA ĐẠN CHẠM VÀO ĐÂU
            Debug.Log($"<color=white>[HITSCAN] Đạn vừa va chạm vào: <b>{hit.collider.name}</b> (Tag: {hit.collider.tag})</color>");

            if (hit.distance > 0.01f) endPt = hit.point;
            kind = (hit.collider.GetComponentInParent<NetworkCarController>() != null || hit.collider.GetComponentInParent<CargoManager>() != null) ? (byte)1 : (byte)2;

            // 1. Kiểm tra trúng Khối hàng Cargo
            CargoManager cargo = hit.collider.GetComponentInParent<CargoManager>();
            if (cargo != null)
            {
                if (MyTeam == PlayerTeam.Hunter)
                {
                    cargo.RPC_TakeDamage(gunDamage);
                    StatCargoDamage(gunDamage);
                    Debug.Log("<color=yellow><b>>> TRÚNG CARGO! ĐÃ TRỪ MÁU! <<</b></color>");
                }
                else
                {
                    Debug.Log("<color=cyan>[HITSCAN] Phe Bảo Vệ bắn trúng Cargo -> Miễn nhiễm sát thương.</color>");
                }
            }

            // 2. Kiểm tra trúng Xe đối thủ
            NetworkCarController hitCar = hit.collider.GetComponentInParent<NetworkCarController>();
            if (hitCar != null && hitCar != this)
            {
                if (hitCar.MyTeam != this.MyTeam)
                {
                    hitCar.RPC_TakeDamage(gunDamage);
                    StatEnemyDamage(hitCar, gunDamage);
                    CreditGuardianIfShielding(hitCar, rayStart, direction, hit.distance, 200f, guardianCargoRadius, gunDamage, "GUN");
                    Debug.Log($"<color=red><b>>> [CHÍ MẠNG] BẮN TRÚNG ĐỐI THỦ {hitCar.MyTeam}! ĐÃ TRỪ {gunDamage} HP! <<</b></color>");
                }
                else
                {
                    Debug.Log($"<color=green>[HITSCAN] Bắn trúng đồng đội {hitCar.MyTeam} -> Chống bắn nhầm (Friendly Fire)!</color>");
                }
            }
        }
        else
        {
            Debug.Log("<color=gray>[HITSCAN] Đạn bắn trượt vào không khí!</color>");
        }

        RPC_DrawTracer(firePos, endPt, kind);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_DrawTracer(Vector3 startPoint, Vector3 endPoint, byte kind)
    {
        if (bulletTracer != null)
        {
            bulletTracer.enabled = true;
            bulletTracer.SetPosition(0, startPoint);
            bulletTracer.SetPosition(1, endPoint);
            tracerTimer = tracerDisplayTime;
        }
        Vector3 dir = endPoint - startPoint;
        float dist = dir.magnitude;
        if (dist > 0.01f) dir /= dist; else dir = Vector3.forward;

        gunKick = 1f;
        gunLastDir = dir;
        CombatVFX.Muzzle(startPoint, dir);
        CombatVFX.Tracer(startPoint, endPoint);
        if (kind != 0) CombatVFX.Hit(endPoint, -dir, kind == 1);
        if (HasInputAuthority) CameraShake.Add(shooterShake);
    }

    // CƠ CHẾ KHOAN
    // CHỈ chạy trên StateAuthority (gọi từ FixedUpdateNetwork)
    void ServerDrillTick()
    {
        drillTickAccum += Runner.DeltaTime;
        if (drillTickAccum < drillTickInterval) return;

        float dmg = drillDps * drillTickAccum;
        drillTickAccum = 0f;

        Vector3 tip = transform.TransformPoint(drillTipLocalOffset);
        int n = Physics.OverlapSphereNonAlloc(tip, drillRadius, drillHits, ~0, QueryTriggerInteraction.Ignore);

        // Mũi khoan đang chạm thẳng Cargo thì không xe nào đang chắn được gì
        bool cargoTouched = false;
        for (int i = 0; i < n; i++)
            if (drillHits[i].GetComponentInParent<CargoManager>() != null) { cargoTouched = true; break; }

        drillAlreadyHit.Clear();
        bool anyHit = false;

        for (int i = 0; i < n; i++)
        {
            Collider c = drillHits[i];

            NetworkCarController car = c.GetComponentInParent<NetworkCarController>();
            if (car != null)
            {
                if (car == this || car.IsDead || car.IsArmored || car.MyTeam == MyTeam) continue;
                if (drillAlreadyHit.Add(car))
                {
                    car.RPC_TakeDamage(dmg);
                    anyHit = true;
                    StatEnemyDamage(car, dmg);
                    if (!cargoTouched)
                        CreditGuardianIfShielding(car, tip, transform.forward, 0f,
                            guardianDrillReach, guardianCargoRadius, dmg, "DRILL");
                }
                continue;
            }

            CargoManager cargo = c.GetComponentInParent<CargoManager>();
            if (cargo != null && MyTeam == PlayerTeam.Hunter && drillAlreadyHit.Add(cargo))
            {
                cargo.RPC_TakeDamage(dmg);
                anyHit = true;
                StatCargoDamage(dmg);
            }
        }
        DrillContact = anyHit;
    }

    //Các hàm bắn tên lửa
    bool TryGetMissileTarget(float power01, out Vector3 target)
    {
        target = default;
        TrackPath tp = TrackPath.Instance;
        if (tp == null || tp.Length <= 0f) return false;
        float d = tp.ProjectDistance(transform.position, ref trackHint);
        float ahead = Mathf.Lerp(missileMinDistance, missileMaxDistance, Mathf.Clamp01(power01));
        target = tp.GetPoint(d + ahead);
        return true;
    }

    // CHỈ chạy trên StateAuthority
    void ServerFireMissile()
    {
        PlayerRef owner = Object.InputAuthority;

        if (!TryGetMissileTarget(missilePowerInput, out Vector3 target))
        {
            Debug.LogWarning("[MISSILE] Không có TrackPath trong scene, chưa bắn được.");
            return;
        }
        Vector3 start = transform.TransformPoint(missileLaunchLocalOffset);
        Vector3 dir = target - start;
        Quaternion rot = dir.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(dir) : transform.rotation;

        HasMissile = false;
        PlayerTeam team = MyTeam;
        int tick = Runner.Tick.Raw;
        float dt = Runner.DeltaTime;
        Runner.Spawn(missilePrefab, start, rot, null, (runner, obj) =>
        {

            obj.GetComponent<NetworkMissile>().Init(start, target, team, owner, tick, dt);
        });
    }

    void ServerBoostTick(bool realDrift)
    {
        if (!realDrift) return;
        if (HasAnyPowerUp || IsTowingCargo) return;   // tạm dừng, giữ nguyên giá trị đã tích

        MatchManager mm = MatchManager.Instance;
        if (mm != null && mm.State != MatchState.Playing) return;

        DriftCharge += Runner.DeltaTime / Mathf.Max(1f, driftSecondsToFull);
        if (DriftCharge >= 1f)
        {
            DriftCharge = 0f;
            PowerUpBox.PowerUpType type = boostPool[UnityEngine.Random.Range(0, boostPool.Length)];
            GivePowerUp(type);
            if (boostDebugLog)
                Debug.Log($"[BOOST] Player {Object.InputAuthority.RawEncoded} nhận power-up ngẫu nhiên: {type}");
        }
    }


    // Vẽ vùng chạm khi chọn xe trong Scene/Game view lúc chạy, để chỉnh drillTipLocalOffset
    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.TransformPoint(drillTipLocalOffset), drillRadius);
    }

    //Các hàm bẫy địa hình 

    public bool IsOiled { get { return IsReady && (OilTimer.RemainingTime(Runner) ?? 0f) > 0f; } }
    public bool IsPadBoosting { get { return IsReady && (PadBoostTimer.RemainingTime(Runner) ?? 0f) > 0f; } }

    // Host: gờ tăng tốc gọi
    public void ServerApplyBoostPad(float seconds, float accel)
    {
        if (!Object.HasStateAuthority || !IsReady || IsDead || Time.time < nextPadTime) return;
        nextPadTime = Time.time + 0.5f;
        PadBoostPower = accel;
        PadBoostTimer = TickTimer.CreateFromSeconds(Runner, seconds);
    }

    // Host: vũng dầu gọi (mỗi bước vật lý khi xe còn trong vũng)
    public void ServerSetOil(float seconds)
    {
        if (!Object.HasStateAuthority || !IsReady || IsDead) return;
        float rem = OilTimer.RemainingTime(Runner) ?? 0f;
        bool active = rem > 0f;
        if (!active)
        {
            OilDir = UnityEngine.Random.value < 0.5f ? -1 : 1;
            nextOilFlip = Time.time + UnityEngine.Random.Range(oilFlipInterval.x, oilFlipInterval.y);
        }
        else if (Time.time >= nextOilFlip)
        {
            if (UnityEngine.Random.value < 0.6f) OilDir = -OilDir;
            nextOilFlip = Time.time + UnityEngine.Random.Range(oilFlipInterval.x, oilFlipInterval.y);
        }
        if (active && rem > seconds * 0.5f) return;   // tránh ghi mạng quá thường xuyên
        OilTimer = TickTimer.CreateFromSeconds(Runner, seconds);
    }

    void HandleBoostPad()
    {
        float rem = PadBoostTimer.RemainingTime(Runner) ?? 0f;
        if (rem > 0f)
        {
            if (currentSpeedKmh < maxSpeedKmh * padSpeedCapMul)
                rb.AddForce(transform.forward * PadBoostPower, ForceMode.Acceleration);
        }
        else if (currentSpeedKmh > maxSpeedKmh * 1.02f)
        {
            rb.AddForce(-rb.linearVelocity.normalized * overspeedBleed, ForceMode.Acceleration);
        }
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        if (blinkMat != null) Destroy(blinkMat);
        if (HasInputAuthority) LocalMissilePower = 0;
        All.Remove(this);
    }

    // Xe chết: tắt collider + đóng băng để không rơi xuyên đất. Gọi lặp lại vô hại.
    void ApplyAliveState(bool alive)
    {
        if (aliveStateApplied == alive || rb == null) return;
        aliveStateApplied = alive;
        if (bodyCollider != null) bodyCollider.enabled = alive;
        rb.constraints = alive ? originalConstraints : RigidbodyConstraints.FreezeAll;
    }

    // CHỈ gọi trên StateAuthority. Mỗi xe chỉ giữ 1 power-up.
    void ClearAllPowerUps()
    {
        if (IsArmored) { IsArmored = false; rb.mass = originalMass; }

        IsArmed = false;
        IsDrilling = false;
        DrillTimer = default;
        drillTickAccum = 0f;
        HasMissile = false;
        // Mốc A (Drill) và Mốc B (Missile) sẽ thêm dòng vào đây.

    }

    // Server gọi khi xe trở thành người kéo: người kéo không được dùng kỹ năng
    public void ServerClearPowerUps()
    {
        if (Object.HasStateAuthority) ClearAllPowerUps();
    }


}