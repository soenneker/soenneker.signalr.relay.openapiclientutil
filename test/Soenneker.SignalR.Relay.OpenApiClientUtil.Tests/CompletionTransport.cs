using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Soenneker.SignalR.Relay.HttpClients.Abstract;

namespace Soenneker.SignalR.Relay.OpenApiClientUtil.Tests;

internal sealed class CompletionTransport : HttpMessageHandler, ISignalRRelayOpenApiHttpClient
{
    private readonly HttpClient _client;

    public CompletionTransport()
    {
        _client = new HttpClient(this, disposeHandler: false) { BaseAddress = new Uri("https://relay.invalid") };
    }

    public string Frame { get; set; } = "";

    public ValueTask<HttpClient> Get(CancellationToken cancellationToken = default) => new(_client);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Frame) });

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _client.Dispose();
        base.Dispose(disposing);
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
