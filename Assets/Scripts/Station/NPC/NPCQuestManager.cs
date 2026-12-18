using System;
using System.Collections.Generic;
using UnityEngine;
using TMPro;

public class NPCQuestManager : MonoBehaviour
{
    private const int DefaultMaxQuestDifficulty = 7;
    private const int MinQuestDifficulty = 1;
    private int maxDifficulty = DefaultMaxQuestDifficulty;

    [Header("Refs")]
    public StationPosManager posManager;
    public ModuleInventoryManager inventoryManager;
    public PackageDurabilityManager packageDurabilityManager;

    [Tooltip("Optional: used for consistent selection across stations.")]
    public int globalSeed = 12345;

    [Header("Offer Constraints")]
    public float pickRadius = 20000f;
    public float minTargetDistance = 1500f;
    public int pickAttempts = 10;

    [Header("Far Search (Option C)")]
    public int maxRingRadiusChunks = 40;   // 40 chunks * 1000 = 40k range potential
    public int samplesPerRing = 12;        // how many coords to test per ring

    [Header("Accepted Quests")]
    public int maxAcceptedQuests = 5;
    public TMP_Text cargoHoldCount;

    [Header("Credit Rewards")]
    public float baseCreditReward = 100f;
    public float rewardPerDifficulty = 50f;

    [Tooltip("Credits gained per world unit traveled. 0.10 = 100 credits per 1000 units.")]
    public float distanceCreditRate = 0.10f;

    [Header("Delivery Type Modifiers")]
    [Tooltip("Chance weight for urgent delivery offers. Default weights are 25 urgent / 50 standard / 25 relaxed.")]
    public int urgentDeliveryWeight = 25;

    [Tooltip("Chance weight for standard delivery offers. Default weights are 25 urgent / 50 standard / 25 relaxed.")]
    public int standardDeliveryWeight = 50;

    [Tooltip("Chance weight for relaxed delivery offers. Default weights are 25 urgent / 50 standard / 25 relaxed.")]
    public int relaxedDeliveryWeight = 25;

    public Vector2 urgentTimeMultiplierRange = new Vector2(0.85f, 0.70f);
    public Vector2 urgentRewardMultiplierRange = new Vector2(1.25f, 1.50f);
    public Vector2 relaxedTimeMultiplierRange = new Vector2(1.50f, 2.00f);
    public Vector2 relaxedRewardMultiplierRange = new Vector2(0.90f, 0.75f);

    [Header("Cargo and Risk Reward Bonuses")]
    [Tooltip("Reward multiplier for any cargo effect. 1 = no bonus. Stacks multiplicatively with urgency and heat, for both credits and reputation XP.")]
    [Min(1f)] public float cargoEffectRewardMultiplier = 1.25f;

    [Tooltip("X = heat 1 multiplier, Y = heat 5 multiplier. Heat 2-4 interpolate evenly; heat 0 gets no bonus. Stacks with urgency and cargo effects.")]
    public Vector2 riskyRewardMultiplierRange = new Vector2(1.25f, 2.25f);

    [Header("Fragility Reward Multipliers (Credits and Reputation XP)")]
    [Tooltip("Applied when the offer is generated. 1 = normal pay. Does not increase XP penalties.")]
    [Min(0.01f)] public float sturdyRewardMultiplier = 1f;
    [Min(0.01f)] public float normalRewardMultiplier = 1f;
    [Min(0.01f)] public float fragileRewardMultiplier = 1.2f;
    [Min(0.01f)] public float delicateRewardMultiplier = 1.5f;

    [Header("Reputation XP Quality Scaling")]
    public float perfectDeliveryReputationMultiplier = 1.25f;
    public float goodDeliveryReputationMultiplier = 1f;
    public float damagedDeliveryReputationMultiplier = 0.45f;
    public float barelyDeliveredReputationMultiplier = 0.15f;
    public float failedDeliveryReputationMultiplier = -0.50f;

    [Header("Rank Quest Offers")]
    public RankQuestConfig[] rankQuestConfigs =
    {
        new RankQuestConfig
        {
            rankName = "Rookie",
            minDifficulty = 1,
            maxDifficulty = 2,
            creditMultiplier = 1f,
            creditBonus = 0f,
            reputationMultiplier = 1f,
            reputationBonus = 0,
            difficultyWeights = new[]
            {
                new WeightedDifficulty { difficulty = 1, weight = 80 },
                new WeightedDifficulty { difficulty = 2, weight = 20 }
            }
        },
        new RankQuestConfig
        {
            rankName = "Runner",
            minDifficulty = 1,
            maxDifficulty = 4,
            creditMultiplier = 1.1f,
            creditBonus = 50f,
            reputationMultiplier = 1.1f,
            reputationBonus = 25,
            difficultyWeights = new[]
            {
                new WeightedDifficulty { difficulty = 1, weight = 25 },
                new WeightedDifficulty { difficulty = 2, weight = 45 },
                new WeightedDifficulty { difficulty = 3, weight = 25 },
                new WeightedDifficulty { difficulty = 4, weight = 5 }
            }
        },
        new RankQuestConfig
        {
            rankName = "Trusted",
            minDifficulty = 2,
            maxDifficulty = 5,
            creditMultiplier = 1.25f,
            creditBonus = 150f,
            reputationMultiplier = 1.25f,
            reputationBonus = 75,
            difficultyWeights = new[]
            {
                new WeightedDifficulty { difficulty = 2, weight = 25 },
                new WeightedDifficulty { difficulty = 3, weight = 40 },
                new WeightedDifficulty { difficulty = 4, weight = 25 },
                new WeightedDifficulty { difficulty = 5, weight = 10 }
            }
        },
        new RankQuestConfig
        {
            rankName = "Made Courier",
            minDifficulty = 3,
            maxDifficulty = 7,
            creditMultiplier = 1.45f,
            creditBonus = 350f,
            reputationMultiplier = 1.45f,
            reputationBonus = 150,
            difficultyWeights = new[]
            {
                new WeightedDifficulty { difficulty = 3, weight = 20 },
                new WeightedDifficulty { difficulty = 4, weight = 30 },
                new WeightedDifficulty { difficulty = 5, weight = 25 },
                new WeightedDifficulty { difficulty = 6, weight = 15 },
                new WeightedDifficulty { difficulty = 7, weight = 10 }
            }
        },
        new RankQuestConfig
        {
            rankName = "Family Legend",
            minDifficulty = 4,
            maxDifficulty = 7,
            creditMultiplier = 1.75f,
            creditBonus = 750f,
            reputationMultiplier = 1.75f,
            reputationBonus = 300,
            difficultyWeights = new[]
            {
                new WeightedDifficulty { difficulty = 4, weight = 20 },
                new WeightedDifficulty { difficulty = 5, weight = 30 },
                new WeightedDifficulty { difficulty = 6, weight = 25 },
                new WeightedDifficulty { difficulty = 7, weight = 25 }
            }
        }
    };

    [Header("Difficulty Rewards")]
    public DifficultyRewardConfig[] difficultyRewardConfigs =
    {
        new DifficultyRewardConfig { difficulty = 1, baseCredits = 150f, distanceCreditRate = 0.08f, baseReputationExp = 180 },
        new DifficultyRewardConfig { difficulty = 2, baseCredits = 250f, distanceCreditRate = 0.10f, baseReputationExp = 300 },
        new DifficultyRewardConfig { difficulty = 3, baseCredits = 400f, distanceCreditRate = 0.12f, baseReputationExp = 475 },
        new DifficultyRewardConfig { difficulty = 4, baseCredits = 600f, distanceCreditRate = 0.15f, baseReputationExp = 700 },
        new DifficultyRewardConfig { difficulty = 5, baseCredits = 850f, distanceCreditRate = 0.18f, baseReputationExp = 975 },
        new DifficultyRewardConfig { difficulty = 6, baseCredits = 1200f, distanceCreditRate = 0.22f, baseReputationExp = 1350 },
        new DifficultyRewardConfig { difficulty = 7, baseCredits = 1700f, distanceCreditRate = 0.28f, baseReputationExp = 1850 }
    };

    [Serializable]
    public struct WeightedDifficulty
    {
        [Min(1)]
        public int difficulty;

        [Min(0)]
        public int weight;
    }

    [Serializable]
    public struct RankQuestConfig
    {
        public string rankName;

        [Min(1)]
        public int minDifficulty;

        [Min(1)]
        public int maxDifficulty;

        [Tooltip("Weighted difficulties offered at this rank. If empty, the min/max range is used evenly.")]
        public WeightedDifficulty[] difficultyWeights;

        [Tooltip("Multiplier applied to the combined item, difficulty and distance credits.")]
        public float creditMultiplier;

        [Tooltip("Flat credit bonus added for every quest offered at this rank.")]
        public float creditBonus;

        [Tooltip("Multiplier applied after the difficulty reputation XP reward is calculated.")]
        public float reputationMultiplier;

        [Tooltip("Flat reputation XP bonus added for every quest offered at this rank.")]
        public int reputationBonus;
    }

    [Serializable]
    public struct DifficultyRewardConfig
    {
        [Min(1)]
        public int difficulty;

        public float baseCredits;

        public int baseReputationExp;

        [Tooltip("Credits gained per world unit traveled for this difficulty.")]
        public float distanceCreditRate;
    }
    public enum DeliveryType
    {
        Standard,
        Urgent,
        Relaxed
    }

    [Serializable]
    public struct QuestOffer
    {
        public int orderId;
        public int npcId;
        public Vector3Int fromCoord;
        public Vector3 fromWorldPos;

        public Vector3Int toCoord;
        public Vector3 toWorldPos;

        public float distance; // from station -> target (world distance)
        public int itemBasePay; // Fixed when offered. Legacy orders have no item pay.
        public int difficulty;
        public int reputationRankIndex;
        public DeliveryType deliveryType;
        public float deliveryTimeMultiplier;
        // Combined delivery bonuses, including item fragility, fixed when offered.
        public float deliveryRewardMultiplier;
        public float deliveryPenaltyMultiplier;
        public float expectedDeliveryTimeSeconds;

        [Range(0, 5)] public int heatLevel;
        public CargoEffectType cargoEffectType;
        public NPCFaction sourceFaction;

        public string questTitle;
        public string shortDescription;
        public string fullDescription;
        public string deliveryItemName;
        public string destinationName;

        public bool valid;
    }

    [Serializable]
    public struct ActiveQuest
    {
        public int questId;
        public int orderId;
        // Keep the original assets after the station's orders are replaced.
        // Legacy deliveries only have display names and a faction.
        public NPCDefinition npcDefinition;
        public ItemDefinition itemDefinition;
        public string npcDisplayName;
        public int intactCredits;
        public Vector3Int fromCoord;
        public int npcId;
        public Vector3Int toCoord;
        public Vector3 toWorldPos;
        public float distanceAtAccept;
        public int itemBasePay;
        public int difficulty;
        public int reputationRankIndex;
        public DeliveryType deliveryType;
        public float deliveryTimeMultiplier;
        // Keep the original terms even after changing stations or tuning rewards.
        public float deliveryRewardMultiplier;
        public float deliveryPenaltyMultiplier;
        public float expectedDeliveryTimeSeconds;

        [Range(0, 5)] public int heatLevel;
        public CargoEffectType cargoEffectType;
        public NPCFaction sourceFaction;

        public string questTitle;
        public string shortDescription;
        public string fullDescription;
        public string deliveryItemName;
        public string destinationName;
    }

    public bool HasClosestQuest { get; private set; }
    public ActiveQuest ClosestQuest { get; private set; }
    public Vector3Int ClosestQuestCoord => ClosestQuest.toCoord;

    private readonly Dictionary<int, QuestOffer> _offersByOrder = new();
    private readonly List<StationOrder> _legacyOrders = new();
    public IReadOnlyList<StationOrder> LegacyOrders => _legacyOrders;
    private IReadOnlyList<StationOrder> _stationOrders = Array.Empty<StationOrder>();
    public event Action StationOrdersChanged;

    // Accepted quests
    public event Action ActiveQuestsChanged;
    private readonly List<ActiveQuest> _active = new();
    private int _nextQuestId = 1;

    // Cached station list (active stations)
    private readonly List<StationPosManager.StationWorldInfo> _tmpStations = new(256);

    // Current station context
    private Vector3Int _currentStationCoord;
    private Vector3 _currentStationWorldPos;
    private int _currentOfferRankIndex;
    private bool _hasStationContext;

    public IReadOnlyList<ActiveQuest> ActiveQuests => _active;

    private void OnEnable()
    {
        RefreshCargoHoldCount();
    }

    public void RefreshOffersForStation(Vector3 stationWorldPos, List<NPCData> stationNpcs = null,
        IReadOnlyList<StationOrder> orders = null)
    {
        if (!posManager) return;

        _currentStationWorldPos = stationWorldPos;
        _currentStationCoord = posManager.WorldToChunkCoord(stationWorldPos);
        _currentOfferRankIndex = GetCurrentReputationRankIndex();
        _hasStationContext = true;

        _legacyOrders.Clear();
        if (stationNpcs != null)
        {
            foreach (var npc in stationNpcs)
                _legacyOrders.Add(new StationOrder(npc));
        }
        _stationOrders = orders ?? _legacyOrders;
        _offersByOrder.Clear();
        StationOrdersChanged?.Invoke();
    }

    public void ClearStationOffers()
    {
        _hasStationContext = false;
        _legacyOrders.Clear();
        _stationOrders = Array.Empty<StationOrder>();
        _offersByOrder.Clear();
        StationOrdersChanged?.Invoke();
    }

    public bool TryGetOffer(int orderId, out QuestOffer offer)
    {
        offer = default;

        if (!_hasStationContext)
        {
            Debug.LogWarning($"[NPCQuestManager] TryGetOffer FAILED: no station context. Did you call RefreshOffersForStation() ?");
            return false;
        }

        if (!posManager)
        {
            Debug.LogWarning($"[NPCQuestManager] TryGetOffer FAILED: posManager is NULL.");
            return false;
        }

        int currentRank = GetCurrentReputationRankIndex();

        if (currentRank != _currentOfferRankIndex)
        {
            _currentOfferRankIndex = currentRank;
            _offersByOrder.Clear();
        }

        if (_offersByOrder.TryGetValue(orderId, out offer))
            return offer.valid;

        if (!TryGetStationOrder(orderId, out var order)) return false;
        offer = GenerateOfferForOrder(order);
        _offersByOrder[orderId] = offer;
        return offer.valid;
    }

    private bool TryGetStationOrder(int orderId, out StationOrder order)
    {
        var source = StationOrder.IsLegacy(orderId) ? _legacyOrders : _stationOrders;
        for (int i = 0; i < source.Count; i++)
        {
            if (source[i].OrderId != orderId) continue;
            order = source[i];
            return true;
        }
        order = default;
        return false;
    }

    public void GetCurrentAvailableOffers(List<QuestOffer> results, bool legacy = false)
    {
        if (results == null)
            return;

        results.Clear();

        if (!_hasStationContext)
            return;

        foreach (var order in legacy ? _legacyOrders : _stationOrders)
        {
            if (HasActiveOrder(order.OrderId))
                continue;

            if (TryGetOffer(order.OrderId, out QuestOffer offer))
                results.Add(offer);
        }
    }
    public float GetPreviewCreditReward(QuestOffer offer)
    {
        if (!offer.valid)
            return 0f;

        ActiveQuest previewQuest = new ActiveQuest
        {
            distanceAtAccept = offer.distance,
            itemBasePay = offer.itemBasePay,
            difficulty = offer.difficulty,
            reputationRankIndex = offer.reputationRankIndex,
            deliveryType = offer.deliveryType,
            deliveryTimeMultiplier = offer.deliveryTimeMultiplier,
            deliveryRewardMultiplier = offer.deliveryRewardMultiplier,
            expectedDeliveryTimeSeconds = offer.expectedDeliveryTimeSeconds
        };

        return Mathf.Round(CalculateQuestCredits(previewQuest));
    }
    public float GetPreviewBaseCreditReward(QuestOffer offer)
    {
        if (!offer.valid)
            return 0f;

        ActiveQuest previewQuest = new ActiveQuest
        {
            distanceAtAccept = offer.distance,
            itemBasePay = offer.itemBasePay,
            difficulty = offer.difficulty,
            reputationRankIndex = offer.reputationRankIndex,
            deliveryType = offer.deliveryType,
            deliveryTimeMultiplier = offer.deliveryTimeMultiplier,
            deliveryRewardMultiplier = 1f,
            expectedDeliveryTimeSeconds = offer.expectedDeliveryTimeSeconds
        };

        return Mathf.Round(CalculateQuestCredits(previewQuest));
    }
    public int GetPreviewReputationExpReward(QuestOffer offer)
    {
        if (!offer.valid)
            return 0;

        ActiveQuest previewQuest = new ActiveQuest
        {
            distanceAtAccept = offer.distance,
            difficulty = offer.difficulty,
            reputationRankIndex = offer.reputationRankIndex,
            deliveryType = offer.deliveryType,
            deliveryTimeMultiplier = offer.deliveryTimeMultiplier,
            deliveryRewardMultiplier = offer.deliveryRewardMultiplier,
            deliveryPenaltyMultiplier = offer.deliveryPenaltyMultiplier,
            expectedDeliveryTimeSeconds = offer.expectedDeliveryTimeSeconds
        };

        return CalculateQuestReputationExp(previewQuest, PackageDurabilityManager.DeliveryQuality.Good);
    }

    public int GetPreviewBaseReputationExpReward(QuestOffer offer)
    {
        if (!offer.valid)
            return 0;

        ActiveQuest previewQuest = new ActiveQuest
        {
            distanceAtAccept = offer.distance,
            difficulty = offer.difficulty,
            reputationRankIndex = offer.reputationRankIndex,
            deliveryType = offer.deliveryType,
            deliveryTimeMultiplier = offer.deliveryTimeMultiplier,
            deliveryRewardMultiplier = 1f,
            expectedDeliveryTimeSeconds = offer.expectedDeliveryTimeSeconds
        };

        return CalculateQuestReputationExp(previewQuest, PackageDurabilityManager.DeliveryQuality.Good);
    }
    public float GetPreviewDeliveryTimeSeconds(QuestOffer offer)
    {
        if (!offer.valid)
            return 0f;

        ActiveQuest previewQuest = new ActiveQuest
        {
            distanceAtAccept = offer.distance,
            difficulty = offer.difficulty,
            reputationRankIndex = offer.reputationRankIndex,
            deliveryType = offer.deliveryType,
            deliveryTimeMultiplier = offer.deliveryTimeMultiplier,
            deliveryRewardMultiplier = offer.deliveryRewardMultiplier,
            expectedDeliveryTimeSeconds = offer.expectedDeliveryTimeSeconds
        };

        if (offer.expectedDeliveryTimeSeconds > 0f)
            return offer.expectedDeliveryTimeSeconds;

        return CalculateExpectedDeliveryTimeSeconds(previewQuest);
    }
    public bool AcceptQuest(int orderId) => AcceptQuest(orderId, out _);

    public bool AcceptQuest(int orderId, out int questId)
    {
        questId = -1;
        if (_active.Count >= maxAcceptedQuests || HasActiveOrder(orderId))
            return false;

        if (!TryGetOffer(orderId, out var offer) || !TryGetStationOrder(orderId, out var order))
            return false;

        // Packages and timers need a unique runtime ID for each acceptance.
        questId = _nextQuestId++;
        var q = new ActiveQuest
        {
            questId = questId,
            orderId = offer.orderId,
            npcDefinition = order.NPC,
            itemDefinition = order.Item,
            npcDisplayName = order.Client.displayName,
            fromCoord = offer.fromCoord,
            npcId = offer.npcId,
            toCoord = offer.toCoord,
            toWorldPos = offer.toWorldPos,
            distanceAtAccept = offer.distance,
            itemBasePay = offer.itemBasePay,
            difficulty = offer.difficulty,
            reputationRankIndex = offer.reputationRankIndex,
            deliveryType = offer.deliveryType,
            deliveryTimeMultiplier = offer.deliveryTimeMultiplier,
            deliveryRewardMultiplier = offer.deliveryRewardMultiplier,
            deliveryPenaltyMultiplier = offer.deliveryPenaltyMultiplier,
            expectedDeliveryTimeSeconds = offer.expectedDeliveryTimeSeconds,
            heatLevel = offer.heatLevel,
            cargoEffectType = offer.cargoEffectType,
            sourceFaction = offer.sourceFaction,
            questTitle = offer.questTitle,
            shortDescription = offer.shortDescription,
            fullDescription = offer.fullDescription,
            deliveryItemName = offer.deliveryItemName,
            destinationName = offer.destinationName,
        };

        q.intactCredits = Mathf.RoundToInt(CalculateQuestCredits(q));
        _active.Add(q);
        RefreshCargoHoldCount();
        if (PackageDurabilityManager.Instance != null)
            PackageDurabilityManager.Instance.RegisterQuest(q);
        RefreshClosestQuest();
        if (WantedLevelManager.Instance != null)
            WantedLevelManager.Instance.RegisterPackageHeat(q.questId, q.heatLevel);
        ActiveQuestsChanged?.Invoke();
        return true;
    }

    private int CompleteQuestsByCoord(Vector3Int coord, out int completed)
    {
        completed = 0;

        // -1 means no delivery completed.
        int returnedQualityIndex = -1;

        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (_active[i].toCoord == coord)
            {
                int qualityIndex = GiveQuestReward(_active[i]);

                // If multiple quests complete at the same station,
                // return the worst quality so the station reaction matches the harshest delivery.
                if (returnedQualityIndex == -1 || qualityIndex < returnedQualityIndex)
                    returnedQualityIndex = qualityIndex;

                if (PackageDurabilityManager.Instance != null)
                    PackageDurabilityManager.Instance.RemoveQuest(_active[i].questId);

                if (WantedLevelManager.Instance != null)
                    WantedLevelManager.Instance.RemovePackageHeat(_active[i].questId);
                _active.RemoveAt(i);
                completed++;
            }
        }

        if (completed > 0)
        {
            RefreshCargoHoldCount();
            RefreshClosestQuest();
            ActiveQuestsChanged?.Invoke();

            if (SaveManager.Instance != null)
                SaveManager.Instance.SaveNow();
        }

        return returnedQualityIndex;
    }

    public int NotifyArrivedAt(Vector3Int coord)
    {
        int completed;
        int qualityIndex = CompleteQuestsByCoord(coord, out completed);

        if (completed > 0)
            Debug.Log($"Completed {completed} quest(s) at {coord}. QualityIndex={qualityIndex}");

        return qualityIndex;
    }
    public bool FailQuest(int questId)
    {
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (_active[i].questId == questId)
            {
                ActiveQuest failedQuest = _active[i];

                if (WantedLevelManager.Instance != null)
                    WantedLevelManager.Instance.RemovePackageHeat(_active[i].questId);
                _active.RemoveAt(i);
                RefreshCargoHoldCount();
                RefreshClosestQuest();

                HandleFailedQuestPenalty(failedQuest);
                ActiveQuestsChanged?.Invoke();

                Debug.Log($"[NPCQuestManager] Quest failed/expired. questId={questId}");

                return true;
            }
        }

        Debug.LogWarning($"[NPCQuestManager] Tried to fail quest, but no active quest matched questId={questId}");
        return false;
    }
    private void HandleFailedQuestPenalty(ActiveQuest quest)
    {
        int reputationExpReward = CalculateQuestReputationExp(quest, PackageDurabilityManager.DeliveryQuality.Failed);

        if (RewardPopupUI.Instance != null)
        {
            RewardPopupUI.Instance.ShowDeliveryReward(
                "<color=#FF3D3D>Delivery Failed</color>",
                0f,
                null,
                reputationExpReward
            );
        }

        if (FamilyReputationManager.Instance != null)
        {
            FamilyReputationManager.Instance.AddReputationExp(
                reputationExpReward
            );
        }
    }

    private QuestOffer GenerateOfferForOrder(StationOrder order)
    {
        var offer = new QuestOffer
        {
            orderId = order.OrderId,
            npcId = order.Client.npcId,
            fromCoord = _currentStationCoord,
            fromWorldPos = _currentStationWorldPos,
            valid = false,
            difficulty = 1,
            reputationRankIndex = _currentOfferRankIndex,
            deliveryType = DeliveryType.Standard,
            deliveryTimeMultiplier = 1f,
            deliveryRewardMultiplier = 1f,
            expectedDeliveryTimeSeconds = 0f
        };

        if (!_hasStationContext || !posManager) return offer;

        // Preserve procedural quest rolls and give each authored order its own seed.
        int rollId = order.NPC ? order.OrderId : order.Client.npcId;
        int seed = unchecked(globalSeed * 73856093 ^ rollId * 19349663 ^ _currentStationCoord.GetHashCode());
        var rng = new System.Random(seed);

        // Pick difficulty (random for now, deterministic due to seed)
        RankQuestConfig rankConfig = GetRankQuestConfig(_currentOfferRankIndex);
        int difficulty = PickDifficulty(rng, rankConfig);
        offer.difficulty = difficulty;
        ApplyDeliveryTypeModifiers(ref offer, rng);

        // Convert difficulty into a distance band inside [minTargetDistance .. pickRadius]
        float tMin01, tMax01;
        GetDifficultyBand01(difficulty, GetHighestConfiguredDifficulty(), out tMin01, out tMax01);

        float minD = minTargetDistance;
        float maxD = pickRadius;

        // Band distances in world units
        float bandMin = Mathf.Lerp(minD, maxD, tMin01);
        float bandMax = Mathf.Lerp(minD, maxD, tMax01);

        float bandMin2 = bandMin * bandMin;
        float bandMax2 = bandMax * bandMax;

        // Helper local function: test a coord against the BAND (not global min/max)
        bool TryCoord(Vector3Int c, out Vector3 wpos)
        {
            wpos = default;

            if (c == _currentStationCoord) return false;

            if (!posManager.TryGetStationWorldPose(c, out var pos, out _))
                return false;

            float d2 = (pos - _currentStationWorldPos).sqrMagnitude;

            if (d2 < bandMin2) return false;
            if (d2 > bandMax2) return false;

            wpos = pos;
            return true;
        }

        // Convert band to ring range so we don't always start at ring 1 (near bias)
        float chunk = Mathf.Max(1f, posManager.chunkSize);
        int ringMin = Mathf.Max(1, Mathf.FloorToInt(bandMin / chunk));
        int ringMax = Mathf.Max(ringMin, Mathf.CeilToInt(bandMax / chunk));

        // Respect your global cap too
        int rMax = Mathf.Max(1, maxRingRadiusChunks);
        int maxRadiusByPick = Mathf.CeilToInt(pickRadius / chunk);
        rMax = Mathf.Min(rMax, Mathf.Max(1, maxRadiusByPick));

        ringMax = Mathf.Min(ringMax, rMax);

        Vector3Int chosenCoord = default;
        Vector3 chosenPos = default;
        bool found = false;

        // Search only within ringMin..ringMax to enforce the band + reduce near bias
        for (int ring = ringMin; ring <= ringMax && !found; ring++)
        {
            int tries = Mathf.Max(1, samplesPerRing);

            for (int t = 0; t < tries; t++)
            {
                int face = rng.Next(0, 6);

                int x = rng.Next(-ring, ring + 1);
                int y = rng.Next(-ring, ring + 1);
                int z = rng.Next(-ring, ring + 1);

                switch (face)
                {
                    case 0: x = ring; break;
                    case 1: x = -ring; break;
                    case 2: y = ring; break;
                    case 3: y = -ring; break;
                    case 4: z = ring; break;
                    case 5: z = -ring; break;
                }

                Vector3Int c = new Vector3Int(
                    _currentStationCoord.x + x,
                    _currentStationCoord.y + y,
                    _currentStationCoord.z + z
                );

                if (TryCoord(c, out var wpos))
                {
                    chosenCoord = c;
                    chosenPos = wpos;
                    found = true;
                    break;
                }
            }
        }

        // Fallback: if band failed, relax back toward your old logic (still bounded by pickRadius)
        if (!found)
        {
            float relaxedMin2 = (minTargetDistance * 0.25f) * (minTargetDistance * 0.25f);
            float max2 = pickRadius * pickRadius;

            for (int ring = 1; ring <= rMax && !found; ring++)
            {
                for (int t = 0; t < Mathf.Max(1, samplesPerRing); t++)
                {
                    int face = rng.Next(0, 6);

                    int x = rng.Next(-ring, ring + 1);
                    int y = rng.Next(-ring, ring + 1);
                    int z = rng.Next(-ring, ring + 1);

                    switch (face)
                    {
                        case 0: x = ring; break;
                        case 1: x = -ring; break;
                        case 2: y = ring; break;
                        case 3: y = -ring; break;
                        case 4: z = ring; break;
                        case 5: z = -ring; break;
                    }

                    Vector3Int c = new Vector3Int(
                        _currentStationCoord.x + x,
                        _currentStationCoord.y + y,
                        _currentStationCoord.z + z
                    );

                    if (c == _currentStationCoord) continue;

                    if (!posManager.TryGetStationWorldPose(c, out var pos, out _))
                        continue;

                    float d2 = (pos - _currentStationWorldPos).sqrMagnitude;
                    if (d2 < relaxedMin2) continue;
                    if (d2 > max2) continue;

                    chosenCoord = c;
                    chosenPos = pos;
                    found = true;
                    break;
                }
            }
        }

        if (!found)
            return offer;

        offer.toCoord = chosenCoord;
        offer.toWorldPos = chosenPos;
        offer.distance = Vector3.Distance(_currentStationWorldPos, chosenPos);
        offer.expectedDeliveryTimeSeconds = CalculateExpectedDeliveryTimeSeconds(offer.distance, offer.deliveryTimeMultiplier);

        offer.destinationName = BuildDestinationName(chosenCoord);

        if (order.NPC && order.Item)
        {
            // The card has already rolled its item. Don't let legacy flavor replace it.
            offer.sourceFaction = order.NPC.faction;
            offer.itemBasePay = order.Item.BasePay;
            // Preserve the original urgency adjustment for negative reputation.
            offer.deliveryPenaltyMultiplier = ResolveDeliveryRewardMultiplier(offer.deliveryRewardMultiplier);
            offer.deliveryRewardMultiplier = offer.deliveryPenaltyMultiplier * GetFragilityRewardMultiplier(order.Item.Fragility);
            offer.questTitle = offer.deliveryItemName = order.Item.DisplayName;
            offer.shortDescription = offer.fullDescription =
                $"Deliver {offer.deliveryItemName} to {offer.destinationName}.";
            offer.valid = true;
            return offer;
        }

        QuestFlavor flavor = QuestFlavorUtil.Generate(order.Client, offer, offer.destinationName, seed);

        offer.questTitle = flavor.questTitle;
        offer.shortDescription = flavor.shortDescription;
        offer.fullDescription = flavor.fullDescription;
        offer.deliveryItemName = flavor.deliveryItemName;

        offer.heatLevel = flavor.heatLevel;
        offer.cargoEffectType = flavor.cargoEffectType;
        offer.sourceFaction = flavor.sourceFaction;

        // Flavor determines cargo and heat, so combine bonuses only after it is assigned.
        // Bake this once into the existing field used by previews, acceptance and UI.
        offer.deliveryRewardMultiplier *= GetCargoEffectRewardMultiplier(offer.cargoEffectType) * GetRiskyRewardMultiplier(offer.heatLevel);
        offer.deliveryPenaltyMultiplier = offer.deliveryRewardMultiplier;

        offer.valid = true;
        return offer;
    }
    public bool HasActiveOrder(int orderId)
    {
        for (int i = 0; i < _active.Count; i++)
        {
            if (_active[i].orderId == orderId && _active[i].fromCoord == _currentStationCoord)
                return true;
        }

        return false;
    }
    private static void GetDifficultyBand01(int difficulty, int maxDifficulty, out float tMin, out float tMax)
    {
        maxDifficulty = Mathf.Max(MinQuestDifficulty, maxDifficulty);
        difficulty = Mathf.Clamp(difficulty, MinQuestDifficulty, maxDifficulty);

        float bandSize = 1f / maxDifficulty;
        tMin = (difficulty - MinQuestDifficulty) * bandSize;
        tMax = difficulty == maxDifficulty ? 1f : difficulty * bandSize;
    }

    private int GetHighestConfiguredDifficulty()
    {
        int highestDifficulty = Mathf.Max(MinQuestDifficulty, maxDifficulty);

        if (difficultyRewardConfigs != null)
        {
            for (int i = 0; i < difficultyRewardConfigs.Length; i++)
                highestDifficulty = Mathf.Max(highestDifficulty, difficultyRewardConfigs[i].difficulty);
        }

        if (rankQuestConfigs != null)
        {
            for (int i = 0; i < rankQuestConfigs.Length; i++)
                highestDifficulty = Mathf.Max(highestDifficulty, rankQuestConfigs[i].maxDifficulty);
        }

        return highestDifficulty;
    }
    private RankQuestConfig GetRankQuestConfig(int rankIndex)
    {
        RankQuestConfig config = default;

        if (rankQuestConfigs != null && rankQuestConfigs.Length > 0)
        {
            int configIndex = Mathf.Clamp(rankIndex, 0, rankQuestConfigs.Length - 1);
            config = rankQuestConfigs[configIndex];
        }

        if (config.minDifficulty <= 0)
            config.minDifficulty = MinQuestDifficulty;

        if (config.maxDifficulty <= 0)
            config.maxDifficulty = Mathf.Max(config.minDifficulty, maxDifficulty);

        config.minDifficulty = Mathf.Max(MinQuestDifficulty, config.minDifficulty);
        config.maxDifficulty = Mathf.Max(config.minDifficulty, config.maxDifficulty);

        if (config.creditMultiplier <= 0f)
            config.creditMultiplier = 1f;

        if (config.reputationMultiplier <= 0f)
            config.reputationMultiplier = 1f;

        return config;
    }
    private int PickDifficulty(System.Random rng, RankQuestConfig rankConfig)
    {
        int minDifficulty = Mathf.Max(MinQuestDifficulty, rankConfig.minDifficulty);
        int maxRankDifficulty = Mathf.Max(minDifficulty, rankConfig.maxDifficulty);

        if (rankConfig.difficultyWeights != null && rankConfig.difficultyWeights.Length > 0)
        {
            int totalWeight = 0;

            for (int i = 0; i < rankConfig.difficultyWeights.Length; i++)
            {
                int difficulty = Mathf.Clamp(rankConfig.difficultyWeights[i].difficulty, minDifficulty, maxRankDifficulty);
                int weight = Mathf.Max(0, rankConfig.difficultyWeights[i].weight);

                if (difficulty <= 0 || weight <= 0)
                    continue;

                totalWeight += weight;
            }

            if (totalWeight > 0)
            {
                int roll = rng.Next(0, totalWeight);
                int cursor = 0;

                for (int i = 0; i < rankConfig.difficultyWeights.Length; i++)
                {
                    int difficulty = Mathf.Clamp(rankConfig.difficultyWeights[i].difficulty, minDifficulty, maxRankDifficulty);
                    int weight = Mathf.Max(0, rankConfig.difficultyWeights[i].weight);

                    if (difficulty <= 0 || weight <= 0)
                        continue;

                    cursor += weight;

                    if (roll < cursor)
                        return difficulty;
                }
            }
        }

        return rng.Next(minDifficulty, maxRankDifficulty + 1);
    }
    private void ApplyDeliveryTypeModifiers(ref QuestOffer offer, System.Random rng)
    {
        DeliveryType deliveryType = PickDeliveryType(rng);
        float rankT = GetRankProgress01(offer.reputationRankIndex);

        offer.deliveryType = deliveryType;
        offer.deliveryTimeMultiplier = GetDeliveryTimeMultiplier(deliveryType, rankT);
        offer.deliveryRewardMultiplier = GetDeliveryRewardMultiplier(deliveryType, rankT);
    }
    private DeliveryType PickDeliveryType(System.Random rng)
    {
        int urgentWeight = Mathf.Max(0, urgentDeliveryWeight);
        int standardWeight = Mathf.Max(0, standardDeliveryWeight);
        int relaxedWeight = Mathf.Max(0, relaxedDeliveryWeight);
        int totalWeight = urgentWeight + standardWeight + relaxedWeight;

        if (totalWeight <= 0)
            return DeliveryType.Standard;

        int roll = rng.Next(0, totalWeight);

        if (roll < urgentWeight)
            return DeliveryType.Urgent;

        roll -= urgentWeight;

        if (roll < standardWeight)
            return DeliveryType.Standard;

        return DeliveryType.Relaxed;
    }
    private float GetRankProgress01(int rankIndex)
    {
        int maxRankIndex = rankQuestConfigs != null && rankQuestConfigs.Length > 0
            ? rankQuestConfigs.Length - 1
            : 0;

        if (maxRankIndex <= 0)
            return 0f;

        return Mathf.Clamp01((float)Mathf.Clamp(rankIndex, 0, maxRankIndex) / maxRankIndex);
    }
    private float GetDeliveryTimeMultiplier(DeliveryType deliveryType, float rankT)
    {
        switch (deliveryType)
        {
            case DeliveryType.Urgent:
                return Mathf.Lerp(urgentTimeMultiplierRange.x, urgentTimeMultiplierRange.y, rankT);

            case DeliveryType.Relaxed:
                return Mathf.Lerp(relaxedTimeMultiplierRange.x, relaxedTimeMultiplierRange.y, rankT);

            default:
                return 1f;
        }
    }
    private float GetDeliveryRewardMultiplier(DeliveryType deliveryType, float rankT)
    {
        switch (deliveryType)
        {
            case DeliveryType.Urgent:
                return Mathf.Lerp(urgentRewardMultiplierRange.x, urgentRewardMultiplierRange.y, rankT);

            case DeliveryType.Relaxed:
                return Mathf.Lerp(relaxedRewardMultiplierRange.x, relaxedRewardMultiplierRange.y, rankT);

            default:
                return 1f;
        }
    }
    public float GetFragilityRewardMultiplier(FragilityTier tier)
    {
        float multiplier = tier switch
        {
            FragilityTier.Sturdy => sturdyRewardMultiplier,
            FragilityTier.Normal => normalRewardMultiplier,
            FragilityTier.Fragile => fragileRewardMultiplier,
            FragilityTier.Delicate => delicateRewardMultiplier,
            _ => 1f
        };
        return Mathf.Max(0.01f, multiplier);
    }

    public float GetCargoEffectRewardMultiplier(CargoEffectType cargoEffectType)
    {
        return cargoEffectType == CargoEffectType.None
            ? 1f
            : Mathf.Max(1f, cargoEffectRewardMultiplier);
    }

    public float GetRiskyRewardMultiplier(int heatLevel)
    {
        if (heatLevel <= 0)
            return 1f;

        float heatT = (Mathf.Clamp(heatLevel, 1, 5) - 1) / 4f;
        float minMultiplier = Mathf.Max(1f, riskyRewardMultiplierRange.x);
        float maxMultiplier = Mathf.Max(minMultiplier, riskyRewardMultiplierRange.y);
        return Mathf.Lerp(minMultiplier, maxMultiplier, heatT);
    }

    private static float ResolveDeliveryRewardMultiplier(float multiplier)
    {
        // Older/default quest data can have an unset (0) multiplier.
        // Preserve positive values below 1 for relaxed deliveries.
        return multiplier > 0f ? multiplier : 1f;
    }

    private float CalculateExpectedDeliveryTimeSeconds(float distance, float timeMultiplier)
    {
        ActiveQuest previewQuest = new ActiveQuest
        {
            distanceAtAccept = distance,
            deliveryTimeMultiplier = timeMultiplier
        };

        return CalculateExpectedDeliveryTimeSeconds(previewQuest);
    }

    private float CalculateExpectedDeliveryTimeSeconds(ActiveQuest quest)
    {
        PackageDurabilityManager packageManager = packageDurabilityManager != null
            ? packageDurabilityManager
            : PackageDurabilityManager.Instance;
        if (packageManager == null)
            packageManager = FindFirstObjectByType<PackageDurabilityManager>();

        if (packageManager != null)
            return packageManager.CalculateStartingDeliveryTime(quest);

        return 0f;
    }
    private int GetCurrentReputationRankIndex()
    {
        if (FamilyReputationManager.Instance == null)
            return 0;

        return FamilyReputationManager.Instance.GetCurrentRankIndex();
    }
    private void RefreshClosestQuest()
    {
        HasClosestQuest = false;
        ClosestQuest = default;

        if (_active.Count == 0)
            return;

        int bestIndex = 0;
        float bestDistance = _active[0].distanceAtAccept;

        for (int i = 1; i < _active.Count; i++)
        {
            if (_active[i].distanceAtAccept < bestDistance)
            {
                bestDistance = _active[i].distanceAtAccept;
                bestIndex = i;
            }
        }

        ClosestQuest = _active[bestIndex];
        HasClosestQuest = true;
    }
    private int GiveQuestReward(ActiveQuest quest)
    {
        ModuleInventoryManager inv = inventoryManager ? inventoryManager : ModuleInventoryManager.Instance;

        if (inv == null)
        {
            Debug.LogWarning("[NPCQuestManager] Cannot give quest reward. No inventory manager found.");
            return 0;
        }

        float integrity = 100f;

        if (PackageDurabilityManager.Instance != null)
        {
            PackageDurabilityManager.Instance.TryGetPackageIntegrity(quest.questId, out integrity);
        }

        bool isLate = PackageDurabilityManager.Instance != null && PackageDurabilityManager.Instance.IsPackageLate(quest.questId);

        PackageDurabilityManager.DeliveryQuality quality =
            isLate
                ? PackageDurabilityManager.DeliveryQuality.Failed
                : PackageDurabilityManager.Instance != null
                    ? PackageDurabilityManager.Instance.GetDeliveryQuality(integrity)
                    : PackageDurabilityManager.DeliveryQuality.Good;

        float multiplier =
            PackageDurabilityManager.Instance != null
                ? PackageDurabilityManager.Instance.GetRewardMultiplier(quality)
                : 1f;

        float rawCredits = CalculateQuestCredits(quest);

        float finalCredits = Mathf.Round(rawCredits * multiplier);

        if (finalCredits > 0f)
            inv.GiveXCredits(finalCredits);

        float moduleRewardChance = GetModuleRewardChance(quality);
        bool shouldGiveModule = UnityEngine.Random.value <= moduleRewardChance;

        ModuleData rewardModule = null;

        if (shouldGiveModule)
            rewardModule = inv.GiveModuleRewardFromCurrentReputation();

        bool gaveModule = rewardModule != null;

        int reputationExpReward = CalculateQuestReputationExp(quest, quality);

        if (RewardPopupUI.Instance != null)
        {
            RewardPopupUI.Instance.ShowDeliveryReward(
                FormatDeliveryQuality(quality),
                finalCredits,
                rewardModule,
                reputationExpReward
            );
        }

        if (FamilyReputationManager.Instance != null)
        {
            FamilyReputationManager.Instance.AddReputationExp(
                reputationExpReward
            );
        }

        if (SaveManager.Instance != null)
            SaveManager.Instance.RecordDelivery(finalCredits);

        Debug.Log(
            $"[NPCQuestManager] Delivery complete. " +
            $"Quality={quality}, Late={isLate}, Integrity={integrity:0}%, " +
            $"Difficulty={quest.difficulty}, OfferRank={quest.reputationRankIndex}, " +
            $"Credits={finalCredits:0}, ReputationXP={reputationExpReward}, ModuleGiven={gaveModule}"
        );

        return GetDeliveryQualityIndex(quality);
    }
    private float CalculateQuestCredits(ActiveQuest quest)
    {
        RankQuestConfig rankConfig = GetRankQuestConfig(quest.reputationRankIndex);
        DifficultyRewardConfig difficultyConfig = GetDifficultyRewardConfig(quest.difficulty);

        float distanceRate = difficultyConfig.distanceCreditRate > 0f
            ? difficultyConfig.distanceCreditRate
            : distanceCreditRate;

        float difficultyCredits = difficultyConfig.baseCredits > 0f
            ? difficultyConfig.baseCredits
            : baseCreditReward + (quest.difficulty * rewardPerDifficulty);

        float distanceBonus = quest.distanceAtAccept * distanceRate;
        float rawCredits = quest.itemBasePay + difficultyCredits + distanceBonus;

        float rankAdjustedCredits = (rawCredits * rankConfig.creditMultiplier) + rankConfig.creditBonus;
        return rankAdjustedCredits * ResolveDeliveryRewardMultiplier(quest.deliveryRewardMultiplier);
    }
    private int CalculateQuestReputationExp(ActiveQuest quest, PackageDurabilityManager.DeliveryQuality quality)
    {
        RankQuestConfig rankConfig = GetRankQuestConfig(quest.reputationRankIndex);
        DifficultyRewardConfig difficultyConfig = GetDifficultyRewardConfig(quest.difficulty);

        int baseReputationExp = difficultyConfig.baseReputationExp > 0
            ? difficultyConfig.baseReputationExp
            : GetFallbackBaseReputationExp(quest.difficulty);

        float rawReputationExp = (baseReputationExp * rankConfig.reputationMultiplier) + rankConfig.reputationBonus;
        float qualityMultiplier = GetReputationQualityMultiplier(quality);

        float deliveryMultiplier = ResolveDeliveryRewardMultiplier(
            qualityMultiplier < 0f && quest.deliveryPenaltyMultiplier > 0f
                ? quest.deliveryPenaltyMultiplier
                : quest.deliveryRewardMultiplier);
        return Mathf.RoundToInt(rawReputationExp * deliveryMultiplier * qualityMultiplier);
    }
    private DifficultyRewardConfig GetDifficultyRewardConfig(int difficulty)
    {
        if (difficultyRewardConfigs != null)
        {
            for (int i = 0; i < difficultyRewardConfigs.Length; i++)
            {
                if (difficultyRewardConfigs[i].difficulty == difficulty)
                    return difficultyRewardConfigs[i];
            }
        }

        return new DifficultyRewardConfig
        {
            difficulty = difficulty,
            baseCredits = baseCreditReward + (difficulty * rewardPerDifficulty),
            distanceCreditRate = distanceCreditRate
        };
    }
    private string BuildDestinationName(Vector3Int coord)
    {
        int nameSeed = posManager != null ? posManager.globalSeed : globalSeed;
        return StationNameUtil.StationName(coord, nameSeed);
    }
    private int GetFallbackBaseReputationExp(int difficulty)
    {
        switch (difficulty)
        {
            case 1:
                return 180;

            case 2:
                return 300;

            case 3:
                return 475;

            case 4:
                return 700;

            case 5:
                return 975;

            case 6:
                return 1350;

            case 7:
                return 1850;

            default:
                return Mathf.Max(0, Mathf.RoundToInt(120f + (Mathf.Max(1, difficulty) * 120f)));
        }
    }
    private float GetReputationQualityMultiplier(PackageDurabilityManager.DeliveryQuality quality)
    {
        switch (quality)
        {
            case PackageDurabilityManager.DeliveryQuality.Perfect:
                return perfectDeliveryReputationMultiplier;

            case PackageDurabilityManager.DeliveryQuality.Good:
                return goodDeliveryReputationMultiplier;

            case PackageDurabilityManager.DeliveryQuality.Damaged:
                return damagedDeliveryReputationMultiplier;

            case PackageDurabilityManager.DeliveryQuality.BarelyDelivered:
                return barelyDeliveredReputationMultiplier;

            case PackageDurabilityManager.DeliveryQuality.Failed:
                return failedDeliveryReputationMultiplier;

            default:
                return 0f;
        }
    }
    private float GetModuleRewardChance(PackageDurabilityManager.DeliveryQuality quality)
    {
        switch (quality)
        {
            case PackageDurabilityManager.DeliveryQuality.Perfect:
                return 0.50f; // 50% chance

            case PackageDurabilityManager.DeliveryQuality.Good:
                return 0.25f; // 25% chance

            default:
                return 0f;
        }
    }
    private int GetDeliveryQualityIndex(PackageDurabilityManager.DeliveryQuality quality)
    {
        switch (quality)
        {
            case PackageDurabilityManager.DeliveryQuality.Failed:
                return 0;

            case PackageDurabilityManager.DeliveryQuality.BarelyDelivered:
                return 1;

            case PackageDurabilityManager.DeliveryQuality.Damaged:
                return 2;

            case PackageDurabilityManager.DeliveryQuality.Good:
                return 3;

            case PackageDurabilityManager.DeliveryQuality.Perfect:
                return 4;

            default:
                return -1;
        }
    }
    private string FormatDeliveryQuality(PackageDurabilityManager.DeliveryQuality quality)
    {
        switch (quality)
        {
            case PackageDurabilityManager.DeliveryQuality.Perfect:
                return "<color=#B84DFF>Perfect Delivery</color>";

            case PackageDurabilityManager.DeliveryQuality.Good:
                return "<color=#4DFF88>Good Delivery</color>";

            case PackageDurabilityManager.DeliveryQuality.Damaged:
                return "<color=#FFD84D>Damaged Delivery</color>";

            case PackageDurabilityManager.DeliveryQuality.BarelyDelivered:
                return "<color=#FF8A3D>Barely Delivered</color>";

            case PackageDurabilityManager.DeliveryQuality.Failed:
                return "<color=#FF3D3D>Delivery Failed</color>";

            default:
                return "<color=#FFFFFF>Delivery Complete</color>";
        }
    }
    private void RefreshCargoHoldCount()
    {
        if (cargoHoldCount != null)
            cargoHoldCount.text = $"{_active.Count:00} / {maxAcceptedQuests:00}";
    }
}
