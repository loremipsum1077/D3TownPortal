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
    public int ReadyCount => (Server.Passed ? 1 : 0) + (Instance.Passed ? 1 : 0);
    public int SourceErrors => new[] { Client, ConsoleData, Packs }.Count(r => r.State == RequirementState.Missing);

    public static async Task<Requirements> Check(Setup setup, Plan plan, CancellationToken token)
    {
        var server = Requirement.Inspect("D3Sanctuary", () =>
        {
            setup.CheckExecutable(plan);
            var revision = plan.BundleRevision > 0 && plan.BundleRevision <= DateTime.MaxValue.Ticks
                ? $"  ·  {new DateTime(plan.BundleRevision, DateTimeKind.Utc):yyyy-MM-dd HH:mm} UTC" : "";
            return $"Version {plan.Version}{revision}  ·  Files verified";
        });
        const string local = "Local instance";
        var instance = new Requirement(local, RequirementState.Blocked, "Check the server installation first.");
        bool running = false;
        if (server.Passed)
        {
            try
            {
                var reply = await setup.Command(plan.Installed, "doctor", token);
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
        var client = Requirement.Inspect("PC game", () => Sources.CheckPc(plan.Pc), plan.Pc != "");
        var console = Requirement.Inspect(plan.Platform == "PS4" ? "PS4 game data" : plan.Platform == "Loose" ? "Loose game data" : "Switch game", () => plan.ConsoleSummary(token),
            plan.Platform != "None" || plan.ConsoleIndex != "");
        token.ThrowIfCancellationRequested();
        var packs = Requirement.Inspect("Custom packs (optional)", () => { PackVersion.Check(plan); return plan.PackSummary(); }, plan.Packs != "");
        return new(server, instance, client, console, packs, running);
    }
}
