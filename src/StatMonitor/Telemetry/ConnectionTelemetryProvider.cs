using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using StatMonitor.Models;

namespace StatMonitor.Telemetry;

public sealed class ConnectionTelemetryProvider : ITelemetryProvider<IReadOnlyList<NetworkConnectionSnapshot>>
{
    private static readonly Regex NetstatLineRegex = new(
        @"^\s*(?<protocol>TCP|UDP)\s+(?<local>\S+)\s+(?<remote>\S+)(?:\s+(?<state>\S+))?\s+(?<pid>\d+)\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private readonly IReadOnlyList<ProcessSnapshot> _processes;

    public ConnectionTelemetryProvider(IReadOnlyList<ProcessSnapshot> processes)
    {
        _processes = processes ?? Array.Empty<ProcessSnapshot>();
    }

    public string Name => "Connections";

    public IReadOnlyList<NetworkConnectionSnapshot> CreateFallback()
    {
        return Array.Empty<NetworkConnectionSnapshot>();
    }

    public IReadOnlyList<NetworkConnectionSnapshot> Read(CancellationToken cancellationToken, ICollection<string> warnings)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var startInfo = new ProcessStartInfo
        {
            FileName = "netstat.exe",
            Arguments = "-a -n -o",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("netstat could not be started.");
        }

        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(5000))
        {
            try
            {
                process.Kill(true);
            }
            catch
            {
                // The process may have exited between the timeout and Kill.
            }

            throw new TimeoutException("netstat did not respond within five seconds.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var output = outputTask.GetAwaiter().GetResult();
        var error = errorTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"netstat failed: {error}");
        }

        return ParseNetstat(output, _processes);
    }

    public static IReadOnlyList<NetworkConnectionSnapshot> ParseNetstat(
        string output,
        IReadOnlyList<ProcessSnapshot> processes)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(processes);
        var processNames = processes
            .GroupBy(process => process.Id)
            .ToDictionary(group => group.Key, group => group.First().Name);
        var connections = new List<NetworkConnectionSnapshot>();

        foreach (var line in output.Split('\n'))
        {
            var match = NetstatLineRegex.Match(line);
            if (!match.Success)
            {
                continue;
            }

            var protocol = match.Groups["protocol"].Value.ToUpperInvariant();
            var local = ParseEndpoint(match.Groups["local"].Value);
            var remote = ParseEndpoint(match.Groups["remote"].Value);
            var hasState = match.Groups["state"].Success;
            var isWildcardRemote = remote.Address == "*"
                || (remote.Port == 0 && (remote.Address == "0.0.0.0" || remote.Address == "::"));
            var state = hasState
                ? match.Groups["state"].Value.ToUpperInvariant()
                : protocol == "UDP"
                    ? isWildcardRemote ? "LISTENING" : "CONNECTED"
                    : "UNKNOWN";
            if (!int.TryParse(match.Groups["pid"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var processId))
            {
                continue;
            }

            var isListener = state.Equals("LISTENING", StringComparison.OrdinalIgnoreCase)
                || isWildcardRemote;
            var processName = processNames.TryGetValue(processId, out var name)
                ? name
                : "Bilinmeyen süreç";

            connections.Add(new NetworkConnectionSnapshot(
                protocol,
                local.Address,
                local.Port,
                remote.Address,
                remote.Port,
                state,
                processId,
                processName,
                isListener ? "Listener" : "Connection"));
        }

        return connections
            .OrderBy(connection => connection.Protocol)
            .ThenBy(connection => connection.LocalPort)
            .ThenBy(connection => connection.ProcessId)
            .ToList();
    }

    private static Endpoint ParseEndpoint(string value)
    {
        var separator = value.LastIndexOf(':');
        if (separator < 0)
        {
            return new Endpoint(value, 0);
        }

        var address = value[..separator].Trim('[', ']');
        var port = int.TryParse(
                       value[(separator + 1)..],
                       NumberStyles.Integer,
                       CultureInfo.InvariantCulture,
                       out var parsed)
                   ? parsed
                   : 0;
        return new Endpoint(address, port);
    }

    private readonly record struct Endpoint(string Address, int Port);
}
