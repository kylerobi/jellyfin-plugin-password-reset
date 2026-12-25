using System.Reflection;

namespace Jellyfin.Plugin.PasswordReset.Services;

/// <summary>
/// Hands messages to the Email Hub plugin when it's installed, so its mail server and look are used. Plugins can't
/// reference each other's DLLs, so its HubApi class is found by name; the names and signatures match that class.
/// </summary>
public static class EmailHubBridge
{
    private static Type? Api => AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => a.GetName().Name == "Jellyfin.Plugin.EmailHub")
        .Select(a => a.GetType("Jellyfin.Plugin.EmailHub.HubApi"))
        .FirstOrDefault(t => t is not null);

    /// <summary>Whether a version of Email Hub that takes messages from other plugins is installed.</summary>
    public static bool IsInstalled => Api is not null;

    /// <summary>Whether it's running and its mail server is filled in.</summary>
    public static bool IsReady => Api?.GetProperty("IsReady")?.GetValue(null) is true;

    public static string? AccentColor => IsReady ? Api!.GetProperty("AccentColor")?.GetValue(null) as string : null;

    public static Task SendAsync(string to, string subject, string html, string serverName, CancellationToken ct) =>
        (Task)Call("SendAsync", to, subject, html, serverName, ct);

    public static Task<string> PreviewAsync(string html, string serverName, CancellationToken ct) =>
        (Task<string>)Call("PreviewAsync", html, serverName, ct);

    private static object Call(string name, params object[] args)
    {
        var method = Api?.GetMethod(name, args.Select(a => a.GetType()).ToArray())
            ?? throw new InvalidOperationException("Email Hub isn't running.");
        try
        {
            return method.Invoke(null, args)!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            // The plain message, not the reflection wrapper.
            throw ex.InnerException;
        }
    }
}
