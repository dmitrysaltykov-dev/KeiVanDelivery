using Mirror;
using Unity.Cinemachine;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class PlayerCarController : NetworkBehaviour
{
    [Header("Wheels (0,1 = front / steering,  2,3 = rear)")]
    public WheelCollider[] wheelColliders;
    public Transform[] wheelMeshes;

    [Header("Drive")]
    private float maxMotorTorque = 1000f;
    private float maxSteerAngle = 40f;
    private float brakeTorque = 2000f;
    private float maxSpeedKmh = 120f;
    private float maxReverseSpeedKmh = 40f;
    private bool allWheelDrive = false;

    [Header("Braking")]
    [Tooltip("S / Down while rolling forward = brake (and W while rolling back). 1 = same force as SPACE")]
    [Range(0f, 1.5f)] public float footBrakeStrength = 1f;
    [Tooltip("Below this speed (m/s) the S key starts reversing instead of braking")]
    public float reverseEngageSpeed = 0.8f;
    [Tooltip("Small brake when no throttle, so the van does not roll forever")]
    public float idleBrakeTorque = 0f;

    [Header("Stability (anti-rollover)")]
    [Tooltip("How far (units) to move the center of mass DOWN from the automatically computed one. Applied live, also in Play mode")]
    public float lowerCenterOfMass = 0.3f;
    [Tooltip("Limits steering at speed so lateral acceleration stays below this (m/s^2). 0 = off. Lower = harder to flip")]
    public float maxLateralAccel = 20f;
    [Tooltip("But never steer less than this (degrees) so the van is still drivable at top speed")]
    public float minSteerAtSpeed = 15f;
    [Range(0f, 0.9f)]
    [Tooltip("Extra linear steering reduction towards max speed (0 = none)")]
    public float steerReductionAtSpeed = 0.4f;
    [Tooltip("Roll stabilizer strength, rad/s^2 per radian of body roll. 0 = off. Mass independent. Try 20-40")]
    public float rollStabilization = 25f;
    [Tooltip("Damping of the roll stabilizer. Try 3-6")]
    public float rollDamping = 4f;
    [Tooltip("Stabilizer switches off beyond this roll angle (already tipping over)")]
    public float rollAssistMaxAngle = 60f;
    [Tooltip("Extra downward acceleration (m/s^2) at max speed, grows with speed squared. Try 2-6")]
    public float downforceAtMaxSpeed = 3f;

    [Header("Network")]
    [SerializeField] private float sendRate = 25f;

    [Header("Camera")]
    public GameObject playerCamera;

    // Inputs (motorInput is read by EngineSound)
    public float motorInput;
    private float steerInput;
    private bool isBraking;

    public float SpeedKmh { get; private set; }
    /// <summary>Last known position of this car on the SERVER side (used for pickup/drop checks).</summary>
    public Vector3 NetPosition { get; private set; }

    private Rigidbody rb;
    private CustomNetworkSync sync;
    private Quaternion[] initialMeshRotations;
    private float[] spin;
    private float sendTimer;
    private float wheelbase;

    // ------------------------------------------------------------------ setup

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        sync = GetComponent<CustomNetworkSync>();

        int n = wheelMeshes != null ? wheelMeshes.Length : 0;
        initialMeshRotations = new Quaternion[n];
        spin = new float[n];
        for (int i = 0; i < n; i++)
            if (wheelMeshes[i] != null) initialMeshRotations[i] = wheelMeshes[i].localRotation;

        NetPosition = transform.position;
    }

    private void Start()
    {
        ApplyCenterOfMass();
        wheelbase = ComputeWheelbase();
    }

    /// <summary>Re-applied whenever you edit values in the inspector during Play mode.</summary>
    private void OnValidate()
    {
        if (Application.isPlaying && rb != null) ApplyCenterOfMass();
    }

    private void ApplyCenterOfMass()
    {
        rb.ResetCenterOfMass();                                   // automatic COM from the colliders
        rb.centerOfMass += Vector3.down * lowerCenterOfMass;      // then lower it (relative -> works with any model pivot)
    }

    private float ComputeWheelbase()
    {
        if (wheelColliders == null || wheelColliders.Length < 4) return 0f;
        for (int i = 0; i < 4; i++) if (wheelColliders[i] == null) return 0f;
        Vector3 front = (wheelColliders[0].transform.position + wheelColliders[1].transform.position) * 0.5f;
        Vector3 rear = (wheelColliders[2].transform.position + wheelColliders[3].transform.position) * 0.5f;
        return Mathf.Abs(Vector3.Dot(front - rear, transform.forward));
    }

    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || rb == null) return;
        Gizmos.color = Color.red;
        Gizmos.DrawSphere(transform.TransformPoint(rb.centerOfMass), 0.12f);   // red dot = center of mass
    }

    public override void OnStartClient()
    {
        base.OnStartClient();

        if (playerCamera == null)
        {
            var vcam = GetComponentInChildren<CinemachineCamera>(true);
            if (vcam != null) playerCamera = vcam.gameObject;
        }
        if (playerCamera != null) playerCamera.SetActive(isLocalPlayer);

        // Remote cars are moved by network snapshots, not by physics
        if (!isLocalPlayer) rb.isKinematic = true;
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        if (!NetworkClient.active) rb.isKinematic = true;   // dedicated server only
    }

    // ------------------------------------------------------------------ input + network send

    private void Update()
    {
        if (!isLocalPlayer) return;

        motorInput = Input.GetAxis("Vertical");
        steerInput = Input.GetAxis("Horizontal");
        isBraking = Input.GetKey(KeyCode.Space);

        if (Input.GetKeyDown(KeyCode.R)) ResetCar();

        NetPosition = transform.position;

        sendTimer += Time.deltaTime;
        float interval = 1f / Mathf.Max(1f, sendRate);
        if (sendTimer >= interval)
        {
            sendTimer = 0f;
            SendState();
        }
    }

    private void SendState()
    {
        float steerAngle = (wheelColliders != null && wheelColliders.Length > 0 && wheelColliders[0] != null)
            ? wheelColliders[0].steerAngle : 0f;
        double ts = NetworkTime.time;

        if (isServer) RpcState(transform.position, transform.rotation, steerAngle, ts);
        else CmdSendState(transform.position, transform.rotation, steerAngle, ts);
    }

    [Command(channel = Channels.Unreliable)]
    private void CmdSendState(Vector3 pos, Quaternion rot, float steerAngle, double timestamp)
    {
        if (float.IsNaN(pos.x) || float.IsNaN(pos.y) || float.IsNaN(pos.z)) return;

        double now = NetworkTime.time;
        if (timestamp > now || timestamp < now - 1.0) timestamp = now;   // never trust the client clock blindly

        NetPosition = pos;

        // On a host the remote car is moved by CustomNetworkSync (smoothing).
        // Only a dedicated server has nobody to smooth it, so it sets the transform directly.
        if (!NetworkClient.active) transform.SetPositionAndRotation(pos, rot);

        RpcState(pos, rot, steerAngle, timestamp);
    }

    [ClientRpc(channel = Channels.Unreliable, includeOwner = false)]
    private void RpcState(Vector3 pos, Quaternion rot, float steerAngle, double timestamp)
    {
        if (isLocalPlayer) return;
        if (sync != null) sync.OnReceiveSnapshotFromServer(pos, rot, steerAngle, timestamp);
    }

    // ------------------------------------------------------------------ physics (owner only)

    private void FixedUpdate()
    {
        if (!isLocalPlayer || wheelColliders == null || wheelColliders.Length < 2) return;

        Vector3 vel = rb.linearVelocity;
        float speedMs = vel.magnitude;
        float speed = speedMs * 3.6f;
        float forwardSpeed = Vector3.Dot(vel, transform.forward);

        // ---- throttle / foot brake
        bool hasInput = Mathf.Abs(motorInput) > 0.05f;
        bool footBraking = hasInput && Mathf.Abs(forwardSpeed) > reverseEngageSpeed
                           && Mathf.Sign(motorInput) != Mathf.Sign(forwardSpeed);

        float speedLimit = motorInput < 0f ? maxReverseSpeedKmh : maxSpeedKmh;
        float torque = (!footBraking && speed < speedLimit) ? motorInput * maxMotorTorque : 0f;

        int driven = allWheelDrive ? wheelColliders.Length : 2;
        for (int i = 0; i < wheelColliders.Length; i++)
            if (wheelColliders[i] != null) wheelColliders[i].motorTorque = i < driven ? torque : 0f;

        // ---- steering: speed sensitive + lateral acceleration limit
        float speedFactor = Mathf.Clamp01(speed / Mathf.Max(1f, maxSpeedKmh));
        float steerLimit = maxSteerAngle * Mathf.Lerp(1f, 1f - steerReductionAtSpeed, speedFactor);
        if (maxLateralAccel > 0f && wheelbase > 0.1f)
        {
            // a_lat = v^2 * tan(steer) / wheelbase  ->  steer <= atan(a_max * wheelbase / v^2)
            float v = Mathf.Max(0.5f, Mathf.Abs(forwardSpeed));
            float limitDeg = Mathf.Atan(maxLateralAccel * wheelbase / (v * v)) * Mathf.Rad2Deg;
            steerLimit = Mathf.Min(steerLimit, Mathf.Max(minSteerAtSpeed, limitDeg));
        }
        float steer = steerInput * steerLimit;
        wheelColliders[0].steerAngle = steer;
        wheelColliders[1].steerAngle = steer;

        // ---- brakes
        float brake;
        if (isBraking) brake = brakeTorque;
        else if (footBraking) brake = brakeTorque * footBrakeStrength * Mathf.Abs(motorInput);
        else brake = hasInput ? 0f : idleBrakeTorque;
        foreach (var wc in wheelColliders)
            if (wc != null) wc.brakeTorque = brake;

        // ---- stability
        if (downforceAtMaxSpeed > 0f)
        {
            float f = Mathf.Clamp01(speed / Mathf.Max(1f, maxSpeedKmh));
            rb.AddForce(-transform.up * (downforceAtMaxSpeed * f * f), ForceMode.Acceleration);   // mass independent
        }
        ApplyRollStabilizer();
    }

    /// <summary>
    /// Active anti-roll: applies a torque around the car's forward axis that pushes the body back to level.
    /// Uses ForceMode.Acceleration, so it behaves the same for any mass / inertia / map scale.
    /// </summary>
    private void ApplyRollStabilizer()
    {
        if (rollStabilization <= 0f) return;

        bool grounded = false;
        foreach (var wc in wheelColliders)
            if (wc != null && wc.isGrounded) { grounded = true; break; }
        if (!grounded) return;                                   // do not "steer" the van in mid-air

        Vector3 fwd = transform.forward;
        Vector3 levelUp = Vector3.ProjectOnPlane(Vector3.up, fwd);
        if (levelUp.sqrMagnitude < 0.0001f) return;
        levelUp.Normalize();

        float rollAngle = Vector3.SignedAngle(transform.up, levelUp, fwd);   // degrees, + = needs +torque about fwd
        if (Mathf.Abs(rollAngle) > rollAssistMaxAngle) return;

        float rollRate = Vector3.Dot(rb.angularVelocity, fwd);
        float accel = rollAngle * Mathf.Deg2Rad * rollStabilization - rollRate * rollDamping;
        rb.AddTorque(fwd * accel, ForceMode.Acceleration);
    }

    /// <summary>R key: lift the van and put it back on its wheels (useful with bad map colliders).</summary>
    private void ResetCar()
    {
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        transform.SetPositionAndRotation(
            transform.position + Vector3.up * 1.5f,
            Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
    }

    // ------------------------------------------------------------------ visuals (everybody)

    private void LateUpdate()
    {
        if (isLocalPlayer) SpeedKmh = rb.linearVelocity.magnitude * 3.6f;
        else if (sync != null) SpeedKmh = sync.EstimatedVelocity.magnitude * 3.6f;

        UpdateWheelVisuals();
    }

    private void UpdateWheelVisuals()
    {
        if (wheelColliders == null || wheelMeshes == null) return;

        bool remote = !isLocalPlayer;
        float signedSpeed = 0f;
        if (remote && sync != null)
            signedSpeed = Vector3.Dot(sync.EstimatedVelocity, transform.forward);

        int count = Mathf.Min(wheelColliders.Length, wheelMeshes.Length);
        count = Mathf.Min(count, initialMeshRotations.Length);

        for (int i = 0; i < count; i++)
        {
            WheelCollider wc = wheelColliders[i];
            Transform mesh = wheelMeshes[i];
            if (wc == null || mesh == null) continue;

            if (remote)
            {
                // kinematic body: the wheel collider does not spin / steer by itself, so we fake it
                if (i < 2 && sync != null) wc.steerAngle = sync.CurrentSteerAngle;
                float add = signedSpeed / Mathf.Max(0.05f, wc.radius) * Mathf.Rad2Deg * Time.deltaTime;
                spin[i] = Mathf.Repeat(spin[i] + add, 360f);
            }

            wc.GetWorldPose(out Vector3 pos, out Quaternion rot);
            if (remote) rot *= Quaternion.Euler(spin[i], 0f, 0f);
            mesh.SetPositionAndRotation(pos, rot * initialMeshRotations[i]);
        }
    }
}
