using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Http;

using Model;
using Model.Persistence;

using Npgsql;

using Serilog;

namespace Processors.Processors;

public partial class AuthenticateHandler : HTTPPacketHandler, IHTTPPacketHandlerSingleton
{
    private const string SteamAppId = "2641470";

    // short timeout so a slow/down steam web api can't hang the auth request; we fall back to the stored name.
    private static readonly HttpClient SteamHttpClient = new() { Timeout = TimeSpan.FromSeconds(5) };
    private static readonly RSA PragmaSigningKey = RSA.Create(2048);
    private static readonly object PragmaSigningKeyLock = new();
    private static readonly string cyberlordKnifeMessageJson = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "staticdata", "CyberlordMessage.json"));
    private static readonly JsonSerializerOptions cyberlordKnifeMessageOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new UnixDateTimeOffsetConverter(), new JsonStringEnumConverter() }
    };

    [SetsRequiredMembers]
    public AuthenticateHandler(HttpMethod method, string route) : base(method, route)
    {
    }

    public static HttpMethod GetMethod()
    {
        return HttpMethod.Post;
    }

    public static string GetRoute()
    {
        return "/v1/account/authenticateorcreatev2";
    }

    public override async Task<IResult> HandleAsync(HttpContext Request)
    {
        AuthenticateHandlerRequest? reqData = await JsonSerializer.DeserializeAsync<AuthenticateHandlerRequest>(
          Request.Request.Body,
          JsonSerializerOptions.Web
        );

        if (reqData == null)
        {
            return Results.BadRequest();
        }
        if (string.IsNullOrWhiteSpace(reqData.providerId))
        {
            return Results.BadRequest();
        }

        string providerId = reqData.providerId.ToUpperInvariant();
        if (providerId != "STEAM")
        {
            return Results.BadRequest($"Unsupported providerId {reqData.providerId}");
        }

        string steamId64;
        string authSource;
        Microsoft.Extensions.Configuration.IConfiguration config = PostgresDatabase.Get().GetConfiguration();
        string? steamApiKey = config["STEAM_WEB_API_KEY"];
        string? whitelistedSteamId = null;
        ApplySteamAuthWhitelistFallback(reqData, ref whitelistedSteamId);
        SteamTicketAuthenticationResult authResult = new(SteamTicketAuthenticationStatus.Unavailable);

        if (!string.IsNullOrWhiteSpace(steamApiKey))
        {
            authResult = await AuthenticateSteamUserTicket(reqData.providerToken, steamApiKey, SteamAppId);
            if (authResult.Status == SteamTicketAuthenticationStatus.Success && !string.IsNullOrWhiteSpace(authResult.SteamId64))
            {
                steamId64 = authResult.SteamId64;
                authSource = "SteamWebApi";
                Log.Information("Steam AuthenticateUserTicket accepted ticket. steamId64={SteamId64}", steamId64);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(whitelistedSteamId))
                {
                    return authResult.Status == SteamTicketAuthenticationStatus.Unavailable
                        ? Results.BadRequest("Steam ticket authentication was unavailable")
                        : Results.BadRequest("Invalid Steam auth ticket");
                }

                steamId64 = whitelistedSteamId;
                authSource = "SteamAuthWhitelist";
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(whitelistedSteamId))
            {
                Log.Warning("STEAM_WEB_API_KEY not configured and auth ticket did not match compiled Steam auth whitelist");
                return Results.BadRequest("Steam Web API key is required unless ticket matches Steam auth whitelist");
            }

            steamId64 = whitelistedSteamId;
            authSource = "SteamAuthWhitelist";
        }

        string? refusal = Hooks.ServerHooks.Authentication?.RefuseReason(steamId64, Request.Connection.RemoteIpAddress);
        if (refusal is not null)
        {
            Log.Warning("Refused Steam login. steamId64={SteamId64} ip={Ip} reason={Reason}", steamId64, Request.Connection.RemoteIpAddress, refusal);
            return Results.BadRequest(refusal);
        }

        // the jwt carries displayName, so the steam persona name has to be resolved and persisted before we build it.
        // resolved before the connection is opened, so that it is not held during the call to steam.
        string? personaName = null;
        if (!string.IsNullOrWhiteSpace(steamApiKey))
        {
            personaName = await ResolveSteamPersonaName(steamId64, steamApiKey);
        }
        else
        {
            Log.Warning("STEAM_WEB_API_KEY not configured; using stored display name");
        }

        Model.ProfileData playerProfile;
        await using (NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync())
        {
            playerProfile = await FindPlayer(connection, providerId, steamId64) ?? await CreateNewPlayerFromSteamId(connection, steamId64);
            if (!string.IsNullOrEmpty(personaName) && personaName != playerProfile.DisplayName.PlayerName)
            {
                playerProfile = await Model.ProfileData.Modify(connection, playerProfile.PlayerId,
                    p => p.DisplayName = p.DisplayName with { PlayerName = personaName });
            }
        }

        Log.Information(
            "Authenticated Steam player. playerId={PlayerId} steamId64={SteamId64} displayName={DisplayName} authSource={AuthSource}",
            playerProfile.PlayerId,
            steamId64,
            playerProfile.DisplayName.PlayerName,
            authSource);

        return Results.Json(new AuthenticateHandlerResponse(new PragmaTokenPair(
            BuildJWT("GAME", playerProfile),
            BuildJWT("SOCIAL", playerProfile)
            )));
    }

    private enum SteamTicketAuthenticationStatus
    {
        Success,
        Rejected,
        Unavailable
    }

    private sealed record SteamTicketAuthenticationResult(SteamTicketAuthenticationStatus Status, string? SteamId64 = null);

    partial void ApplySteamAuthWhitelistFallback(AuthenticateHandlerRequest request, ref string? steamId64);

    private static string BuildJWT(string backendType, Model.ProfileData profile)
    {
        JsonObject jwtHeader = new()
        {
            ["kid"] = "d3JtOq6jy3_HquwTsrzt81wh3BLiA-4f-qM8mj-0-YQ=",
            ["alg"] = "RS256",
            ["typ"] = "JWT"
        };
        JsonObject payload = new()
        {
            ["iss"] = "pragma",
            ["sub"] = profile.PlayerId.ToString(),
            ["iat"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["exp"] = DateTimeOffset.UtcNow.AddHours(24).ToUnixTimeSeconds(),
            ["jti"] = Guid.NewGuid().ToString(),
            ["sessionType"] = "PLAYER",
            ["backendType"] = backendType,
            ["displayName"] = profile.DisplayName.PlayerName,
            ["discriminator"] = profile.DisplayName.Discriminator,
            ["pragmaSocialId"] = profile.PlayerId.ToString(),
            ["idProvider"] = "STEAM",
            ["extSessionInfo"] = "{\"permissions\":0,\"accountTags\":[\"canary\"]}",
            ["expiresInMillis"] = "86400000",
            ["refreshInMillis"] = "36203000",
            ["pragmaPlayerId"] = profile.PlayerId.ToString()
        };

        if (backendType == "GAME")
        {
            payload["gameShardId"] = "00000000-0000-0000-0000-000000000001";
        }

        string headerString = jwtHeader.ToJsonString();
        string payloadString = payload.ToJsonString();
        string encodedHeader = Base64UrlEncode(Encoding.UTF8.GetBytes(headerString));
        string encodedPayload = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadString));
        string stringToSign = $"{encodedHeader}.{encodedPayload}";
        byte[] bytesToSign = Encoding.UTF8.GetBytes(stringToSign);
        byte[] signature;
        lock (PragmaSigningKeyLock)
        {
            signature = PragmaSigningKey.SignData(bytesToSign, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        string encodedSignature = Base64UrlEncode(signature);
        return $"{stringToSign}.{encodedSignature}";
    }

    private static string Base64UrlEncode(byte[] input)
    {
        return Convert.ToBase64String(input)
            .Replace("+", "-")
            .Replace("/", "_")
            .TrimEnd('=');
    }

    private static async Task<SteamTicketAuthenticationResult> AuthenticateSteamUserTicket(string authTicket, string apiKey, string appId)
    {
        try
        {
            string url = $"https://api.steampowered.com/ISteamUserAuth/AuthenticateUserTicket/v1/?key={apiKey}&appid={Uri.EscapeDataString(appId)}&ticket={Uri.EscapeDataString(authTicket)}";
            using HttpResponseMessage resp = await SteamHttpClient.GetAsync(url);
            if (!resp.IsSuccessStatusCode)
            {
                Log.Warning("Steam AuthenticateUserTicket returned {StatusCode}", (int)resp.StatusCode);
                return new SteamTicketAuthenticationResult(SteamTicketAuthenticationStatus.Unavailable);
            }

            using Stream stream = await resp.Content.ReadAsStreamAsync();
            using JsonDocument doc = await JsonDocument.ParseAsync(stream);
            if (!doc.RootElement.TryGetProperty("response", out JsonElement response))
            {
                Log.Warning("Steam AuthenticateUserTicket response did not contain a response object");
                return new SteamTicketAuthenticationResult(SteamTicketAuthenticationStatus.Unavailable);
            }

            if (response.TryGetProperty("params", out JsonElement parameters))
            {
                string? result = parameters.TryGetProperty("result", out JsonElement resultElement)
                    ? resultElement.GetString()
                    : null;
                string? steamId = parameters.TryGetProperty("steamid", out JsonElement steamIdElement)
                    ? steamIdElement.GetString()
                    : null;

                if (string.Equals(result, "OK", StringComparison.OrdinalIgnoreCase) && IsSteamId64(steamId))
                {
                    return new SteamTicketAuthenticationResult(SteamTicketAuthenticationStatus.Success, steamId);
                }

                Log.Warning("Steam AuthenticateUserTicket rejected ticket with result {Result}", result ?? "<missing>");
                return new SteamTicketAuthenticationResult(SteamTicketAuthenticationStatus.Rejected);
            }

            if (response.TryGetProperty("error", out JsonElement error))
            {
                string? errorDescription = error.TryGetProperty("errordesc", out JsonElement errorDescElement)
                    ? errorDescElement.GetString()
                    : null;
                Log.Warning("Steam AuthenticateUserTicket rejected ticket: {ErrorDescription}", errorDescription ?? "<missing>");
                return new SteamTicketAuthenticationResult(SteamTicketAuthenticationStatus.Rejected);
            }

            Log.Warning("Steam AuthenticateUserTicket response did not contain params or error");
            return new SteamTicketAuthenticationResult(SteamTicketAuthenticationStatus.Unavailable);
        }
        catch (Exception ex)
        {
            Log.Warning("Failed to authenticate Steam ticket: {Message}", ex.Message);
            return new SteamTicketAuthenticationResult(SteamTicketAuthenticationStatus.Unavailable);
        }
    }

    private static async Task<string?> ResolveSteamPersonaName(string steamId64, string apiKey)
    {
        try
        {
            string url = $"https://api.steampowered.com/ISteamUser/GetPlayerSummaries/v2/?key={apiKey}&steamids={steamId64}";
            using HttpResponseMessage resp = await SteamHttpClient.GetAsync(url);
            if (!resp.IsSuccessStatusCode)
            {
                Log.Warning($"Steam GetPlayerSummaries returned {(int)resp.StatusCode} for steamId {steamId64}");
                return null;
            }
            using Stream stream = await resp.Content.ReadAsStreamAsync();
            using JsonDocument doc = await JsonDocument.ParseAsync(stream);
            JsonElement players = doc.RootElement.GetProperty("response").GetProperty("players");
            if (players.GetArrayLength() == 0)
            {
                Log.Warning($"Steam returned no summary for steamId {steamId64}");
                return null;
            }
            return players[0].GetProperty("personaname").GetString();
        }
        catch (Exception ex)
        {
            Log.Warning($"Failed to resolve steam persona name for {steamId64}: {ex.Message}");
            return null;
        }
    }

    private static bool IsSteamId64(string? value)
    {
        const ulong steamId64Base = 76561197960265728UL;
        return ulong.TryParse(value, out ulong steamId)
            && steamId > steamId64Base
            && steamId <= steamId64Base + uint.MaxValue;
    }

    private static Guid PlayerIdFromSteamId(string steamId)
    {
        // Creates a new GUID using steamId as the seed so the same steamId will always yield the same playerId;
        byte[] steamIdBytes = Encoding.UTF8.GetBytes(steamId);
        byte[] hashBytes = SHA256.HashData(steamIdBytes);
        return new Guid(hashBytes.AsSpan(0, 16));
    }

    private static async Task<Model.ProfileData?> FindPlayer(NpgsqlConnection connection, string providerId, string providerAccountId)
    {
        List<Model.ProfileData> profiles = await Model.ProfileData.RetrieveWhere(connection, "account_id_provider = $1 AND provider_account_id = $2", providerId, providerAccountId);
        return profiles.FirstOrDefault();
    }

    private static Guid OwnedItemId(Dictionary<string, Guid> itemIds, string catalogId)
    {
        return itemIds.TryGetValue(catalogId, out Guid instanceId)
            ? instanceId
            : throw new InvalidDataException($"The default inventory has no item with catalog id {catalogId}");
    }

    private static void FixupOutfitLoadout(Model.OutfitLoadout loadout, Dictionary<string, Guid> itemIds)
    {
        // an empty slot is legitimate (the default defender wears no face style)
        Model.OutfitData Fix(Model.OutfitData slot) => slot with
        {
            ItemInstanceId = string.IsNullOrEmpty(slot.ItemCatalogId) ? Guid.Empty : OwnedItemId(itemIds, slot.ItemCatalogId)
        };
        loadout.Head = Fix(loadout.Head);
        loadout.Hair = Fix(loadout.Hair);
        loadout.FaceStyle = Fix(loadout.FaceStyle);
        loadout.FaceAccessory = Fix(loadout.FaceAccessory);
        loadout.Outfit = Fix(loadout.Outfit);
    }

    private static void FixupWeaponLoadout(Model.WeaponLoadout loadout, Dictionary<string, Guid> itemIds)
    {
        Model.WeaponData Fix(Model.WeaponData slot) => slot with
        {
            ItemInstanceId = OwnedItemId(itemIds, slot.ItemCatalogId),
            Attachment = slot.Attachment is null ? null : slot.Attachment with
            {
                AttachmentItemInstanceId = OwnedItemId(itemIds, slot.Attachment.AttachmentItemCatalogId)
            }
        };
        loadout.SemiAutoPistol = Fix(loadout.SemiAutoPistol);
        loadout.SuppressedPistol = Fix(loadout.SuppressedPistol);
        loadout.AutoPistol = Fix(loadout.AutoPistol);
        loadout.HighcalPistol = Fix(loadout.HighcalPistol);
        loadout.HeavyShotgun = Fix(loadout.HeavyShotgun);
        loadout.AutoShotgun = Fix(loadout.AutoShotgun);
        loadout.TacticalSmg = Fix(loadout.TacticalSmg);
        loadout.RapidfireSmg = Fix(loadout.RapidfireSmg);
        loadout.SuppressedSmg = Fix(loadout.SuppressedSmg);
        loadout.StandardAr = Fix(loadout.StandardAr);
        loadout.SemiAutoAr = Fix(loadout.SemiAutoAr);
        loadout.BurstAr = Fix(loadout.BurstAr);
        loadout.TacticalAr = Fix(loadout.TacticalAr);
        loadout.SuppressedAr = Fix(loadout.SuppressedAr);
        loadout.HeavyAr = Fix(loadout.HeavyAr);
        loadout.HighcalMg = Fix(loadout.HighcalMg);
        loadout.RapidfireMg = Fix(loadout.RapidfireMg);
        loadout.SemiAutoSniper = Fix(loadout.SemiAutoSniper);
        loadout.BoltActionSniper = Fix(loadout.BoltActionSniper);
        loadout.Melee = Fix(loadout.Melee);
    }

    private static async Task BulkInsert<T>(NpgsqlConnection connection, IEnumerable<T> rows) where T : IBulkWriteable
    {
        // a connection can only run one import at a time, so it has to be finished and disposed here
        using NpgsqlBinaryImporter importer = T.CreateBulkWriter(connection);
        foreach (T row in rows)
        {
            await row.WriteToBulkWriter(importer);
        }
        await importer.CompleteAsync();
    }

    private static async Task<Model.ProfileData> CreateNewPlayerFromSteamId(NpgsqlConnection connection, string steamId)
    {
        Guid playerId = PlayerIdFromSteamId(steamId);
        await InsertNewPlayerUnlessExists(connection, playerId, steamId);
        return await Model.ProfileData.Retrieve(connection, playerId)
            ?? throw new InvalidDataException($"Player {playerId} was not found after signing up");
    }

    // in a transaction of its own, which has ended when this returns
    private static async Task InsertNewPlayerUnlessExists(NpgsqlConnection connection, Guid playerId, string steamId)
    {
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();

        // the client may retry its first login while it is still running. the second one waits here until the
        // first commits, then finds the player. the lock is released with the transaction.
        await using (NpgsqlCommand lockCmd = new("SELECT pg_advisory_xact_lock(hashtextextended(@player_id, 0))", connection, transaction))
        {
            lockCmd.Parameters.AddWithValue("player_id", playerId.ToString());
            await lockCmd.ExecuteNonQueryAsync();
        }
        await using NpgsqlCommand existsCmd = new("SELECT EXISTS (SELECT 1 FROM profile_data WHERE player_id = @player_id)", connection, transaction);
        existsCmd.Parameters.AddWithValue("player_id", playerId);
        if (await existsCmd.ExecuteScalarAsync() is false)
        {
            await InsertNewPlayer(connection, transaction, playerId, steamId);
            await transaction.CommitAsync();
        }
    }

    private static async Task InsertNewPlayer(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid playerId, string steamId)
    {
        await using NpgsqlBatch batch = new(connection, transaction);
        DefaultInventory inventory = DefaultInventory.CreateFor(playerId);
        Dictionary<string, Guid> itemIds = inventory.CustomizedInstancedItems.ToDictionary(item => item.CatalogId, item => item.InstanceId);
        await BulkInsert(connection, inventory.StackableItems);
        await BulkInsert(connection, inventory.CustomizedInstancedItems);
        await BulkInsert(connection, inventory.ProgresionTrackingItems);
        await BulkInsert(connection, inventory.SponsorUnlockItems);
        Model.BattlepassData bpData = Model.BattlepassData.CreateDefault(playerId);
        bpData.AddSyncToBatch(batch);
        Model.ColorVisionConfig colorVisionConfig = Model.ColorVisionConfig.CreateDefault(playerId);
        colorVisionConfig.AddSyncToBatch(batch);
        Model.CrosshairConfig crosshairCfg = Model.CrosshairConfig.CreateDefault(playerId);
        crosshairCfg.AddSyncToBatch(batch);
        IndividualTrackedProgression individualProg = IndividualTrackedProgression.CreateDefault(playerId);
        individualProg.AddSyncToBatch(batch);
        TeamTrackedProgression teamProg = TeamTrackedProgression.CreateDefault(playerId);
        teamProg.AddSyncToBatch(batch);
        Model.PlayerMatchmakingData mmData = Model.PlayerMatchmakingData.CreateDefault(playerId);
        mmData.AddSyncToBatch(batch);
        Model.LegacySeasonData lgSeason = Model.LegacySeasonData.CreateDefault(playerId);
        lgSeason.AddSyncToBatch(batch);
        for (LegacyStatsType type = 0; type < LegacyStatsType.Team + 1; type++)
        {
            Model.LegacyStatsData statsData = Model.LegacyStatsData.CreateDefault(new LegacyStatsDataKey(playerId, type));
            statsData.AddSyncToBatch(batch);
        }
        Model.FriendsList friends = Model.FriendsList.CreateDefault(playerId);
        friends.AddSyncToBatch(batch);
        Model.GamepadConfig gamepadCfg = Model.GamepadConfig.CreateDefault(playerId);
        gamepadCfg.AddSyncToBatch(batch);
        Model.OutfitLoadout attackerOutfitLoadout = Model.OutfitLoadout.CreateDefault(playerId);
        FixupOutfitLoadout(attackerOutfitLoadout, itemIds);
        attackerOutfitLoadout.AddSyncToBatch(batch);
        Model.OutfitLoadout defenderOutfitLoadout = Model.OutfitLoadout.CreateDefaultDefender(playerId);
        FixupOutfitLoadout(defenderOutfitLoadout, itemIds);
        defenderOutfitLoadout.AddSyncToBatch(batch);
        Model.WeaponLoadout attackerWeaponLoadout = Model.WeaponLoadout.CreateDefault(playerId);
        FixupWeaponLoadout(attackerWeaponLoadout, itemIds);
        attackerWeaponLoadout.AddSyncToBatch(batch);
        Model.WeaponLoadout defenderWeaponLoadout = Model.WeaponLoadout.CreateDefault(playerId);
        FixupWeaponLoadout(defenderWeaponLoadout, itemIds);
        defenderWeaponLoadout.AddSyncToBatch(batch);
        Model.SubtitleUserSettings subtitleSettings = Model.SubtitleUserSettings.CreateDefault(playerId);
        subtitleSettings.AddSyncToBatch(batch);
        Model.PlayerPresence presence = Model.PlayerPresence.CreateDefault(playerId);
        presence.AddSyncToBatch(batch);
        Model.PlayerConfig playerConfig = Model.PlayerConfig.CreateDefault(playerId);
        playerConfig.AddSyncToBatch(batch);
        Model.ProfileData playerProfile = Model.ProfileData.CreateDefault(playerId);
        playerProfile.DefenderOutfitLoadoutId = defenderOutfitLoadout.LoadoutId;
        playerProfile.AttackerOutfitLoadoutId = attackerOutfitLoadout.LoadoutId;
        playerProfile.DefenderWeaponLoadoutId = defenderWeaponLoadout.LoadoutId;
        playerProfile.AttackerWeaponLoadoutId = attackerWeaponLoadout.LoadoutId;
        playerProfile.LastLogin = DateTimeOffset.UtcNow;
        playerProfile.LastUpdated = DateTimeOffset.UtcNow;
        playerProfile.ProviderAccountId = steamId;
        playerProfile.PreSprayItemId = OwnedItemId(itemIds, "SpectreSprayItemDef:SprayID_Default_01");
        playerProfile.MatchSprayItemId = OwnedItemId(itemIds, "SpectreSprayItemDef:SprayID_Default_01");
        playerProfile.PostSprayItemId = OwnedItemId(itemIds, "SpectreSprayItemDef:SprayID_Default_01");
        playerProfile.BannerItemId = OwnedItemId(itemIds, "SpectreBannerItemDef:BannerID_Default");
        playerProfile.AddSyncToBatch(batch);
        // read again for every player, since a row is a class and not shared
        ClientMessage cyberlordKnifeMessage = JsonSerializer.Deserialize<ClientMessage>(cyberlordKnifeMessageJson, cyberlordKnifeMessageOptions)!;
        cyberlordKnifeMessage.PlayerId = playerId;
        cyberlordKnifeMessage.MessageId = Guid.NewGuid();
        cyberlordKnifeMessage.AddSyncToBatch(batch);
        await batch.ExecuteNonQueryAsync();
    }

    public record AuthenticateHandlerRequest(string providerId, string providerToken, string gameShardId, string loginQueuePassToken);

    public record PragmaTokenPair(string pragmaGameToken, string pragmaSocialToken);

    public record AuthenticateHandlerResponse(PragmaTokenPair pragmaTokens)
    {
    }
}