using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[RequireComponent(typeof(Image))]
public sealed class DensityMapPoiIcon : MonoBehaviour,
    IPointerEnterHandler, IPointerExitHandler
{
    public RectTransform Rect => (RectTransform)transform;
    public Vector3 MapPosition { get; private set; }
    public string Label { get; private set; }
    public float RevealStart { get; set; }

    private Action<DensityMapPoiIcon> onEnter;
    private Action<DensityMapPoiIcon> onExit;

    public void Configure(
        Vector3 mapPosition, string label, Sprite sprite, Color tint,
        Action<DensityMapPoiIcon> enter, Action<DensityMapPoiIcon> exit)
    {
        MapPosition = mapPosition;
        Label = label;
        onEnter = enter;
        onExit = exit;

        Image image = GetComponent<Image>();
        image.sprite = sprite;
        image.color = tint;
    }

    public void OnPointerEnter(PointerEventData eventData) => onEnter?.Invoke(this);
    public void OnPointerExit(PointerEventData eventData) => onExit?.Invoke(this);

    private void OnDisable() => onExit?.Invoke(this);
}
