using FluentAssertions;

using Google.Protobuf;

using Tests.Generated;

namespace Tests;

/// <summary>Tests the code generated for protos/Everything.proto, which uses every feature.</summary>
[TestClass]
public class GeneratorTests
{
    private static Everything CreateExample()
    {
        return new Everything
        {
            Id = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            BigNumber = 9007199254740993,
            NumberAsDouble = 42,
            CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(1740507440512),
            Tags = ["a", "b"],
            FriendIds = [Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"), Guid.Parse("aaaaaaaa-0000-4000-8000-000000000002")],
            Stats = new() { ["kills"] = "3" },
            MainPart = CreatePart("main"),
            Parts = [CreatePart("first"), CreatePart("second")],
            TeamId = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000001"),
            LastPart = CreatePart("last"),
            Mood = Generated.Mood.Angry,
            OtherMood = Generated.Mood.Angry,
            Settings = CreatePart("with \"quotes\" and spaces"),
            Viewed = true,
            Note = "nested",
            Small = -7,
            Enabled = true,
            Bought = true,
            Secret = "never sent"
        };
    }

    private static Part CreatePart(string text)
    {
        return new Part { PartId = Guid.Parse("cccccccc-0000-4000-8000-000000000001"), Details = [new Detail { Text = text }] };
    }

    [TestMethod]
    public void PacketHasTheExpectedJson()
    {
        JsonFormatter formatter = new(new JsonFormatter.Settings(true).WithFormatEnumsAsIntegers(true).WithPreserveProtoFieldNames(true));
        const string part = """{ "partId": "cccccccc-0000-4000-8000-000000000001", "details": [ { "text": "TEXT" } ] }""";
        string expected = $$"""
            { "id": "11111111-2222-3333-4444-555555555555", "bigNumber": "9007199254740993", "numberAsDouble": 42,
            "createdAt": "1740507440512", "tags": [ "a", "b" ],
            "friendIds": [ "aaaaaaaa-0000-4000-8000-000000000001", "aaaaaaaa-0000-4000-8000-000000000002" ],
            "stats": { "kills": "3" }, "mainPart": {{part.Replace("TEXT", "main")}},
            "parts": [ {{part.Replace("TEXT", "first")}}, {{part.Replace("TEXT", "second")}} ],
            "teamId": "bbbbbbbb-0000-4000-8000-000000000001", "lastPart": {{part.Replace("TEXT", "last")}},
            "mood": 1, "moodText": "Angry",
            "settings": "{\"partId\":\"cccccccc-0000-4000-8000-000000000001\",\"details\":[{\"text\":\"with \\\"quotes\\\" and spaces\"}]}",
            "ext": { "viewed": true, "details": { "note": "nested" } },
            "version": "173322", "notNeeded": "", "small": -7, "enabled": true, "bought": true }
            """.ReplaceLineEndings(" ");
        Assert.AreEqual(expected, formatter.Format(CreateExample().ToPacket()));
    }

    [TestMethod]
    public void PacketsCanBeReadBack()
    {
        Everything original = CreateExample();
        Everything copy = Everything.FromPacket(original.ToPacket());
        copy.Should().BeEquivalentTo(original, options => options.Excluding(e => e.Secret));
        Assert.AreEqual("", copy.Secret);
    }

    [TestMethod]
    public void OptionalFieldsCanBeLeftOut()
    {
        Everything original = CreateExample();
        original.TeamId = null;
        original.LastPart = null;
        TestPackets.Everything packet = original.ToPacket();
        Assert.IsFalse(packet.HasTeamId);
        Assert.IsNull(packet.LastPart);

        Everything copy = Everything.FromPacket(packet);
        Assert.IsNull(copy.TeamId);
        Assert.IsNull(copy.LastPart);
    }

    [TestMethod]
    public void MissingNestedMessagesAreEmpty()
    {
        TestPackets.Everything packet = CreateExample().ToPacket();
        packet.MainPart = null;
        packet.Ext = null;
        packet.Settings = "";

        Everything read = Everything.FromPacket(packet);
        Assert.AreEqual(Guid.Empty, read.MainPart.PartId);
        Assert.IsEmpty(read.MainPart.Details);
        Assert.AreEqual(Guid.Empty, read.Settings.PartId);
        Assert.IsFalse(read.Viewed);
        Assert.AreEqual("", read.Note);
    }

    [TestMethod]
    public void UnreadableIdsAreRejectedUnlessLenient()
    {
        TestPackets.Everything packet = CreateExample().ToPacket();
        packet.MainPart.PartId = "";
        Assert.AreEqual(Guid.Empty, Everything.FromPacket(packet).MainPart.PartId);

        packet.Id = "";
        Assert.ThrowsExactly<FormatException>(() => Everything.FromPacket(packet));
    }

    [TestMethod]
    public void NestedValuesAreComparedByContent()
    {
        Assert.AreEqual(CreatePart("same"), CreatePart("same"));
        Assert.AreEqual(CreatePart("same").GetHashCode(), CreatePart("same").GetHashCode());
        Assert.AreNotEqual(CreatePart("same"), CreatePart("different"));
    }

    [TestMethod]
    public void KeysThatAreNotSentComeFromTheCaller()
    {
        Guid player = Guid.NewGuid();
        Settings settings = new() { PlayerId = player, Version = 7, Color = new Color { R = 255, G = 1 }, UseThing = true, ChangedAt = DateTimeOffset.UnixEpoch };
        TestPackets.SettingsPacket packet = settings.ToPacket();
        Assert.AreEqual(7, packet.Version);
        Assert.AreEqual(255u, packet.Color.R);
        Assert.IsTrue(packet.BUseThing);

        // changed_at is not sent, so it comes back empty
        Settings read = Settings.FromPacket(packet, player);
        read.Should().BeEquivalentTo(settings, options => options.Excluding(s => s.ChangedAt));
    }

    [TestMethod]
    public void DefaultsCanBeWrittenLikeThePacket()
    {
        Guid player = Guid.NewGuid();
        Settings settings = Settings.CreateDefault(player);
        Assert.AreEqual(player, settings.PlayerId);
        Assert.AreEqual(4, settings.Version);
        Assert.AreEqual(new Color { R = 10, G = 20 }, settings.Color);
        Assert.IsTrue(settings.UseThing);
    }

    [TestMethod]
    public void CustomFieldsUseTheHandWrittenConversion()
    {
        Guid player = Guid.NewGuid();
        Part extra = new() { PartId = Guid.NewGuid(), Details = [new Detail { Text = "hand written" }] };
        Settings settings = new() { PlayerId = player, Version = 1, Color = new Color { R = 1, G = 2 }, UseThing = false, Extra = extra, ChangedAt = DateTimeOffset.UnixEpoch };
        TestPackets.SettingsPacket packet = settings.ToPacket();
        Assert.AreEqual(extra.PartId.ToString(), packet.ExtraId);
        Assert.AreEqual("hand written", packet.ExtraText);
        Assert.AreEqual(extra, Settings.FromPacket(packet, player).Extra);
    }
}