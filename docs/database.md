# Database

The server uses Postgres. Tables and types are declared in `.proto` files (see [Proto syntax](proto-syntax.md)) and
created when the server starts.

## Reading and writing rows

```csharp
PlayerMatchmakingData? row = await PlayerMatchmakingData.Retrieve(connection, playerId);
row.CasualMmr = 1250;
await row.Update(connection);
```

| Method | What it does |
|---|---|
| `Retrieve` | loads a row, or returns null |
| `RetrieveForUpdate` | the same, and locks the row until the transaction ends, so others changing it wait |
| `RetrieveWhere(connection, "owning_player_id = $1", playerId)` | loads every row that matches; pass values as parameters, never inside the condition |
| `Insert` | adds a row, and fails if one with the same key exists |
| `Upsert` | adds a row or replaces every column of the existing one |
| `Update` | writes only the columns changed since the row was loaded; throws `RowConflictException` if someone else changed one of them |
| `Modify(connection, key, row => ...)` | loads, changes and updates, and starts over on a conflict; use it to change a value based on its current one |
| `Increment(connection, key, casualMatchesWon: 1)` | for `(db).counter` fields, adds in the database |
| `Delete(connection, key)` | removes a row, and says whether there was one |
| `CreateDefault(key)` | with `defaults_file`, a new row with the values from `Model/defaults` |

With `defaults_file`, every property except the key has to be in the file. With `defaults_file_is_packet` the file is
written like the packet, and an unknown name is an error.

`RetrieveFromDatabase(key)` and `SyncToDatabase()` open a connection of their own. They exist for code written before
the generator. Don't use them inside an RPC's `Process`; see [Adding an RPC](adding-an-rpc.md#one-connection).

## SQL scripts

For what the generator cannot write, such as extensions, foreign keys and checks, put SQL scripts in
`Model/commands/init`. They run on every start, after the generated tables and types: everything in folder `0` first,
then `1`, and so on. If script B needs something from script A, put A in a lower folder.

Because they run on every start, write them so that running twice is harmless. A script that fails is logged, and the
server starts anyway.
