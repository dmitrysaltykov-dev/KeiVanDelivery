using System;
using UnityEngine;

[Serializable]
public class OrderData
{
    public string id;
    public OrderType type;
    public string description;
    public int rewardMoney;
    public int rewardExp;
    public int requiredLevel = 1;
    public float timeLimitSeconds;          // 0 = no limit
    public Vector3 pickupPosition;
    public Vector3 dropPosition;

    // Server-only state (JsonUtility ignores [NonSerialized])
    [NonSerialized] public bool isTaken;
    [NonSerialized] public int takenByConnId = -1;

    public enum OrderType
    {
        Basic,
        Fragile,
        Urgent
    }

    public static int RequiredLevelFor(OrderType type)
    {
        switch (type)
        {
            case OrderType.Fragile: return 2;
            case OrderType.Urgent: return 3;
            default: return 1;
        }
    }
}
