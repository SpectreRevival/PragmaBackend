using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

using Model;
using Model.Persistence;

using Npgsql;

namespace Processors.Processors;

public class GetPlayerIdentitiesByProviderAccountIdsProcessor : WebsocketPacketProcessor,
    IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public GetPlayerIdentitiesByProviderAccountIdsProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("AccountRpc.GetPlayerIdentitiesByProviderAccountIdsV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        List<ProviderAccountLookup> requestedAccounts = ParseRequestedAccounts(Packet.RequestPayload);
        Dictionary<ProviderAccountLookup, Model.ProfileData> foundProfiles =
            await QueryProfilesByProviderAccountIds(requestedAccounts);

        JsonArray playerIdentities = [];
        HashSet<Guid> addedPlayers = [];
        foreach (ProviderAccountLookup account in requestedAccounts)
        {
            if (!foundProfiles.TryGetValue(account, out Model.ProfileData? profile) ||
                !addedPlayers.Add(profile.PlayerId))
            {
                continue;
            }

            playerIdentities.Add(new JsonObject
            {
                ["pragmaPlayerId"] = profile.PlayerId.ToString(),
                ["pragmaDisplayName"] =
                    new JsonObject
                    {
                        ["displayName"] = profile.DisplayName.PlayerName,
                        ["discriminator"] = profile.DisplayName.Discriminator
                    },
                ["idProviderAccounts"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["idProviderType"] = account.ProviderType,
                        ["accountId"] = profile.ProviderAccountId,
                        ["providerDisplayName"] = new JsonObject
                        {
                            ["displayName"] = profile.DisplayName.PlayerName, ["discriminator"] = ""
                        }
                    }
                },
                ["pragmaSocialId"] = profile.PlayerId.ToString()
            });
        }

        return SpectreWebsocketMessage.From(new JsonObject { ["playerIdentities"] = playerIdentities });
    }

    private static List<ProviderAccountLookup> ParseRequestedAccounts(JsonObject payload)
    {
        List<ProviderAccountLookup> requestedAccounts = [];
        if (payload["providerAccountIds"] is not JsonArray providerAccountIds)
        {
            return requestedAccounts;
        }

        foreach (JsonNode? entry in providerAccountIds)
        {
            if (entry is not JsonObject accountObject)
            {
                continue;
            }

            string? providerType = accountObject["idProviderType"]?.GetValue<string>();
            string? providerAccountId = accountObject["providerAccountId"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(providerType) || string.IsNullOrWhiteSpace(providerAccountId))
            {
                continue;
            }

            requestedAccounts.Add(new ProviderAccountLookup(providerType.ToUpperInvariant(), providerAccountId));
        }

        return requestedAccounts;
    }

    private static async Task<Dictionary<ProviderAccountLookup, Model.ProfileData>> QueryProfilesByProviderAccountIds(
        List<ProviderAccountLookup> requestedAccounts)
    {
        Dictionary<ProviderAccountLookup, Model.ProfileData> results = [];
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        foreach (IGrouping<string, ProviderAccountLookup> providerGroup in requestedAccounts
                     .Distinct()
                     .GroupBy(account => account.ProviderType))
        {
            string[] providerAccountIds = providerGroup.Select(account => account.ProviderAccountId).ToArray();
            List<Model.ProfileData> profiles = await Model.ProfileData.RetrieveWhere(connection, "account_id_provider = $1 AND provider_account_id = ANY($2)", providerGroup.Key, providerAccountIds);
            foreach (Model.ProfileData profile in profiles)
            {
                results[new ProviderAccountLookup(profile.AccountIdProvider, profile.ProviderAccountId)] = profile;
            }
        }

        return results;
    }

    private sealed record ProviderAccountLookup(string ProviderType, string ProviderAccountId);
}