using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class ContractCardJitterManager : MonoBehaviour
{
    private const string PackageImagePath = "PackageIcon/Image";

    public static ContractCardJitterManager Instance { get; private set; }

    [Header("Layout")]
    [SerializeField] private VerticalLayoutGroup mainVerticalLayoutGroup;

    [Header("Jitter Settings")]
    [SerializeField] private float baseXPosition = 170f;
    [SerializeField] private float jitterAmount = 20f;
    [SerializeField, Range(0f, 10f)] private float iconCounterJitterAmount = 8f;
    [SerializeField] private float jitterDuration = 0.25f;
    [SerializeField] private float jitterStepTime = 0.035f;
    [SerializeField] private bool resetToBaseXAfterJitter = true;

    private readonly List<CardJitterTarget> jitterTargets = new List<CardJitterTarget>();
    private Coroutine jitterRoutine;
    private bool shakingCards;

    private sealed class CardJitterTarget
    {
        public readonly RectTransform Card;
        public readonly RectTransform Icon;
        public readonly float IconRestX;

        public CardJitterTarget(RectTransform card)
        {
            Card = card;
            Icon = card.Find(PackageImagePath) as RectTransform;
            if (Icon != null)
                IconRestX = Icon.anchoredPosition.x;
        }

        public void SetIconOffset(float offset)
        {
            // This shifts both stretched edges together and preserves the width.
            if (Icon != null)
                Icon.anchoredPosition = new Vector2(IconRestX + offset, Icon.anchoredPosition.y);
        }
    }

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private void OnDisable()
    {
        if (jitterRoutine == null)
            return;

        StopCoroutine(jitterRoutine);
        FinishJitter();
    }

    public void RegisterCard(RectTransform cardRect)
    {
        if (cardRect == null)
            return;

        if (!jitterTargets.Exists(target => target.Card == cardRect))
            jitterTargets.Add(new CardJitterTarget(cardRect));
    }

    public void UnregisterCard(RectTransform cardRect)
    {
        if (cardRect == null)
            return;

        int index = jitterTargets.FindIndex(target => target.Card == cardRect);
        if (index < 0)
            return;

        jitterTargets[index].SetIconOffset(0f);
        jitterTargets.RemoveAt(index);
    }

    public void JitterAllCards()
    {
        if (!isActiveAndEnabled || jitterDuration <= 0f || jitterStepTime <= 0f)
            return;

        if (jitterRoutine != null)
        {
            StopCoroutine(jitterRoutine);
            if (shakingCards && jitterAmount == 0f)
                FinishJitter();
        }

        shakingCards = jitterAmount != 0f;
        jitterRoutine = StartCoroutine(JitterRoutine());
    }

    private IEnumerator JitterRoutine()
    {
        if (shakingCards)
            SetLayoutEnabled(false);

        float elapsed = 0f;

        while (elapsed < jitterDuration)
        {
            for (int i = jitterTargets.Count - 1; i >= 0; i--)
            {
                CardJitterTarget entry = jitterTargets[i];
                RectTransform target = entry.Card;

                if (target == null)
                {
                    jitterTargets.RemoveAt(i);
                    continue;
                }

                float shake = Random.Range(-1f, 1f);
                if (shakingCards)
                {
                    target.anchoredPosition = new Vector2(
                        baseXPosition + shake * Mathf.Abs(jitterAmount),
                        target.anchoredPosition.y
                    );
                }

                entry.SetIconOffset(-shake * iconCounterJitterAmount);
            }

            yield return new WaitForSeconds(jitterStepTime);
            elapsed += jitterStepTime;
        }

        FinishJitter();
    }

    private void FinishJitter()
    {
        ResetCards(shakingCards && resetToBaseXAfterJitter);
        if (shakingCards)
            SetLayoutEnabled(true);

        shakingCards = false;
        jitterRoutine = null;
    }

    public void ResetAllCardsToBaseX()
    {
        ResetCards(true);
    }

    private void ResetCards(bool resetCardX)
    {
        for (int i = jitterTargets.Count - 1; i >= 0; i--)
        {
            CardJitterTarget entry = jitterTargets[i];
            RectTransform target = entry.Card;

            if (target == null)
            {
                jitterTargets.RemoveAt(i);
                continue;
            }

            entry.SetIconOffset(0f);

            if (resetCardX)
                target.anchoredPosition = new Vector2(baseXPosition, target.anchoredPosition.y);
        }
    }

    private void SetLayoutEnabled(bool enabled)
    {
        if (mainVerticalLayoutGroup != null)
            mainVerticalLayoutGroup.enabled = enabled;
    }
}
