using UnityEngine;
using System.Collections.Generic;

public class SpawnPointManager : MonoBehaviour
{
    public List<Transform> pickupPoints;
    public List<Transform> dropPoints;

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.green;
        foreach (var p in pickupPoints)
            if (p) Gizmos.DrawWireSphere(p.position, 0.5f);
        Gizmos.color = Color.red;
        foreach (var p in dropPoints)
            if (p) Gizmos.DrawWireSphere(p.position, 0.5f);
    }
}