using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "OrderPool", menuName = "Delivery/OrderPool", order = 1)]
public class OrderPool : ScriptableObject
{
    public OrderData.OrderType orderType;
    public List<string> descriptions;
    public List<int> moneyValues;
    public List<int> expValues;
    public bool hasTimeLimit;
    public List<float> timeLimitValues;
}