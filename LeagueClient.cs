using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BPMusic;

internal sealed class LeagueClient : IDisposable
{
    private sealed record Lockfile(int ProcessId, int Port, string Password)
    {
        public override string ToString() => $"League Client {ProcessId} / {Port}";
    }

    private static readonly Regex ClientPort = new(
        """(?:^|[\s"])--app-port="?(\d{1,5})(?=["\s]|$)""",
        RegexOptions.CultureInvariant);
    private static readonly Regex ClientToken = new(
        """(?:^|[\s"])--remoting-auth-token="?([^"\s]+)""",
        RegexOptions.CultureInvariant);

    private readonly X509Certificate2 _riotRoot;
    private readonly HttpClient _http;
    private Lockfile? _client;
    private GameStage _stage;
    private int _failureCount;

    public LeagueClient()
    {
        using var stream = typeof(LeagueClient).Assembly.GetManifestResourceStream("BPMusic.riotgames.pem")!;
        using var reader = new StreamReader(stream);
        _riotRoot = X509Certificate2.CreateFromPem(reader.ReadToEnd());
        _http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ServerCertificateCustomValidationCallback = ValidateCertificate
        })
        {
            Timeout = TimeSpan.FromSeconds(2)
        };
    }

    public async Task<(GameStage Stage, string Message)> PollAsync(CancellationToken cancellationToken)
    {
        if (_client is null)
        {
            _client = FindClient(out bool clientRunning);
            if (_client is null)
                return (_stage = GameStage.Disconnected, clientRunning
                    ? "已检测到客户端，正在等待本机接口"
                    : "等待英雄联盟客户端");
        }

        try
        {
            using var phase = await ReadAsync("/lol-gameflow/v1/gameflow-phase", cancellationToken);
            var stage = GameStages.FromPhase(phase?.RootElement.GetString());
            if (stage == GameStage.Pick)
            {
                using var session = await ReadAsync("/lol-champ-select/v1/session", cancellationToken);
                stage = session is null
                    ? (_stage == GameStage.Ban ? GameStage.Ban : GameStage.Pick)
                    : GameStages.FromChampionSelect(session.RootElement, _stage);
            }

            _failureCount = 0;
            _stage = stage;
            return (_stage, "英雄联盟已连接");
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            exception is HttpRequestException or IOException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            string connection = exception switch
            {
                HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }
                    => "客户端会话已变更，正在重连",
                HttpRequestException => "正在重连客户端",
                _ => "等待客户端响应"
            };
            if (++_failureCount < 2 && _stage != GameStage.Disconnected)
                return (_stage, connection);

            _client = null;
            _failureCount = 0;
            return (_stage = GameStage.Disconnected, connection);
        }
    }

    private async Task<JsonDocument?> ReadAsync(string route, CancellationToken cancellationToken)
    {
        var client = _client!;
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://127.0.0.1:{client.Port}{route}");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"riot:{client.Password}")));
        using var response = await _http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
    }

    private bool ValidateCertificate(HttpRequestMessage request, X509Certificate2? certificate,
        X509Chain? serverChain, SslPolicyErrors errors)
    {
        if (request.RequestUri?.Host != "127.0.0.1" || certificate is null)
            return false;
        if (errors == SslPolicyErrors.None)
            return true;

        // The LCU certificate can use a name other than 127.0.0.1.
        // Trust the Riot chain only for this fixed loopback endpoint.
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(_riotRoot);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        if (serverChain is not null)
        {
            foreach (var element in serverChain.ChainElements)
                chain.ChainPolicy.ExtraStore.Add(element.Certificate);
        }
        return chain.Build(certificate);
    }

    internal static bool TryReadLockfile(string text, HashSet<int> processIds, out int processId,
        out int port, out string password)
    {
        var fields = text.Trim().Split(':');
        processId = 0;
        port = 0;
        password = "";
        if (fields.Length != 5 || !int.TryParse(fields[1], out processId)
            || !processIds.Contains(processId) || !int.TryParse(fields[2], out port)
            || port is < 1 or > 65535 || string.IsNullOrWhiteSpace(fields[3])
            || !string.Equals(fields[4], "https", StringComparison.OrdinalIgnoreCase))
            return false;

        password = fields[3];
        return true;
    }

    private static Lockfile? FindClient(out bool clientRunning)
    {
        var processIds = new HashSet<int>();
        var uiStartTimes = new Dictionary<int, DateTime>();
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in new[] { "LeagueClient", "LeagueClientUx" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    processIds.Add(process.Id);
                    if (name == "LeagueClientUx")
                    {
                        try
                        {
                            uiStartTimes.Add(process.Id, process.StartTime.ToUniversalTime());
                        }
                        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
                            or InvalidOperationException or NotSupportedException)
                        {
                        }
                    }
                    try
                    {
                        if (Path.GetDirectoryName(process.MainModule?.FileName) is { } directory)
                            folders.Add(directory);
                    }
                    catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
                        or InvalidOperationException or NotSupportedException)
                    {
                    }
                }
            }
        }

        clientRunning = processIds.Count > 0;
        if (!clientRunning)
            return null;

        var manifest = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Riot Games", "RiotClientInstalls.json");
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifest));
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("associated_client", out var installs)
                && installs.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in installs.EnumerateObject())
                    if (Path.IsPathFullyQualified(entry.Name))
                        folders.Add(Path.GetFullPath(entry.Name));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or JsonException or ArgumentException or NotSupportedException)
        {
        }

        foreach (var folder in folders)
        {
            try
            {
                using var stream = new FileStream(Path.Combine(folder, "lockfile"), FileMode.Open,
                    FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                if (stream.Length < 2048
                    && TryReadLockfile(reader.ReadToEnd(), processIds, out var processId, out var port, out var password))
                    return new Lockfile(processId, port, password);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return FindFromClientArguments(processIds) ?? FindFromCurrentLogs(folders, uiStartTimes);
    }

    private static Lockfile? FindFromCurrentLogs(IEnumerable<string> folders,
        Dictionary<int, DateTime> uiStartTimes)
    {
        // WeGame can leave the lockfile empty and restrict process argument access.
        // Read only the startup section of a log for a currently running UI process.
        var startup = new char[32 * 1024];
        foreach (var folder in folders)
        {
            foreach (var (processId, startedAt) in uiStartTimes)
            {
                try
                {
                    var logs = new DirectoryInfo(folder).EnumerateFiles($"*_{processId}_LeagueClientUx.log")
                        .Where(log => log.LastWriteTimeUtc >= startedAt.AddSeconds(-10))
                        .OrderByDescending(log => log.LastWriteTimeUtc);
                    foreach (var log in logs)
                    {
                        using var stream = new FileStream(log.FullName, FileMode.Open, FileAccess.Read,
                            FileShare.ReadWrite | FileShare.Delete);
                        using var reader = new StreamReader(stream);
                        int chars = reader.ReadBlock(startup);
                        var lines = new string(startup, 0, chars).Split('\n');
                        int completeLines = chars == startup.Length ? lines.Length - 1 : lines.Length;
                        for (int i = 0; i < completeLines; i++)
                            if (TryReadClientArguments(lines[i], out int port, out string password))
                                return new Lockfile(processId, port, password);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        return null;
    }

    private static Lockfile? FindFromClientArguments(HashSet<int> processIds)
    {
        // Some installs leave an empty lockfile and pass the endpoint to LeagueClientUx.
        var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
        if (locatorType is null)
            return null;

        try
        {
            dynamic locator = Activator.CreateInstance(locatorType)!;
            dynamic service = locator.ConnectServer(".", @"root\cimv2");
            foreach (dynamic process in service.ExecQuery(
                "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'LeagueClientUx.exe'"))
            {
                int processId = Convert.ToInt32(process.ProcessId);
                if (processIds.Contains(processId) && (string?)process.CommandLine is { } commandLine
                    && TryReadClientArguments(commandLine, out var port, out var password))
                    return new Lockfile(processId, port, password);
            }
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException
            or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
        }
        return null;
    }

    internal static bool TryReadClientArguments(string commandLine, out int port, out string password)
    {
        var token = ClientToken.Match(commandLine);
        password = token.Success ? token.Groups[1].Value : "";
        return int.TryParse(ClientPort.Match(commandLine).Groups[1].Value, out port)
            && port is >= 1 and <= 65535 && token.Success;
    }

    public void Dispose()
    {
        _http.Dispose();
        _riotRoot.Dispose();
    }
}
