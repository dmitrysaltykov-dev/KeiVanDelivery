using UnityEngine;

public class OrderMarker : MonoBehaviour
{
    private PlayerDelivery owner;

    public void SetOwner(PlayerDelivery player)
    {
        owner = player;
    }
}