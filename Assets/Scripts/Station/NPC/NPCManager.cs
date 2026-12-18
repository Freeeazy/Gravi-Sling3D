using System.Collections.Generic;
using TMPro;
using UnityEngine;

public class NPCManager : MonoBehaviour
{
    public static NPCManager Instance;

    [Header("References")]
    public StationPosManager posManager;
    public NPCQuestManager questManager;
    public NPCLibrary npcLibrary;

    [Header("Population Settings")]
    [Min(0)] public int minPopulation = 6;
    [Min(0)] public int maxPopulation = 12;
    [Tooltip("Chance to pick a local NPC while both locals and visitors are available.")]
    [Range(0, 100)] public int localFactionPercent = 60;

    [Header("Orders per NPC (relative weights)")]
    [Min(0)] public int singleOrderWeight = 55;
    [Min(0)] public int doubleOrderWeight = 35;
    [Min(0)] public int tripleOrderWeight = 10;

    [Header("Delivery Cards")]
    [Range(1, 18)] public int maxAvailableOrders = 18;
    public DeliveryCardUI[] deliveryCards = new DeliveryCardUI[18];
    [SerializeField] private QuestBoardPopUpUI deliveryPopup;
    [SerializeField] private TMP_Text availableAmountText;

    public NPCFaction CurrentStationFaction { get; private set; } = NPCFaction.None;
    public IReadOnlyList<StationOrder> Orders => orders;

    private readonly List<StationOrder> orders = new();
    private readonly List<DeliveryCardUI> slots = new();

    private void Awake()
    {
        Instance = this;
        CollectSlots();
    }

    private void OnEnable()
    {
        if (questManager) questManager.ActiveQuestsChanged += RefreshCards;
        RefreshCards();
    }

    private void OnDisable()
    {
        if (questManager) questManager.ActiveQuestsChanged -= RefreshCards;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public void SetCurrentStationByWorldPos(
        Vector3 stationWorldPos, NPCFaction stationFaction = NPCFaction.None)
    {
        if (!posManager)
        {
            ClearStation();
            return;
        }

        CollectSlots();
        orders.Clear();
        CurrentStationFaction = stationFaction;
        Vector3Int coord = posManager.WorldToChunkCoord(stationWorldPos);
        int seed = POIRuntimeGenerator.HashSeed(posManager.globalSeed, coord);
        int limit = Mathf.Min(slots.Count, Mathf.Clamp(maxAvailableOrders, 1, 18));

        int min = Mathf.Clamp(minPopulation, 0, 18);
        int max = Mathf.Clamp(maxPopulation, min, 18);
        if (npcLibrary && limit > 0)
            GenerateOrders(coord, seed, limit, min, max);

        // Keep risk and cargo offers intact for the original board and radial menu.
        if (questManager)
            questManager.RefreshOffersForStation(stationWorldPos,
                NPCUtil.GeneratePopulation(coord, posManager.globalSeed, min, max),
                orders);

        // Cards read the cached offer for their order ID during binding.
        RefreshCards();
    }

    private void GenerateOrders(Vector3Int coord, int seed, int limit, int min, int max)
    {
        var rng = new System.Random(seed);
        int target = Mathf.Min(limit, rng.Next(min, max + 1));
        var clients = new List<(NPCDefinition npc, List<ItemDefinition> items)>(target);

        foreach (var npc in PickClients(rng))
        {
            if (clients.Count >= target) break;

            int count = RollOrderCount(rng);
            var items = new List<ItemDefinition>(count);
            for (int i = 0; i < count; i++)
            {
                var item = npc.RollItem(rng, excluded: items);
                if (!item) break;
                items.Add(item);
            }
            if (items.Count > 0) clients.Add((npc, items));
        }

        // Give each client one slot before filling second and third orders.
        for (int round = 0; round < 3; round++)
        {
            for (int i = 0; i < clients.Count && orders.Count < limit; i++)
            {
                var (npc, items) = clients[i];
                if (round >= items.Count) continue;

                int npcId = NPCUtil.NpcId(coord, posManager.globalSeed, i);
                int orderId = StationOrder.GetId(seed, i * 3 + round);
                orders.Add(new StationOrder(orderId, npcId, npc, items[round]));
            }
        }
    }

    private IEnumerable<NPCDefinition> PickClients(System.Random rng)
    {
        var groups = new Dictionary<NPCFaction, List<NPCDefinition>>();
        var visitors = new List<NPCFaction>();
        var seen = new HashSet<NPCDefinition>();

        foreach (var npc in npcLibrary.NPCs)
        {
            if (!npc || !seen.Add(npc) || !npc.HasPreferences) continue;

            if (!groups.TryGetValue(npc.faction, out var group))
            {
                group = new List<NPCDefinition>();
                groups.Add(npc.faction, group);
                if (npc.faction != CurrentStationFaction || CurrentStationFaction == NPCFaction.None)
                    visitors.Add(npc.faction);
            }
            group.Add(npc);
        }

        groups.TryGetValue(CurrentStationFaction, out var locals);
        if (CurrentStationFaction == NPCFaction.None) locals = null;

        while (locals?.Count > 0 || visitors.Count > 0)
        {
            // Choose a faction first so larger asset folders don't crowd out smaller ones.
            bool local = visitors.Count == 0 || (locals?.Count > 0 && rng.Next(100) < localFactionPercent);
            var faction = local ? CurrentStationFaction : visitors[rng.Next(visitors.Count)];
            var group = groups[faction];
            int index = rng.Next(group.Count);
            var npc = group[index];
            group.RemoveAt(index);
            if (group.Count == 0 && !local) visitors.Remove(faction);

            yield return npc;
        }
    }

    private int RollOrderCount(System.Random rng)
    {
        double one = Mathf.Max(0, singleOrderWeight);
        double two = Mathf.Max(0, doubleOrderWeight);
        double total = one + two + Mathf.Max(0, tripleOrderWeight);
        if (total == 0) return 1;

        double roll = rng.NextDouble() * total;
        return roll < one ? 1 : roll < one + two ? 2 : 3;
    }

    private void CollectSlots()
    {
        slots.Clear();
        if (deliveryCards == null) return;
        foreach (var card in deliveryCards)
            if (card && !slots.Contains(card)) slots.Add(card);
    }

    private void InspectOrder(int orderId)
    {
        if (!deliveryPopup)
        {
            Debug.LogWarning("Assign the Delivery Popup on NPCManager to inspect orders.", this);
            return;
        }

        foreach (var order in orders)
        {
            if (order.OrderId != orderId) continue;
            deliveryPopup.Open(order, questManager);
            return;
        }
    }

    private void RefreshCards()
    {
        // Count valid slots even when the Available tab itself is hidden.
        int available = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            var card = slots[i];
            if (!card) continue;

            if (i < orders.Count && (!questManager || !questManager.HasActiveOrder(orders[i].OrderId)))
            {
                card.Bind(orders[i], questManager, InspectOrder);
                if (!questManager || card.CurrentOffer.valid)
                {
                    card.gameObject.SetActive(true);
                    available++;
                    continue;
                }
            }

            card.ClearCard();
            card.gameObject.SetActive(false);
        }

        if (availableAmountText) availableAmountText.text = available.ToString();
    }

    public void ClearStation()
    {
        CurrentStationFaction = NPCFaction.None;
        orders.Clear();
        RefreshCards();
        if (questManager) questManager.ClearStationOffers();
    }
}
