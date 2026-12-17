using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent, RequireComponent(typeof(Button))]
public sealed class QuestBoardTabButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField] private QuestBoardTabButton otherTab;
    [SerializeField] private bool selected;
    [Tooltip("Optional content panel shown while this tab is selected.")]
    [SerializeField] private GameObject panel;
    [SerializeField] private Image fill;
    [SerializeField] private Image border;
    [SerializeField] private TMP_Text label;
    [SerializeField] private TMP_Text amount;
    [SerializeField] private Material highlightedFill;

    [Header("Text")]
    [SerializeField] private Color selectedColor = new Color32(9, 38, 27, 255);
    [SerializeField] private Color idleColor = new Color32(161, 190, 184, 255);
    [SerializeField] private Color hoverColor = new Color32(133, 247, 171, 255);
    [SerializeField, Range(0f, 1f)] private float amountOpacity = 0.8f;

    private Button button;
    private Material normalFill;
    private bool hovered;

    public bool IsSelected => selected;

    private void Awake()
    {
        button = GetComponent<Button>();
        button.transition = Selectable.Transition.None;
        normalFill = fill.material;
        fill.raycastTarget = true;
        border.raycastTarget = false;
    }

    private void OnEnable()
    {
        button.onClick.AddListener(SelectTab);
        Refresh();
        SyncPanel();
    }

    private void OnDisable()
    {
        button.onClick.RemoveListener(SelectTab);
        hovered = false;
    }

    public void SelectTab()
    {
        selected = true;
        otherTab.selected = false;
        otherTab.SyncPanel();
        SyncPanel();
        Refresh();
        if (otherTab.isActiveAndEnabled)
            otherTab.Refresh();
    }

    private void SyncPanel()
    {
        if (panel != null && panel.activeSelf != selected)
            panel.SetActive(selected);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        hovered = button.IsInteractable();
        Refresh();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        hovered = false;
        Refresh();
    }

    private void Refresh()
    {
        // The glow shader ignores vertex alpha. Use UI/Default for the invisible hit area.
        fill.material = selected ? (hovered && highlightedFill ? highlightedFill : normalFill) : null;
        fill.color = selected ? Color.white : Color.clear;
        border.enabled = !selected && hovered;
        border.color = Color.white;

        Color color = selected ? selectedColor : hovered ? hoverColor : idleColor;
        label.color = color;
        color.a *= amountOpacity;
        amount.color = color;
    }
}
