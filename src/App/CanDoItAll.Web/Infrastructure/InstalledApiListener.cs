using System.Globalization;
using System.Net;
using CanDoItAll.Installer.Contracts;
using CanDoItAll.Web.Api;

namespace CanDoItAll.Web.Infrastructure;

internal static class InstalledApiListener {
    private static readonly object DedicatedListener = new();

    public static bool IsOperatorRequest(HttpContext context) =>
        !context.Items.ContainsKey(DedicatedListener) && !ApiTransportMiddleware.IsApiRequest(context);

    public static Task ServeMappedEndpoint(HttpContext context, RequestDelegate next) {
        if (context.Items.ContainsKey(DedicatedListener) &&
                context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Components.Endpoints.ComponentTypeMetadata>() is not null) {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }
        return next(context);
    }

    public static void Attach(WebApplication app, IConfiguration configuration) {
        var name = configuration[ProductApiListener.AddressSetting];
        var portText = configuration[ProductApiListener.PortSetting];
        if (name is null && portText is null) {
            return;
        }
        if (!Enum.TryParse<ProductApiAddress>(name, out var address) || name != address.ToString() ||
                !int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
                !Uri.TryCreate(configuration["urls"], UriKind.Absolute, out var web) || !web.IsLoopback || web.Scheme != Uri.UriSchemeHttp) {
            throw new InvalidOperationException("The installed API and local application listener settings are invalid.");
        }
        new ProductApiListener(address, port).Validate(web.Port);
        app.Urls.Add(web.GetLeftPart(UriPartial.Authority));
        var ip = address == ProductApiAddress.Loopback ? IPAddress.Loopback : IPAddress.Any;
        app.Urls.Add(new UriBuilder(Uri.UriSchemeHttp, ip.ToString(), port).Uri.GetLeftPart(UriPartial.Authority));

        app.Use(async (context, next) => {
            if (context.Connection.LocalPort == port) {
                context.Items[DedicatedListener] = true;
                if (!IsPublishedRoute(context)) {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
            }
            await next(context);
        });
    }

    private static bool IsPublishedRoute(HttpContext context) =>
        ApiTransportMiddleware.IsApiRequest(context) || context.Request.Path.StartsWithSegments("/openapi") ||
        context.Request.Path.StartsWithSegments("/swagger");
}
