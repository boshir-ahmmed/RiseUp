using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

namespace RiseUp.Web.UI.Infrastructure;

public static class DeploymentSecurity
{
    public static void Configure(WebApplicationBuilder builder)
    {
        builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
        var proxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
        var addresses = proxies.Select(value => IPAddress.TryParse(value, out var ip) ? ip
            : throw new InvalidOperationException("ForwardedHeaders:KnownProxies must contain explicit proxy IP addresses.")).ToArray();
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            // Never trust an arbitrary client's X-Forwarded-* headers. Empty configuration
            // disables forwarding; deployments must name the immediate trusted proxy.
            options.ForwardedHeaders = addresses.Length == 0 ? ForwardedHeaders.None
                : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (var address in addresses) options.KnownProxies.Add(address);
        });

        var keyPath = builder.Configuration["DataProtection:KeyPath"];
        if (!builder.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(keyPath))
            throw new InvalidOperationException("Set DataProtection:KeyPath to a persistent private key directory outside Development.");
        if (!string.IsNullOrWhiteSpace(keyPath))
            builder.Services.AddDataProtection().SetApplicationName("RiseUp")
                .PersistKeysToFileSystem(new DirectoryInfo(Path.GetFullPath(keyPath, builder.Environment.ContentRootPath)));
    }
}
