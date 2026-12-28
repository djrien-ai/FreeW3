using Microsoft.Win32;

namespace TransparentBrowser;

/// <summary>Wat er in het installatieprogramma gekozen is. Telt alleen voor wie FreeW3 voor het eerst opent.</summary>
public sealed record SetupChoice(bool Relaxed, bool Check)
{
    public static SetupChoice Read()
    {
        if (!OperatingSystem.IsWindows()) return new(false, false);
        using var key = Registry.LocalMachine.OpenSubKey(@"Software\FreeW3\Setup");
        return Of(key?.GetValue("Mode") as string, key?.GetValue("Check") as string);
    }

    /// <summary>Iets onbekends is altijd de veilige stand.</summary>
    public static SetupChoice Of(string? mode, string? check) => new(mode == "relaxed", check == "yes1");

    /// <summary>Soepel: downloads gewoon op de pc, en Windows-apps mogen bestanden openen. De rest van de bescherming blijft.</summary>
    public void Apply(BrowserSettings settings)
    {
        if (Relaxed) (settings.Container, settings.WindowsApps) = (false, true);
    }
}
