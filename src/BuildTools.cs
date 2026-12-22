using System.ComponentModel;
using System.Diagnostics;

namespace TownPortal;

// Microsoft's free C++ build tools, which the game server is compiled with.
// TownPortal finds them, or starts Microsoft's own installer for them.
public static class BuildTools
{
    public const string License = "https://visualstudio.microsoft.com/license-terms/";
    const string Bootstrapper = "https://aka.ms/vs/17/release/vs_BuildTools.exe";
    const string Msvc = "Microsoft.VisualStudio.Component.VC.Tools.x86.x64";

    // Studio is an installation with the C++ compiler. An empty value is missing.
    public sealed record Found(string Studio, string Clang, string Cmake)
    {
        public bool Ready => Studio != "" && Clang != "" && Cmake != "";
    }

    static string Installer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        "Microsoft Visual Studio", "Installer");

    static async Task<string[]> Where(string products, CancellationToken token, params string[] args)
    {
        var exe = Path.Combine(Installer, "vswhere.exe");
        if (!File.Exists(exe)) return [];
        var start = new ProcessStartInfo(exe) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
        foreach (var arg in new[] { "-products", products, "-sort", "-utf8" }.Concat(args)) start.ArgumentList.Add(arg);
        start.StandardOutputEncoding = System.Text.Encoding.UTF8;
        using var child = Process.Start(start) ?? throw new IOException("Could not look for the build tools.");
        var output = await child.StandardOutput.ReadToEndAsync(token);
        await child.WaitForExitAsync(token);
        return output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    public static async Task<Found> Find(CancellationToken token)
    {
        var studio = await Where("*", token, "-requires", Msvc, "-property", "installationPath");
        var clang = await Where("*", token, "-find", @"VC\Tools\Llvm\x64\bin\clang-cl.exe");
        var onPath = (Environment.GetEnvironmentVariable("PATH") ?? "").Replace("\"", "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return new(studio.FirstOrDefault() ?? "",
            clang.Append(Path.Combine(programs, "LLVM", "bin", "clang-cl.exe"))
                .Concat(onPath.Select(p => Path.Combine(p, "clang-cl.exe"))).FirstOrDefault(File.Exists) ?? "",
            Setup.Cmake() ?? "");
    }

    // Adds what is missing to an installed Visual Studio with C++, or installs the
    // Build Tools. Windows asks the player for permission; nothing runs without it.
    public static async Task Install(string folder, IProgress<string> progress, CancellationToken token)
    {
        string[] parts = ["--add", "Microsoft.VisualStudio.Workload.VCTools", "--includeRecommended"];
        string[] clang = ["--add", "Microsoft.VisualStudio.Component.VC.Llvm.Clang"];
        string[] quiet = ["--passive", "--norestart"];
        var setup = Path.Combine(Installer, "setup.exe");
        var studio = File.Exists(setup) ? (await Where("*", token, "-requires", Msvc, "-property", "installationPath")).FirstOrDefault() : null;
        var tools = File.Exists(setup) ? (await Where("Microsoft.VisualStudio.Product.BuildTools", token,
            "-property", "installationPath")).FirstOrDefault() : null;
        string exe;
        string[] args;
        if (studio != null)
            (exe, args) = (setup, ["modify", "--installPath", studio, .. clang, "--add", "Microsoft.VisualStudio.Component.VC.CMake.Project", .. quiet]);
        else if (tools != null)
            (exe, args) = (setup, ["modify", "--installPath", tools, .. parts, .. clang, .. quiet]);
        else
        {
            progress.Report("Getting Microsoft's installer…");
            exe = await FetchInstaller(folder, token);
            args = [.. parts, .. clang, .. quiet, "--wait"];
        }
        progress.Report("Microsoft's installer is running. Windows asks for your permission first. This can take a while.");
        var start = new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        int code;
        try
        {
            using var child = Process.Start(start) ?? throw new IOException("Microsoft's installer did not start.");
            await child.WaitForExitAsync(token);
            code = child.ExitCode;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            throw new InvalidDataException("The build tools were not installed, because Windows did not get your permission.");
        }
        if ((await Find(token)).Ready) return;
        throw new InvalidDataException(code is 3010 or 1641
            ? "Restart Windows to finish installing the build tools, then open Play again."
            : "The build tools are not complete yet. Finish or retry Microsoft's installer, then open Play again.");
    }

    internal static async Task<string> FetchInstaller(string folder, CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        var exe = Path.Combine(folder, "vs_BuildTools.exe");
        await GameServer.Fetch(Bootstrapper, exe, token);
        await CheckSignature(exe, token);
        return exe;
    }

    // The installer has no fixed hash. Run it only with Microsoft's valid signature.
    static async Task CheckSignature(string file, CancellationToken token)
    {
        var start = new ProcessStartInfo("powershell.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command",
            "$s = Get-AuthenticodeSignature -LiteralPath $env:TOWNPORTAL_FILE; \"$($s.Status)|$($s.SignerCertificate.Subject)\"" })
            start.ArgumentList.Add(arg);
        start.Environment["TOWNPORTAL_FILE"] = file;
        start.Environment.Remove("PSModulePath");  // PowerShell 7's modules do not load in Windows PowerShell.
        using var child = Process.Start(start) ?? throw new IOException("Could not check Microsoft's installer.");
        var output = (await child.StandardOutput.ReadToEndAsync(token)).Trim();
        await child.WaitForExitAsync(token);
        if (!output.StartsWith("Valid|", StringComparison.Ordinal) || !output.Contains("O=Microsoft Corporation,", StringComparison.Ordinal))
        {
            File.Delete(file);
            throw new InvalidDataException("The downloaded installer is not signed by Microsoft, so it was not started.");
        }
    }
}
