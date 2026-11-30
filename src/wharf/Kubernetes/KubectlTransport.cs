using System.Diagnostics;
using System.Formats.Tar;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

namespace Wharf.Kubernetes;

internal sealed class KubernetesException(string message, string kind = "Transport") : Exception(message)
{
    public string Kind { get; } = kind;
}

internal sealed record KubectlResult(int ExitCode, byte[] Output, string Error)
{
    public string Text => Encoding.UTF8.GetString(Output);
}

internal sealed record KubernetesWatchEvent(string Type, string Uid, string ResourceVersion, string Name)
{
    public static KubernetesWatchEvent Parse(string line)
    {
        string[] fields = line.Split('|');
        if (fields.Length != 4 || fields[0] is not ("ADDED" or "MODIFIED" or "DELETED") ||
            fields.Skip(1).Any(string.IsNullOrWhiteSpace))
            throw new KubernetesException("malformed Kubernetes watch frame", "Policy");
        return new(fields[0], fields[1], fields[2], fields[3]);
    }
}

internal sealed class KubectlTransport(string context, string executable = "kubectl")
{
    private const int MaximumOutputBytes = 128 * 1024 * 1024;
    public string Context { get; } = !string.IsNullOrWhiteSpace(context) && !context.Any(char.IsControl)
        ? context : throw new KubernetesException("an explicit Kubernetes context is required", "Admission");

    internal ProcessStartInfo StartInfo(string? ns, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string name in new[] { "WHARF_API_KEY", "WHARF_TOKEN", "WHARF_PASSWORD",
            "GH_TOKEN", "GITHUB_TOKEN", "CLAUDE_CODE_OAUTH_TOKEN", "ANTHROPIC_API_KEY",
            "OPENAI_API_KEY", "CODEX_API_KEY", "WHARF_CODEX_AUTH_JSON" })
            info.Environment.Remove(name);
        info.ArgumentList.Add("--context");
        info.ArgumentList.Add(Context);
        info.ArgumentList.Add($"--request-timeout={Math.Max(1, (int)Math.Ceiling(timeout.TotalSeconds))}s");
        if (ns is not null)
        {
            info.ArgumentList.Add("--namespace");
            info.ArgumentList.Add(ns);
        }
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        return info;
    }

    public async Task<KubectlResult> RunAsync(
        string? ns, IReadOnlyList<string> arguments, byte[]? input = null,
        CancellationToken cancellationToken = default, TimeSpan? timeout = null)
    {
        TimeSpan limit = timeout ?? TimeSpan.FromSeconds(30);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(limit);
        using var process = new Process { StartInfo = StartInfo(ns, arguments, limit) };
        bool started = false;
        try
        {
            process.Start();
            started = true;
            Task<byte[]> output = ReadBoundedAsync(process.StandardOutput.BaseStream, deadline.Token);
            Task<byte[]> error = ReadBoundedAsync(process.StandardError.BaseStream, deadline.Token);
            if (input is not null)
                await process.StandardInput.BaseStream.WriteAsync(input, deadline.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(deadline.Token);
            return new(process.ExitCode, await output, Encoding.UTF8.GetString(await error));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new KubernetesException("kubectl transport deadline exceeded");
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception)
        {
            throw new KubernetesException("kubectl transport failed; remote evidence may remain");
        }
        finally
        {
            if (started && !process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(buffer, cancellationToken)) != 0)
        {
            if (output.Length + count > MaximumOutputBytes)
                throw new KubernetesException("kubectl output exceeds retention limit", "Retention");
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    public async Task<JsonDocument> JsonAsync(
        string? ns, IReadOnlyList<string> arguments, object? input = null,
        CancellationToken cancellationToken = default)
    {
        KubectlResult result = await RunAsync(ns, arguments,
            input is null ? null : JsonSerializer.SerializeToUtf8Bytes(input), cancellationToken);
        RequireSuccess(result);
        try { return JsonDocument.Parse(result.Output); }
        catch (JsonException) { throw new KubernetesException("kubectl returned malformed JSON"); }
    }

    public static void RequireSuccess(KubectlResult result)
    {
        if (result.ExitCode != 0)
            throw new KubernetesException($"kubectl failed with exit code {result.ExitCode}");
    }

    public async Task DeleteAsync(string? ns, string path, string uid, CancellationToken cancellationToken = default)
    {
        KubectlResult result = await RunAsync(ns, ["delete", "--raw", path, "-f", "-"],
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                apiVersion = "v1",
                kind = "DeleteOptions",
                preconditions = new { uid }
            }), cancellationToken);
        RequireSuccess(result);
    }

    public async Task WatchAsync(string ns, string resource, Action<KubernetesWatchEvent> observe,
        CancellationToken cancellationToken, TimeSpan? timeout = null)
    {
        TimeSpan limit = timeout ?? TimeSpan.FromHours(1);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(limit);
        CancellationToken watchCancellation = deadline.Token;
        using var process = new Process
        {
            StartInfo = StartInfo(ns,
                ["get", resource, "--watch", "--output-watch-events", "-o",
                 """jsonpath={.type}{"|"}{.object.metadata.uid}{"|"}{.object.metadata.resourceVersion}{"|"}{.object.metadata.name}{"\n"}"""],
                limit)
        };
        bool started = false;
        try
        {
            process.Start();
            started = true;
            process.StandardInput.Close();
            Task<byte[]> error = ReadBoundedAsync(process.StandardError.BaseStream, watchCancellation);
            while (await process.StandardOutput.ReadLineAsync(watchCancellation) is { } line)
            {
                if (line.Length > 4096)
                    throw new KubernetesException("oversized Kubernetes watch frame", "Policy");
                observe(KubernetesWatchEvent.Parse(line));
            }
            await process.WaitForExitAsync(watchCancellation);
            await error;
            throw new KubernetesException($"Kubernetes watch terminated with exit code {process.ExitCode}", "Policy");
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception)
        {
            throw new KubernetesException("kubectl watch transport failed", "Policy");
        }
        finally
        {
            if (started && !process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    public async Task ReceiveAsync(string ns, string pod, string remoteDirectory,
        string destination, IReadOnlyList<string> required, CancellationToken cancellationToken)
    {
        using JsonDocument hashes = await JsonAsync(ns,
            ["exec", pod, "--", "python3", "-c",
             """
             import os,sys,json,hashlib,stat
             root=sys.argv[1]; result={}
             if os.path.realpath(root)!=root: raise RuntimeError('unsafe evidence root')
             for folder,dirs,files in os.walk(root):
                 for name in dirs+files:
                     if os.path.islink(os.path.join(folder,name)): raise RuntimeError('unsafe evidence link')
                 for name in files:
                     path=os.path.join(folder,name)
                     if not stat.S_ISREG(os.stat(path).st_mode): raise RuntimeError('unsafe evidence file')
                     result[os.path.relpath(path,root)]=hashlib.sha256(open(path,'rb').read()).hexdigest()
             print(json.dumps(result))
             """, remoteDirectory], cancellationToken: cancellationToken);
        var expected = hashes.RootElement.EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value.GetString()!, StringComparer.Ordinal);
        KubectlResult result = await RunAsync(ns,
            ["exec", pod, "--", "tar", "-C", remoteDirectory, "-cf", "-", "."],
            cancellationToken: cancellationToken, timeout: TimeSpan.FromMinutes(2));
        RequireSuccess(result);
        ExtractValidated(result.Output, destination, required, expected);
    }

    internal static void ExtractValidated(byte[] archive, string destination, IReadOnlyList<string> required,
        IReadOnlyDictionary<string, string>? expected = null)
    {
        string stage = destination + ".incoming-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
            if (archive.Length < 1024 || archive.Length % 512 != 0 ||
                archive.AsSpan(archive.Length - 1024).IndexOfAnyExcept((byte)0) >= 0)
                throw new KubernetesException("truncated evidence archive", "Retention");
            using var stream = new MemoryStream(archive, writable: false);
            using var reader = new TarReader(stream);
            var names = new HashSet<string>(StringComparer.Ordinal);
            TarEntry? entry;
            while ((entry = reader.GetNextEntry()) is not null)
            {
                string name = entry.Name;
                if (name.StartsWith("./", StringComparison.Ordinal))
                    name = name[2..];
                if (name.Length == 0 && entry.EntryType == TarEntryType.Directory)
                    continue;
                if (Path.IsPathRooted(name) || name.Split('/').Any(part => part == "..") ||
                    name.Contains('\\') || name.Any(char.IsControl) ||
                    entry.EntryType is not (TarEntryType.Directory or TarEntryType.RegularFile or TarEntryType.V7RegularFile) ||
                    !names.Add(name))
                    throw new KubernetesException("unsafe evidence archive member", "Retention");
                string target = Path.Combine(stage, name);
                if (entry.EntryType == TarEntryType.Directory)
                    Directory.CreateDirectory(target);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    using var file = File.Create(target);
                    entry.DataStream?.CopyTo(file);
                    if (file.Length != entry.Length)
                        throw new KubernetesException("incomplete evidence archive member", "Retention");
                }
            }
            foreach (string name in required)
                if (!File.Exists(Path.Combine(stage, name)))
                    throw new KubernetesException($"required evidence missing: {name}", "Retention");
            if (expected is not null)
            {
                string[] files = Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories).ToArray();
                if (files.Length != expected.Count || files.Any(file =>
                    !expected.TryGetValue(Path.GetRelativePath(stage, file), out string? hash) ||
                    Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file))) != hash))
                    throw new KubernetesException("evidence membership/hash mismatch", "Retention");
            }
            Directory.CreateDirectory(destination);
            foreach (string file in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(destination, Path.GetRelativePath(stage, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(file, target, overwrite: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new KubernetesException("malformed evidence archive", "Retention");
        }
        finally { Directory.Delete(stage, recursive: true); }
    }

    public async Task SendDirectoryAsync(string ns, string pod, string source, string remote,
        CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream();
        using (var writer = new TarWriter(stream, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    throw new KubernetesException("symlinks cannot be transferred", "Admission");
                writer.WriteEntry(file, Path.GetRelativePath(source, file));
            }
        }
        RequireSuccess(await RunAsync(ns,
            ["exec", "-i", pod, "--", "tar", "-C", remote, "-xf", "-"],
            stream.ToArray(), cancellationToken, TimeSpan.FromMinutes(2)));
    }
}
