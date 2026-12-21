using System;
using System.Buffers;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Text.Json;
using Soenneker.SignalR.Relay.OpenApiClient.Models;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Soenneker.Extensions.ValueTask;
using Soenneker.SignalR.Relay.HttpClients.Abstract;
using Soenneker.SignalR.Relay.OpenApiClientUtil.Abstract;
using Soenneker.SignalR.Relay.OpenApiClient;
using Soenneker.Utils.AsyncSingleton;

namespace Soenneker.SignalR.Relay.OpenApiClientUtil;

/// <summary>Provides a shared Kiota client for relay management.</summary>
public sealed class SignalRRelayOpenApiClientUtil : ISignalRRelayOpenApiClientUtil
{
    private readonly AsyncSingleton<SignalRRelayOpenApiClient> _client;

    public SignalRRelayOpenApiClientUtil(ISignalRRelayOpenApiHttpClient httpClientUtil)
    {
        _client = new AsyncSingleton<SignalRRelayOpenApiClient>(httpClientUtil, static async (state, token) =>
        {
            var clientProvider = (ISignalRRelayOpenApiHttpClient)state;
            HttpClient httpClient = await clientProvider.Get(token).NoSync();

            var requestAdapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: httpClient)
            {
                BaseUrl = httpClient.BaseAddress!.GetLeftPart(UriPartial.Authority)
            };

            return new SignalRRelayOpenApiClient(requestAdapter);
        });
    }

    public ValueTask<SignalRRelayOpenApiClient> Get(CancellationToken cancellationToken = default)
    {
        return _client.Get(cancellationToken);
    }

    public async ValueTask<JsonElement?> InvokeAsync(string hub, string connectionId, ManagementInvocation invocation,
        Guid? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        var client = await Get(cancellationToken).ConfigureAwait(false);
        using var stream = await client.Api.Hubs[hub].Connections[connectionId].Invoke.PostAsync(invocation, request =>
        {
            if (idempotencyKey.HasValue) request.Headers.Add("Idempotency-Key", idempotencyKey.Value.ToString("D"));
        }, cancellationToken).ConfigureAwait(false);
        if (stream is null) throw new InvalidDataException("The relay returned no completion.");
        cancellationToken.ThrowIfCancellationRequested();
        if (stream.GetType() == typeof(MemoryStream))
            return ReadBufferedCompletion((MemoryStream)stream);

        return await ReadCompletion(stream, cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask<JsonElement?> ReadCompletion(Stream stream, CancellationToken cancellationToken)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(4096);
        int length = 0;
        try
        {
            while (true)
            {
                if (length == buffer.Length)
                {
                    byte[] larger = ArrayPool<byte>.Shared.Rent(checked(length + 1));
                    buffer.AsSpan().CopyTo(larger);
                    ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
                    buffer = larger;
                }

                int read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    return ParseCompletion(buffer.AsMemory(0, length));

                length += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private static JsonElement? ReadBufferedCompletion(MemoryStream stream)
    {
        int length = checked((int)Math.Max(0, stream.Length - stream.Position));
        if (stream.TryGetBuffer(out ArraySegment<byte> segment))
            return ParseCompletion(segment.AsMemory(segment.Count - length));

        // For a small private buffer a single exact copy costs less than renting and clearing.
        if (length <= 256 && stream.Position == 0)
            return ParseCompletion(stream.ToArray());

        byte[] buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            stream.ReadExactly(buffer.AsSpan(0, length));
            return ParseCompletion(buffer.AsMemory(0, length));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private static JsonElement? ParseCompletion(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.IsEmpty || bytes.Span[^1] != 0x1e) throw new InvalidDataException("Missing completion terminator.");
        using var doc = JsonDocument.Parse(bytes[..^1]);
        var frame = doc.RootElement;
        if (frame.GetProperty("type").GetInt32() != 3) throw new InvalidDataException("Expected a client completion.");
        if (frame.TryGetProperty("error", out var error)) throw new InvalidOperationException(error.GetString());
        return frame.TryGetProperty("result", out var result) ? result.Clone() : null;
    }

    public void Dispose()
    {
        _client.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        return _client.DisposeAsync();
    }
}
