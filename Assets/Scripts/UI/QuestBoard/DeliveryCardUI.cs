using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class DeliveryCardUI : MonoBehaviour
{
    // -------------------------------------------------
    // DATA
    // -------------------------------------------------

    [Header("Data References")]
    [SerializeField] private NPCDefinition npcDefinition;
    [SerializeField] private ItemDefinition itemDefinition;

    // Public read-only access for other systems.
    public NPCDefinition NPC => npcDefinition;
    public ItemDefinition Item => itemDefinition;
    public int OrderId { get; private set; } = -1;
    public NPCQuestManager.QuestOffer CurrentOffer { get; private set; }
    private NPCQuestManager questManager;
    private NPCQuestManager.ActiveQuest? acceptedQuest;
    private System.Action<int> inspectOrder;
    private Button cardButton;


    // -------------------------------------------------
    // NPC UI
    // -------------------------------------------------

    [Header("NPC UI")]
    public TMP_Text npcNameText;
    public TMP_Text factionNameText;
    public Image npcPortraitImage;

    [Header("Faction Visuals")]
    [SerializeField] private FactionVisualLibrary factionVisualLibrary;
    [SerializeField] private Image npcBorderImage;

    [Header("Item UI")]
    [SerializeField] private TMP_Text deliveryItemNameText;
    [Tooltip("Item maximum HP before package plating.")]
    [SerializeField] private TMP_Text itemMaxHPText;
    [SerializeField] private Image itemIcon;
    [SerializeField] private Sprite fallbackItemIcon;

    [Header("Fragility Colors")]
    [SerializeField] private Color sturdyColor = new Color32(136, 229, 178, 255);
    [SerializeField] private Color normalColor = Color.white;
    [SerializeField] private Color fragileColor = new Color32(255, 188, 86, 255);
    [SerializeField] private Color delicateColor = new Color32(255, 108, 108, 255);

    [Header("Delivery UI")]
    [SerializeField] private TMP_Text stationNameText;
    [SerializeField] private TMP_Text distanceText;
    [SerializeField] private TMP_Text urgencyText;
    [SerializeField] private TMP_Text timerText;
    [SerializeField] private Image timerIcon;
    [SerializeField] private TMP_Text creditsAmountText;

    [Header("Urgency Colors")]
    [SerializeField] private Color relaxedColor = new Color32(136, 229, 178, 255);
    [SerializeField] private Color standardColor = new Color(0.42f, 0.76f, 1f);
    [SerializeField] private Color urgentColor = new Color(1f, 0.30f, 0.22f);

    // -------------------------------------------------
    // INITIALIZATION
    // -------------------------------------------------

    private void OnEnable()
    {
        // The popup uses this same view without a root button.
        if (TryGetComponent(out cardButton))
            cardButton.onClick.AddListener(InspectOrder);

        RefreshCard();
    }

    private void OnDisable()
    {
        if (cardButton)
            cardButton.onClick.RemoveListener(InspectOrder);
    }

    private void InspectOrder()
    {
        if (CurrentOffer.valid && OrderId >= 0)
            inspectOrder?.Invoke(OrderId);
    }


    // -------------------------------------------------
    // CARD REFRESH
    // -------------------------------------------------

    [ContextMenu("Refresh Card")]
    public void RefreshCard()
    {
        RefreshNPC();
        RefreshItem();
        RefreshDelivery();
    }

    // -------------------------------------------------
    // ORDER
    // -------------------------------------------------

    [ContextMenu("Roll Order")]
    public void RollOrder()
    {
        if (OrderId >= 0)
        {
            Debug.LogWarning("Station orders are managed by NPCManager. Use a standalone card to test rolls.", this);
            return;
        }

        if (!npcDefinition)
        {
            Debug.LogWarning("Assign an NPC Definition before rolling an order.", this);
            return;
        }

        ItemDefinition item = npcDefinition.RollItem();
        if (!item)
            Debug.LogWarning($"No item rolled for {npcDefinition.DisplayName}. Check their order preferences.", this);

        Bind(npcDefinition, item);
    }

    private void RefreshItem()
    {
        if (deliveryItemNameText)
            deliveryItemNameText.text = itemDefinition ? itemDefinition.DisplayName
                : acceptedQuest?.deliveryItemName ?? string.Empty;

        if (itemMaxHPText)
        {
            itemMaxHPText.text = itemDefinition ? $"{itemDefinition.MaxHP:0.##} HP" : string.Empty;
            var tier = itemDefinition ? itemDefinition.Fragility : FragilityTier.Normal;
            itemMaxHPText.color = tier switch
            {
                FragilityTier.Sturdy => sturdyColor,
                FragilityTier.Fragile => fragileColor,
                FragilityTier.Delicate => delicateColor,
                _ => normalColor
            };
        }

        if (itemIcon)
        {
            itemIcon.sprite = itemDefinition && itemDefinition.icon ? itemDefinition.icon
                : acceptedQuest.HasValue ? fallbackItemIcon : null;
            itemIcon.enabled = itemIcon.sprite != null;
        }
    }

    private void RefreshDelivery()
    {
        CurrentOffer = default;
        // Accepted deliveries must still render when the original station cache is gone.
        if (acceptedQuest is NPCQuestManager.ActiveQuest quest)
        {
            if (stationNameText) stationNameText.text = quest.destinationName;
            if (creditsAmountText) creditsAmountText.text = quest.intactCredits.ToString("N0");
            SetUrgency(quest.deliveryType);
            RefreshAcceptedProgress();
            return;
        }

        if (!questManager || OrderId < 0 || !questManager.TryGetOffer(OrderId, out var offer))
        {
            if (stationNameText) stationNameText.text = string.Empty;
            if (distanceText) distanceText.text = string.Empty;
            if (urgencyText) urgencyText.text = string.Empty;
            if (timerText) timerText.text = string.Empty;
            if (timerIcon) timerIcon.enabled = false;
            if (creditsAmountText)
                creditsAmountText.text = itemDefinition && !questManager
                    ? itemDefinition.BasePay.ToString("N0")
                    : string.Empty;
            return;
        }

        CurrentOffer = offer;
        if (stationNameText) stationNameText.text = offer.destinationName;
        if (distanceText) distanceText.text = $"{offer.distance:N0} u";
        if (creditsAmountText)
            creditsAmountText.text = questManager.GetPreviewCreditReward(offer).ToString("N0");

        SetUrgency(offer.deliveryType);
        if (timerText)
        {
            int seconds = Mathf.FloorToInt(questManager.GetPreviewDeliveryTimeSeconds(offer));
            timerText.text = seconds > 0 ? $"{seconds / 60:00}:{seconds % 60:00}" : "--:--";
        }
    }

    internal void RefreshAcceptedProgress()
    {
        if (acceptedQuest is not NPCQuestManager.ActiveQuest quest) return;
        var packages = PackageDurabilityManager.Instance;
        if (distanceText)
        {
            float distance = packages && packages.player
                ? Vector3.Distance(packages.player.position, quest.toWorldPos)
                : quest.distanceAtAccept;
            distanceText.text = $"{distance:N0} u";
        }

        if (timerText)
            timerText.text = packages && packages.TryGetPackageTimer(quest.questId, out float remaining)
                ? PackageDurabilityManager.FormatPackageTimer(remaining)
                : "--:--";
    }

    private void SetUrgency(NPCQuestManager.DeliveryType type)
    {
        Color color = type switch
        {
            NPCQuestManager.DeliveryType.Relaxed => relaxedColor,
            NPCQuestManager.DeliveryType.Urgent => urgentColor,
            _ => standardColor
        };

        if (urgencyText)
        {
            urgencyText.text = type.ToString();
            urgencyText.color = color;
        }

        if (timerText) timerText.color = color;

        if (timerIcon)
        {
            timerIcon.enabled = true;
            timerIcon.color = color;
        }
    }

    // -------------------------------------------------
    // NPC
    // -------------------------------------------------

    private void RefreshNPC()
    {
        if (!npcDefinition && !acceptedQuest.HasValue)
        {
            ClearNPCUI();
            return;
        }

        // NPC name + nickname.
        if (npcNameText)
            npcNameText.text = npcDefinition ? GetFormattedNPCName(npcDefinition)
                : acceptedQuest.Value.npcDisplayName;

        // NPC faction.
        NPCFaction faction = npcDefinition ? npcDefinition.faction : acceptedQuest.Value.sourceFaction;
        if (factionNameText)
        {
            factionNameText.text = NPCProfileUtil.GetFactionLabel(faction);
            factionNameText.color = NPCProfileUtil.GetFactionColor(faction);
        }

        if (npcBorderImage)
            npcBorderImage.material = factionVisualLibrary
                ? factionVisualLibrary.GetBrightMaterial(faction)
                : null;

        // NPC portrait.
        if (npcPortraitImage)
        {
            npcPortraitImage.sprite = npcDefinition ? npcDefinition.portrait : null;
            npcPortraitImage.enabled = npcPortraitImage.sprite != null;
        }
    }


    // -------------------------------------------------
    // NAME FORMATTING
    // -------------------------------------------------

    private string GetFormattedNPCName(NPCDefinition npc)
    {
        if (!npc)
            return string.Empty;

        string displayName = npc.DisplayName.Trim();

        int splitIndex = displayName.IndexOf(' ');

        string firstName = splitIndex >= 0
            ? displayName.Substring(0, splitIndex)
            : displayName;

        string nickname = string.IsNullOrWhiteSpace(npc.nickname)
            ? string.Empty
            : $"\"{npc.nickname.Trim()}\"";

        string lastName = splitIndex >= 0
            ? displayName.Substring(splitIndex + 1).Trim()
            : string.Empty;

        string fullName = string.IsNullOrEmpty(nickname)
            ? displayName
            : $"{firstName} {nickname} {lastName}".Trim();

        return fullName;
    }


    // -------------------------------------------------
    // PUBLIC API
    // -------------------------------------------------

    public void SetNPC(NPCDefinition npc)
    {
        Bind(npc, itemDefinition);
    }

    public void SetItem(ItemDefinition item)
    {
        Bind(npcDefinition, item);
    }

    public void Bind(StationOrder order, NPCQuestManager manager = null,
        System.Action<int> onInspect = null)
    {
        acceptedQuest = null;
        questManager = manager;
        inspectOrder = onInspect;
        OrderId = order.OrderId;
        npcDefinition = order.NPC;
        itemDefinition = order.Item;
        RefreshCard();
    }

    public void BindAccepted(NPCQuestManager.ActiveQuest quest)
    {
        questManager = null;
        inspectOrder = null;
        acceptedQuest = quest;
        OrderId = quest.orderId;
        npcDefinition = quest.npcDefinition;
        itemDefinition = quest.itemDefinition;
        RefreshCard();
    }

    public void Bind(NPCDefinition npc, ItemDefinition item)
    {
        acceptedQuest = null;
        questManager = null;
        inspectOrder = null;
        OrderId = -1;
        npcDefinition = npc;
        itemDefinition = item;

        RefreshCard();
    }


    // -------------------------------------------------
    // CLEAR
    // -------------------------------------------------

    private void ClearNPCUI()
    {
        if (npcNameText)
            npcNameText.text = string.Empty;

        if (factionNameText)
            factionNameText.text = string.Empty;

        if (npcBorderImage)
            npcBorderImage.material = null;

        if (npcPortraitImage)
        {
            npcPortraitImage.sprite = null;
            npcPortraitImage.enabled = false;
        }
    }

    public void ClearCard()
    {
        Bind(null, null);
    }
}
