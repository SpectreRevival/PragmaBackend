# Generator

Our own classes are described in `.proto` files in `Model/protos`. On every build, protoc reads them and passes them to
this project, a protoc plugin, which writes for each message:

- the C# class, in the `Model` namespace
- `ToPacket` and `FromPacket`, to convert to and from the matching message in `Packets`
- for tables, the code to read and write rows, and the SQL that creates the table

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

The messages in `Packets` are what the game sends and expects. Every field of the packet with the same name has to be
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
| `int64` | `long` | int64, double, string |
| `double` | `double` | double, string |
| `string` | `string` | string |
| `Uuid` | `Guid` | string |
| `google.protobuf.Timestamp` | `DateTimeOffset` | string of unix milliseconds |
| an enum from these files | that enum | the packet's enum, or its name as a string |
| a message from these files | that record | its packet message, or its packet as JSON inside a string |
| `map<string, string>` | `Dictionary<string, string>` | map, stored as hstore |

`repeated` makes an array, `optional` a value that can be null. An optional field needs an optional packet field.

Other field options:

- `(packet).name`: the name in the packet, which can be a path into nested messages, such as `"ext.viewed"`
- `(packet).omit`: the field is never sent, and is empty in `FromPacket`
- `(packet).lenient`: an empty or unreadable value in a packet becomes the empty value instead of an error

## Storing messages

- `option (table) = "name"`: rows of a table. Needs at least one field with `(db).key = true`.
- `option (composite) = "name"`: stored inside a column of a table, as a Postgres composite type. Messages and enums
  used by a table or composite must be stored too, with `(composite)` or `(db_enum)`.
- Messages with neither are only sent, never stored.

Tables are classes with settable properties. Everything else is a record you change with `with`, so a value that is
shared cannot be changed by accident.

## Reading and writing rows

```csharp
PlayerMatchmakingData? row = await PlayerMatchmakingData.Retrieve(connection, playerId);
row.CasualMmr = 1250;
await row.Update(connection);
```

- `Retrieve`: loads a row, or returns null.
- `Insert`: adds a row, and fails if one with the same key exists.
- `Upsert`: adds a row or replaces every column of the existing one.
- `Update`: writes only the columns that changed since the row was loaded. If someone else changed one of those columns
  in the meantime, it throws `RowConflictException` instead of undoing their change.
- `Modify(connection, key, row => ...)`: loads, changes and updates, and starts over on a conflict. Use it to change a
  value based on its current one.
- `Increment(connection, key, casualMatchesWon: 1)`: for `(db).counter` fields, adds in the database.
- `CreateDefault(key)`: with `option (defaults_file)`, a new row with the values from `Model/defaults`.

`RetrieveFromDatabase(key)` and `SyncToDatabase()` open a connection of their own. They exist for code written before
the generator.

## Checking your work

`Tests/protos/Everything.proto` uses every feature, and `GeneratorTests` and `GeneratorDatabaseTests` check what is
generated for it. Mistakes in a `.proto` file are reported by the build with the file and line.
