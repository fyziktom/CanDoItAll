using System.Globalization;
using System.Net;
using System.Net.Sockets;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Web.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace CanDoItAll.Tests.Integration;

[Trait("Category", "HostPlatform")]
public sealed class InstalledApiListenerTests {
    [Theory]
    [InlineData(ProductApiAddress.Loopback)]
    [InlineData(ProductApiAddress.AllIPv4)]
    public async Task Dedicated_socket_serves_the_open_API_and_keeps_the_operator_surface_on_loopback(ProductApiAddress address) {
        using var reservation = new TcpListener(IPAddress.Loopback, 0);
        reservation.Start();
        var apiPort = ((IPEndPoint)reservation.LocalEndpoint).Port;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls(new UriBuilder(Uri.UriSchemeHttp, IPAddress.Loopback.ToString(), 0).Uri.AbsoluteUri);
        builder.Configuration[ProductApiListener.AddressSetting] = address.ToString();
        builder.Configuration[ProductApiListener.PortSetting] = apiPort.ToString(CultureInfo.InvariantCulture);
        await using var app = builder.Build();
        InstalledApiListener.Attach(app, builder.Configuration);
        app.UseRouting();
        app.Use(InstalledApiListener.ServeMappedEndpoint);
        app.MapGet("/api/access/status", () => Results.Json(new { open = true }));
        app.MapGet("/openapi/v1.json", () => Results.Ok());
        app.MapGet("/", () => "operator");
        app.MapGet("/api/sample-component", () => "operator").WithMetadata(new ComponentTypeMetadata(typeof(CanDoItAll.Web.Components.App)));
        reservation.Stop();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = deadline.Token;
        await app.StartAsync(ct);
        try {
            var advertised = app.Urls.Select(value => new Uri(value)).Single(uri => uri.Port == apiPort);
            Assert.Equal(address == ProductApiAddress.AllIPv4 ? IPAddress.Any.ToString() : IPAddress.Loopback.ToString(), advertised.Host);
            var local = app.Urls.Select(value => new Uri(value)).Single(uri => uri.Port != apiPort);
            Assert.True(local.IsLoopback);
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) {
                BaseAddress = new UriBuilder(Uri.UriSchemeHttp, IPAddress.Loopback.ToString(), apiPort).Uri
            };
            Assert.Contains("true", await client.GetStringAsync("/api/access/status", ct));
            using var spec = await client.GetAsync("/openapi/v1.json", ct);
            Assert.Equal(HttpStatusCode.OK, spec.StatusCode);
            foreach (var path in new[] { "/", "/settings", "/_blazor", "/health", "/api/sample-component" }) {
                using var response = await client.GetAsync(path, ct);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Empty(await response.Content.ReadAsStringAsync(ct));
            }
            Assert.Equal("operator", await client.GetStringAsync(local, ct));
        } finally {
            await app.StopAsync(CancellationToken.None);
        }
    }
}
