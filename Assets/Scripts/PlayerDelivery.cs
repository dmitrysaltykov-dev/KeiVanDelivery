using Mirror;
using UnityEngine;

public enum DeliveryStage { None = 0, ToPickup = 1, ToDrop = 2 }

/// <summary>
/// Per-player delivery logic.
/// SERVER decides everything (pickup/drop detection by distance, timers, damage, rewards).
/// The owning CLIENT only receives state through TargetRpc and shows it (markers, HUD).
/// </summary>
[RequireComponent(typeof(PlayerCarController))]
public class PlayerDelivery : NetworkBehaviour
{
    public static PlayerDelivery Local { get; private set; }

    [Header("Markers (visual only, local to the owner)")]
    public GameObject pickupMarkerPrefab;
    public GameObject dropMarkerPrefab;
    public AudioClip rewardSound;

    [Header("Rules")]
    [Tooltip("How close (world units, flat) the car must be to pickup / drop point")]
    public float zoneRadius = 8f;
    public float fragileImpactThreshold = 4f;   // m/s of relative velocity
    public float fragileDamagePerUnit = 6f;     // % cargo damage per m/s above threshold
    public float impactCooldown = 0.3f;

    // Synced to everybody (name tags, player list)
    [SyncVar] public string nickname = "";
    [SyncVar] public int syncedLevel = 1;
    [SyncVar] public int syncedMoney;
    [SyncVar] public int syncedStage;           // DeliveryStage as int

    public PlayerCarController Car { get; private set; }

    // ---------- owner-client state (read by GameUI)
    public int Money { get; private set; }
    public int Level { get; private set; } = 1;
    public int Exp { get; private set; }
    public OrderData ClientOrder { get; private set; }
    public DeliveryStage ClientStage { get; private set; }
    public float ClientIntegrity { get; private set; } = 100f;
    public float ClientTimeLeft
    {
        get
        {
            if (ClientOrder == null || ClientOrder.timeLimitSeconds <= 0f) return -1f;
            return Mathf.Max(0f, clientDeadline - Time.time);
        }
    }
    private float clientDeadline;
    private GameObject pickupMarker, dropMarker;

    // ---------- server state
    private OrderData serverOrder;
    private DeliveryStage serverStage;
    private float serverTimeLeft;
    private float serverIntegrity = 100f;
    private float lastImpactTime = -10f;

    // =================================================================== lifecycle

    private void Awake()
    {
        Car = GetComponent<PlayerCarController>();
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        if (GetComponent<PlayerNameTag>() == null) gameObject.AddComponent<PlayerNameTag>();
    }

    public override void OnStartLocalPlayer()
    {
        base.OnStartLocalPlayer();
        Local = this;

        string nick = PlayerSettings.nickname;
        Money = PlayerPrefs.GetInt("Money_" + nick, 0);
        Level = Mathf.Max(1, PlayerPrefs.GetInt("Level_" + nick, 1));
        Exp = PlayerPrefs.GetInt("Exp_" + nick, 0);

        CmdInit(nick, Money, Level, Exp);
        CmdRequestOrders();
    }

    public override void OnStopServer()
    {
        // player left while carrying an order -> give it back to the board
        if (serverOrder != null && DeliveryManager.Instance != null)
            DeliveryManager.Instance.ReleaseOrder(serverOrder);
        serverOrder = null;
    }

    private void OnDestroy()
    {
        if (Local == this) Local = null;
        ClearMarkers();
    }

    private void Update()
    {
        if (isServer) ServerTick();
    }

    // =================================================================== SERVER

    private void ServerTick()
    {
        if (serverOrder == null) return;

        if (serverOrder.timeLimitSeconds > 0f)
        {
            serverTimeLeft -= Time.deltaTime;
            if (serverTimeLeft <= 0f) { FailOrder("Time is up!"); return; }
        }

        Vector3 pos = Car.NetPosition;

        if (serverStage == DeliveryStage.ToPickup &&
            FlatDistance(pos, serverOrder.pickupPosition) <= zoneRadius)
        {
            serverStage = DeliveryStage.ToDrop;
            syncedStage = (int)serverStage;
            TargetStageChanged((int)serverStage);
            TargetNotify("Package picked up - head to the drop-off!", 1);
        }
        else if (serverStage == DeliveryStage.ToDrop &&
                 FlatDistance(pos, serverOrder.dropPosition) <= zoneRadius)
        {
            CompleteOrder();
        }
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0; b.y = 0;
        return Vector3.Distance(a, b);
    }

    private void BeginOrder(OrderData order)
    {
        serverOrder = order;
        serverStage = DeliveryStage.ToPickup;
        serverTimeLeft = order.timeLimitSeconds;
        serverIntegrity = 100f;
        syncedStage = (int)serverStage;
        TargetOrderStarted(JsonUtility.ToJson(order), (int)serverStage);
    }

    private void EndOrderServer()
    {
        serverOrder = null;
        serverStage = DeliveryStage.None;
        syncedStage = 0;
    }

    private void CompleteOrder()
    {
        var mgr = DeliveryManager.Instance;
        OrderData order = serverOrder;
        PlayerProgress p = mgr.GetProgress(connectionToClient);

        float mult = 1f;
        if (order.type == OrderData.OrderType.Fragile)
            mult *= Mathf.Lerp(0.4f, 1f, serverIntegrity / 100f);

        bool fast = order.timeLimitSeconds > 0f && serverTimeLeft > order.timeLimitSeconds * 0.5f;
        if (fast) mult *= 1.25f;

        int money = Mathf.RoundToInt(order.rewardMoney * mult);
        bool levelUp = mgr.AddReward(p, money, order.rewardExp);

        mgr.RemoveOrder(order);
        EndOrderServer();
        SyncProgress(p);
        TargetOrderCompleted(money, order.rewardExp, levelUp ? p.level : 0, fast);
    }

    private void FailOrder(string reason)
    {
        if (serverOrder == null) return;
        if (DeliveryManager.Instance != null) DeliveryManager.Instance.RemoveOrder(serverOrder);
        EndOrderServer();
        TargetOrderFailed(reason);
    }

    private void SyncProgress(PlayerProgress p)
    {
        syncedLevel = p.level;
        syncedMoney = p.money;
        TargetProgress(p.money, p.level, p.exp);
    }

    private static string SanitizeNick(string n)
    {
        if (string.IsNullOrWhiteSpace(n)) return "Player";
        n = n.Replace("<", "").Replace(">", "").Trim();
        if (n.Length > 16) n = n.Substring(0, 16);
        return n.Length == 0 ? "Player" : n;
    }

    // =================================================================== COMMANDS (client -> server)

    [Command]
    public void CmdInit(string nick, int money, int level, int exp)
    {
        if (DeliveryManager.Instance == null) return;
        nickname = SanitizeNick(nick);

        // NOTE: progress is stored on the client (PlayerPrefs) and trusted here.
        // Fine for a prototype; for production move the save to the server.
        PlayerProgress p = DeliveryManager.Instance.GetProgress(connectionToClient);
        p.money = Mathf.Max(0, money);
        p.level = Mathf.Clamp(level, 1, 99);
        p.exp = Mathf.Clamp(exp, 0, DeliveryManager.ExpForNextLevel(p.level) - 1);
        SyncProgress(p);
    }

    [Command]
    public void CmdRequestOrders()
    {
        if (DeliveryManager.Instance == null) return;
        TargetReceiveOrders(DeliveryManager.Instance.GetBoardJson());
    }

    [Command]
    public void CmdTakeOrder(string orderId)
    {
        var mgr = DeliveryManager.Instance;
        if (mgr == null) return;
        if (serverOrder != null)
        {
            TargetNotify("Finish or cancel your current order first", 2);
            return;
        }

        OrderData order = mgr.TryTake(this, orderId, out string error);
        if (order == null)
        {
            TargetNotify(error ?? "Cannot take this order", 2);
            return;
        }
        BeginOrder(order);
    }

    [Command]
    public void CmdCancelOrder()
    {
        if (serverOrder == null) return;
        DeliveryManager.Instance?.ReleaseOrder(serverOrder);
        EndOrderServer();
        TargetOrderCancelled();
    }

    [Command]
    public void CmdReportImpact(float magnitude)
    {
        if (serverOrder == null || serverOrder.type != OrderData.OrderType.Fragile) return;
        if (serverStage == DeliveryStage.None) return;
        if (Time.time - lastImpactTime < impactCooldown) return;
        lastImpactTime = Time.time;

        magnitude = Mathf.Clamp(magnitude, 0f, 40f);
        if (magnitude < fragileImpactThreshold) return;

        serverIntegrity -= (magnitude - fragileImpactThreshold) * fragileDamagePerUnit;
        if (serverIntegrity <= 0f)
        {
            serverIntegrity = 0f;
            FailOrder("The cargo was destroyed!");
            return;
        }
        TargetIntegrity(serverIntegrity);
    }

    // =================================================================== TARGET RPCs (server -> owner)

    [TargetRpc]
    public void TargetReceiveOrders(string json)
    {
        var wrapper = JsonUtility.FromJson<OrderListWrapper>(json);
        GameUI.Instance?.SetOrders(wrapper != null ? wrapper.orders : null);
    }

    [TargetRpc]
    private void TargetOrderStarted(string orderJson, int stage)
    {
        ClientOrder = JsonUtility.FromJson<OrderData>(orderJson);
        ClientStage = (DeliveryStage)stage;
        ClientIntegrity = 100f;
        clientDeadline = Time.time + ClientOrder.timeLimitSeconds;
        ShowMarkerForStage();
        GameUI.Instance?.OnOrderChanged(true);
        GameUI.Instance?.Toast("Order accepted - go to the pickup point", 0);
    }

    [TargetRpc]
    private void TargetStageChanged(int stage)
    {
        ClientStage = (DeliveryStage)stage;
        ShowMarkerForStage();
    }

    [TargetRpc]
    private void TargetIntegrity(float value)
    {
        ClientIntegrity = value;
        GameUI.Instance?.Toast("Cargo damaged! Integrity " + Mathf.RoundToInt(value) + "%", 2);
    }

    [TargetRpc]
    private void TargetOrderCompleted(int money, int exp, int newLevel, bool fast)
    {
        ClearClientOrder();
        if (rewardSound != null) AudioSource.PlayClipAtPoint(rewardSound, transform.position);
        GameUI.Instance?.Banner("DELIVERED", "+$" + money + "    +" + exp + " XP" + (fast ? "    FAST BONUS" : ""), 1);
        if (newLevel > 0)
            GameUI.Instance?.Toast("LEVEL UP! You are now level " + newLevel + " - new orders unlocked", 1);
    }

    [TargetRpc]
    private void TargetOrderFailed(string reason)
    {
        ClearClientOrder();
        GameUI.Instance?.Banner("ORDER FAILED", reason, 2);
    }

    [TargetRpc]
    private void TargetOrderCancelled()
    {
        ClearClientOrder();
        GameUI.Instance?.Toast("Order cancelled", 0);
    }

    [TargetRpc]
    private void TargetProgress(int money, int level, int exp)
    {
        Money = money; Level = level; Exp = exp;
        string nick = PlayerSettings.nickname;
        PlayerPrefs.SetInt("Money_" + nick, money);
        PlayerPrefs.SetInt("Level_" + nick, level);
        PlayerPrefs.SetInt("Exp_" + nick, exp);
        PlayerPrefs.Save();
        GameUI.Instance?.OnOrderChanged(false);   // lock state of rows may have changed
    }

    [TargetRpc]
    public void TargetNotify(string message, int kind)
    {
        GameUI.Instance?.Toast(message, kind);
    }

    // =================================================================== client helpers

    private void OnCollisionEnter(Collision collision)
    {
        if (!isLocalPlayer) return;
        if (ClientOrder == null || ClientOrder.type != OrderData.OrderType.Fragile) return;
        if (ClientStage == DeliveryStage.None) return;

        float impact = collision.relativeVelocity.magnitude;
        if (impact > fragileImpactThreshold) CmdReportImpact(impact);
    }

    private void ClearClientOrder()
    {
        ClientOrder = null;
        ClientStage = DeliveryStage.None;
        ClientIntegrity = 100f;
        ClearMarkers();
        GameUI.Instance?.OnOrderChanged(false);
    }

    private void ShowMarkerForStage()
    {
        ClearMarkers();
        if (ClientOrder == null) return;

        if (ClientStage == DeliveryStage.ToPickup)
            pickupMarker = SpawnMarker(pickupMarkerPrefab, ClientOrder.pickupPosition, ZoneType.Pickup);
        else if (ClientStage == DeliveryStage.ToDrop)
            dropMarker = SpawnMarker(dropMarkerPrefab, ClientOrder.dropPosition, ZoneType.Dropoff);
    }

    private GameObject SpawnMarker(GameObject prefab, Vector3 position, ZoneType type)
    {
        GameObject go;
        if (prefab != null)
        {
            go = Instantiate(prefab, position, Quaternion.identity);
        }
        else
        {
            // fallback beacon so the game works even if the prefab is not assigned
            go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            var col = go.GetComponent<Collider>();
            if (col) Destroy(col);
            go.transform.position = position + Vector3.up * 10f;
            go.transform.localScale = new Vector3(zoneRadius * 2f, 10f, zoneRadius * 2f);
            Color c = type == ZoneType.Pickup ? new Color(1f, 0.72f, 0.18f, 0.3f) : new Color(0.3f, 0.8f, 0.5f, 0.3f);
            var mat = new Material(Shader.Find("Sprites/Default")) { color = c };
            go.GetComponent<Renderer>().sharedMaterial = mat;
        }

        var zone = go.GetComponent<DeliveryZone>();
        if (zone != null)
        {
            zone.zoneType = type;
            zone.associatedOrderId = ClientOrder.id;
        }
        return go;
    }

    private void ClearMarkers()
    {
        if (pickupMarker) Destroy(pickupMarker);
        if (dropMarker) Destroy(dropMarker);
        pickupMarker = null;
        dropMarker = null;
    }
}
