# Generator

Our own classes and RPCs are described in `.proto` files in `Model/protos`. On every build, protoc reads them and passes
them to this project, a protoc plugin, which writes for each message:

- the C# class, in the `Model` namespace
- `ToPacket` and `FromPacket`, to convert to and from the matching message in `Packets`
- for tables, the code to read and write rows, and the SQL that creates the table

and for each rpc a processor class in the Processors project (see [Adding an RPC](#adding-an-rpc)).

The generated files are in `Model/obj/<configuration>/net10.0/generated`. Don't edit them. To add code to a generated
class, write a `partial class` with the same name in another file.

## Adding a table

```proto
syntax = "proto3";

package spectre;

import "spectre/options.proto";
import "google/protobuf/timestamp.proto";

message PlayerMatchmakingData {
  option (table) = "player_matchmaking_data";
  option (defaults_file) = "PlayerMatchmakingData.json";
  option (packet_constant) = {name: "country", text: "US"};

  Uuid player_id = 1 [(db).key = true];
  int64 casual_matches_won = 2 [(packet).name = "casualMatchesWonCount", (db).counter = true];
  google.protobuf.Timestamp priority_matchmaking_until = 3;
}
```

Field names are snake_case. The C# property is `CasualMatchesWon`, the column is `casual_matches_won`, and in the packet it
is `casualMatchesWon` unless `(packet).name` says otherwise.

## The packet has to match exactly

The messages in `Packets` (the files in `Model/api`) are what the game sends and expects. Every field of the packet with the same name has to be
covered by one of:

- a field of ours, whose type can be converted (see below)
- `option (packet_constant)`, for a value that is always the same and not stored
- `option (packet_unused)`, for a field we neither fill in nor read

Otherwise the build fails and says which field is missing or does not fit. The same happens for a field of ours that
the packet does not have. Use `option (packet_message)` if the packet has another name, and `option (no_packet) = true`
for a message that is never sent.

## Types

| In the .proto | In C# | Can be sent as |
|---|---|---|
| `bool` | `bool` | bool |
| `int32` | `int` | int32, uint32, double, string |
| `int64` | `long` | int64, int32 (for versions), double, string |
| `double` | `double` | double, string |
| `string` | `string` | string |
| `Byte` | `byte` | uint32, int32; stored in the `uint8` domain |
| `Uuid` | `Guid` | string |
| `google.protobuf.Timestamp` | `DateTimeOffset` | string of unix milliseconds |
| an enum from these files | that enum | the packet's enum, or its name as a string |
| a message from these files | that record | its packet message, or its packet as JSON inside a string |
| `map<string, string>` | `Dictionary<string, string>` | map, stored as hstore |

`repeated` makes an array, `optional` a value that can be null. An optional field needs an optional packet field.
An enum stored in the database has labels equal to the C# names of its values, unless a value has
`[(db_value) = "LABEL"]`.

Other field options:

- `(db).column`: the name of the column, or of the attribute in a composite, if it differs from the field name
- `(db).nullable`: a list whose column may be null. The property is nullable too, and null is sent as an empty list.
- `(db).last_updated`: a timestamp the database sets to the current time on every update, with a generated trigger.
  `Update` never writes it or checks it for conflicts, so a loaded row may have an older value than the database
- `(packet).name`: the name in the packet, which can be a path into nested messages, such as `"ext.viewed"`
- `(packet).omit`: the field is never sent, and is empty in `FromPacket`
- `(packet).lenient`: an empty or unreadable value in a packet becomes the empty value instead of an error
- `(packet).custom`: for a field the rules cannot express, such as one composite sent as two flat packet fields. List
  the packet fields it covers; the generated class then declares `<Field>ToPacket` and `<Field>FromPacket`, and the build
  fails until you write them in a partial class in another file

## Storing messages

- `option (table) = "name"`: rows of a table. Needs at least one field with `(db).key = true`. If the key is not in the
  packet, as with settings that belong to a player, `FromPacket` takes it as a second parameter.
- `option (composite) = "name"`: stored inside a column of a table, as a Postgres composite type. Messages and enums
  used by a table or composite must be stored too, with `(composite)` or `(db_enum)`.
- Messages with neither are only sent, never stored.
- `option (index) = {name: "idx_items_by_player", columns: ["owning_player_id"], unique: false}`: an index on a table.

Tables are classes with settable properties. Everything else is a record you change with `with`, so a value that is
shared cannot be changed by accident.

## Reading and writing rows

```csharp
PlayerMatchmakingData? row = await PlayerMatchmakingData.Retrieve(connection, playerId);
row.CasualMmr = 1250;
await row.Update(connection);
```

- `Retrieve`: loads a row, or returns null.
- `RetrieveForUpdate`: the same, and locks the row until the transaction ends, so others changing it wait.
- `Delete(connection, key)`: removes a row, and says whether there was one.
- `RetrieveWhere(connection, "owning_player_id = $1", playerId)`: loads every row that matches. Pass values as
  parameters, never inside the condition.
- `Insert`: adds a row, and fails if one with the same key exists.
- `Upsert`: adds a row or replaces every column of the existing one.
- `Update`: writes only the columns that changed since the row was loaded. If someone else changed one of those columns
  in the meantime, it throws `RowConflictException` instead of undoing their change.
- `Modify(connection, key, row => ...)`: loads, changes and updates, and starts over on a conflict. Use it to change a
  value based on its current one.
- `Increment(connection, key, casualMatchesWon: 1)`: for `(db).counter` fields, adds in the database.
- `CreateDefault(key)`: with `option (defaults_file)`, a new row with the values from `Model/defaults`. Every property
  except the key has to be in the file. With `option (defaults_file_is_packet) = true` the file is written like the
  packet instead, with packet field names, and an unknown name is an error.

`RetrieveFromDatabase(key)` and `SyncToDatabase()` open a connection of their own. They exist for code written before
the generator.

## Adding an RPC

1. Declare it in a service in `Model/protos/rpcs`. The service and method name make up the name the game uses:

   ```proto
   syntax = "proto3";

   package spectre;

   import "FetchLoadoutsRequest.proto";
   import "PlayerMatchmakingData.proto";

   service MtnPlayerDataServiceRpc {
     rpc GetMatchmakingDataClientV1(Packets.FetchLoadoutsRequest) returns (Packets.PlayerMatchmakingDataResponse);
   }
   ```

   This is `MtnPlayerDataServiceRpc.GetMatchmakingDataClientV1Request` and `...Response`. Both have to be in
   `BackendServer/resources/rpctypes.json`, or the build fails and suggests the closest name. The request and response
   can be packets, one of our messages (converted with `FromPacket` and `ToPacket`), or `google.protobuf.Empty` for `{}`.

2. Build. The generated `GetMatchmakingDataClientV1Processor` in `Processors.Rpcs.MtnPlayerDataServiceRpc` leaves
   `Process` unwritten, so the build fails with CS0534 until you write it.

3. Write it in `Processors/Rpcs/<service>/<method>.cs`:

   ```csharp
   namespace Processors.Rpcs.MtnPlayerDataServiceRpc;

   public sealed partial class GetMatchmakingDataClientV1Processor
   {
       protected override async Task<PlayerMatchmakingDataResponse> Process(FetchLoadoutsRequest request, RpcContext context)
       {
           Model.PlayerMatchmakingData? data = await Model.PlayerMatchmakingData.Retrieve(await context.Database(), playerId);
           ...
       }
   }
   ```

4. Run the server. It finds every processor when it starts, and refuses to start if two handle the same RPC, so delete
   a hand-written processor when you replace it.

`RpcContext` has:

- `PlayerId`, the sender, and `ResolveActingPlayer` and `MayActFor` for requests that name a player. A client can only
  act as itself; partner sessions, our game servers, can act for the player they name.
- `Database()`, the connection of the request's transaction. It is committed when `Process` returns and rolled back
  when it throws. Pass it to the generated table methods.
- `Notify(player, type, payload)`, sent only after the commit. To the sender it arrives on the same socket, after the
  response.

An exception in `Process` makes the server answer `{}`, as before.

Inside `Process`, read and write only through `context.Database()`. The methods without a connection, such as
`Retrieve(key)`, `RetrieveFromDatabase` and `SyncToDatabase`, and the hand-written models, open a second connection.
That one does not see what the request has written so far, and a write there to a row the request already changed
waits for the request's transaction, which only ends after `Process` returns, so it waits forever.
This is checked: opening another connection inside `Process` throws an `InvalidOperationException` that names the
processor.

## Checking your work

`Tests/protos/Everything.proto` uses every feature, and `GeneratorTests` and `GeneratorDatabaseTests` check what is
generated for it. `Tests/protos/TestRpcs.proto` declares an rpc for `RpcProcessorTests`. Mistakes in a `.proto` file are reported by the build with the file and line.
