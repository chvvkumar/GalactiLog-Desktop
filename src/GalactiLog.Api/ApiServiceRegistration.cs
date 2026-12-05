using GalactiLog.Api.Mcp;
using GalactiLog.Api.Pipeline;
using GalactiLog.Api.Services;
using GalactiLog.Data.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace GalactiLog.Api;

// The server's own container: what a service, a route or a tool may take as a parameter. It is
// rebuilt on every start, so nothing in it outlives a restart except what ApiServer hands in.
//
// Everything is a singleton. The services open a short-lived database context per call, as the
// repositories do, so there is no per-request state to scope.
internal static class ApiServiceRegistration
{
    public static void AddApiServices(
        this IServiceCollection services,
        ApiHostServices host,
        ApiServerOptions options,
        HostRules hostRules,
        WindowCounters counters,
        ILoggerFactory loggerFactory,
        TimeProvider timeProvider)
    {
        // Logging goes to the host's factory and nowhere else: no console, no debug output.
        services.RemoveAll<ILoggerFactory>();
        services.AddSingleton<ILoggerFactory>(new FrameworkQuietingLoggerFactory(loggerFactory));
        services.TryAdd(ServiceDescriptor.Singleton(typeof(ILogger<>), typeof(Logger<>)));

        // From the host.
        services.AddSingleton(host);
        services.AddSingleton(host.Database);
        services.AddSingleton(host.Settings);
        services.AddSingleton(host.Scan);
        services.AddSingleton(host.Thumbnails);
        services.AddSingleton(host.Changes);

        // The server's own.
        services.AddSingleton(options);
        services.AddSingleton(timeProvider);
        services.AddSingleton(hostRules);
        services.AddSingleton(counters);
        services.AddSingleton(provider => new ApiKeyRepository(
            provider.GetRequiredService<GalactiLog.Data.DatabaseConnectionString>().Value,
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IApiKeyVerifier, RepositoryApiKeyVerifier>();
        services.AddHttpContextAccessor();
        services.AddSingleton<ApiCallerAccessor>();

        // The four areas. One line each, and none of them ever needs to change: an
        // implementation's constructor takes whatever is registered above.
        services.AddSingleton<ITargetsApi, TargetsApi>();
        services.AddSingleton<ILibraryApi, LibraryApi>();
        services.AddSingleton<IScanApi, ScanApi>();
        services.AddSingleton<INotesApi, NotesApi>();

        services.AddRoutingCore();
        if (options.McpEnabled)
        {
            services.AddApiMcp(options);
        }
    }
}
