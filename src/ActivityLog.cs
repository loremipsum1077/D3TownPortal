using System.Text.Json;
using System.Text.RegularExpressions;

namespace TownPortal;

// Persist only closed sets of codes. Neither command output nor exception text is a log field.
public enum Operation
{
    Launcher, Setup, ServerUpgrade, WorkspaceCheck, ServerFiles, LocalInstance, PcClient,
    ConsoleData, CustomPacks, DataSelection, DataCoverage, GameFiles, DataIndex, Definitions,
    SanctuaryDoctor, SanctuarySetup, SanctuarySimulation, SanctuaryStart, SanctuaryStop,
    SanctuaryData, WorkspaceCreation, WorkspaceSettings, Backup, Restore, SupportReport, PackImport, PackInstall, GameDiscovery, AppUpdate, PackCatalog, PackRemoval,
    ServerMove, ServerLocate, ServerRepair, ServerUninstall, Play, PlayStop, BugReport, Heroes, AccountChange, Settings, BuildTools
}
public enum Outcome { Started, Passed, Canceled, Failed, Missing, Blocked, Unconfigured, Skipped, Warning, Stopped }
public enum Cause { None, AccessDenied, TimedOut, MissingFile, InvalidData, Storage, Unsupported, UnexpectedExit,
    InvalidRecords, MissingDependencies, MissingRecords, Busy, SourceLoad }

public record LogEntry(DateTime Utc, Operation Task, Outcome Result, Cause Reason)
{
    public string Level => Result switch
    {
        Outcome.Failed or Outcome.Missing => "Error",
        Outcome.Warning or Outcome.Blocked or Outcome.Unconfigured or Outcome.Canceled => "Warning",
        _ => "Info"
    };
    public string Title => Regex.Replace(Task.ToString(), "(?<!^)[A-Z]", " $0").Replace("Pc Client", "PC Client");
    public string Summary => $"{Title} · {Result}" + (Reason == Cause.None ? "" : " · " +
        Regex.Replace(Reason.ToString(), "(?<!^)[A-Z]", " $0"));
    public string Advice => Level == "Info" ? "" : Result == Outcome.Canceled ? "Retry when ready." : Reason switch
    {
        Cause.AccessDenied => "Check that you can read the source and write to the destination.",
        Cause.TimedOut => "Wait for disk activity to finish and retry.",
        Cause.Storage => "Check free space and storage permissions.",
        Cause.Busy => "Stop the running instance or wait for the current operation to finish.",
        Cause.Unsupported => "Check for a compatible Sanctuary build in Setup.",
        Cause.UnexpectedExit => "Recheck the local instance on Home before restarting.",
        Cause.SourceLoad => "Check the game folders and enabled packs.",
        Cause.MissingDependencies or Cause.InvalidRecords => "Open Home and review game data issues.",
        Cause.MissingRecords => "Review missing IDs in Data Coverage.",
        _ => Task switch
        {
            Operation.WorkspaceCheck => "Open Home to see the failed checks and suggested fixes.",
            Operation.ServerUpgrade => "Check the previous build on Home and verify saved sources before retrying.",
            Operation.PcClient or Operation.ConsoleData or Operation.DataIndex or Operation.GameFiles =>
                "Check the selected folder and game version in Data Sources.",
            Operation.GameDiscovery => "Choose an accessible folder containing your PC or unpacked console installation.",
        Operation.PackImport => "Choose a valid JSON pack or a ZIP with all its resources.",
            Operation.PackInstall or Operation.CustomPacks => "Check the pack folder and enabled packs in Data Packs.",
            Operation.Definitions or Operation.SanctuaryData or Operation.DataSelection or Operation.DataCoverage =>
                "Review Data Sources and enabled packs. Run Check data in Diagnostics.",
            Operation.WorkspaceSettings or Operation.WorkspaceCreation or Operation.Backup or Operation.Restore or Operation.SupportReport =>
                "Check free space and folder permissions. Stop Sanctuary before changing settings.",
            _ => "Check the installation in Setup and run the workspace checks again."
        }
    };
}

public sealed class ActivityLog
{
    const int FileLimit = 128 * 1024;
    readonly string file;
    readonly Queue<LogEntry> entries = new();
    public bool StorageIssue { get; private set; }
    public event Action? Changed;

    public ActivityLog(string directory)
    {
        file = Path.Combine(directory, "activity.jsonl");
        foreach (var path in new[] { file + ".1", file })
        {
            try
            {
                if (!File.Exists(path)) continue;
                if (new FileInfo(path).Length > FileLimit + 1024) { StorageIssue = true; continue; }
                foreach (var line in File.ReadLines(path))
                {
                    try
                    {
                        var e = JsonSerializer.Deserialize<LogEntry>(line, Json);
                        if (e is { Utc.Kind: DateTimeKind.Utc } && Enum.IsDefined(e.Task) &&
                            Enum.IsDefined(e.Result) && Enum.IsDefined(e.Reason)) Remember(e);
                        else StorageIssue = true;
                    }
                    catch (JsonException) { StorageIssue = true; }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { StorageIssue = true; }
        }
    }

    void Remember(LogEntry entry)
    {
        entries.Enqueue(entry);
        if (entries.Count > 500) entries.Dequeue();
    }

    public LogEntry[] Recent() { lock (entries) return entries.Reverse().ToArray(); }

    public void Write(Operation task, Outcome result, Cause reason = Cause.None)
    {
        lock (entries)
        {
            var entry = new LogEntry(DateTime.UtcNow, task, result, reason);
            Remember(entry);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if (File.Exists(file) && new FileInfo(file).Length >= FileLimit) File.Move(file, file + ".1", true);
                File.AppendAllText(file, JsonSerializer.Serialize(entry, Json) + "\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { StorageIssue = true; }
        }
        Changed?.Invoke();
    }

    static readonly JsonSerializerOptions Json = new()
    {
        IgnoreReadOnlyProperties = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public void Fail(Operation task, Exception error) => Write(task, Outcome.Failed, error.GetBaseException() switch
    {
        UnauthorizedAccessException => Cause.AccessDenied,
        TimeoutException => Cause.TimedOut,
        FileNotFoundException or DirectoryNotFoundException => Cause.MissingFile,
        InvalidDataException or JsonException => Cause.InvalidData,
        NotSupportedException => Cause.Unsupported,
        ServerFailure failure => failure.Reason,
        IOException => Cause.None,
        _ => Cause.None
    });

    public void Checks(Requirements checks)
    {
        void Record(Operation task, Requirement check) => Write(task, check.State switch
        {
            RequirementState.Ready => Outcome.Passed, RequirementState.Skipped => Outcome.Skipped,
            RequirementState.Unconfigured => Outcome.Unconfigured, RequirementState.Blocked => Outcome.Blocked,
            _ => Outcome.Missing
        });
        Record(Operation.ServerFiles, checks.Server);
        Record(Operation.LocalInstance, checks.Instance);
        Record(Operation.PcClient, checks.Client);
        Record(Operation.ConsoleData, checks.ConsoleData);
        Record(Operation.CustomPacks, checks.Packs);
    }

    public string Report(Plan plan)
    {
        // Reconstruct the preview from typed fields even when log files have been edited.
        var version = Version.TryParse(plan.Version, out var parsed) && parsed.Revision < 0 ? parsed.ToString() : "unknown";
        var history = Recent();
        var lines = new List<string>
        {
            $"TownPortal {typeof(App).Assembly.GetName().Version} support report",
            $"Sanctuary {version} · {plan.Mode} installation",
            "Console source: " + (plan.Platform is "Switch" or "PS4" or "None" or "Loose" ? plan.Platform : "Other"),
            "Custom packs selected: " + (string.IsNullOrEmpty(plan.Packs) ? "No" : "Yes"),
            "", "Latest workspace checks"
        };
        var checks = history.Where(e => e.Task is Operation.ServerFiles or Operation.LocalInstance
            or Operation.PcClient or Operation.ConsoleData or Operation.CustomPacks)
            .DistinctBy(e => e.Task).ToArray();
        if (checks.Length == 0) lines.Add("No checks recorded.");
        lines.AddRange(checks.Select(e => e.Summary));
        lines.AddRange(["", "Recent activity (newest first)"]);
        lines.AddRange(history.Take(40).Select(e => $"{e.Level} · {e.Summary}"));
        return string.Join(Environment.NewLine, lines);
    }
}

public sealed partial class Setup
{
    ActivityLog? journal;
    string? loggedId;
    public ActivityLog Log
    {
        get
        {
            var id = Current.Id;
            if (journal == null || loggedId != id)
            {
                journal = new ActivityLog(Path.Combine(Home, "logs", id));
                loggedId = id;
            }
            return journal;
        }
    }

    public async Task<Processes.Reply> Command(string exe, string command, CancellationToken token, bool walk = false)
    {
        var task = command switch
        {
            "doctor" => Operation.SanctuaryDoctor, "simulate" => Operation.SanctuarySimulation,
            "setup" => Operation.SanctuarySetup, "stop" => Operation.SanctuaryStop,
            _ => throw new ArgumentException(nameof(command))
        };
        var log = Log;
        try
        {
            var reply = await Processes.Cli(exe, Instance, command, token, walk);
            log.Write(task, reply.Code == "setup_required" ? Outcome.Unconfigured : Outcome.Passed);
            return reply;
        }
        catch (OperationCanceledException) { log.Write(task, Outcome.Canceled); throw; }
        catch (Exception e) { log.Fail(task, e); throw; }
    }
}
