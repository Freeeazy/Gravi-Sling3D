// One station can have several orders from the same client.
public readonly struct StationOrder
{
    // Reserve a bit for the original board during migration. -1 means unbound in UI.
    private const int LegacyFlag = 1 << 30;
    public static bool IsLegacy(int id) => (id & LegacyFlag) != 0;

    public static int GetId(int seed, int slot, bool legacy = false)
    {
        int id = unchecked(seed * 397 + slot) & (LegacyFlag - 1);
        return legacy ? id | LegacyFlag : id;
    }

    public readonly int OrderId;
    public readonly NPCData Client;
    public readonly NPCDefinition NPC;
    public readonly ItemDefinition Item;

    public StationOrder(int orderId, int npcId, NPCDefinition npc, ItemDefinition item)
    {
        OrderId = orderId;
        var profile = new NPCProfile { npcId = npcId, primaryFaction = npc.faction, ageBand = npc.ageBand };
        Client = new NPCData(npcId, npc.DisplayName, profile);
        NPC = npc;
        Item = item;
    }

    public StationOrder(NPCData legacyClient)
    {
        OrderId = GetId(legacyClient.npcId, 0, legacy: true);
        Client = legacyClient;
        NPC = null;
        Item = null;
    }
}
