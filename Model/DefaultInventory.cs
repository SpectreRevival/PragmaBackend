namespace Model;

public record class DefaultInventory
{
    private static readonly DefaultInventory defaultData = Read();

    public required StackableItem[] StackableItems { get; set; }
    public required CustomizedInstancedItem[] CustomizedInstancedItems { get; set; }
    public required ProgressionTrackingItem[] ProgresionTrackingItems { get; set; }
    public required SponsorUnlockTrackerItem[] SponsorUnlockItems { get; set; }

    /// <summary>The shared template. Its items have no owner and no instance id, so never change or save them.</summary>
    public static DefaultInventory Get()
    {
        return defaultData;
    }

    /// <summary>The default items for a new player, with fresh instance ids. The shared template stays untouched.</summary>
    public static DefaultInventory CreateFor(Guid playerId)
    {
        DefaultInventory inventory = Read();
        foreach (StackableItem item in inventory.StackableItems)
        {
            item.InstanceId = Guid.NewGuid();
            item.OwningPlayerId = playerId;
        }
        foreach (CustomizedInstancedItem item in inventory.CustomizedInstancedItems)
        {
            item.InstanceId = Guid.NewGuid();
            item.OwningPlayerId = playerId;
        }
        foreach (ProgressionTrackingItem item in inventory.ProgresionTrackingItems)
        {
            item.InstanceId = Guid.NewGuid();
            item.OwningPlayerId = playerId;
        }
        foreach (SponsorUnlockTrackerItem item in inventory.SponsorUnlockItems)
        {
            item.InstanceId = Guid.NewGuid();
            item.OwningPlayerId = playerId;
        }
        return inventory;
    }

    private static DefaultInventory Read()
    {
        return Defaults.Read<DefaultInventory>("Inventory.json", "InstanceId", "OwningPlayerId");
    }
}
