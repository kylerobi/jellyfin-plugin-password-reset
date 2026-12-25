using Jellyfin.Plugin.PasswordReset.Configuration;
using Jellyfin.Plugin.PasswordReset.Data;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.PasswordReset;

/// <summary>
/// Replaces Jellyfin's "Forgot password" screen: people get a single-use reset link by email, which opens a page where they
/// choose a new password that meets the administrator's rules.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public const string PluginGuid = "74fd02ad-e01a-4833-b88b-d85d8cf59157";

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        PrivateFile.Restrict(ConfigurationFilePath);
        MigrateEmailTemplate();
        MigrateAdminResetLog();
    }

    /// <summary>Earlier versions wrote administrators' reset links to the server log by default. Turn that off once; it can be turned back on.</summary>
    private void MigrateAdminResetLog()
    {
        var c = Configuration;
        if (c.AdminResetLogMigrated)
        {
            return;
        }

        c.AdminResetToLog = false;
        c.AdminResetLogMigrated = true;
        SaveConfiguration();
    }

    public static Plugin? Instance { get; private set; }

    /// <summary>Version 0.1.0.x emailed a temporary password. Its email template has no reset link, so swap in the new default.</summary>
    private void MigrateEmailTemplate()
    {
        var c = Configuration;
        if ((c.ResetBody ?? string.Empty).Contains("{resetUrl}", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        c.ResetBody = PluginConfiguration.DefaultBody;
        if (string.IsNullOrWhiteSpace(c.ResetSubject) || c.ResetSubject.Contains("temporary", StringComparison.OrdinalIgnoreCase))
        {
            c.ResetSubject = PluginConfiguration.DefaultSubject;
        }

        SaveConfiguration();
    }

    /// <summary>The settings hold the mail password and Seerr key, so keep the file private however it was created.</summary>
    public override void SaveConfiguration(PluginConfiguration config)
    {
        base.SaveConfiguration(config);
        PrivateFile.Restrict(ConfigurationFilePath);
    }

    public override string Name => "Password Reset";

    public override string Description => "Emails people a reset link when they forget their password. The link opens a page where they choose a new one that meets your rules.";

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
