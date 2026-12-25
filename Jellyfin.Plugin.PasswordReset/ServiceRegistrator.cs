using Jellyfin.Plugin.PasswordReset.Data;
using Jellyfin.Plugin.PasswordReset.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.PasswordReset;

public class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<UserStore>();
        serviceCollection.AddSingleton<SeerrClient>();
        serviceCollection.AddSingleton<Mailer>();
        serviceCollection.AddSingleton<Throttle>();
        serviceCollection.AddSingleton<EmailLookup>();
        serviceCollection.AddSingleton<ResetService>();
        serviceCollection.AddSingleton<WebHooks>();
        serviceCollection.AddSingleton<SeerrSync>();
        serviceCollection.AddHostedService(p => p.GetRequiredService<SeerrSync>());

        // Adds the sign-in and web client hooks in front of Jellyfin's own request pipeline.
        serviceCollection.AddTransient<IStartupFilter, WebHooksStartupFilter>();
    }
}
