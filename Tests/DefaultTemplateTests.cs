using Model;

namespace Tests;

/// <summary>CreateDefault copies a shared template, so changing one copy must not change the next one.</summary>
[TestClass]
public class DefaultTemplateTests
{
    [TestMethod]
    public void RenamingOnePlayerDoesNotRenameTheDefault()
    {
        ProfileData first = ProfileData.CreateDefault(Guid.NewGuid());
        string original = first.DisplayName.PlayerName;
        first.DisplayName = first.DisplayName with { PlayerName = "someone else" };
        Assert.AreEqual(original, ProfileData.CreateDefault(Guid.NewGuid()).DisplayName.PlayerName);
    }

    [TestMethod]
    public void WeaponLoadoutsDoNotShareSlots()
    {
        WeaponLoadout first = WeaponLoadout.CreateDefault(Guid.NewGuid());
        WeaponLoadout second = WeaponLoadout.CreateDefault(Guid.NewGuid());
        foreach (System.Reflection.PropertyInfo slot in typeof(WeaponLoadout).GetProperties().Where(p => p.PropertyType == typeof(WeaponData)))
        {
            WeaponData firstSlot = (WeaponData)slot.GetValue(first)!;
            WeaponData secondSlot = (WeaponData)slot.GetValue(second)!;
            Assert.AreNotSame(firstSlot, secondSlot, slot.Name);
            if (firstSlot.Attachment != null)
            {
                Assert.AreNotSame(firstSlot.Attachment, secondSlot.Attachment, slot.Name);
            }
        }
    }

    [TestMethod]
    public void NewInventoriesLeaveTheDefaultsAlone()
    {
        Guid before = DefaultInventory.Get().StackableItems[0].InstanceId;
        Guid player = Guid.NewGuid();
        DefaultInventory copy = DefaultInventory.CreateFor(player);
        Assert.AreEqual(player, copy.StackableItems[0].OwningPlayerId);
        Assert.AreEqual(before, DefaultInventory.Get().StackableItems[0].InstanceId);
    }
}
