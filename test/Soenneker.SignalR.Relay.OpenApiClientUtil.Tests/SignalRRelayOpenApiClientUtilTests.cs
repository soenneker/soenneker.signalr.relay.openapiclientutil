using Soenneker.SignalR.Relay.OpenApiClientUtil.Abstract;
using Soenneker.Tests.HostedUnit;
using System.IO;
using System.Threading.Tasks;
using Soenneker.SignalR.Relay.OpenApiClient.Models;

namespace Soenneker.SignalR.Relay.OpenApiClientUtil.Tests;

[ClassDataSource<Host>(Shared = SharedType.PerTestSession)]
public sealed class SignalRRelayOpenApiClientUtilTests : HostedUnitTest
{
    private readonly ISignalRRelayOpenApiClientUtil _openapiclientutil;

    public SignalRRelayOpenApiClientUtilTests(Host host) : base(host)
    {
        _openapiclientutil = Resolve<ISignalRRelayOpenApiClientUtil>(true);
    }

    [Test]
    public async Task Completion_result_outlives_the_response_and_rejects_missing_terminator()
    {
        string text = new string('x', 17000);
        using var transport = new CompletionTransport();
        using var client = new SignalRRelayOpenApiClientUtil(transport);
        var invocation = new ManagementInvocation { Target = "Echo" };
        transport.Frame = "{\"type\":3,\"result\":\"" + text + "\"}\u001e";
        var result = await client.InvokeAsync("sample", "client", invocation);

        transport.Frame = "{\"type\":3}";
        await Assert.That(async () => await client.InvokeAsync("sample", "client", invocation)).Throws<InvalidDataException>();
        await Assert.That(result?.GetString()).IsEqualTo(text);
    }

    [Test]
    public async System.Threading.Tasks.Task SharesOneClientAndBuildsGroupSendRequests()
    {
        var client = await _openapiclientutil.Get();
        await Assert.That(object.ReferenceEquals(client, await _openapiclientutil.Get())).IsTrue();
        await Assert.That(client.Api.Hubs["sample"].Groups["one"].Send.ToPostRequestInformation(
            new global::Soenneker.SignalR.Relay.OpenApiClient.Models.ManagementInvocation { Target = "Changed" }).UrlTemplate)
            .Contains("/api/hubs/{hub}/groups/{group}/:send");
    }
}
