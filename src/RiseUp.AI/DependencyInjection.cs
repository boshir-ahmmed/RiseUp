using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RiseUp.AI.Sandbox;
using RiseUp.Entities.Abstractions;

namespace RiseUp.AI;

public static class DependencyInjection
{
    public static IServiceCollection AddAi(this IServiceCollection services, IConfiguration configuration, bool isProduction = false)
    {
        services.Configure<AiOptions>(configuration.GetSection("Ai"));
        var provider = configuration["Ai:ContentSafetyProvider"] ?? (isProduction ? "Disabled" : "Sandbox");
        if (provider == "Sandbox" && !isProduction)
            services.AddSingleton<IContentSafetyModel, SandboxContentSafetyModel>();
        else if (provider == "Http")
        {
            var endpoint = configuration["Ai:ModerationEndpoint"];
            var token = configuration["Ai:ModerationToken"];
            HttpContentSafetyModel.ValidateConfiguration(endpoint, token);
            services.AddSingleton<IContentSafetyModel>(_ => new HttpContentSafetyModel(endpoint, token));
        }
        else if (provider == "Disabled")
            services.AddSingleton<IContentSafetyModel, UnavailableContentSafetyModel>();
        else
            throw new InvalidOperationException("Configure a supported content safety provider. Sandbox moderation is not allowed in Production.");
        services.AddSingleton<IAiMatchingService, ProfileMatchingService>();
        return services;
    }
}
