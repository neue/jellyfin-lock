using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.AutoLock;

/// <summary>
/// Registers the filter that watches the Identify and image endpoints.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        // A global action filter runs after authorization, so it only ever sees requests the
        // server has already accepted as coming from an administrator.
        serviceCollection.PostConfigure<MvcOptions>(options => options.Filters.Add<AutoLockFilter>());
    }
}
