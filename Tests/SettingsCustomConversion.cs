using TestPackets;

namespace Tests.Generated;

// the conversion GeneratorTests checks for a field marked custom: one composite sent as two flat packet fields
public sealed partial class Settings
{
    private static partial void ExtraToPacket(Part? value, SettingsPacket packet)
    {
        if (value is not null)
        {
            packet.ExtraId = value.PartId.ToString();
            packet.ExtraText = value.Details.FirstOrDefault()?.Text ?? "";
        }
    }

    private static partial Part? ExtraFromPacket(SettingsPacket packet)
    {
        return Guid.TryParse(packet.ExtraId, out Guid id) ? new Part { PartId = id, Details = [new Detail { Text = packet.ExtraText }] } : null;
    }
}
