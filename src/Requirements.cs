namespace TownPortal;

public enum RequirementState { Ready, Missing, Skipped, Blocked, Unconfigured }

public record Requirement(string Name, RequirementState State, string Detail)
{
    public bool Passed => State == RequirementState.Ready;

    public static Requirement Inspect(string name, Func<string> check, bool selected = true)
    {
        if (!selected) return new(name, RequirementState.Skipped, "Not selected");
        try { return new(name, RequirementState.Ready, check()); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new(name, RequirementState.Missing, e.Message);
        }
    }
}

public record Requirements(Requirement Server, Requirement Instance, Requirement Client,
    Requirement ConsoleData, Requirement Packs, bool Running)
{
    public bool NeedsPreparation { get; init; }
    public int ReadyCount => (Server.Passed ? 1 : 0) + (Instance.Passed ? 1 : 0);
    public int SourceErrors => new[] { Client, ConsoleData, Packs }.Count(r => r.State == RequirementState.Missing);

    public static async Task<Requirements> Check(Setup setup, Plan plan, CancellationToken token)
    {
        var server = Requirement.Inspect("D3Sanctuary", () =>
        {
            setup.CheckExecutable(plan);
            return $"Version {plan.Version}  ·  File verified";
        });
        const string local = "Local instance";
        var instance = new Requirement(local, RequirementState.Blocked, "Check the server installation first.");
        bool running = false;
        if (server.Passed)
        {
            try
            {
                var reply = await Processes.Cli(plan.Installed, setup.Instance, "doctor", token);
                running = reply.Code == "running";
                instance = reply.Code == "setup_required"
                    ? new(local, RequirementState.Unconfigured, "The private instance needs setup.")
                    : new(local, RequirementState.Ready, running ? "Running locally" : "Configured and stopped");
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                instance = new(local, RequirementState.Missing, e.Message);
            }
        }
        token.ThrowIfCancellationRequested();
        var client = Requirement.Inspect("PC client", () => Sources.CheckPc(plan.Pc), plan.Pc != "");
        var preparation = new Preparation(setup.Home);
        bool stale = false;
        string Status(string name, byte[] bytes, string detail, bool mapped)
        {
            if (mapped && preparation.Current(name, bytes)) return detail + "  ·  Prepared";
            stale = true;
            return detail + "  ·  Needs preparation";
        }
        var console = Requirement.Inspect("Console data", () =>
        {
            bool mapped = false;
            var bytes = Preparation.ConsoleData(plan, out var detail, token,
                map => mapped = preparation.Current(Preparation.ConsoleMap, map));
            return Status(Preparation.ConsoleFile, bytes, detail, mapped);
        },
            plan.Platform != "None" || plan.ConsoleIndex != "");
        token.ThrowIfCancellationRequested();
        var packs = Requirement.Inspect("Custom packs", () =>
        {
            bool mapped = false;
            var bytes = Preparation.Packs(plan, out var detail,
                map => mapped = preparation.Current(Preparation.PackMap, map));
            return Status(Preparation.PackFile, bytes, detail, mapped);
        }, plan.Packs != "");
        return new(server, instance, client, console, packs, running) { NeedsPreparation = stale };
    }
}
