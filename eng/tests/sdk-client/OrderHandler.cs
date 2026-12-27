using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;


namespace TestApp.Client;

internal sealed class OrderHandler : HttpMessageHandler
{
    internal int Calls { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        Calls++;
        string body = await request.Content!.ReadAsStringAsync(cancellationToken);
        if (request.Method != HttpMethod.Post || request.RequestUri?.PathAndQuery != "/api/aggregates/order/A17/create"
            || body != "{\"product\":\"Book\"}")
        {
            throw new InvalidOperationException("Unexpected order request.");
        }

        Console.WriteLine($"In-memory {request.Method} {request.RequestUri.PathAndQuery} {body}");
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"success\":true}", Encoding.UTF8, "application/json"),
        };
    }
}
