namespace PolishApp.Api.Features.Claude;

/// <summary>Whether this server may run Claude.</summary>
public enum ClaudeMode
{
    /// <summary>A local run with the CLI: translations are judged at once, "Explain more" asks Claude.</summary>
    Live,

    /// <summary>
    /// The hosted site: Claude never runs. Only reviews already stored are shown; other answers wait in the queue
    /// for the local worker.
    /// </summary>
    Offline,
}

/// <summary>Settings from the <c>Claude</c> configuration section.</summary>
public sealed class ClaudeOptions
{
    public const string Section = "Claude";

    /// <summary>
    /// Path to the CLI. Default: <c>%USERPROFILE%\.local\bin\claude.exe</c> on Windows (not claude.cmd), <c>claude</c> elsewhere.
    /// </summary>
    public string? ExecutablePath { get; set; }

    public string Model { get; set; } = "haiku";

    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>How many CLI processes may run at once.</summary>
    public int MaxConcurrency { get; set; } = 2;

    /// <summary>Use canned answers instead of the CLI (tests, CI, machines without Claude). Only in <see cref="ClaudeMode.Live"/>.</summary>
    public bool UseFake { get; set; }

    public ClaudeMode Mode { get; set; } = ClaudeMode.Live;

    public string ResolveExecutable()
    {
        if (!string.IsNullOrWhiteSpace(ExecutablePath))
        {
            return ExecutablePath;
        }

        return OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe")
            : "claude";
    }
}
