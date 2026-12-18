using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Place on DeliveryItemPopUp. Wire the shared item, NPC and timer fields on
// the companion DeliveryCardUI, but keep it out of NPCManager's list of slots.
[DisallowMultipleComponent]
[RequireComponent(typeof(UIBackgroundBlur), typeof(DeliveryCardUI))]
public sealed class QuestBoardPopUpUI : MonoBehaviour
{
    [Header("Delivery details")]
    [SerializeField] private TMP_Text informationText;
    [SerializeField] private TMP_Text difficultyTextAmount;
    [SerializeField] private TMP_Text intactPayoutTextAmount;

    [Header("Accept delivery")]
    [Tooltip("The OpenQuestBoard controlling QuestBoard2.0. The timer waits for this board to close.")]
    [SerializeField] private OpenQuestBoard questBoard;
    [SerializeField] private Button acceptButton;
    [SerializeField] private TMP_Text acceptText;
    [SerializeField] private string acceptLabel = "Accept Delivery";
    [SerializeField] private string fullLabel = "Hold Full";

    private NPCQuestManager manager;
    private UIBackgroundBlur blur;
    private DeliveryCardUI details;

    public void Open(StationOrder order, NPCQuestManager questManager)
    {
        if (!questManager || !order.NPC || !order.Item || questManager.HasActiveOrder(order.OrderId))
            return;

        // The overlay may still be inactive and have never received Awake.
        details = GetComponent<DeliveryCardUI>();
        blur = GetComponent<UIBackgroundBlur>();
        details.Bind(order, questManager);
        if (!details.CurrentOffer.valid)
        {
            blur.Hide();
            return;
        }

        if (manager) manager.StationOrdersChanged -= Close;
        manager = questManager;
        manager.StationOrdersChanged += Close;
        RefreshDetails();
        blur.Show();
    }

    private void OnEnable()
    {
        if (acceptButton) acceptButton.onClick.AddListener(AcceptDelivery);
    }

    private void OnDisable()
    {
        if (acceptButton) acceptButton.onClick.RemoveListener(AcceptDelivery);
        if (manager) manager.StationOrdersChanged -= Close;
        manager = null;
        if (details) details.ClearCard();
    }

    private void Close() => blur.Hide();

    private void RefreshDetails()
    {
        var offer = details.CurrentOffer;
        if (informationText) informationText.text = offer.fullDescription;
        if (difficultyTextAmount) difficultyTextAmount.text = offer.difficulty.ToString();
        if (intactPayoutTextAmount)
        {
            float credits = manager.GetPreviewCreditReward(offer);
            int xp = manager.GetPreviewReputationExpReward(offer);
            intactPayoutTextAmount.text = $"{credits:N0} credits   +{xp:N0} XP";
        }

        bool full = manager.ActiveQuests.Count >= manager.maxAcceptedQuests;
        if (acceptButton) acceptButton.interactable = !full;
        if (acceptText) acceptText.text = full ? fullLabel : acceptLabel;
    }

    private void AcceptDelivery()
    {
        if (!manager || !details) return;

        // A rank change invalidates cached offers. Show the new terms before accepting.
        var displayed = details.CurrentOffer;
        details.RefreshCard();
        var current = details.CurrentOffer;
        if (!current.valid || current.fromCoord != displayed.fromCoord || manager.HasActiveOrder(current.orderId))
        {
            Close();
            return;
        }

        if (current.reputationRankIndex != displayed.reputationRankIndex ||
            !manager.AcceptQuest(current.orderId, out int questId))
        {
            RefreshDetails();
            return;
        }

        if (PackageDurabilityManager.Instance)
            PackageDurabilityManager.Instance.DeferQuestTimerUntilBoardCloses(questId, questBoard);

        Close();
    }
}
