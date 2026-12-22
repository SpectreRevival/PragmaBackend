# Proto syntax

Our own classes and RPCs are described in `.proto` files in `Model/protos`. They are proto3 with the options of
`Generator/protos/spectre/options.proto`. On every build, `protoc` reads them and passes them to the `Generator`
project, which writes for each message:

- the C# class, in the `Model` namespace
- `ToPacket` and `FromPacket`, to convert to and from the matching message in `Packets`
- for tables, the code to read and write rows, and the SQL that creates the table

and for each rpc a processor class; see [Adding an RPC](adding-an-rpc.md).

The generated files are in `Model/obj/<configuration>/net10.0/generated`. Don't edit them. To add code to a generated
class, write a `partial class` with the same name in another file.

## Two kinds of `.proto` files

| | `Model/api` | `Model/protos` |
|---|---|---|
| Describes | what goes over the wire | what we store and work with |
| Package | `Packets` | `spectre` |
| Can change | fields are only added | yes |
| Names of fields | as the game sends them, such as `casualMatchesWonCount` | snake_case, such as `casual_matches_won` |

## A file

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

This is shortened; the real file has every field of the packet, which the build requires.

The C# property is `CasualMatchesWon`, the column is `casual_matches_won`, and in the packet it is `casualMatchesWon`
unless `(packet).name` says otherwise.

### Imports

| To use | Write |
|---|---|
| the options, `Uuid`, `Byte` | `import "spectre/options.proto";` |
| a timestamp | `import "google/protobuf/timestamp.proto";` |
| another of our files | `import "protos/Color.proto";` (the path from `Model`) |
| a packet | `import "PlayerData.proto";` (the file name in `Model/api`) |

### Not supported

These limits apply to our files in `Model/protos`, not to the packets in `Model/api`:

- messages or enums declared inside a message. Declare them at the top level of the file instead; both are supported there
- `oneof`; use `optional` fields
- maps other than `map<string, string>`
- scalar types that are not in the table below, such as `float` or `uint32`

Streaming rpcs are not supported either.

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

## Enums

```proto
enum PartyTeam {
  option (db_enum) = "partyteam";
  PARTY_TEAM_TEAM0 = 0 [(db_value) = "TEAM0"];
  PARTY_TEAM_TEAM1 = 1 [(db_value) = "TEAM1"];
  PARTY_TEAM_SPECTATOR = 2 [(db_value) = "SPECTATOR"];
}
```

Values start with the enum's name, which is removed in C#. An enum stored in the database needs `db_enum`; its labels
are the C# names of the values, unless a value has `db_value`.

## The packet has to match exactly

Every field of the packet with the same name as the message has to be covered by one of:

- a field of ours, whose type can be converted
- `option (packet_constant)`, for a value that is always the same and not stored
- `option (packet_unused)`, for a field we neither fill in nor read

Otherwise the build fails and says which field is missing or does not fit. The same happens for a field of ours that
the packet does not have. Use `option (packet_message)` if the packet has another name, and `option (no_packet) = true`
for a message that is never sent.

## Message options

| Option | Meaning |
|---|---|
| `(table) = "name"` | rows of a table; needs at least one `(db).key` field |
| `(composite) = "name"` | stored inside a column, as a Postgres composite type |
| `(index) = {name: "...", columns: ["..."], unique: false}` | an index on a table; may be repeated |
| `(packet_message) = "Name"` | the packet has this name |
| `(no_packet) = true` | never sent or received |
| `(packet_constant) = {name: "...", text: "..."}` | a packet field with a fixed value; `text`, `number` or `flag` |
| `(packet_unused) = "field"` | a packet field we ignore; may be repeated |
| `(defaults_file) = "File.json"` | the values of a new row, from `Model/defaults`; generates `CreateDefault` |
| `(defaults_file_is_packet) = true` | that file uses the packet's field names |

A message is a table, a composite, or neither: then it is only sent, never stored. Messages and enums used by a table
or composite must be stored too, with `(composite)` or `(db_enum)`.

Tables are classes with settable properties. Everything else is a record you change with `with`, so a value that is
shared cannot be changed by accident.

## Field options

| Option | Meaning |
|---|---|
| `(db).key` | part of the primary key |
| `(db).counter` | a number several writers add to; adds a parameter to `Increment` |
| `(db).column` | name of the column or attribute, if it differs from the field name |
| `(db).nullable` | a list whose column may be null; null is sent as an empty list |
| `(db).last_updated` | a timestamp the database sets on every update; `Update` never writes or checks it |
| `(packet).name` | name in the packet; can be a path into nested messages, such as `"ext.viewed"` |
| `(packet).omit` | never sent, and empty in `FromPacket` |
| `(packet).lenient` | an empty or unreadable value in a packet becomes the empty value instead of an error |
| `(packet).custom` | converted by hand, see below |

If a table's key is not in the packet, as with settings that belong to a player, `FromPacket` takes it as a second
parameter.

### Custom conversion

For what the rules cannot express, such as one composite sent as two flat packet fields, list the packet fields:

```proto
optional Part extra = 5 [(packet).custom = "extraId", (packet).custom = "extraText"];
```

The generated class declares `ExtraToPacket` and `ExtraFromPacket`, and the build fails until you write them in a
partial class in another file. `Tests/SettingsCustomConversion.cs` is an example.

## Examples

`Tests/protos/Everything.proto` uses every feature, and `GeneratorTests` and `GeneratorDatabaseTests` check what is
generated for it. Mistakes in a `.proto` file are reported by the build with the file and line.
