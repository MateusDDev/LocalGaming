namespace LocalGaming.Server.Input.Viiper;

public sealed class ViiperOptions
{
    public const string SectionName = "Input:Viiper";

    /// <summary>viiper.exe. Empty: %LOCALAPPDATA%\VIIPER\viiper.exe, where its installer puts it.</summary>
    public string? ExecutablePath { get; set; }

    /// <summary>VIIPER's control API. Bound to 127.0.0.1 only: nothing on the LAN talks to it directly.</summary>
    public int ApiPort { get; set; } = 3242;

    /// <summary>VIIPER's USB/IP server, used by the Windows driver on this same machine.</summary>
    public int UsbPort { get; set; } = 3241;

    public string ResolveExecutablePath() => string.IsNullOrWhiteSpace(ExecutablePath)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VIIPER", "viiper.exe")
        : ExecutablePath;
}
