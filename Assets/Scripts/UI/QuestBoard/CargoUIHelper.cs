using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class CargoUIHelper : MonoBehaviour
{
    public const int Capacity = 5;

    [SerializeField, Tooltip("Assign in fill order, starting at index 0.")]
    private Image[] slots = new Image[Capacity];
    [SerializeField] private Material activeMaterial;
    [SerializeField] private Material normalMaterial;
    [SerializeField] private TMP_Text cargoText;
    [SerializeField, Range(0, Capacity)] private int currentCargo;

    public int cargo
    {
        get => currentCargo;
        set => SetCargo(value);
    }

    private void OnEnable() => SetCargo(currentCargo);

    public void SetCargo(int amount)
    {
        currentCargo = Mathf.Clamp(amount, 0, Capacity);
        if (cargoText != null)
            cargoText.SetText("{0} / {1}", currentCargo, Capacity);

        for (int i = 0; i < slots.Length && i < Capacity; i++)
        {
            if (slots[i] != null)
                slots[i].material = i < currentCargo ? activeMaterial : normalMaterial;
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
