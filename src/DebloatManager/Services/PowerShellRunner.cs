using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DebloatManager.Services;

public sealed record PowerShellResult(bool Success, string Output, string Error)
{
    public string FailureText(string fallback)
    {
        var text = string.IsNullOrWhiteSpace(Error) ? Output : Error;
        return string.IsNullOrWhiteSpace(text) ? fallback : text;
    }
}

public static partial class PowerShellRunner
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(10);

    private const string Preamble =
        "$ProgressPreference='SilentlyContinue';$WarningPreference='SilentlyContinue';" +
        "[Console]::OutputEncoding=New-Object System.Text.UTF8Encoding($false);";

    private static readonly string PowerShellPath =
        Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    // PowerShell also treats typographic single quotes as string delimiters.
    public static string Quote(string value) => $"'{SingleQuotePattern().Replace(value, "$0$0")}'";

    public static async Task<PowerShellResult> RunAsync(string script, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(Preamble + script));
        var startInfo = new ProcessStartInfo
        {
            FileName = PowerShellPath,
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -OutputFormat Text -EncodedCommand {encoded}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        // An inherited PowerShell 7 module path breaks the Appx and DISM modules in Windows PowerShell.
        startInfo.Environment.Remove("PSModulePath");

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();

        var limit = timeout ?? DefaultTimeout;
        using var timeoutSource = new CancellationTokenSource(limit);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

        try
        {
            await process.WaitForExitAsync(linkedSource.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Stop(process);
            await process.WaitForExitAsync();
            return new PowerShellResult(false, (await outputTask).Trim(), $"The operation did not finish within {DescribeDuration(limit)} and was stopped.");
        }
        catch (OperationCanceledException)
        {
            Stop(process);
            throw;
        }

        return new PowerShellResult(process.ExitCode == 0, (await outputTask).Trim(), (await errorTask).Trim());
    }

    public static T? ParseJson<T>(string output) where T : class
    {
        var lastLine = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        return string.IsNullOrWhiteSpace(lastLine) ? null : JsonSerializer.Deserialize<T>(lastLine, JsonOptions);
    }

    private static void Stop(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // The process already exited or cannot be controlled.
        }
    }

    private static string DescribeDuration(TimeSpan span)
        => span.TotalMinutes >= 1 ? $"{span.TotalMinutes:0.#} minutes" : $"{span.TotalSeconds:0.#} seconds";

    [GeneratedRegex("['‘’‚‛]")]
    private static partial Regex SingleQuotePattern();
}
