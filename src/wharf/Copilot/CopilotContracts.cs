using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Buffers.Binary;
using Wharf.Agent;

namespace Wharf.Copilot;

public sealed record CopilotLocalProvider(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("endpoint")] string Endpoint,
    [property: JsonPropertyName("wireModel")] string WireModel,
    [property: JsonPropertyName("maxPromptTokens")] int MaxPromptTokens,
    [property: JsonPropertyName("maxOutputTokens")] int MaxOutputTokens,
    [property: JsonPropertyName("offline")] bool Offline = true,
    [property: JsonPropertyName("relayUpstream")] string? RelayUpstream = null,
    [property: JsonPropertyName("relaySubnet")] string? RelaySubnet = null)
{
    public const string SupportedCliVersion = "1.0.119";
    public const string LiveExecutionBlockedMessage =
        "local provider live execution is blocked until the dedicated authenticated, source-restricted relay is validated";

    public void Validate(string cli, string version)
    {
        if (cli != "copilot" || version != SupportedCliVersion)
            throw new CopilotAdapterException(
                $"local providers require Copilot CLI {SupportedCliVersion}; use --cli-version {SupportedCliVersion}");
        if (!Offline)
            throw new CopilotAdapterException("local providers require offline mode; hosted fallback is not supported");
        if (string.IsNullOrWhiteSpace(Name) ||
            Name.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')) ||
            string.IsNullOrWhiteSpace(WireModel) ||
            WireModel.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_' or '.' or '/' or ':')))
            throw new CopilotAdapterException("local provider name or wire model is invalid");
        if (MaxPromptTokens <= 0 || MaxOutputTokens <= 0)
            throw new CopilotAdapterException("local provider prompt and output token limits must be positive");
        if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out Uri? uri) ||
            uri.Scheme is not ("http" or "https") ||
            uri.Port <= 0 ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            uri.AbsolutePath != "/v1" ||
            !IPAddress.TryParse(uri.IdnHost, out IPAddress? address) ||
            !IsPrivateAddress(address))
            throw new CopilotAdapterException(
                "local provider endpoint must use a private or loopback IP literal with /v1 and no credentials, query, or fragment");
        if (RelayUpstream is not null || RelaySubnet is not null)
        {
            if (uri.Scheme != "http" || IPAddress.IsLoopback(address) ||
                !IPNetwork.TryParse(RelaySubnet, out IPNetwork subnet) ||
                subnet.BaseAddress.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
                !IsPrivateSubnet(subnet) || !subnet.Contains(address) ||
                address.Equals(subnet.BaseAddress) ||
                IsBroadcastAddress(address, subnet) ||
                !Uri.TryCreate(RelayUpstream, UriKind.Absolute, out Uri? upstream) ||
                upstream.Scheme != "http" || upstream.AbsolutePath != "/v1" ||
                upstream.UserInfo.Length != 0 || upstream.Query.Length != 0 || upstream.Fragment.Length != 0 ||
                !IPAddress.TryParse(upstream.IdnHost, out IPAddress? upstreamAddress) ||
                !IPAddress.IsLoopback(upstreamAddress))
                throw new CopilotAdapterException(
                    "managed relay requires a private HTTP gateway in relaySubnet and a loopback HTTP /v1 relayUpstream");
        }
    }

    private static bool IsPrivateSubnet(IPNetwork subnet)
    {
        byte[] bytes = subnet.BaseAddress.GetAddressBytes();
        return subnet.PrefixLength <= 30 &&
            (bytes[0] == 10 && subnet.PrefixLength >= 8 ||
             bytes[0] == 172 && bytes[1] is >= 16 and <= 31 && subnet.PrefixLength >= 12 ||
             bytes[0] == 192 && bytes[1] == 168 && subnet.PrefixLength >= 16);
    }

    private static bool IsBroadcastAddress(IPAddress address, IPNetwork subnet)
    {
        uint hostMask = uint.MaxValue >> subnet.PrefixLength;
        return (BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes()) & hostMask) == hostMask;
    }

    private static bool IsPrivateAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
            return true;
        byte[] bytes = address.GetAddressBytes();
        return bytes.Length == 4 &&
            (bytes[0] == 10 ||
             bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
             bytes[0] == 192 && bytes[1] == 168);
    }
}

public enum CopilotCredentialSourceKind
{
    Environment,
    File,
    Stdin
}

public sealed partial record CopilotCredentialSource(
    CopilotCredentialSourceKind Kind,
    string Reference)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Reference))
        {
            throw new ArgumentException("credential source reference must not be empty", nameof(Reference));
        }

        if (Kind is CopilotCredentialSourceKind.Environment &&
            !EnvironmentVariableRegex().IsMatch(Reference))
        {
            throw new ArgumentException("credential environment reference is not a valid variable name", nameof(Reference));
        }
    }

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex EnvironmentVariableRegex();
}

public sealed record CopilotAdapterOptions(
    string RequestedVersion,
    string Model,
    string NativeEffort,
    string FrontierEffort,
    IReadOnlyList<string> SubagentModels,
    CopilotCredentialSource Credential,
    IReadOnlyList<string> Endpoints,
    IReadOnlySet<string> AllowedEndpointHosts,
    CopilotLocalProvider? LocalProvider = null);

public sealed record CopilotCliVersion(string Value);

public sealed record CopilotInvocation(
    string Executable,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string> Environment,
    bool ReadsCredentialFromStdin,
    string RequestedVersion,
    string EffectiveVersion,
    string Model,
    string NativeEffort,
    string FrontierEffort,
    IReadOnlyList<string> SubagentModels,
    IReadOnlyList<string> Endpoints,
    [property: JsonIgnore] string? CredentialValue = null,
    string Cli = "copilot",
    CopilotLocalProvider? LocalProvider = null)
{
    public string RedactedCommand =>
        string.Join(
            ' ',
            new[] { Executable }.Concat(Arguments.Select(Quote)));

    public override string ToString() => RedactedCommand;

    private static string Quote(string value) =>
        value.Any(char.IsWhiteSpace) ? $"\"{value.Replace("\"", "\\\"", StringComparison.Ordinal)}\"" : value;
}

public interface ICopilotCliProbe
{
    Task<CopilotCliVersion> GetVersionAsync(CancellationToken cancellationToken);
}

public sealed class CopilotAdapterException(string message) : Exception(message);

public sealed partial class CopilotAdapter
{
    private readonly ICopilotCliProbe probe;
    private readonly string executable;
    private readonly AgentCli cli;

    public CopilotAdapter(ICopilotCliProbe probe, string executable = "copilot", string cli = "copilot")
    {
        this.probe = probe ?? throw new ArgumentNullException(nameof(probe));
        this.executable = string.IsNullOrWhiteSpace(executable)
            ? throw new ArgumentException("CLI executable must not be empty", nameof(executable))
            : executable;
        this.cli = AgentCli.For(cli);
    }

    public async Task<string> ResolveVersionAsync(
        string requestedVersion,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(requestedVersion))
            throw new CopilotAdapterException($"requested {cli.Name} CLI version is required");
        return requestedVersion.Equals("latest", StringComparison.OrdinalIgnoreCase)
            ? NormalizeVersion((await probe.GetVersionAsync(cancellationToken)).Value, $"published {cli.Name}")
            : NormalizeVersion(requestedVersion, $"requested {cli.Name}");
    }

    public async Task<CopilotInvocation> PrepareAsync(
        CopilotAdapterOptions options,
        CancellationToken cancellationToken = default)
    {
        ValidateOptions(options);
        string? credential = ReadFileCredential(options.Credential);
        if (options.LocalProvider is not null &&
            (string.IsNullOrWhiteSpace(credential) || credential.Any(char.IsWhiteSpace) || credential.Any(char.IsControl)))
            throw new CopilotAdapterException("local provider credential file must contain one nonempty bearer token");
        string requestedVersion = await ResolveVersionAsync(options.RequestedVersion, cancellationToken);
        string effectiveVersion = requestedVersion;

        string normalizedFrontierEffort = NormalizeFrontierEffort(options.FrontierEffort);
        bool isHydraFusion = cli.Name == "copilot" &&
            options.Model.Equals("hydrafusion", StringComparison.OrdinalIgnoreCase);
        bool useModelDefaultEffort = options.NativeEffort.Equals(
            "default",
            StringComparison.OrdinalIgnoreCase);
        List<string> arguments = cli.Name switch
        {
            "claude" =>
            [
                "--model", options.Model,
                "--print", "--output-format", "stream-json", "--verbose",
                "--dangerously-skip-permissions"
            ],
            "codex" =>
            [
                "exec", "--json",
                "--model", options.Model,
                "--dangerously-bypass-approvals-and-sandbox",
                "--config", "cli_auth_credentials_store=\"file\"",
                "--config", "forced_login_method=\"chatgpt\""
            ],
            _ =>
            [
                "--model", options.Model,
                "--allow-all-tools",
                "--no-auto-update"
            ]
        };
        string nativeEffort = cli.Name == "codex" && options.NativeEffort == "max"
            ? "xhigh"
            : options.NativeEffort;
        if (!isHydraFusion && !useModelDefaultEffort)
        {
            if (cli.Name == "codex")
            {
                arguments.Add("--config");
                arguments.Add($"model_reasoning_effort=\"{nativeEffort}\"");
            }
            else
            {
                arguments.Add(cli.Name == "claude" ? "--effort" : "--reasoning-effort");
                arguments.Add(nativeEffort);
            }
        }

        if (isHydraFusion)
        {
            arguments.Add("--experimental");
            arguments.Add("--log-level");
            arguments.Add("all");
            arguments.Add("--log-dir");
            arguments.Add("/workspace/.copilot-logs");
        }
        foreach (string subagent in options.SubagentModels)
        {
            arguments.Add("--subagent-model");
            arguments.Add(subagent);
        }

        foreach (string endpoint in options.Endpoints)
        {
            arguments.Add("--endpoint");
            arguments.Add(endpoint);
        }

        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["WHARF_COPILOT_CREDENTIAL_SOURCE"] = options.Credential.Kind.ToString().ToLowerInvariant()
        };
        if (options.LocalProvider is { } provider)
        {
            environment["COPILOT_OFFLINE"] = "true";
            environment["COPILOT_HOME"] = "/home/wharf/.copilot-local";
            environment["COPILOT_SYSTEM_PROXY"] = "false";
            environment["NO_PROXY"] = "*";
            environment["COPILOT_PROVIDER_TYPE"] = "openai";
            environment["COPILOT_PROVIDER_BASE_URL"] = provider.Endpoint;
            environment["COPILOT_PROVIDER_WIRE_API"] = "completions";
            environment["COPILOT_PROVIDER_TRANSPORT"] = "http";
            environment["COPILOT_PROVIDER_WIRE_MODEL"] = provider.WireModel;
            environment["COPILOT_PROVIDER_MAX_PROMPT_TOKENS"] = provider.MaxPromptTokens.ToString(CultureInfo.InvariantCulture);
            environment["COPILOT_PROVIDER_MAX_OUTPUT_TOKENS"] = provider.MaxOutputTokens.ToString(CultureInfo.InvariantCulture);
        }
        if (cli.Name == "claude")
            environment["DISABLE_AUTOUPDATER"] = "1";
        if (cli.Name == "codex")
            environment["CODEX_HOME"] = "/home/wharf/.codex";
        bool stdin = options.Credential.Kind is CopilotCredentialSourceKind.Stdin;
        if (options.Credential.Kind is CopilotCredentialSourceKind.Environment)
        {
            environment["WHARF_COPILOT_CREDENTIAL_VARIABLE"] = options.Credential.Reference;
        }
        else if (options.Credential.Kind is CopilotCredentialSourceKind.File)
        {
            environment["WHARF_COPILOT_CREDENTIAL_VARIABLE"] = options.LocalProvider is null
                ? cli.CredentialVariable
                : "COPILOT_PROVIDER_BEARER_TOKEN";
        }
        else
        {
            arguments.Add("--credential-stdin");
        }

        return new CopilotInvocation(
            executable,
            arguments,
            environment,
            stdin,
            requestedVersion,
            effectiveVersion,
            options.Model,
            nativeEffort,
            normalizedFrontierEffort,
            options.SubagentModels,
            options.Endpoints,
            CredentialValue: credential,
            Cli: cli.Name,
            LocalProvider: options.LocalProvider);
    }

    private string? ReadFileCredential(CopilotCredentialSource source)
    {
        if (source.Kind is not CopilotCredentialSourceKind.File)
            return null;

        string path = ExpandHome(source.Reference);
        if (!File.Exists(path))
        {
            string message = $"credential file does not exist: {path}";
            if (cli.Name == "codex")
                message += "\nSign in with your ChatGPT account using file-based storage:\n" +
                    "  codex -c 'cli_auth_credentials_store=\"file\"' login\n" +
                    "For SSH/headless machines:\n" +
                    "  codex -c 'cli_auth_credentials_store=\"file\"' login --device-auth\n" +
                    "If CODEX_HOME is set, use the same value when signing in.";
            throw new CopilotAdapterException(message);
        }

        string credential = File.ReadAllText(path).Trim();
        if (string.IsNullOrWhiteSpace(credential))
            throw new CopilotAdapterException($"credential file is empty: {path}");
        if (cli.Name == "codex")
            ValidateCodexCredential(credential);
        return credential;
    }

    private void ValidateOptions(CopilotAdapterOptions options)
    {
        if (options is null)
        {
            throw new CopilotAdapterException($"{cli.Name} adapter options are required");
        }

        if (string.IsNullOrWhiteSpace(options.RequestedVersion))
        {
            throw new CopilotAdapterException($"requested {cli.Name} CLI version is required");
        }

        if (string.IsNullOrWhiteSpace(options.Model))
        {
            throw new CopilotAdapterException($"{cli.Name} model is required");
        }

        ValidateEffort(options.NativeEffort, "native effort");
        NormalizeFrontierEffort(options.FrontierEffort);
        options.Credential.Validate();
        if (options.LocalProvider is { } provider)
        {
            provider.Validate(cli.Name, options.RequestedVersion);
            if (options.Credential.Kind is not CopilotCredentialSourceKind.File ||
                options.NativeEffort != "default" || options.FrontierEffort != "default" ||
                options.Endpoints.Count != 0 || options.SubagentModels.Count != 0 ||
                options.Model.Equals("hydrafusion", StringComparison.OrdinalIgnoreCase))
                throw new CopilotAdapterException(
                    "local providers require a separate bearer-token file, default effort, and no hosted endpoint, HydraFusion, or subagent overrides");
        }
        if (cli.Name != "copilot" &&
            (options.Credential.Kind is CopilotCredentialSourceKind.Stdin ||
             options.SubagentModels.Count != 0 || options.Endpoints.Count != 0))
        {
            throw new CopilotAdapterException(
                $"{cli.Name} requires file or environment credentials and does not support Copilot subagent or endpoint options");
        }
        if (cli.Name == "codex" && options.Credential.Kind is not CopilotCredentialSourceKind.File)
            throw new CopilotAdapterException("Codex requires a ChatGPT auth.json credential file");
        foreach (string subagent in options.SubagentModels)
        {
            if (string.IsNullOrWhiteSpace(subagent))
            {
                throw new CopilotAdapterException("subagent model names must not be empty");
            }

        }

        foreach (string endpoint in options.Endpoints)
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri) ||
                uri.Scheme is not "https" ||
                !options.AllowedEndpointHosts.Contains(uri.Host))
            {
                throw new CopilotAdapterException($"endpoint is not allowed: {endpoint}");
            }
        }
    }

    private static void ValidateCodexCredential(string credential)
    {
        const string message = "Codex credential file must contain ChatGPT auth.json with a nonempty tokens.access_token, not an API key";
        try
        {
            using JsonDocument document = JsonDocument.Parse(credential);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("tokens", out JsonElement tokens) ||
                tokens.ValueKind != JsonValueKind.Object ||
                !tokens.TryGetProperty("access_token", out JsonElement accessToken) ||
                accessToken.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(accessToken.GetString()) ||
                (root.TryGetProperty("OPENAI_API_KEY", out JsonElement apiKey) &&
                 apiKey.ValueKind != JsonValueKind.Null) ||
                (root.TryGetProperty("auth_mode", out JsonElement mode) &&
                 mode.ValueKind != JsonValueKind.Null &&
                 (mode.ValueKind != JsonValueKind.String || mode.GetString() != "chatgpt")))
            {
                throw new CopilotAdapterException(message);
            }
        }
        catch (JsonException)
        {
            throw new CopilotAdapterException(message);
        }
    }

    internal static string NormalizeVersion(string version, string name)
    {
        string normalized = version.Trim();
        normalized = normalized.TrimStart('v');
        if (!SemverRegex().IsMatch(normalized))
        {
            throw new CopilotAdapterException($"{name} CLI version is invalid: {version}");
        }

        return normalized;
    }

    private static string NormalizeFrontierEffort(string effort) =>
        effort.Trim().ToLowerInvariant() switch
        {
            "default" => "default",
            "low" => "low",
            "medium" => "medium",
            "high" => "high",
            "xhigh" => "high",
            "max" => "max",
            _ => throw new CopilotAdapterException($"unsupported frontier effort: {effort}")
        };

    private static string ExpandHome(string path) =>
        path == "~"
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : path.StartsWith("~/", StringComparison.Ordinal)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    path[2..])
                : path;

    private static void ValidateEffort(string effort, string name)
    {
        if (effort.Trim().ToLowerInvariant() is not ("default" or "low" or "medium" or "high" or "max"))
        {
            throw new CopilotAdapterException($"unsupported {name}: {effort}");
        }
    }

    [GeneratedRegex(
        @"^\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:\.[0-9A-Za-z]+)*)?(?:\+[0-9A-Za-z]+(?:\.[0-9A-Za-z]+)*)?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex SemverRegex();
}

public sealed class NpmRegistryCopilotCliProbe(HttpClient? client = null, string cli = "copilot") : ICopilotCliProbe
{
    private readonly AgentCli cli = AgentCli.For(cli);
    private static readonly HttpClient SharedClient = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };
    private readonly HttpClient client = client ?? SharedClient;

    public async Task<CopilotCliVersion> GetVersionAsync(CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            var uri = new Uri($"https://registry.npmjs.org/{Uri.EscapeDataString(cli.Package)}/latest");
            response = await client.GetAsync(uri, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new CopilotAdapterException(
                $"{cli.Name} CLI latest-version lookup failed: {exception.Message}");
        }

        using (response)
        {
            if (response.StatusCode is not HttpStatusCode.OK)
            {
                throw new CopilotAdapterException(
                    $"{cli.Name} CLI latest-version lookup failed with HTTP {(int)response.StatusCode}");
            }

            string metadata = await response.Content.ReadAsStringAsync(cancellationToken);
            return new CopilotCliVersion(ParseVersion(metadata, cli.Name));
        }
    }

    internal static string ParseVersion(string metadata, string cli = "copilot")
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(metadata);
            if (document.RootElement.TryGetProperty("version", out JsonElement version) &&
                version.ValueKind is JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(version.GetString()))
            {
                return version.GetString()!;
            }
        }
        catch (JsonException exception)
        {
            throw new CopilotAdapterException(
                $"{cli} CLI latest-version lookup returned invalid JSON: {exception.Message}");
        }

        throw new CopilotAdapterException(
            $"{cli} CLI latest-version lookup returned no version");
    }
}
