using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RiseUp.AI.Sandbox;
using RiseUp.Entities.Abstractions;

namespace RiseUp.AI;

public static class DependencyInjection
{
    public static IServiceCollection AddAi(this IServiceCollection services, IConfiguration configuration, bool isProduction = false)
    {
        services.Configure<AiOptions>(configuration.GetSection("Ai"));
        var local = configuration.GetValue<bool>("Ai:LocalModels");
        var provider = configuration["Ai:ContentSafetyProvider"] ?? (local ? "Qwen3Guard" : isProduction ? "Disabled" : "Sandbox");
        string? cache = null;
        if (local || provider == "Qwen3Guard")
        {
            var token = configuration["Ai:LocalToken"];
            // The launcher writes a new key for every run. A file path keeps it out of process settings and saved profiles.
            // The file wins, because a token saved earlier in user secrets or the environment belongs to an old run.
            if (configuration["Ai:LocalTokenFile"] is { Length: > 0 } file)
            {
                // Same default folder as tools/ai/run.py when RISEUP_AI_HOME is not set.
                file = Environment.ExpandEnvironmentVariables(file).Replace("%RISEUP_AI_HOME%",
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".riseup-ai"));
                if (!File.Exists(file))
                    throw new InvalidOperationException("The local AI models are not running. Start them with Start-RiseUp-AI.cmd --models-only, then start RiseUp again.");
                token = File.ReadAllText(file).Trim();
                cache = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, "embeddings.bin");
            }
            if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Missing Ai:LocalToken.");
            services.AddSingleton(_ => new LocalInference(token));
        }
        if (local)
        {
            services.AddSingleton(p => new BgeEmbeddings(p.GetRequiredService<LocalInference>(), cache));
            services.AddSingleton<IGuideModel, QwenGuide>();
        }
        var cloud = configuration.GetSection("Ai:Cloud").Get<CloudGuideOptions>() ?? new();
        if (cloud.Enabled)
            services.AddSingleton<IGuideWriter>(p => new ClaudeGuide(cloud, p.GetRequiredService<ILogger<ClaudeGuide>>()));
        if (provider == "Sandbox" && !isProduction)
            services.AddSingleton<IContentSafetyModel, SandboxContentSafetyModel>();
        else if (provider == "Qwen3Guard")
            services.AddSingleton<IContentSafetyModel, QwenGuard>();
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
