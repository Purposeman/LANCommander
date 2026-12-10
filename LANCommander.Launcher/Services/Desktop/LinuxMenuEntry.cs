using System;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Platform;
using LANCommander.Launcher.Services.Protocol;
using LANCommander.SDK;
using Microsoft.Extensions.Logging;

namespace LANCommander.Launcher.Services.Desktop;

/// <summary>
/// Puts the launcher in the Linux desktop's application menu, with its icon, so it installs itself: an
/// AppImage or a folder copied anywhere shows up the first time it's started. Runs at every start, so the
/// entry follows the launcher when it moves or updates, and keeps the data folder it was started with.
/// </summary>
public static class LinuxMenuEntry
{
    public const string DesktopFileName = "lancommander.desktop";
    public const string IconName = "lancommander";

    public static void Register(ILogger logger)
    {
        if (!OperatingSystem.IsLinux())
            return;

        try
        {
            var command = ProtocolHandlerRegistration.GetLaunchCommand();

            if (command == null)
            {
                logger.LogWarning("Could not determine the launcher's path; it won't be put in the application menu");
                return;
            }

            var dataHome = ProtocolHandlerRegistration.GetLinuxDataHome();

            WriteIcon(Path.Combine(dataHome, "icons", "hicolor", "256x256", "apps", $"{IconName}.png"));

            // The data folder depends on where the launcher is started from, which a menu doesn't keep
            var arguments = new[]
            {
                "env",
                $"{AppPaths.DataDirectoryEnvironmentVariable}={AppPaths.GetConfigDirectory()}",
                command.Value.Executable,
                command.Value.Assembly,
            };

            var exec = string.Join(' ', arguments
                .Where(a => a != null)
                .Select(a => ProtocolHandlerRegistration.QuoteDesktopExecArgument(a!)));

            var applications = Path.Combine(dataHome, "applications");
            var path = Path.Combine(applications, DesktopFileName);
            var entry = BuildDesktopEntry(exec);

            // Rewriting an unchanged entry would only make the desktop rescan its applications
            if (File.Exists(path) && File.ReadAllText(path) == entry)
                return;

            Directory.CreateDirectory(applications);
            File.WriteAllText(path, entry, new UTF8Encoding(false));

            ProtocolHandlerRegistration.RunBestEffort("update-desktop-database", logger, applications);

            logger.LogInformation("Put the launcher in the application menu, starting {Executable}", command.Value.Executable);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to put the launcher in the application menu");
        }
    }

    internal static string BuildDesktopEntry(string exec) =>
        "[Desktop Entry]\n" +
        "Type=Application\n" +
        "Name=LANCommander\n" +
        "Comment=Play the games on your LANCommander server\n" +
        $"Exec={exec}\n" +
        $"Icon={IconName}\n" +
        "Terminal=false\n" +
        "Categories=Game;\n";

    private static void WriteIcon(string path)
    {
        using var source = AssetLoader.Open(new Uri("avares://LANCommander.Launcher/Assets/icon.png"));
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);

        var icon = buffer.ToArray();

        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(icon))
            return;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, icon);
    }
}
