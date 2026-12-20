using System.Net;
using System.Text.Json;
using BomaFiti.Services.Sms;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Microsoft.Extensions.Options;

namespace Trustline.Boma.Tests;

public sealed class AdvantaSmsClientTests
{
    [Fact]
    public void Partner_id_is_used_exactly_as_saved_for_reseller_accounts()
    {
        var credentials = new AdvantaCredentials("account-key", "14248", "https://tenant-gateway.example");
        Assert.Equal("14248", credentials.PartnerId);
    }

    [Fact]
    public async Task Personalized_bulk_uses_account_domain_and_documented_sendbulk_payload()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {"responses":[{"response-code":200,"response-description":"Success","mobile":254700000001,"messageid":98765,"networkid":1}]}
                """)
        });
        var client = CreateClient(handler);
        var credentials = new AdvantaCredentials("tenant-key", "14248", "https://tenant-gateway.example");

        var result = await client.SendBulkAsync(credentials, "TENANT", [new(42, "254700000001", "Hello")]);

        Assert.True(result.RequestSucceeded);
        Assert.Single(result.AcceptedRecipients);
        Assert.Equal("98765", result.Recipients[0].MessageId);
        Assert.Equal(new Uri("https://tenant-gateway.example/api/services/sendbulk"), handler.RequestUri);
        using var payload = JsonDocument.Parse(handler.Body!);
        Assert.Equal(1, payload.RootElement.GetProperty("count").GetInt32());
        var item = Assert.Single(payload.RootElement.GetProperty("smslist").EnumerateArray());
        Assert.Equal("14248", item.GetProperty("partnerID").GetString());
        Assert.Equal("tenant-key", item.GetProperty("apikey").GetString());
        Assert.Equal("TENANT", item.GetProperty("shortcode").GetString());
        Assert.Equal(42, item.GetProperty("clientsmsid").GetInt32());
    }

    [Fact]
    public async Task Advanta_does_not_send_to_an_http_gateway_url()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var client = CreateClient(handler);

        var result = await client.GetBalanceAsync(new AdvantaCredentials("key", "partner", "http://gateway.example"));

        Assert.False(result.Success);
        Assert.Null(handler.RequestUri);
    }

    private static AdvantaSmsClient CreateClient(RecordingHandler handler) => new(
        new HttpClient(handler),
        Options.Create(new AdvantaSettings { UseSandbox = false }),
        NullLogger<AdvantaSmsClient>.Instance);

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            Body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return responseFactory(request);
        }
    }
}
