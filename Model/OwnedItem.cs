namespace Model;

/// <summary>An item that belongs to a player.</summary>
public interface IOwnedItem
{
    Guid OwningPlayerId { get; }
}

public sealed partial class StackableItem : IOwnedItem
{
}

public sealed partial class CustomizedInstancedItem : IOwnedItem
{
}

public sealed partial class ProgressionTrackingItem : IOwnedItem
{
}

public sealed partial class SponsorUnlockTrackerItem : IOwnedItem
{
}
