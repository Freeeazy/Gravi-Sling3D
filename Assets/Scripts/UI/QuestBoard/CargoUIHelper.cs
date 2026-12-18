using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class CargoUIHelper : MonoBehaviour
{
    public const int Capacity = 5;

    [SerializeField] private NPCQuestManager questManager;
    [SerializeField, Tooltip("Assign in fill order, starting at index 0.")]
    private Image[] slots = new Image[Capacity];
    [SerializeField] private Material activeMaterial;
    [SerializeField] private Material normalMaterial;
    [SerializeField] private TMP_Text cargoText;
    [Tooltip("Preview count when no quest manager is assigned.")]
    [SerializeField, Range(0, Capacity)] private int currentCargo;

    public int cargo
    {
        get => questManager ? questManager.ActiveQuests.Count : currentCargo;
        set => SetCargo(value);
    }

    private void OnEnable()
    {
        if (questManager) questManager.ActiveQuestsChanged += Refresh;
        Refresh();
    }

    private void OnDisable()
    {
        if (questManager) questManager.ActiveQuestsChanged -= Refresh;
    }

    public void SetCargo(int amount)
    {
        if (questManager) return;
        currentCargo = Mathf.Clamp(amount, 0, Capacity);
        Refresh();
    }

    private void Refresh()
    {
        int count = cargo;
        int limit = questManager ? questManager.maxAcceptedQuests : Capacity;
        if (cargoText != null)
            cargoText.SetText("{0} / {1}", count, limit);

        for (int i = 0; i < slots.Length; i++)
        {
            if (!slots[i]) continue;
            slots[i].enabled = i < limit;
            slots[i].material = i < count ? activeMaterial : normalMaterial;
        }
    }

    public void IncrementCargo() => SetCargo(currentCargo + 1);
    public void DecrementCargo() => SetCargo(currentCargo - 1);

    private void OnValidate()
    {
        if (slots == null || slots.Length != Capacity)
            System.Array.Resize(ref slots, Capacity);

        currentCargo = Mathf.Clamp(currentCargo, 0, Capacity);
    }
}
