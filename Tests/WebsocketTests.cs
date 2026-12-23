using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Model.Persistence;

using Npgsql;

using Serilog;

namespace Tests;

[TestClass]
public class WebsocketTests
{
    // every test file signs in as a player of its own, so that what one test saves is not seen by another, whatever
    // order they run in
    private const long FirstSteamId = 76561199999990040;

    public static IEnumerable<object[]> GetWebsocketTestInstances()
    {
        string wsReqDir = Path.Combine(Path.Combine(AppContext.BaseDirectory, "testrequests"), "ws");
        int index = 0;
        foreach (string filePath in Directory.EnumerateFiles(wsReqDir, "*.json").Order(StringComparer.Ordinal))
        {
            WebsocketTestData? testData = JsonDocument.Parse(File.ReadAllText(filePath)).Deserialize<WebsocketTestData>();
            yield return new object[]
            {
                filePath,
                testData.rpcType,
                index++
            };
        }
    }

    public static string GetCustomTestName(MethodInfo methodInfo, object[] data)
    {
        return data != null && data.Length > 1 && data[1] is string testName ? $"{methodInfo.Name}_{testName}" : methodInfo.Name;
    }

    [TestMethod]
    [Retry(3)]
    [DynamicData(nameof(GetWebsocketTestInstances), DynamicDataDisplayName = nameof(GetCustomTestName))]
    public async Task RunWebsocketTest(string testDataFile, string testName, int index)
    {
        string token = await TestPlayer.SignInAsync((FirstSteamId + index).ToString());
        string playerId = TestPlayer.PlayerIdFromToken(token).ToString();
        string[] skippedWsTests = File.ReadAllLines(Path.Combine(Path.Combine(AppContext.BaseDirectory, "testrequests"), "wsSkipTests.txt"));
        WebsocketTestData? testData = JsonDocument.Parse(File.ReadAllText(testDataFile)).Deserialize<WebsocketTestData>();
        Assert.IsNotNull(testData);
        if (testData.responsePayloadFromFile != null)
        {
            testData.responsePayload = JsonObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, testData.responsePayloadFromFile))).AsObject();
        }
        testData.requestBody.ReplaceToken("$PLAYER_ID", playerId);
        testData.responsePayload.ReplaceToken("$PLAYER_ID", playerId);
        if (skippedWsTests.Any(rpc => rpc == testData.rpcType))
        {
            Assert.Inconclusive($"Skipping because rpc {testData.rpcType} is in the skipped websocket tests list");
        }
        // data a request needs that no RPC can create, in a file next to the test with the same name
        string setup = Path.ChangeExtension(testDataFile, ".setup.sql");
        if (File.Exists(setup))
        {
            await using NpgsqlCommand cmd = PostgresDatabase.CreateCommand(File.ReadAllText(setup).Replace("$PLAYER_ID", playerId));
            await cmd.ExecuteNonQueryAsync();
        }
        using CancellationTokenSource cts = new();
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        using ClientWebSocket ws = new();
        ws.Options.SetRequestHeader("Authorization", $"Bearer {token}");
        await ws.ConnectAsync(new Uri($"ws://{TestEnvironment.BackendUrl}/"), cts.Token);
        JsonObject fullSendMessage = new()
        {
            ["requestId"] = 0,
            ["type"] = testData.rpcType,
            ["payload"] = testData.requestBody
        };

        byte[] sendBuf = Encoding.UTF8.GetBytes(fullSendMessage.ToJsonString());
        ArraySegment<byte> sendSegment = new(sendBuf);

        await ws.SendAsync(sendSegment, WebSocketMessageType.Text, endOfMessage: true, cts.Token);

        while (!cts.IsCancellationRequested)
        {
            byte[] recvBuf = new byte[16 * 1024 * 1024];
            using MemoryStream memStreamer = new();
            WebSocketReceiveResult result;

            do
            {
                ArraySegment<byte> receiveSegment = new(recvBuf);
                result = await ws.ReceiveAsync(receiveSegment, cts.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    Log.Error("Remote closed the websocket");
                    Assert.Fail();
                    throw new WebSocketException("Websocket channel closed");
                }
                memStreamer.Write(recvBuf, 0, result.Count);
            } while (!result.EndOfMessage);

            memStreamer.Seek(0, SeekOrigin.Begin);
            using StreamReader reader = new(memStreamer, Encoding.UTF8);
            string resText = await reader.ReadToEndAsync(cts.Token);
            if (resText.Contains("notification"))
            {
                continue; // skip notifications
            }

            SpectreWebsocketResponse? res = JsonDocument.Parse(resText).Deserialize<SpectreWebsocketResponse>();
            if (res == null)
            {
                Assert.Fail();
                throw new InvalidDataException("Failed to convert res to SpectreWebsocketResponse json");
            }
            if (testData.onlyCheckResponse == true)
            {
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Completed request", cts.Token);
                break;
            }
            if (!JsonTestUtil.JsonMatchesSchema(res.response.payload.ToJsonString(), testData.responsePayload.ToJsonString(), testData.ignoreReplace == true, testData.ignoreAdd == true))
            {
                Assert.Fail("Json schema did not match");
            }
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Completed request", cts.Token);
            break;
        }
    }
}