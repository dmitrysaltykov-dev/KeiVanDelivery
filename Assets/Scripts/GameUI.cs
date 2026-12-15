using System;
using System.Collections.Generic;
using System.Text;
using Mirror;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// One script = the whole UI (main menu, HUD, orders board, pause menu, toasts).
/// Everything is built from code at startup, so there is nothing to assemble in the editor:
/// just put this component on an empty GameObject in the scene.
/// Replaces: LobbyUI, HUDManager, OrderUI, OrderRow, NetworkUIController.
/// UI text is ASCII/English on purpose (the default TMP font has no Cyrillic).
/// </summary>
public class GameUI : MonoBehaviour
{
    public static GameUI Instance { get; private set; }

    [Header("Settings")]
    [Tooltip("Multiply world units to get the 'meters' shown in the UI")]
    public float distanceScale = 1f;
    public string gameTitle = "KEI COURIER";
    public string defaultAddress = "localhost";
    public float connectTimeout = 10f;

    // ---------------------------------------------------------------- palette
    private static readonly Color PanelColor = new Color(0.10f, 0.13f, 0.19f, 0.95f);
    private static readonly Color PanelDark = new Color(0.06f, 0.08f, 0.12f, 0.90f);
    private static readonly Color FieldColor = new Color(0.04f, 0.06f, 0.09f, 1f);
    private static readonly Color RowColor = new Color(0.15f, 0.19f, 0.27f, 1f);
    private static readonly Color Accent = new Color(1f, 0.72f, 0.18f, 1f);
    private static readonly Color Good = new Color(0.30f, 0.80f, 0.50f, 1f);
    private static readonly Color Bad = new Color(0.93f, 0.33f, 0.33f, 1f);
    private static readonly Color Blue = new Color(0.36f, 0.62f, 1f, 1f);
    private static readonly Color TextMain = new Color(0.94f, 0.96f, 0.99f, 1f);
    private static readonly Color TextMuted = new Color(0.62f, 0.68f, 0.78f, 1f);
    private static readonly Color Dark = new Color(0.07f, 0.09f, 0.13f, 1f);

    private struct Bar { public RectTransform fill; public Image fillImg; }
    private class ToastItem { public RectTransform rt; public CanvasGroup cg; public float life; }

    // ---------------------------------------------------------------- state
    private RectTransform root;
    private Sprite round, pill, arrowSprite;
    private readonly Dictionary<CanvasGroup, float> fades = new Dictionary<CanvasGroup, float>();

    // menu
    private CanvasGroup menuGroup;
    private TMP_InputField nickInput, addressInput;
    private Button hostBtn, joinBtn;
    private TMP_Text statusLabel;
    private string statusMessage = "";
    private float connectStart;
    private bool userDisconnect;

    // hud
    private CanvasGroup hudGroup, navGroup, orderCardGroup;
    private TMP_Text moneyLabel, levelLabel, expLabel;
    private Bar expBar;
    private TMP_Text orderTitle, orderTypeLabel, stageLabel, timeValue, cargoValue;
    private Image orderTypeChip;
    private GameObject timeGroupGO, cargoGroupGO;
    private Bar timeBar, cargoBar;
    private RectTransform arrowRt;
    private Image arrowImg;
    private TMP_Text distLabel, targetLabel, speedLabel;
    private RectTransform playersCard;
    private TMP_Text playersNames, playersInfo;
    private RectTransform toastRoot;
    private readonly List<ToastItem> toasts = new List<ToastItem>();
    private CanvasGroup bannerGroup;
    private TMP_Text bannerTitle, bannerSub;
    private float bannerTimer = 99f;

    private int shownMoney = int.MinValue, shownLevel = int.MinValue, shownExp = int.MinValue, shownSpeed = -1;
    private string shownOrderId;
    private float arrowAngle;
    private float playersTimer, rowsTimer;

    // orders panel
    private CanvasGroup ordersGroup;
    private RectTransform ordersContent;
    private TMP_Text ordersLevelLabel, ordersEmptyLabel;
    private List<OrderData> orders = new List<OrderData>();
    private bool ordersOpen, ordersDirty;
    private class RowRef { public OrderData order; public TMP_Text info; }
    private readonly List<RowRef> rowRefs = new List<RowRef>();

    // pause
    private CanvasGroup pauseGroup;
    private bool pauseOpen;

    // =================================================================== lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        round = MakeRoundedSprite(64, 18);
        pill = MakeRoundedSprite(64, 32);
        arrowSprite = MakeArrowSprite();

        EnsureEventSystem();
        BuildCanvas();
        BuildHud();
        BuildToasts();
        BuildBanner();
        BuildOrdersPanel();
        BuildPause();
        BuildMenu();
    }

    private void Start()
    {
        SetGroup(menuGroup, true, true);
        SetGroup(hudGroup, false, true);
        SetGroup(ordersGroup, false, true);
        SetGroup(pauseGroup, false, true);
    }

    private void OnEnable()
    {
        NetworkClient.OnDisconnectedEvent += OnDisconnected;
    }

    private void OnDisable()
    {
        NetworkClient.OnDisconnectedEvent -= OnDisconnected;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void OnDisconnected()
    {
        if (userDisconnect) statusMessage = "";
        else if (PlayerDelivery.Local == null) statusMessage = "Could not connect to the server.";
        else statusMessage = "Disconnected from the server.";
        userDisconnect = false;
        orders.Clear();
    }

    // =================================================================== public API (called from PlayerDelivery)

    public void SetOrders(List<OrderData> list)
    {
        orders = list ?? new List<OrderData>();
        ordersDirty = true;
    }

    public void OnOrderChanged(bool closePanel)
    {
        if (closePanel) ordersOpen = false;
        ordersDirty = true;
        shownOrderId = null;
    }

    public void Toast(string message, int kind = 0)
    {
        if (toastRoot == null) return;
        Color c = KindColor(kind);

        Image card = Box(toastRoot, "Toast", PanelColor, round);
        var le = card.gameObject.AddComponent<LayoutElement>();
        le.preferredHeight = 54;
        le.preferredWidth = 620;
        var cg = card.gameObject.AddComponent<CanvasGroup>();
        cg.alpha = 0f;
        cg.blocksRaycasts = false;
        AddShadow(card);

        Image stripe = Box(card.transform, "Stripe", c, round);
        stripe.rectTransform.anchorMin = new Vector2(0, 0);
        stripe.rectTransform.anchorMax = new Vector2(0, 1);
        stripe.rectTransform.offsetMin = new Vector2(12, 10);
        stripe.rectTransform.offsetMax = new Vector2(20, -10);

        TMP_Text l = Label(card.transform, message, 22, TextMain, TextAlignmentOptions.MidlineLeft);
        Stretch(l.rectTransform, 36, 0, 16, 0);

        toasts.Add(new ToastItem { rt = card.rectTransform, cg = cg, life = 4.2f });
        while (toasts.Count > 4)
        {
            Destroy(toasts[0].rt.gameObject);
            toasts.RemoveAt(0);
        }
    }

    public void Banner(string title, string subtitle, int kind = 0)
    {
        if (bannerGroup == null) return;
        bannerTitle.text = title;
        bannerTitle.color = KindColor(kind);
        bannerSub.text = subtitle;
        bannerTimer = 0f;
    }

    // =================================================================== Update

    private void Update()
    {
        float dt = Time.unscaledDeltaTime;
        foreach (var kv in fades)
            kv.Key.alpha = Mathf.MoveTowards(kv.Key.alpha, kv.Value, dt * 7f);

        PlayerDelivery pd = PlayerDelivery.Local;
        bool inGame = pd != null;
        if (!inGame) { ordersOpen = false; pauseOpen = false; }

        SetGroup(menuGroup, !inGame);
        SetGroup(hudGroup, inGame);
        SetGroup(ordersGroup, inGame && ordersOpen);
        SetGroup(pauseGroup, inGame && pauseOpen);

        if (!inGame)
        {
            UpdateMenu();
        }
        else
        {
            HandleInput(pd);
            UpdateHud(pd, dt);
            UpdateOrdersPanel(pd, dt);
        }

        UpdateToasts(dt);
        UpdateBanner(dt);
    }

    private void HandleInput(PlayerDelivery pd)
    {
        if (Input.GetKeyDown(KeyCode.Tab) && !pauseOpen)
        {
            ordersOpen = !ordersOpen;
            if (ordersOpen) { pd.CmdRequestOrders(); ordersDirty = true; }
        }

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (ordersOpen) ordersOpen = false;
            else pauseOpen = !pauseOpen;
        }

        if (Input.GetKeyDown(KeyCode.X) && !ordersOpen && !pauseOpen && pd.ClientOrder != null)
            pd.CmdCancelOrder();
    }

    // =================================================================== menu logic

    private void UpdateMenu()
    {
        bool connecting = NetworkClient.active;
        hostBtn.interactable = !connecting;
        joinBtn.interactable = !connecting;

        if (connecting)
        {
            statusLabel.color = TextMuted;
            statusLabel.text = NetworkServer.active ? "Starting server..." : "Connecting...";

            if (!NetworkServer.active && Time.unscaledTime - connectStart > connectTimeout)
            {
                NetworkManager.singleton.StopClient();
                statusMessage = "Connection timed out.";
            }
        }
        else
        {
            statusLabel.color = Bad;
            statusLabel.text = statusMessage;
        }
    }

    private bool ApplyNetworkSettings()
    {
        if (NetworkManager.singleton == null)
        {
            statusMessage = "NetworkManager not found in the scene.";
            return false;
        }

        string nick = nickInput.text.Replace("<", "").Replace(">", "").Trim();
        if (nick.Length == 0) nick = "Player";
        PlayerSettings.nickname = nick;
        PlayerPrefs.SetString("Nickname", nick);
        statusMessage = "";
        return true;
    }

    private void OnHostClicked()
    {
        if (!ApplyNetworkSettings()) return;
        connectStart = Time.unscaledTime;
        NetworkManager.singleton.StartHost();
    }

    private void OnJoinClicked()
    {
        if (!ApplyNetworkSettings()) return;
        string address = addressInput.text.Trim();
        if (address.Length == 0) address = "localhost";
        NetworkManager.singleton.networkAddress = address;
        connectStart = Time.unscaledTime;
        NetworkManager.singleton.StartClient();
    }

    private void OnDisconnectClicked()
    {
        userDisconnect = true;
        pauseOpen = false;
        var nm = NetworkManager.singleton;
        if (nm == null) return;

        if (NetworkServer.active && NetworkClient.isConnected) nm.StopHost();
        else if (NetworkClient.active) nm.StopClient();
        else if (NetworkServer.active) nm.StopServer();
    }

    // =================================================================== HUD update

    private void UpdateHud(PlayerDelivery pd, float dt)
    {
        // --- stats
        if (pd.Money != shownMoney) { shownMoney = pd.Money; moneyLabel.text = "$ " + shownMoney.ToString("N0"); }
        if (pd.Level != shownLevel) { shownLevel = pd.Level; levelLabel.text = "LV " + shownLevel; }
        if (pd.Exp != shownExp || expLabel.text.Length == 0)
        {
            shownExp = pd.Exp;
            int need = DeliveryManager.ExpForNextLevel(pd.Level);
            expLabel.text = "EXP " + pd.Exp + " / " + need;
            SetBar(expBar, (float)pd.Exp / need);
        }

        // --- speed
        int speed = Mathf.RoundToInt(pd.Car != null ? pd.Car.SpeedKmh : 0f);
        if (speed != shownSpeed) { shownSpeed = speed; speedLabel.text = speed.ToString(); }

        // --- active order card
        OrderData o = pd.ClientOrder;
        SetGroup(orderCardGroup, o != null);
        if (o != null)
        {
            if (shownOrderId != o.id)
            {
                shownOrderId = o.id;
                orderTitle.text = o.description;
                orderTypeLabel.text = o.type.ToString().ToUpper();
                orderTypeChip.color = TypeColor(o.type);
                timeGroupGO.SetActive(o.timeLimitSeconds > 0f);
                cargoGroupGO.SetActive(o.type == OrderData.OrderType.Fragile);
            }

            bool toPickup = pd.ClientStage == DeliveryStage.ToPickup;
            stageLabel.text = toPickup ? "Go to the PICKUP point" : "Deliver to the DROP-OFF";
            stageLabel.color = toPickup ? Accent : Good;

            if (o.timeLimitSeconds > 0f)
            {
                float left = pd.ClientTimeLeft;
                float frac = Mathf.Clamp01(left / o.timeLimitSeconds);
                timeValue.text = FormatTime(left);
                SetBar(timeBar, frac);
                timeBar.fillImg.color = Color.Lerp(Bad, Good, Mathf.Clamp01(frac * 1.6f));
            }
            if (o.type == OrderData.OrderType.Fragile)
            {
                float integrity = Mathf.Clamp01(pd.ClientIntegrity / 100f);
                cargoValue.text = Mathf.RoundToInt(pd.ClientIntegrity) + "%";
                SetBar(cargoBar, integrity);
                cargoBar.fillImg.color = Color.Lerp(Bad, Good, integrity);
            }
        }

        // --- navigation arrow
        bool hasTarget = o != null && pd.ClientStage != DeliveryStage.None;
        SetGroup(navGroup, hasTarget);
        if (hasTarget)
        {
            Vector3 target = pd.ClientStage == DeliveryStage.ToPickup ? o.pickupPosition : o.dropPosition;
            Vector3 to = target - pd.transform.position;
            to.y = 0f;

            Transform reference = Camera.main != null ? Camera.main.transform : pd.transform;
            Vector3 fwd = reference.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.0001f) fwd = pd.transform.forward;

            float angle = Vector3.SignedAngle(fwd, to, Vector3.up);
            arrowAngle = Mathf.LerpAngle(arrowAngle, -angle, 1f - Mathf.Exp(-14f * dt));
            arrowRt.localRotation = Quaternion.Euler(0f, 0f, arrowAngle);

            bool pickup = pd.ClientStage == DeliveryStage.ToPickup;
            arrowImg.color = pickup ? Accent : Good;
            targetLabel.text = pickup ? "PICKUP" : "DROP-OFF";
            targetLabel.color = pickup ? Accent : Good;
            distLabel.text = FormatDist(to.magnitude);
        }

        // --- players list (twice a second is plenty)
        playersTimer -= dt;
        if (playersTimer <= 0f) { playersTimer = 0.5f; RefreshPlayers(); }
    }

    private void RefreshPlayers()
    {
        PlayerDelivery[] all = FindObjectsByType<PlayerDelivery>(FindObjectsSortMode.None);
        Array.Sort(all, (a, b) =>
        {
            int c = b.syncedLevel.CompareTo(a.syncedLevel);
            return c != 0 ? c : b.syncedMoney.CompareTo(a.syncedMoney);
        });

        var names = new StringBuilder();
        var info = new StringBuilder();
        int count = Mathf.Min(all.Length, 8);
        for (int i = 0; i < count; i++)
        {
            PlayerDelivery p = all[i];
            string name = string.IsNullOrEmpty(p.nickname) ? "..." : p.nickname;
            string line = (p.syncedStage != 0 ? "* " : "") + name;
            names.Append(p == PlayerDelivery.Local ? "<color=#FFB82E>" + line + "</color>" : line);
            info.Append("Lv " + p.syncedLevel + "  $" + p.syncedMoney);
            if (i < count - 1) { names.Append('\n'); info.Append('\n'); }
        }
        playersNames.text = names.ToString();
        playersInfo.text = info.ToString();
        playersCard.sizeDelta = new Vector2(330, 56 + count * 25);
    }

    // =================================================================== orders panel

    private void UpdateOrdersPanel(PlayerDelivery pd, float dt)
    {
        if (!ordersOpen) return;

        if (ordersDirty) { RebuildRows(pd); ordersDirty = false; }

        rowsTimer -= dt;
        if (rowsTimer <= 0f)
        {
            rowsTimer = 0.5f;
            foreach (var r in rowRefs) r.info.text = RowInfo(r.order, pd);
        }
    }

    private void RebuildRows(PlayerDelivery pd)
    {
        foreach (Transform child in ordersContent) Destroy(child.gameObject);
        rowRefs.Clear();

        int level = pd.Level;
        bool busy = pd.ClientOrder != null;
        ordersLevelLabel.text = "YOUR LEVEL: " + level;
        ordersEmptyLabel.gameObject.SetActive(orders.Count == 0);

        var sorted = new List<OrderData>(orders);
        sorted.Sort((a, b) =>
        {
            bool la = a.requiredLevel > level, lb = b.requiredLevel > level;
            if (la != lb) return la ? 1 : -1;
            return b.rewardMoney.CompareTo(a.rewardMoney);
        });

        foreach (var o in sorted) BuildRow(o, o.requiredLevel > level, busy, pd);
    }

    private void BuildRow(OrderData o, bool locked, bool busy, PlayerDelivery pd)
    {
        Image row = Box(ordersContent, "Row", RowColor, round);
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = 88;

        Image chip = Box(row.transform, "Chip", locked ? TextMuted : TypeColor(o.type), pill);
        RectTransform cr = chip.rectTransform;
        cr.anchorMin = cr.anchorMax = new Vector2(0, 0.5f);
        cr.pivot = new Vector2(0, 0.5f);
        cr.anchoredPosition = new Vector2(18, 0);
        cr.sizeDelta = new Vector2(108, 34);
        TMP_Text cl = Label(chip.transform, o.type.ToString().ToUpper(), 17, Dark, TextAlignmentOptions.Center, FontStyles.Bold);
        Stretch(cl.rectTransform);

        TMP_Text title = Label(row.transform, o.description, 25, locked ? TextMuted : TextMain, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        title.rectTransform.anchorMin = new Vector2(0, 0.5f);
        title.rectTransform.anchorMax = new Vector2(1, 1);
        title.rectTransform.offsetMin = new Vector2(144, 0);
        title.rectTransform.offsetMax = new Vector2(-330, -8);

        TMP_Text info = Label(row.transform, RowInfo(o, pd), 19, TextMuted, TextAlignmentOptions.MidlineLeft);
        info.rectTransform.anchorMin = new Vector2(0, 0);
        info.rectTransform.anchorMax = new Vector2(1, 0.5f);
        info.rectTransform.offsetMin = new Vector2(144, 8);
        info.rectTransform.offsetMax = new Vector2(-330, 0);
        rowRefs.Add(new RowRef { order = o, info = info });

        TMP_Text money = Label(row.transform, "$" + o.rewardMoney, 32, locked ? TextMuted : Accent, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        RectTransform mr = money.rectTransform;
        mr.anchorMin = mr.anchorMax = new Vector2(1, 0.5f);
        mr.pivot = new Vector2(1, 0);
        mr.anchoredPosition = new Vector2(-168, 0);
        mr.sizeDelta = new Vector2(150, 38);

        TMP_Text xp = Label(row.transform, "+" + o.rewardExp + " XP", 20, TextMuted, TextAlignmentOptions.MidlineRight);
        RectTransform xr = xp.rectTransform;
        xr.anchorMin = xr.anchorMax = new Vector2(1, 0.5f);
        xr.pivot = new Vector2(1, 1);
        xr.anchoredPosition = new Vector2(-168, 0);
        xr.sizeDelta = new Vector2(150, 30);

        string btnText = locked ? "LEVEL " + o.requiredLevel : (busy ? "BUSY" : "TAKE");
        Color btnColor = (locked || busy) ? new Color(0.28f, 0.32f, 0.40f, 1f) : Accent;
        Color btnTextColor = (locked || busy) ? TextMuted : Dark;
        string id = o.id;
        Button btn = MakeButton(row.transform, btnText, btnColor, btnTextColor, () =>
        {
            if (PlayerDelivery.Local != null) PlayerDelivery.Local.CmdTakeOrder(id);
        }, 22);
        RectTransform br = (RectTransform)btn.transform;
        br.anchorMin = br.anchorMax = new Vector2(1, 0.5f);
        br.pivot = new Vector2(1, 0.5f);
        br.anchoredPosition = new Vector2(-18, 0);
        br.sizeDelta = new Vector2(130, 48);
        btn.interactable = !locked && !busy;
    }

    private string RowInfo(OrderData o, PlayerDelivery pd)
    {
        var sb = new StringBuilder();
        if (pd != null)
            sb.Append("Pickup ").Append(FormatDist(Flat(pd.transform.position, o.pickupPosition))).Append(" away  |  ");
        sb.Append("Trip ").Append(FormatDist(Flat(o.pickupPosition, o.dropPosition)));
        if (o.timeLimitSeconds > 0f) sb.Append("  |  ").Append(FormatTime(o.timeLimitSeconds)).Append(" limit");
        return sb.ToString();
    }

    // =================================================================== toasts / banner

    private void UpdateToasts(float dt)
    {
        for (int i = toasts.Count - 1; i >= 0; i--)
        {
            ToastItem t = toasts[i];
            t.life -= dt;
            if (t.life <= 0f)
            {
                Destroy(t.rt.gameObject);
                toasts.RemoveAt(i);
                continue;
            }
            float fadeIn = Mathf.Clamp01((4.2f - t.life) / 0.2f);
            float fadeOut = Mathf.Clamp01(t.life / 0.6f);
            t.cg.alpha = Mathf.Min(fadeIn, fadeOut);
        }
    }

    private void UpdateBanner(float dt)
    {
        bannerTimer += dt;
        float a;
        if (bannerTimer < 0.2f) a = bannerTimer / 0.2f;
        else if (bannerTimer < 2.4f) a = 1f;
        else a = 1f - (bannerTimer - 2.4f) / 0.7f;
        bannerGroup.alpha = Mathf.Clamp01(a);

        float scale = 1f + Mathf.Clamp01(1f - bannerTimer / 0.25f) * 0.15f;   // little "pop"
        bannerGroup.transform.localScale = Vector3.one * scale;
    }

    // =================================================================== BUILD: canvas / menu / hud / panels

    private void EnsureEventSystem()
    {
        if (FindAnyObjectByType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    private void BuildCanvas()
    {
        var go = new GameObject("GameUI_Canvas", typeof(RectTransform));
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        go.AddComponent<GraphicRaycaster>();
        root = (RectTransform)go.transform;
    }

    private void BuildMenu()
    {
        RectTransform rt = NewRect("Menu", root);
        Stretch(rt);
        menuGroup = rt.gameObject.AddComponent<CanvasGroup>();

        Image dim = Box(rt, "Dim", new Color(0.03f, 0.05f, 0.09f, 0.78f), null, true);
        Stretch(dim.rectTransform);

        Image card = Box(rt, "Card", PanelColor, round, true);
        Center(card.rectTransform, 0, 0, 580, 660);
        AddShadow(card);

        Image strip = Box(card.transform, "Strip", Accent, pill);
        TopCenter(strip.rectTransform, 0, 0, 120, 8);

        TMP_Text title = Label(card.transform, gameTitle, 58, Accent, TextAlignmentOptions.Center, FontStyles.Bold);
        TopCenter(title.rectTransform, 0, 44, 520, 72);
        TMP_Text sub = Label(card.transform, "Courier simulator  |  Multiplayer", 22, TextMuted, TextAlignmentOptions.Center);
        TopCenter(sub.rectTransform, 0, 118, 520, 30);

        TMP_Text l1 = Label(card.transform, "NICKNAME", 16, TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        TopCenter(l1.rectTransform, 0, 178, 460, 22);
        nickInput = MakeInput(card.transform, "Enter nickname", PlayerPrefs.GetString("Nickname", PlayerSettings.nickname));
        TopCenter((RectTransform)nickInput.transform, 0, 204, 460, 58);

        TMP_Text l2 = Label(card.transform, "SERVER ADDRESS (to join)", 16, TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        TopCenter(l2.rectTransform, 0, 282, 460, 22);
        addressInput = MakeInput(card.transform, "IP or hostname", defaultAddress);
        addressInput.characterLimit = 64;
        TopCenter((RectTransform)addressInput.transform, 0, 308, 460, 58);

        hostBtn = MakeButton(card.transform, "HOST GAME", Accent, Dark, OnHostClicked, 28);
        TopCenter((RectTransform)hostBtn.transform, 0, 402, 460, 64);
        joinBtn = MakeButton(card.transform, "JOIN GAME", Blue, Dark, OnJoinClicked, 28);
        TopCenter((RectTransform)joinBtn.transform, 0, 480, 460, 64);

        statusLabel = Label(card.transform, "", 20, Bad, TextAlignmentOptions.Center);
        TopCenter(statusLabel.rectTransform, 0, 560, 500, 30);

        TMP_Text foot = Label(card.transform, "Host on one PC, join from another using its IP address.", 16, TextMuted, TextAlignmentOptions.Center);
        TopCenter(foot.rectTransform, 0, 604, 520, 24);
    }

    private void BuildHud()
    {
        RectTransform rt = NewRect("HUD", root);
        Stretch(rt);
        hudGroup = rt.gameObject.AddComponent<CanvasGroup>();
        hudGroup.blocksRaycasts = false;

        // ---------- stats card (top-left)
        Image stats = Box(rt, "Stats", PanelDark, round);
        Corner(stats.rectTransform, new Vector2(0, 1), 24, 24, 380, 124);
        AddShadow(stats);

        moneyLabel = Label(stats.transform, "$ 0", 46, Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        Corner(moneyLabel.rectTransform, new Vector2(0, 1), 20, 10, 240, 58);

        Image chip = Box(stats.transform, "LevelChip", Accent, pill);
        Corner(chip.rectTransform, new Vector2(1, 1), 20, 20, 110, 38);
        levelLabel = Label(chip.transform, "LV 1", 22, Dark, TextAlignmentOptions.Center, FontStyles.Bold);
        Stretch(levelLabel.rectTransform);

        expBar = MakeBar(stats.transform, Blue, out RectTransform expBg);
        Corner(expBg, new Vector2(0, 1), 20, 82, 340, 14);
        expLabel = Label(stats.transform, "", 16, TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        Corner(expLabel.rectTransform, new Vector2(0, 1), 20, 98, 340, 22);

        // ---------- active order card (under stats)
        Image card = Box(rt, "OrderCard", PanelDark, round);
        Corner(card.rectTransform, new Vector2(0, 1), 24, 162, 380, 100);
        AddShadow(card);
        orderCardGroup = card.gameObject.AddComponent<CanvasGroup>();
        var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(18, 18, 14, 14);
        vlg.spacing = 8;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        card.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        RectTransform header = NewRect("Header", card.transform);
        header.gameObject.AddComponent<LayoutElement>().preferredHeight = 34;
        orderTypeChip = Box(header, "TypeChip", Blue, pill);
        orderTypeChip.rectTransform.anchorMin = new Vector2(0, 0.5f);
        orderTypeChip.rectTransform.anchorMax = new Vector2(0, 0.5f);
        orderTypeChip.rectTransform.pivot = new Vector2(0, 0.5f);
        orderTypeChip.rectTransform.sizeDelta = new Vector2(92, 28);
        orderTypeLabel = Label(orderTypeChip.transform, "BASIC", 15, Dark, TextAlignmentOptions.Center, FontStyles.Bold);
        Stretch(orderTypeLabel.rectTransform);
        orderTitle = Label(header, "", 22, TextMain, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        Stretch(orderTitle.rectTransform, 104, 0, 0, 0);

        stageLabel = Label(card.transform, "", 20, Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        stageLabel.gameObject.AddComponent<LayoutElement>().preferredHeight = 26;

        timeGroupGO = MakeBarGroup(card.transform, "TIME LEFT", Good, out timeValue, out timeBar);
        cargoGroupGO = MakeBarGroup(card.transform, "CARGO", Good, out cargoValue, out cargoBar);

        TMP_Text hint = Label(card.transform, "X - cancel order", 15, TextMuted, TextAlignmentOptions.MidlineLeft);
        hint.gameObject.AddComponent<LayoutElement>().preferredHeight = 20;

        // ---------- navigation arrow (top-center)
        RectTransform nav = NewRect("Nav", rt);
        TopCenter(nav, 0, 24, 260, 190);
        navGroup = nav.gameObject.AddComponent<CanvasGroup>();
        Image navBg = Box(nav, "Bg", PanelDark, round);
        Stretch(navBg.rectTransform);
        AddShadow(navBg);

        var arrowGo = new GameObject("Arrow", typeof(RectTransform), typeof(Image));
        arrowGo.transform.SetParent(nav, false);
        arrowRt = (RectTransform)arrowGo.transform;
        TopCenter(arrowRt, 0, 14, 84, 84);
        arrowImg = arrowGo.GetComponent<Image>();
        arrowImg.sprite = arrowSprite;
        arrowImg.color = Accent;
        arrowImg.raycastTarget = false;

        distLabel = Label(nav, "0 m", 38, TextMain, TextAlignmentOptions.Center, FontStyles.Bold);
        TopCenter(distLabel.rectTransform, 0, 104, 240, 46);
        targetLabel = Label(nav, "PICKUP", 18, Accent, TextAlignmentOptions.Center, FontStyles.Bold);
        TopCenter(targetLabel.rectTransform, 0, 150, 240, 26);

        // ---------- players (top-right)
        Image players = Box(rt, "Players", PanelDark, round);
        playersCard = players.rectTransform;
        Corner(playersCard, new Vector2(1, 1), 24, 24, 330, 100);
        AddShadow(players);
        TMP_Text ph = Label(players.transform, "PLAYERS   (* = delivering)", 15, TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        Corner(ph.rectTransform, new Vector2(0, 1), 16, 10, 300, 22);
        playersNames = Label(players.transform, "", 20, TextMain, TextAlignmentOptions.TopLeft);
        Corner(playersNames.rectTransform, new Vector2(0, 1), 16, 38, 180, 220);
        playersInfo = Label(players.transform, "", 20, TextMuted, TextAlignmentOptions.TopRight);
        Corner(playersInfo.rectTransform, new Vector2(1, 1), 16, 38, 130, 220);

        // ---------- speedometer (bottom-right)
        Image speed = Box(rt, "Speed", PanelDark, round);
        Corner(speed.rectTransform, new Vector2(1, 0), 24, 24, 200, 100);
        AddShadow(speed);
        speedLabel = Label(speed.transform, "0", 56, TextMain, TextAlignmentOptions.Center, FontStyles.Bold);
        TopCenter(speedLabel.rectTransform, 0, 6, 190, 64);
        TMP_Text unit = Label(speed.transform, "KM/H", 18, TextMuted, TextAlignmentOptions.Center, FontStyles.Bold);
        TopCenter(unit.rectTransform, 0, 68, 190, 24);

        // ---------- key hints (bottom-left)
        TMP_Text hints = Label(rt, "TAB orders   |   X cancel order   |   R reset car   |   ESC menu", 18, TextMuted, TextAlignmentOptions.MidlineLeft);
        Corner(hints.rectTransform, new Vector2(0, 0), 28, 22, 900, 28);
    }

    private void BuildToasts()
    {
        toastRoot = NewRect("Toasts", root);
        toastRoot.anchorMin = toastRoot.anchorMax = new Vector2(0.5f, 0);
        toastRoot.pivot = new Vector2(0.5f, 0);
        toastRoot.anchoredPosition = new Vector2(0, 120);
        toastRoot.sizeDelta = new Vector2(640, 360);
        var vlg = toastRoot.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.childAlignment = TextAnchor.LowerCenter;
        vlg.spacing = 8;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = false;
        vlg.childForceExpandHeight = false;
    }

    private void BuildBanner()
    {
        RectTransform rt = NewRect("Banner", root);
        TopCenter(rt, 0, 250, 1000, 150);
        bannerGroup = rt.gameObject.AddComponent<CanvasGroup>();
        bannerGroup.blocksRaycasts = false;
        bannerGroup.alpha = 0f;

        bannerTitle = Label(rt, "", 72, Good, TextAlignmentOptions.Center, FontStyles.Bold);
        TopCenter(bannerTitle.rectTransform, 0, 0, 1000, 90);
        bannerSub = Label(rt, "", 32, TextMain, TextAlignmentOptions.Center, FontStyles.Bold);
        TopCenter(bannerSub.rectTransform, 0, 92, 1000, 44);
    }

    private void BuildOrdersPanel()
    {
        RectTransform rt = NewRect("OrdersPanel", root);
        Stretch(rt);
        ordersGroup = rt.gameObject.AddComponent<CanvasGroup>();

        Image dim = Box(rt, "Dim", new Color(0f, 0f, 0f, 0.5f), null, true);
        Stretch(dim.rectTransform);

        Image card = Box(rt, "Card", PanelColor, round, true);
        Center(card.rectTransform, 0, 0, 1040, 740);
        AddShadow(card);

        TMP_Text title = Label(card.transform, "AVAILABLE ORDERS", 40, Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        Corner(title.rectTransform, new Vector2(0, 1), 36, 26, 600, 56);

        Image chip = Box(card.transform, "LevelChip", RowColor, pill);
        Corner(chip.rectTransform, new Vector2(1, 1), 36, 34, 220, 40);
        ordersLevelLabel = Label(chip.transform, "YOUR LEVEL: 1", 20, TextMain, TextAlignmentOptions.Center, FontStyles.Bold);
        Stretch(ordersLevelLabel.rectTransform);

        // scroll area
        RectTransform scrollRt = NewRect("Scroll", card.transform);
        scrollRt.anchorMin = Vector2.zero;
        scrollRt.anchorMax = Vector2.one;
        scrollRt.offsetMin = new Vector2(28, 64);
        scrollRt.offsetMax = new Vector2(-28, -96);
        var scroll = scrollRt.gameObject.AddComponent<ScrollRect>();

        RectTransform viewport = NewRect("Viewport", scrollRt);
        Stretch(viewport);
        viewport.gameObject.AddComponent<RectMask2D>();
        var vpImg = viewport.gameObject.AddComponent<Image>();
        vpImg.color = new Color(0, 0, 0, 0.001f);

        ordersContent = NewRect("Content", viewport);
        ordersContent.anchorMin = new Vector2(0, 1);
        ordersContent.anchorMax = new Vector2(1, 1);
        ordersContent.pivot = new Vector2(0.5f, 1);
        ordersContent.anchoredPosition = Vector2.zero;
        ordersContent.sizeDelta = Vector2.zero;
        var vlg = ordersContent.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 10;
        vlg.padding = new RectOffset(0, 0, 0, 10);
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        ordersContent.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scroll.viewport = viewport;
        scroll.content = ordersContent;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 40f;

        ordersEmptyLabel = Label(scrollRt, "No orders right now - new ones are on the way...", 26, TextMuted, TextAlignmentOptions.Center);
        Stretch(ordersEmptyLabel.rectTransform);

        TMP_Text foot = Label(card.transform, "TAB - close      Higher level unlocks Fragile and Urgent orders", 18, TextMuted, TextAlignmentOptions.MidlineLeft);
        Corner(foot.rectTransform, new Vector2(0, 0), 36, 20, 900, 28);
    }

    private void BuildPause()
    {
        RectTransform rt = NewRect("Pause", root);
        Stretch(rt);
        pauseGroup = rt.gameObject.AddComponent<CanvasGroup>();

        Image dim = Box(rt, "Dim", new Color(0f, 0f, 0f, 0.6f), null, true);
        Stretch(dim.rectTransform);

        Image card = Box(rt, "Card", PanelColor, round, true);
        Center(card.rectTransform, 0, 0, 480, 470);
        AddShadow(card);

        TMP_Text title = Label(card.transform, "PAUSED", 48, Accent, TextAlignmentOptions.Center, FontStyles.Bold);
        TopCenter(title.rectTransform, 0, 30, 400, 64);

        TMP_Text controls = Label(card.transform,
            "W / S  or  Up / Down - drive\nA / D  or  Left / Right - steer\nSPACE - handbrake\nR - reset car\nTAB - orders      X - cancel order",
            19, TextMuted, TextAlignmentOptions.Center);
        TopCenter(controls.rectTransform, 0, 108, 420, 140);

        Button resume = MakeButton(card.transform, "RESUME", Accent, Dark, () => pauseOpen = false, 26);
        TopCenter((RectTransform)resume.transform, 0, 280, 380, 60);
        Button leave = MakeButton(card.transform, "DISCONNECT", Bad, Dark, OnDisconnectClicked, 26);
        TopCenter((RectTransform)leave.transform, 0, 356, 380, 60);
    }

    // =================================================================== widgets / helpers

    private static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static void Stretch(RectTransform rt, float l = 0, float t = 0, float r = 0, float b = 0)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(l, b);
        rt.offsetMax = new Vector2(-r, -t);
    }

    /// <summary>Anchored to top-center, y measured downward.</summary>
    private static void TopCenter(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1);
        rt.pivot = new Vector2(0.5f, 1);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
    }

    private static void Center(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(w, h);
    }

    /// <summary>Anchor/pivot = the given corner; x,y are offsets inward from that corner.</summary>
    private static void Corner(RectTransform rt, Vector2 corner, float x, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = corner;
        rt.anchoredPosition = new Vector2(corner.x > 0.5f ? -x : x, corner.y > 0.5f ? -y : y);
        rt.sizeDelta = new Vector2(w, h);
    }

    private static Image Box(Transform parent, string name, Color color, Sprite sprite = null, bool raycast = false)
    {
        RectTransform rt = NewRect(name, parent);
        var img = rt.gameObject.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = raycast;
        if (sprite != null)
        {
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
        }
        return img;
    }

    private static TMP_Text Label(Transform parent, string text, float size, Color color,
        TextAlignmentOptions align = TextAlignmentOptions.Left, FontStyles style = FontStyles.Normal)
    {
        RectTransform rt = NewRect("Label", parent);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.fontStyle = style;
        t.raycastTarget = false;
        t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    private static void AddShadow(Graphic g)
    {
        var s = g.gameObject.AddComponent<Shadow>();
        s.effectColor = new Color(0, 0, 0, 0.35f);
        s.effectDistance = new Vector2(0, -6);
    }

    private Button MakeButton(Transform parent, string label, Color color, Color textColor, Action onClick, float fontSize)
    {
        Image img = Box(parent, label + "Button", color, pill, true);
        var btn = img.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        // no keyboard navigation: otherwise SPACE (handbrake) would "click" the last pressed button
        btn.navigation = new Navigation { mode = Navigation.Mode.None };

        ColorBlock cb = btn.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(0.88f, 0.88f, 0.88f, 1f);
        cb.pressedColor = new Color(0.70f, 0.70f, 0.70f, 1f);
        cb.selectedColor = Color.white;
        cb.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.75f);
        cb.fadeDuration = 0.08f;
        btn.colors = cb;

        TMP_Text l = Label(img.transform, label, fontSize, textColor, TextAlignmentOptions.Center, FontStyles.Bold);
        Stretch(l.rectTransform);

        btn.onClick.AddListener(() =>
        {
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            if (onClick != null) onClick();
        });
        return btn;
    }

    private TMP_InputField MakeInput(Transform parent, string placeholder, string initial)
    {
        Image img = Box(parent, "Input", FieldColor, round, true);
        img.gameObject.SetActive(false);     // configure first, enable afterwards

        RectTransform area = NewRect("TextArea", img.transform);
        Stretch(area, 18, 6, 18, 6);
        area.gameObject.AddComponent<RectMask2D>();

        TMP_Text ph = Label(area, placeholder, 24, TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Italic);
        Stretch(ph.rectTransform);
        ph.overflowMode = TextOverflowModes.Overflow;
        TMP_Text tx = Label(area, "", 24, TextMain, TextAlignmentOptions.MidlineLeft);
        Stretch(tx.rectTransform);
        tx.overflowMode = TextOverflowModes.Overflow;

        var input = img.gameObject.AddComponent<TMP_InputField>();
        input.targetGraphic = img;
        input.textViewport = area;
        input.textComponent = tx;
        input.placeholder = ph;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.characterLimit = 16;
        input.customCaretColor = true;
        input.caretColor = Accent;
        input.selectionColor = new Color(1f, 0.72f, 0.18f, 0.35f);
        input.text = initial;

        img.gameObject.SetActive(true);
        return input;
    }

    private Bar MakeBar(Transform parent, Color fillColor, out RectTransform bgRect)
    {
        Image bg = Box(parent, "Bar", FieldColor, pill);
        Image fill = Box(bg.transform, "Fill", fillColor, pill);
        Stretch(fill.rectTransform);
        bgRect = bg.rectTransform;
        return new Bar { fill = fill.rectTransform, fillImg = fill };
    }

    private static void SetBar(Bar bar, float value)
    {
        bar.fill.anchorMax = new Vector2(Mathf.Clamp01(value), 1f);
    }

    private GameObject MakeBarGroup(Transform parent, string title, Color fill, out TMP_Text valueLabel, out Bar bar)
    {
        RectTransform g = NewRect(title + "Group", parent);
        g.gameObject.AddComponent<LayoutElement>().preferredHeight = 40;

        TMP_Text t = Label(g, title, 15, TextMuted, TextAlignmentOptions.TopLeft, FontStyles.Bold);
        t.rectTransform.anchorMin = new Vector2(0, 1);
        t.rectTransform.anchorMax = new Vector2(0.5f, 1);
        t.rectTransform.pivot = new Vector2(0, 1);
        t.rectTransform.anchoredPosition = Vector2.zero;
        t.rectTransform.sizeDelta = new Vector2(0, 22);

        valueLabel = Label(g, "", 18, TextMain, TextAlignmentOptions.TopRight, FontStyles.Bold);
        valueLabel.rectTransform.anchorMin = new Vector2(0.5f, 1);
        valueLabel.rectTransform.anchorMax = new Vector2(1, 1);
        valueLabel.rectTransform.pivot = new Vector2(1, 1);
        valueLabel.rectTransform.anchoredPosition = Vector2.zero;
        valueLabel.rectTransform.sizeDelta = new Vector2(0, 22);

        bar = MakeBar(g, fill, out RectTransform bg);
        bg.anchorMin = new Vector2(0, 0);
        bg.anchorMax = new Vector2(1, 0);
        bg.pivot = new Vector2(0.5f, 0);
        bg.anchoredPosition = Vector2.zero;
        bg.sizeDelta = new Vector2(0, 10);
        return g.gameObject;
    }

    private void SetGroup(CanvasGroup g, bool visible, bool instant = false)
    {
        if (g == null) return;
        fades[g] = visible ? 1f : 0f;
        if (instant) g.alpha = visible ? 1f : 0f;
        g.blocksRaycasts = visible && g != hudGroup;
        g.interactable = visible;
    }

    // =================================================================== formatting

    private static Color TypeColor(OrderData.OrderType t)
    {
        switch (t)
        {
            case OrderData.OrderType.Fragile: return new Color(0.95f, 0.55f, 0.85f, 1f);
            case OrderData.OrderType.Urgent: return new Color(1f, 0.45f, 0.35f, 1f);
            default: return Blue;
        }
    }

    private static Color KindColor(int kind)
    {
        return kind == 1 ? Good : kind == 2 ? Bad : Accent;
    }

    private static float Flat(Vector3 a, Vector3 b)
    {
        a.y = 0; b.y = 0;
        return Vector3.Distance(a, b);
    }

    private string FormatDist(float worldUnits)
    {
        float m = worldUnits * distanceScale;
        return m >= 1000f ? (m / 1000f).ToString("0.0") + " km" : Mathf.RoundToInt(m) + " m";
    }

    private static string FormatTime(float seconds)
    {
        int s = Mathf.CeilToInt(Mathf.Max(0f, seconds));
        return (s / 60) + ":" + (s % 60).ToString("00");
    }

    // =================================================================== procedural sprites

    private static Sprite MakeRoundedSprite(int size, int radius)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float cx = Mathf.Clamp(x + 0.5f, radius, size - radius);
                float cy = Mathf.Clamp(y + 0.5f, radius, size - radius);
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(radius - d + 0.5f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
    }

    private static Sprite MakeArrowSprite()
    {
        const int s = 128;
        Vector2[] poly =
        {
            new Vector2(64, 122), new Vector2(114, 10), new Vector2(64, 38), new Vector2(14, 10)
        };
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        var px = new Color32[s * s];
        for (int y = 0; y < s; y++)
        {
            for (int x = 0; x < s; x++)
            {
                int hits = 0;
                for (int sy = 0; sy < 3; sy++)
                    for (int sx = 0; sx < 3; sx++)
                        if (InPoly(poly, x + (sx + 0.5f) / 3f, y + (sy + 0.5f) / 3f)) hits++;
                px[y * s + x] = new Color32(255, 255, 255, (byte)(hits * 255 / 9));
            }
        }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 100f);
    }

    private static bool InPoly(Vector2[] p, float x, float y)
    {
        bool inside = false;
        for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
        {
            if (((p[i].y > y) != (p[j].y > y)) &&
                (x < (p[j].x - p[i].x) * (y - p[i].y) / (p[j].y - p[i].y) + p[i].x))
                inside = !inside;
        }
        return inside;
    }
}
