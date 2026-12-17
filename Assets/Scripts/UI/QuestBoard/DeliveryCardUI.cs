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
    [SerializeField] private Image itemIcon;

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
        RefreshCard();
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
            deliveryItemNameText.text = itemDefinition ? itemDefinition.DisplayName : string.Empty;

        if (itemIcon)
        {
            itemIcon.sprite = itemDefinition ? itemDefinition.icon : null;
            itemIcon.enabled = itemIcon.sprite != null;
        }
    }

    private void RefreshDelivery()
    {
        CurrentOffer = default;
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

        Color color = offer.deliveryType switch
        {
            NPCQuestManager.DeliveryType.Relaxed => relaxedColor,
            NPCQuestManager.DeliveryType.Urgent => urgentColor,
            _ => standardColor
        };

        if (urgencyText)
        {
            urgencyText.text = offer.deliveryType.ToString();
            urgencyText.color = color;
        }

        // Show the starting allowance. The package timer runs only after acceptance.
        if (timerText)
        {
            int seconds = Mathf.FloorToInt(questManager.GetPreviewDeliveryTimeSeconds(offer));
            timerText.text = seconds > 0 ? $"{seconds / 60:00}:{seconds % 60:00}" : "--:--";
            timerText.color = color;
        }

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
        if (!npcDefinition)
        {
            ClearNPCUI();
            return;
        }

        // NPC name + nickname.
        if (npcNameText)
            npcNameText.text = GetFormattedNPCName(npcDefinition);

        // NPC faction.
        if (factionNameText)
        {
            factionNameText.text =
                NPCProfileUtil.GetFactionLabel(npcDefinition.faction);
            factionNameText.color = NPCProfileUtil.GetFactionColor(npcDefinition.faction);
        }

        if (npcBorderImage)
            npcBorderImage.material = factionVisualLibrary
                ? factionVisualLibrary.GetBrightMaterial(npcDefinition.faction)
                : null;

        // NPC portrait.
        if (npcPortraitImage)
        {
            npcPortraitImage.sprite = npcDefinition.portrait;
            npcPortraitImage.enabled = npcDefinition.portrait != null;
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

    public void Bind(StationOrder order, NPCQuestManager manager = null)
    {
        questManager = manager;
        OrderId = order.OrderId;
        npcDefinition = order.NPC;
        itemDefinition = order.Item;
        RefreshCard();
    }

    public void Bind(NPCDefinition npc, ItemDefinition item)
    {
        questManager = null;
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
