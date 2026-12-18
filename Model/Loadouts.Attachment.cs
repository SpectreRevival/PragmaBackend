namespace Model;

public sealed partial record WeaponData
{
    private static partial void AttachmentToPacket(WeaponAttachment? value, Packets.WeaponData packet)
    {
        if (value is not null)
        {
            packet.AttachmentItemInstanceId = value.AttachmentItemInstanceId.ToString();
            packet.AttachmentItemCatalogId = value.AttachmentItemCatalogId;
        }
    }

    // the client never sends attachmentItemCatalogId (charms are saved by instance only), so requiring it here would
    // drop every equipped charm. SaveWeaponLoadout fills in the catalog id from the item.
    private static partial WeaponAttachment? AttachmentFromPacket(Packets.WeaponData packet)
    {
        return Guid.TryParse(packet.AttachmentItemInstanceId, out Guid instanceId) && instanceId != Guid.Empty
            ? new WeaponAttachment { AttachmentItemInstanceId = instanceId, AttachmentItemCatalogId = packet.AttachmentItemCatalogId }
            : null;
    }
}
