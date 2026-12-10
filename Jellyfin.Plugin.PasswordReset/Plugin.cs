using Jellyfin.Plugin.PasswordReset.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.PasswordReset;

/// <summary>
/// Replaces Jellyfin's "Forgot password" screen: people get a single-use temporary password by email, then choose a new
/// password that meets the administrator's rules.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public const string PluginGuid = "74fd02ad-e01a-4833-b88b-d85d8cf59157";

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "Password Reset";

    public override string Description => "Emails people a temporary password when they forget theirs, then has them choose a new one that meets your rules.";

    public override Guid Id => Guid.Parse(PluginGuid);

    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = Name,
                DisplayName = "Password Reset",
                EmbeddedResourcePath = $"{GetType().Namespace}.Web.configPage.html",
                EnableInMainMenu = true,
                MenuIcon = "lock_reset"
            }
        };
    }
}
