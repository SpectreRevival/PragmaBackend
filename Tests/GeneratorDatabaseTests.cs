using FluentAssertions;

using Model.Persistence;

using Npgsql;

using Tests.Generated;

namespace Tests;

/// <summary>Tests the table code generated for protos/Everything.proto against the database.</summary>
[TestClass]
public class GeneratorDatabaseTests
{
    private static Everything CreateRow()
    {
        Part part = new() { PartId = Guid.NewGuid(), Details = [new Detail { Text = "detail" }] };
        return new Everything
        {
            Id = Guid.NewGuid(),
            BigNumber = 9007199254740993,
            NumberAsDouble = 1,
            CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(1740507440512),
            Tags = ["a"],
            FriendIds = [Guid.NewGuid()],
            Stats = new() { ["kills"] = "3" },
            MainPart = part,
            Parts = [part, part with { Details = [] }],
            TeamId = Guid.NewGuid(),
            LastPart = part,
            Mood = Mood.Angry,
            OtherMood = Mood.Calm,
            Settings = part,
            Viewed = true,
            Note = "note",
            Small = 2,
            Enabled = true,
            Bought = false,
            Secret = "secret"
        };
    }

    private static async Task<NpgsqlConnection> Connect()
    {
        return await PostgresDatabase.OpenConnectionAsync();
    }

    [TestMethod]
    public async Task RowsCanBeReadBack()
    {
        await using NpgsqlConnection connection = await Connect();
        Everything row = CreateRow();
        await row.Insert(connection);

        Everything? read = await Everything.Retrieve(connection, row.Id);
        read.Should().BeEquivalentTo(row);
        Assert.IsTrue(read!.IsStored());
    }

    [TestMethod]
    public async Task OptionalColumnsCanBeEmpty()
    {
        await using NpgsqlConnection connection = await Connect();
        Everything row = CreateRow();
        row.TeamId = null;
        row.LastPart = null;
        await row.Insert(connection);

        Everything read = (await Everything.Retrieve(connection, row.Id))!;
        Assert.IsNull(read.TeamId);
        Assert.IsNull(read.LastPart);
    }

    [TestMethod]
    public async Task ChangesToDifferentColumnsAreAllKept()
    {
        await using NpgsqlConnection connection = await Connect();
        Everything row = CreateRow();
        await row.Insert(connection);

        Everything first = (await Everything.Retrieve(connection, row.Id))!;
        Everything second = (await Everything.Retrieve(connection, row.Id))!;
        first.Note = "changed by the first";
        second.Tags = ["changed", "by the second"];
        await first.Update(connection);
        await second.Update(connection);

        Everything read = (await Everything.Retrieve(connection, row.Id))!;
        Assert.AreEqual("changed by the first", read.Note);
        CollectionAssert.AreEqual(new[] { "changed", "by the second" }, read.Tags);
    }

    [TestMethod]
    public async Task ChangingTheSameColumnTwiceIsAConflict()
    {
        await using NpgsqlConnection connection = await Connect();
        Everything row = CreateRow();
        await row.Insert(connection);

        Everything first = (await Everything.Retrieve(connection, row.Id))!;
        Everything second = (await Everything.Retrieve(connection, row.Id))!;
        first.Note = "first";
        second.Note = "second";
        await first.Update(connection);
        await Assert.ThrowsExactlyAsync<RowConflictException>(() => second.Update(connection));
        Assert.AreEqual("first", (await Everything.Retrieve(connection, row.Id))!.Note);
    }

    [TestMethod]
    public async Task ChangesInsideListsAreSaved()
    {
        await using NpgsqlConnection connection = await Connect();
        Everything row = CreateRow();
        await row.Insert(connection);

        // changed in place, which a copy made when loading must not see
        row.Tags[0] = "changed in place";
        row.Stats["kills"] = "4";
        row.Parts[0].Details[0] = new Detail { Text = "changed in place" };
        await row.Update(connection);

        Everything read = (await Everything.Retrieve(connection, row.Id))!;
        Assert.AreEqual("changed in place", read.Tags[0]);
        Assert.AreEqual("4", read.Stats["kills"]);
        Assert.AreEqual("changed in place", read.Parts[0].Details[0].Text);
    }

    [TestMethod]
    public async Task ModifyRetriesUntilItWins()
    {
        await using NpgsqlConnection connection = await Connect();
        Everything row = CreateRow();
        await row.Insert(connection);

        // ten writers each add one by reading and writing the same column; none of them may get lost
        await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            await using NpgsqlConnection own = await Connect();
            await Everything.Modify(own, row.Id, r => r.Note += "x");
        }));
        Assert.AreEqual("note" + new string('x', 10), (await Everything.Retrieve(connection, row.Id))!.Note);
    }

    [TestMethod]
    public async Task ModifyCreatesAMissingRowOnce()
    {
        await using NpgsqlConnection connection = await Connect();
        Guid id = Guid.NewGuid();
        Everything Create()
        {
            Everything created = CreateRow();
            created.Id = id;
            return created;
        }

        // ten writers find no row; one inserts it, and the others must apply their change to that row
        await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            await using NpgsqlConnection own = await Connect();
            await Everything.Modify(own, id, r => r.Note += "x", Create);
        }));
        Assert.AreEqual("note" + new string('x', 10), (await Everything.Retrieve(connection, id))!.Note);
    }

    [TestMethod]
    public async Task IncrementAddsInTheDatabase()
    {
        await using NpgsqlConnection connection = await Connect();
        Everything row = CreateRow();
        await row.Insert(connection);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            await using NpgsqlConnection own = await Connect();
            await Everything.Increment(own, row.Id, bigNumber: 2, small: 1);
        }));
        Everything read = (await Everything.Retrieve(connection, row.Id))!;
        Assert.AreEqual(9007199254740993 + 40, read.BigNumber);
        Assert.AreEqual(22, read.Small);
        Assert.IsFalse(await Everything.Increment(connection, Guid.NewGuid(), small: 1));
    }

    [TestMethod]
    public async Task UpsertReplacesAndInsertDoesNot()
    {
        await using NpgsqlConnection connection = await Connect();
        Everything row = CreateRow();
        await row.Upsert(connection);
        Everything replacement = CreateRow();
        replacement.Id = row.Id;
        replacement.Note = "replaced";
        await replacement.Upsert(connection);
        Assert.AreEqual("replaced", (await Everything.Retrieve(connection, row.Id))!.Note);

        await Assert.ThrowsAsync<PostgresException>(() => CreateRow().With(r => r.Id = row.Id).Insert(connection));
    }

    [TestMethod]
    public async Task BulkWritesAndBatchesWork()
    {
        await using NpgsqlConnection connection = await Connect();
        Everything[] rows = [CreateRow(), CreateRow()];
        using (NpgsqlBinaryImporter importer = Everything.CreateBulkWriter(connection))
        {
            foreach (Everything row in rows)
            {
                await row.WriteToBulkWriter(importer);
            }
            await importer.CompleteAsync();
        }
        Everything batched = CreateRow();
        await using NpgsqlBatch batch = new(connection);
        batch.BatchCommands.Add(batched.CreateBatchSyncCommand().Single());
        await batch.ExecuteNonQueryAsync();

        foreach (Everything row in rows.Append(batched))
        {
            (await Everything.Retrieve(connection, row.Id)).Should().BeEquivalentTo(row);
        }
    }

    [TestMethod]
    public async Task RenamedColumnsAndBytesAreStored()
    {
        await using NpgsqlConnection connection = await Connect();
        Settings settings = new() { PlayerId = Guid.NewGuid(), Version = 3, Color = new Color { R = 200, G = 0 }, UseThing = true, ChangedAt = DateTimeOffset.UnixEpoch };
        await settings.Insert(connection);
        (await Settings.Retrieve(connection, settings.PlayerId)).Should().BeEquivalentTo(settings);

        await using NpgsqlCommand columns = new("SELECT string_agg(column_name, ',' ORDER BY ordinal_position) FROM information_schema.columns WHERE table_name = 'test_settings'", connection);
        Assert.AreEqual("player_id,test_settings_version,color,thing,extra,changed_at", await columns.ExecuteScalarAsync());
    }

    [TestMethod]
    public async Task IncompleteCompositesAreRejected()
    {
        await using NpgsqlConnection connection = await Connect();
        Everything inColumn = CreateRow();
        inColumn.MainPart = inColumn.MainPart with { Details = null! };
        await Assert.ThrowsAsync<PostgresException>(() => inColumn.Insert(connection));

        Everything inList = CreateRow();
        inList.Parts = [inList.Parts[0] with { Details = null! }];
        await Assert.ThrowsAsync<PostgresException>(() => inList.Insert(connection));
    }

    [TestMethod]
    public async Task LastUpdatedIsSetByTheDatabaseAndNeverConflicts()
    {
        await using NpgsqlConnection connection = await Connect();
        Settings settings = new() { PlayerId = Guid.NewGuid(), Version = 1, Color = new Color { R = 1, G = 1 }, UseThing = false, ChangedAt = DateTimeOffset.UnixEpoch };
        await settings.Insert(connection);
        Settings first = (await Settings.Retrieve(connection, settings.PlayerId))!;
        Settings second = (await Settings.Retrieve(connection, settings.PlayerId))!;

        first.Version = 2;
        await first.Update(connection);
        // the trigger changed changed_at, which must not count as a conflict for a change to another column
        second.UseThing = true;
        second.ChangedAt = DateTimeOffset.UnixEpoch.AddDays(1);
        await second.Update(connection);

        Settings read = (await Settings.Retrieve(connection, settings.PlayerId))!;
        Assert.AreEqual(2, read.Version);
        Assert.IsTrue(read.UseThing);
        Assert.IsTrue(read.ChangedAt > DateTimeOffset.UtcNow.AddMinutes(-5), "set by the trigger, not by the row");
    }

    [TestMethod]
    public async Task RowsCanBeFoundByCondition()
    {
        await using NpgsqlConnection connection = await Connect();
        string note = "find me " + Guid.NewGuid();
        Everything[] rows = [CreateRow(), CreateRow(), CreateRow()];
        rows[0].Note = note;
        rows[2].Note = note;
        foreach (Everything row in rows)
        {
            await row.Insert(connection);
        }

        List<Everything> found = await Everything.RetrieveWhere(connection, "note = $1", note);
        CollectionAssert.AreEquivalent(new[] { rows[0].Id, rows[2].Id }, found.Select(r => r.Id).ToArray());
        Assert.IsTrue(found.All(r => r.IsStored()));

        await using NpgsqlCommand index = new("SELECT indexdef FROM pg_indexes WHERE indexname = 'idx_test_everything_by_note'", connection);
        StringAssert.Contains((string)(await index.ExecuteScalarAsync())!, "(note, small)");
    }

    [TestMethod]
    public async Task EnumLabelsAndNullableListsAreStored()
    {
        await using NpgsqlConnection connection = await Connect();
        Everything row = CreateRow();
        row.Mood = Mood.Angry;
        row.MaybeParts = null;
        await row.Insert(connection);
        Everything read = (await Everything.Retrieve(connection, row.Id))!;
        Assert.IsNull(read.MaybeParts);
        Assert.AreEqual(Mood.Angry, read.Mood);

        read.MaybeParts = [];
        await read.Update(connection);
        Assert.AreEqual(0, (await Everything.Retrieve(connection, row.Id))!.MaybeParts!.Length);

        await using NpgsqlCommand label = new("SELECT mood::text FROM test_everything WHERE id = $1", connection) { Parameters = { new() { Value = row.Id } } };
        Assert.AreEqual("ANGRY", await label.ExecuteScalarAsync());
    }
}

internal static class RowExtensions
{
    public static T With<T>(this T row, Action<T> change)
    {
        change(row);
        return row;
    }
}