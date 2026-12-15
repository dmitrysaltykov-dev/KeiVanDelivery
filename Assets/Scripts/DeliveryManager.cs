using System.Collections;
using System.Collections.Generic;
using Mirror;
using UnityEngine;

/// <summary>
/// Lives in the scene (needs a NetworkIdentity). All logic runs on the server only:
/// generates orders, keeps the board, stores per-player progress.
/// Players talk to it through PlayerDelivery commands.
/// </summary>
public class DeliveryManager : NetworkBehaviour
{
    public static DeliveryManager Instance { get; private set; }

    [Header("Generation Settings")]
    public int maxOrders = 8;                 // max UNTAKEN orders on the board
    public float generationInterval = 4f;
    [Tooltip("Pickup and drop-off will be at least this far apart (world units)")]
    public float minTripDistance = 40f;
    public List<OrderPool> orderPools = new List<OrderPool>();
    public SpawnPointManager spawnPointManager;

    private readonly List<OrderData> orders = new List<OrderData>();
    private readonly Dictionary<int, PlayerProgress> progressByConn = new Dictionary<int, PlayerProgress>();

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else if (Instance != this) Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        for (int i = 0; i < 3; i++) TryGenerateOrder(false);   // board is not empty at start
        StartCoroutine(GenerateOrdersRoutine());
    }

    public override void OnStopServer()
    {
        StopAllCoroutines();
        orders.Clear();
        progressByConn.Clear();
    }

    private IEnumerator GenerateOrdersRoutine()
    {
        var wait = new WaitForSeconds(generationInterval);
        while (true)
        {
            yield return wait;
            TryGenerateOrder(true);
        }
    }

    // ------------------------------------------------------------------ generation

    private bool TryGenerateOrder(bool broadcast)
    {
        int untaken = 0;
        foreach (var o in orders) if (!o.isTaken) untaken++;
        if (untaken >= maxOrders) return false;

        if (orderPools == null || orderPools.Count == 0) return false;
        if (spawnPointManager == null) return false;

        OrderPool pool = orderPools[Random.Range(0, orderPools.Count)];
        if (pool == null || pool.descriptions == null || pool.descriptions.Count == 0) return false;

        Transform pickup = RandomPoint(spawnPointManager.pickupPoints);
        if (pickup == null) return false;

        // choose a drop point that is far enough (max 20 attempts -> no infinite loops)
        Transform drop = null;
        float best = -1f;
        for (int i = 0; i < 20; i++)
        {
            Transform c = RandomPoint(spawnPointManager.dropPoints);
            if (c == null) continue;
            float d = FlatDistance(c.position, pickup.position);
            if (d > best) { best = d; drop = c; }
            if (d >= minTripDistance) break;
        }
        if (drop == null || best < 1f) return false;

        var order = new OrderData
        {
            id = System.Guid.NewGuid().ToString(),
            type = pool.orderType,
            description = Pick(pool.descriptions, "Delivery"),
            rewardMoney = Pick(pool.moneyValues, 50),
            rewardExp = Pick(pool.expValues, 5),
            timeLimitSeconds = pool.hasTimeLimit ? Pick(pool.timeLimitValues, 120f) : 0f,
            requiredLevel = OrderData.RequiredLevelFor(pool.orderType),
            pickupPosition = pickup.position,
            dropPosition = drop.position
        };

        orders.Add(order);
        if (broadcast) BroadcastBoard();
        return true;
    }

    private static T Pick<T>(List<T> list, T fallback)
    {
        return (list == null || list.Count == 0) ? fallback : list[Random.Range(0, list.Count)];
    }

    private static Transform RandomPoint(List<Transform> points)
    {
        if (points == null || points.Count == 0) return null;
        return points[Random.Range(0, points.Count)];
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0; b.y = 0;
        return Vector3.Distance(a, b);
    }

    // ------------------------------------------------------------------ board

    public string GetBoardJson()
    {
        return JsonUtility.ToJson(new OrderListWrapper { orders = orders.FindAll(o => !o.isTaken) });
    }

    /// <summary>Sends the current list of free orders to every connected player.</summary>
    public void BroadcastBoard()
    {
        string json = GetBoardJson();
        foreach (var conn in NetworkServer.connections.Values)
        {
            if (conn == null || conn.identity == null) continue;
            var pd = conn.identity.GetComponent<PlayerDelivery>();
            if (pd != null) pd.TargetReceiveOrders(json);
        }
    }

    public OrderData TryTake(PlayerDelivery player, string orderId, out string error)
    {
        error = null;
        OrderData order = orders.Find(o => o.id == orderId);
        if (order == null) { error = "This order is no longer available"; return null; }
        if (order.isTaken) { error = "Somebody already took this order"; return null; }

        PlayerProgress progress = GetProgress(player.connectionToClient);
        if (progress.level < order.requiredLevel)
        {
            error = "Requires level " + order.requiredLevel;
            return null;
        }

        order.isTaken = true;
        order.takenByConnId = player.connectionToClient.connectionId;
        BroadcastBoard();
        return order;
    }

    /// <summary>Order goes back to the board (player cancelled or disconnected).</summary>
    public void ReleaseOrder(OrderData order)
    {
        if (order == null || !orders.Contains(order)) return;
        order.isTaken = false;
        order.takenByConnId = -1;
        BroadcastBoard();
    }

    /// <summary>Order is gone for good (completed or failed).</summary>
    public void RemoveOrder(OrderData order)
    {
        if (order != null && orders.Remove(order)) BroadcastBoard();
    }

    // ------------------------------------------------------------------ progress

    public static int ExpForNextLevel(int level)
    {
        return Mathf.Max(1, level) * 10;
    }

    public PlayerProgress GetProgress(NetworkConnectionToClient conn)
    {
        if (!progressByConn.TryGetValue(conn.connectionId, out PlayerProgress p))
        {
            p = new PlayerProgress();
            progressByConn[conn.connectionId] = p;
        }
        return p;
    }

    /// <returns>true if the player gained a level</returns>
    public bool AddReward(PlayerProgress p, int money, int exp)
    {
        p.money += money;
        p.exp += exp;
        bool levelUp = false;
        while (p.exp >= ExpForNextLevel(p.level))
        {
            p.exp -= ExpForNextLevel(p.level);
            p.level++;
            levelUp = true;
        }
        return levelUp;
    }
}

[System.Serializable]
public class OrderListWrapper
{
    public List<OrderData> orders;
}

[System.Serializable]
public class PlayerProgress
{
    public int money;
    public int level = 1;
    public int exp;
}
