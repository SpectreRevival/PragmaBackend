using System.Text.Json;
using System.Text.Json.Nodes;

using Google.Protobuf;

using Model.Persistence;

using Npgsql;

using Packets;

using Processors.Sessions;

using Serilog;

namespace Processors.Parties;

/// <summary>What is sent about a party: the JSON of a party, the messages that carry it and the notifications to the other members.</summary>
public static class PartyJson
{
    private static readonly SpectreRpcType PartyDetailsNotificationType =
        new("PartyRpc.PartyDetailsV1Notification");

    internal static readonly JsonFormatter ProtoFormatter = new(
        new JsonFormatter.Settings(true)
            .WithFormatDefaultValues(true)
            .WithFormatEnumsAsIntegers(true)
            .WithIndentation("")
            .WithPreserveProtoFieldNames(true));

    private static readonly JsonParser ProtoParser = new(JsonParser.Settings.Default);

    /// <summary>
    /// Whether the player is in a party, and which. On the first sync of a connection, IPartyHooks may take the player
    /// out of the party they are in.
    /// </summary>
    public static async Task<SpectreWebsocketMessage> CreatePartySyncMessage(SpectreWebsocket connection)
    {
        bool firstSync = !connection.PartySyncedOnce;
        connection.PartySyncedOnce = true;
        Guid playerId = connection.PlayerId;
        Model.Party? party = await FindPartyOfAsync(playerId);
        if (party is not null && firstSync && Hooks.ServerHooks.Parties is Hooks.IPartyHooks hooks && !await hooks.KeepOnFirstSync(party, connection))
        {
            Log.Information("PARTYDIAG: taking {PlayerId} out of party {PartyId} on their first sync, as the party hook asked", playerId, party.PartyId);
            await PartyMembership.RemoveFromParty(playerId, party.PartyId);
            party = null;
        }
        return await CreatePartySyncMessage(playerId, party);
    }

    private static async Task<Model.Party?> FindPartyOfAsync(Guid playerId)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        Guid? partyId = await PartyStore.FindPartyOf(connection, playerId);
        return partyId is Guid id ? await Model.Party.Retrieve(connection, id) : null;
    }

    private static async Task<SpectreWebsocketMessage> CreatePartySyncMessage(Guid playerId, Model.Party? party)
    {
        Log.Information("PARTYDIAG: party sync/init for {PlayerId}: {Result}", playerId, party is null ? "NOT in party" : $"in party {party.PartyId} v{party.Version} pool={party.QueuePool}");
        if (party is null)
        {
            return SpectreWebsocketMessage.From("{\"isInParty\":false}");
        }

        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        JsonObject partyRoot = JsonNode.Parse(await BuildPartyJson(connection, party))!.AsObject();
        JsonNode? partyNode = partyRoot["party"];
        partyRoot.Remove("party");
        JsonObject response = new()
        {
            ["isInParty"] = true,
            ["party"] = partyNode
        };
        return SpectreWebsocketMessage.From(response);
    }

    public static async Task<SpectreWebsocketMessage> CreatePartyMessage(Model.Party party, WebsocketNotification[]? notifs = null)
    {
        return SpectreWebsocketMessage.From(await BuildPartyJson(party), notifs);
    }

    public static async Task<SpectreWebsocketMessage> CreatePartyMessageWithMemberFanout(Model.Party party, Guid excludePlayerId)
    {
        string partyJson = await BuildPartyJson(party);
        return SpectreWebsocketMessage.From(partyJson, postResponseActions:
        [
            async () => await NotifyOtherMembersBestEffort(party, excludePlayerId, partyJson)
        ]);
    }

    /// <summary>Reads what it needs about the members through a connection of its own, which is closed when it returns.</summary>
    public static async Task<string> BuildPartyJson(Model.Party party)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        return await BuildPartyJson(connection, party);
    }

    private static async Task<string> BuildPartyJson(NpgsqlConnection connection, Model.Party party)
    {
        PartyResponse response = await BuildPartyResponse(connection, party);
        return PostProcessPartyJson(ProtoFormatter.Format(response));
    }

    public static async Task NotifyOtherMembersBestEffort(Model.Party party, Guid excludePlayerId, string partyJson)
    {
        WebsocketNotification notification = new(partyJson, PartyDetailsNotificationType);
        foreach (Model.PartyMember member in party.Members)
        {
            if (member.PlayerId == excludePlayerId)
            {
                continue;
            }

            try
            {
                await SessionManager.SendToPlayerAsync(member.PlayerId, notification);
            }
            catch (Exception ex)
            {
                Log.Warning("Failed to send party details notification to {PlayerId}: {Message}", member.PlayerId, ex.Message);
            }
        }
    }

    public static async Task<JsonObject> CreatePlayerInfoJson(Guid playerId)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        Model.ProfileData profile = await Model.ProfileData.Retrieve(connection, playerId)
            ?? throw new InvalidDataException($"No profile found for player {playerId}");
        return new JsonObject
        {
            ["playerId"] = playerId.ToString(),
            ["socialId"] = playerId.ToString(),
            ["displayName"] = new JsonObject
            {
                ["displayName"] = profile.DisplayName.PlayerName,
                ["discriminator"] = profile.DisplayName.Discriminator
            }
        };
    }

    private static async Task<PartyResponse> BuildPartyResponse(NpgsqlConnection connection, Model.Party modelParty)
    {
        PartyResponse response = new()
        {
            Party = new Packets.Party
            {
                ExtBroadcastParty = new BroadcastPartyExtraInfo()
            }
        };
        Packets.Party packetParty = response.Party;
        packetParty.PartyId = modelParty.PartyId.ToString();
        packetParty.InviteCode = modelParty.InviteCode;
        packetParty.Version = modelParty.Version.ToString();
        packetParty.PreferredGameServerZones.Add(modelParty.PreferredGameServerZones);

        BroadcastPartyExtraInfo broadcast = packetParty.ExtBroadcastParty;
        broadcast.Pool = modelParty.QueuePool;
        broadcast.LobbyMode = modelParty.LobbyMode;
        string chatChannel = $"party-{modelParty.PartyId:N}";
        broadcast.ChatId = chatChannel;
        if (VivoxTokenGenerator.IsConfigured)
        {
            foreach (Model.PartyMember chatMember in modelParty.Members)
            {
                broadcast.Tokens.Add(new LobbyChatToken
                {
                    PlayerId = chatMember.PlayerId.ToString(),
                    ChatToken = VivoxTokenGenerator.GenerateToken(chatMember.PlayerId, VivoxTokenAction.JOIN, chatChannel)
                });
            }
        }
        broadcast.Version = modelParty.PartyExtVersion;
        broadcast.Region = modelParty.Region;
        broadcast.Tag = modelParty.Tag;
        broadcast.Profile = modelParty.Profile;
        broadcast.UseTeamMmr = modelParty.UseTeamMmr;
        broadcast.HasAcceptableRegion = modelParty.HasAcceptableRegion;
        broadcast.CrossPlayPreference = new CrossplayPreferences { Platform = modelParty.CrossplayPlatform };

        if (!string.IsNullOrEmpty(modelParty.CustomJson))
        {
            CustomGameInfo custom = ProtoParser.Parse<CustomGameInfo>(modelParty.CustomJson);
            custom.TeamAssignments.Clear();
            foreach (Model.PartyMember member in modelParty.Members)
            {
                custom.TeamAssignments.Add(new TeamAssignment
                {
                    PlayerId = member.PlayerId.ToString(),
                    Team = Model.PartyTeams.ToTeamNumber(member.PreferredTeam)
                });
            }
            broadcast.Custom = custom;
        }
        else
        {
            broadcast.Standard.Add(modelParty.Standard);
        }

        foreach (Model.PartyMember member in modelParty.Members)
        {
            packetParty.PartyMembers.Add(await BuildPartyMember(connection, member));
        }

        return response;
    }

    private static async Task<PartyMember> BuildPartyMember(NpgsqlConnection connection, Model.PartyMember modelMember)
    {
        Model.ProfileData? profile = await Model.ProfileData.Retrieve(connection, modelMember.PlayerId);
        if (profile is null)
        {
            // one member without a profile must not make the whole party unreadable for the others
            Log.Warning("PARTYDIAG: party member {PlayerId} has no profile, sending a placeholder", modelMember.PlayerId);
            return new PartyMember
            {
                Ext = new PartyMemberExtraInfo { PreferredTeam = Model.PartyTeams.ToText(modelMember.PreferredTeam) },
                PlayerId = modelMember.PlayerId.ToString(),
                SocialId = modelMember.PlayerId.ToString(),
                IsReady = modelMember.IsReady,
                IsLeader = modelMember.IsLeader,
                DisplayName = new DisplayName { DisplayName_ = "<unknown>", Discriminator = "0000" }
            };
        }

        PartyMember member = new()
        {
            Ext = new PartyMemberExtraInfo(),
            PlayerId = modelMember.PlayerId.ToString(),
            SocialId = modelMember.PlayerId.ToString(),
            IsReady = modelMember.IsReady,
            IsLeader = modelMember.IsLeader,
            DisplayName = new DisplayName
            {
                DisplayName_ = profile.DisplayName.PlayerName,
                Discriminator = profile.DisplayName.Discriminator
            }
        };

        PartyMemberExtraInfo ext = member.Ext;
        ext.Version = modelMember.PartyMemberVersion <= 0 ? "" : modelMember.PartyMemberVersion.ToString();
        ext.Region = modelMember.Region;
        ext.PreferredTeam = Model.PartyTeams.ToText(modelMember.PreferredTeam);
        ext.RankedModeUnlocked = modelMember.RankedModeUnlocked;
        Model.CrewPlayer? crewPlayer = await Model.CrewPlayer.Retrieve(connection, modelMember.PlayerId);
        ext.SharedClientData = CreateSharedClientData(profile, crewPlayer?.CrewId);
        ext.PlayerData = await CreatePartyMemberPlayerData(connection, profile);
        ext.LimitedInstancedInventory.Add(await CreateLimitedInstancedInventory(connection, modelMember.PlayerId));

        return member;
    }

    private static PartySharedClientData CreateSharedClientData(Model.ProfileData profile, Guid? crewId)
    {
        PartySharedClientData sharedData = new()
        {
            AccountIdProvider = profile.AccountIdProvider,
            PlatformName = profile.PlatformName,
            CrossPlayPlatformKind = profile.CrossplayPlatformKind,
            CurrentProviderAccountId = profile.ProviderAccountId,
            CrewId = crewId?.ToString() ?? "",
            GamesRemainingUntilCrewJoin = (uint)Math.Max(0, profile.GamesRemainingUntilCrewJoin),
            BattlePassLevel = 0
        };
        return sharedData;
    }

    private static async Task<PartyMemberPlayerData> CreatePartyMemberPlayerData(NpgsqlConnection connection, Model.ProfileData profile)
    {
        PartyMemberPlayerData data = new()
        {
            AttackerWeaponLoadout = new WeaponLoadoutReference
            {
                PlayerId = profile.PlayerId.ToString(),
                LoadoutId = profile.AttackerWeaponLoadoutId.ToString()
            },
            DefenderWeaponLoadout = new WeaponLoadoutReference
            {
                PlayerId = profile.PlayerId.ToString(),
                LoadoutId = profile.DefenderWeaponLoadoutId.ToString()
            },

            AttackerOutfitLoadout = (await Model.OutfitLoadout.Retrieve(connection, profile.AttackerOutfitLoadoutId))!.ToPacket(),
            DefenderOutfitLoadout = (await Model.OutfitLoadout.Retrieve(connection, profile.DefenderOutfitLoadoutId))!.ToPacket(),
            MatchmakingData = (await Model.PlayerMatchmakingData.Retrieve(connection, profile.PlayerId))!.ToPacket(),
            Banner = await CreateFlatInstancedItem(connection, profile.BannerItemId)
        };
        return data;
    }

    private static async Task<FlatInstancedItem> CreateFlatInstancedItem(NpgsqlConnection connection, Guid instanceId)
    {
        Model.CustomizedInstancedItem? model = await Model.CustomizedInstancedItem.Retrieve(connection, instanceId);
        FlatInstancedItem packet = new()
        {
            ItemInstanceId = instanceId.ToString()
        };
        if (model is null)
        {
            return packet;
        }

        packet.ItemCatalogId = model.CatalogId;
        foreach (Model.AlterationChannel channel in model.AlterationChannels ?? [])
        {
            foreach (string alterationId in channel.Alterations)
            {
                packet.AlterationData.Add(new ActiveAlterationData
                {
                    ChannelId = channel.ChannelId,
                    AlterationId = alterationId
                });
            }
        }

        return packet;
    }

    private static async Task<InstancedItem[]> CreateLimitedInstancedInventory(NpgsqlConnection connection, Guid playerId)
    {
        List<InstancedItem> items = [];
        // one query per member; the previous per-item lookups made every lobby update crawl
        // once real parties with full inventories showed up
        foreach (Model.CustomizedInstancedItem item in await Model.CustomizedInstancedItem.RetrieveWhere(connection, "owning_player_id = $1 AND alteration_channels IS NOT NULL", playerId))
        {
            InstancedItem packet = new()
            {
                CatalogId = item.CatalogId,
                InstanceId = item.InstanceId.ToString(),
                Ext = new InstanceExtData
                {
                    Reserved = 0,
                    Viewed = item.Viewed,
                    InstancedCustomizationData = new InstancedCustomizationData()
                }
            };

            foreach (Model.AlterationChannel channel in item.AlterationChannels ?? [])
            {
                AlterationChannel packetChannel = new()
                {
                    ChannelId = channel.ChannelId
                };
                packetChannel.OwnedAlterations.Add(channel.Alterations);
                packet.Ext.InstancedCustomizationData.InstancedAlterationChannels.Add(packetChannel);
            }

            items.Add(packet);
        }

        return items.ToArray();
    }

    private static string PostProcessPartyJson(string json)
    {
        JsonObject root = JsonNode.Parse(json)!.AsObject();
        JsonObject? party = root["party"]?.AsObject();
        JsonObject? broadcast = party?["extBroadcastParty"]?.AsObject();

        RemoveEmptyObject(broadcast, "standard");
        RemoveEmptyObject(broadcast, "custom");

        if (party?["partyMembers"] is JsonArray members)
        {
            foreach (JsonNode? member in members)
            {
                JsonObject? ext = member?["ext"]?.AsObject();
                if (ext?["sharedClientData"] is JsonObject sharedClientData)
                {
                    ext["sharedClientData"] =
                        sharedClientData.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
                }
            }
        }

        return root.ToJsonString();
    }

    private static void RemoveEmptyObject(JsonObject? parent, string propertyName)
    {
        if (parent?[propertyName] is JsonObject obj && obj.Count == 0)
        {
            parent.Remove(propertyName);
        }
    }
}