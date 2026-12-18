using TMPro;
using UnityEngine;

// Keep this on the board above both tabs so the count updates while Available is selected.
[DisallowMultipleComponent]
public sealed class AcceptedDeliveriesUI : MonoBehaviour
{
    [SerializeField] private NPCQuestManager questManager;
    [Tooltip("Optional. Stops distance and timer updates when the board is rotated closed.")]
    [SerializeField] private OpenQuestBoard questBoard;
    [Tooltip("Only the cards under Body-Accepted, in display order.")]
    [SerializeField] private DeliveryCardUI[] cards = new DeliveryCardUI[5];
    [SerializeField] private TMP_Text emptyCargoHoldText;
    [SerializeField] private TMP_Text acceptedAmountText;

    private float nextProgressUpdate;

    private void OnEnable()
    {
        if (!questManager)
        {
            Debug.LogWarning("Assign the quest manager for the Accepted tab.", this);
            return;
        }

        questManager.ActiveQuestsChanged += Refresh;
        Refresh();
    }

    private void OnDisable()
    {
        if (questManager) questManager.ActiveQuestsChanged -= Refresh;
    }

    public void Refresh()
    {
        if (!questManager) return;

        var active = questManager.ActiveQuests;
        if (emptyCargoHoldText) emptyCargoHoldText.gameObject.SetActive(active.Count == 0);
        if (acceptedAmountText) acceptedAmountText.text = active.Count.ToString();

        int index = 0;
        foreach (var card in cards)
        {
            if (!card) continue;
            if (index < active.Count)
            {
                card.BindAccepted(active[index++]);
                card.gameObject.SetActive(true);
            }
            else
            {
                card.gameObject.SetActive(false);
                card.ClearCard();
            }
        }

        if (index < active.Count)
            Debug.LogWarning("Not enough Accepted cards assigned for the active deliveries.", this);
    }

    private void Update()
    {
        if (!questManager || (questBoard && !questBoard.IsOpen) ||
            questManager.ActiveQuests.Count == 0 || Time.unscaledTime < nextProgressUpdate)
            return;

        nextProgressUpdate = Time.unscaledTime + 0.25f;
        foreach (var card in cards)
            if (card && card.isActiveAndEnabled)
                card.RefreshAcceptedProgress();
    }
}
