using System.Collections.Generic;
using Mirror;
using UnityEngine;

/// <summary>
/// Snapshot interpolation for REMOTE cars.
/// The owner stamps every snapshot with the server time; remote clients render the car
/// a little in the past (interpolationDelay) so movement stays smooth despite network jitter.
/// ConvergenceBlender is no longer needed - interpolation already gives a smooth result.
/// </summary>
[RequireComponent(typeof(NetworkIdentity))]
public class CustomNetworkSync : MonoBehaviour
{
    public struct Snapshot
    {
        public Vector3 position;
        public Quaternion rotation;
        public float steer;
        public double timestamp;
    }

    [Header("Network")]
    [Tooltip("Render remote cars this many seconds in the past. ~3x the send interval.")]
    [SerializeField] private float interpolationDelay = 0.12f;
    [SerializeField] private float extrapolationTimeout = 0.25f;
    [Tooltip("If a new snapshot is further than this from the previous one, snap instead of interpolating")]
    [SerializeField] private float teleportDistance = 8f;
    [SerializeField] private int maxBuffer = 32;

    [Header("Debug")]
    [SerializeField] private bool useSmoothing = true;

    public Vector3 EstimatedVelocity { get; private set; }
    public float CurrentSteerAngle { get; private set; }

    private readonly List<Snapshot> buffer = new List<Snapshot>(32);
    private NetworkIdentity identity;
    private Vector3 lastPos;

    private void Awake()
    {
        identity = GetComponent<NetworkIdentity>();
        lastPos = transform.position;
    }

    /// <summary>Called from the car's ClientRpc.</summary>
    public void OnReceiveSnapshotFromServer(Vector3 pos, Quaternion rot, float steer, double serverTime)
    {
        if (identity != null && identity.isLocalPlayer) return;

        if (!useSmoothing)
        {
            transform.SetPositionAndRotation(pos, rot);
            CurrentSteerAngle = steer;
            return;
        }

        // teleport / respawn: drop old data and snap
        if (buffer.Count > 0)
        {
            Vector3 last = buffer[buffer.Count - 1].position;
            if ((last - pos).sqrMagnitude > teleportDistance * teleportDistance)
            {
                buffer.Clear();
                transform.SetPositionAndRotation(pos, rot);
                lastPos = pos;
                EstimatedVelocity = Vector3.zero;
            }
        }

        var snap = new Snapshot { position = pos, rotation = rot, steer = steer, timestamp = serverTime };

        // keep the buffer sorted by time (unreliable channel can reorder packets)
        int index = buffer.Count;
        while (index > 0 && buffer[index - 1].timestamp > serverTime) index--;
        buffer.Insert(index, snap);

        while (buffer.Count > maxBuffer) buffer.RemoveAt(0);
    }

    private void Update()
    {
        if (identity.isLocalPlayer) return;   // the owner is driven by physics; the host also smooths OTHER players

        if (useSmoothing) Smooth();
        TrackVelocity();
    }

    private void Smooth()
    {
        int count = buffer.Count;
        if (count == 0) return;

        if (count == 1)
        {
            Apply(buffer[0].position, buffer[0].rotation, buffer[0].steer);
            return;
        }

        double renderTime = NetworkTime.time - interpolationDelay;

        while (buffer.Count > 2 && buffer[1].timestamp <= renderTime)
            buffer.RemoveAt(0);

        Snapshot a = buffer[0];
        Snapshot b = buffer[1];

        if (renderTime <= a.timestamp)
        {
            Apply(a.position, a.rotation, a.steer);
        }
        else if (renderTime <= b.timestamp)
        {
            double span = b.timestamp - a.timestamp;
            float t = span > 1e-6 ? (float)((renderTime - a.timestamp) / span) : 1f;
            Apply(Vector3.Lerp(a.position, b.position, t),
                  Quaternion.Slerp(a.rotation, b.rotation, t),
                  Mathf.Lerp(a.steer, b.steer, t));
        }
        else
        {
            // ran out of data -> short extrapolation from the last two snapshots
            Snapshot last = buffer[buffer.Count - 1];
            Snapshot prev = buffer[buffer.Count - 2];
            double dt = last.timestamp - prev.timestamp;
            Vector3 vel = dt > 1e-6 ? (last.position - prev.position) / (float)dt : Vector3.zero;
            vel = Vector3.ClampMagnitude(vel, 40f);
            float ahead = (float)System.Math.Min(renderTime - last.timestamp, extrapolationTimeout);
            Apply(last.position + vel * ahead, last.rotation, last.steer);
        }
    }

    private void Apply(Vector3 pos, Quaternion rot, float steer)
    {
        transform.SetPositionAndRotation(pos, rot);
        CurrentSteerAngle = steer;
    }

    private void TrackVelocity()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        Vector3 v = (transform.position - lastPos) / dt;
        lastPos = transform.position;
        if (v.sqrMagnitude > 60f * 60f) v = EstimatedVelocity;   // ignore snaps

        EstimatedVelocity = Vector3.Lerp(EstimatedVelocity, v, 1f - Mathf.Exp(-12f * dt));
    }
}
