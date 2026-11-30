using System.Reflection;

namespace ParentalControl.Server.Hosting;

/// <summary>The version of the server image. The image workflow sets it from the tag <c>server-v*</c> (<c>-p:Version=</c>).</summary>
public static class ServerVersion
{
    public static string Current { get; } =
        typeof(ServerVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    public static string DisplayName => $"Server v{Current}";
}
