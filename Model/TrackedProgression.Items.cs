using Npgsql;

namespace Model;

public sealed partial class IndividualTrackedProgression
{
    /// <summary>The packet with the battlepass of the player, which is stored in a table of its own.</summary>
    public async Task<Packets.TrackedProgression> AssemblePacketIndividualProgression(NpgsqlConnection connection)
    {
        Packets.TrackedProgression packet = ToPacket();
        BattlepassData bpData = (await BattlepassData.Retrieve(connection, PlayerId))!;
        packet.BpTrackerData = bpData.ToPacketWithSeason();
        return packet;
    }

    public async Task<Packets.InstancedItem> ToProgressionTrackerItem(NpgsqlConnection connection)
    {
        Packets.InstancedItem packet = new()
        {
            CatalogId = "MtnManualItem:ProgressionTracker",
            InstanceId = Guid.NewGuid().ToString()
        };
        Packets.InstanceExtData ext = new()
        {
            TrackedProgression = await AssemblePacketIndividualProgression(connection)
        };
        packet.Ext = ext;
        return packet;
    }
}

public sealed partial class TeamTrackedProgression
{
    public Packets.InstancedItem ToProgressionTrackerItem()
    {
        Packets.InstancedItem packet = new()
        {
            CatalogId = "MtnManualItem:TeamProgressionTracker",
            InstanceId = Guid.NewGuid().ToString()
        };
        Packets.InstanceExtData ext = new();
        Packets.TrackedProgression prog = ToPacket();
        ext.TrackedProgression = prog;
        packet.Ext = ext;
        return packet;
    }
}
