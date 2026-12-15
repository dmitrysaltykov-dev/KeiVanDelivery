using UnityEngine;

public enum ZoneType { Pickup, Dropoff }

/// <summary>
/// Pickup / drop-off markers are now VISUAL ONLY.
/// The server detects arrival by distance (PlayerDelivery.zoneRadius), so wrong trigger
/// colliders on the marker prefab can no longer break deliveries.
/// Keep this component on your existing marker prefabs: it just spins and bobs the marker.
/// </summary>
public class DeliveryZone : MonoBehaviour
{
    public ZoneType zoneType;
    public string associatedOrderId;

    [Header("Visual")]
    public float spinSpeed = 45f;
    public float bobHeight = 0.3f;
    public float bobSpeed = 2f;

    private Vector3 basePosition;

    private void Start()
    {
        basePosition = transform.position;
    }

    private void Update()
    {
        transform.Rotate(0f, spinSpeed * Time.deltaTime, 0f, Space.World);
        transform.position = basePosition + Vector3.up * (Mathf.Sin(Time.time * bobSpeed) * bobHeight);
    }
}
