using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Zarek.Live.Core;

namespace Zarek.Live.Infrastructure;

internal sealed record VoiceAsset(string Name, string Url, string Sha256, long Bytes);
internal sealed record BaseVoice(string Id, string Engine, string Locale, string Gender, string License, string Source,
    int SampleRate, VoiceAsset Model, VoiceAsset Auxiliary);

internal sealed class VerifiedVoiceAssets(string root, string manifest)
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly JsonSerializerOptions ManifestJson = new(JsonSerializerDefaults.Web);

    public IReadOnlyList<BaseVoice> Voices { get; } = ReadManifest(manifest);
    public BaseVoice? Find(string id) => Voices.FirstOrDefault(voice => voice.Id == id);

    public bool IsPresent(BaseVoice voice) => IsPresent(voice.Model) && IsPresent(voice.Auxiliary);

    private bool IsPresent(VoiceAsset asset)
    {
        try
        {
            var file = new FileInfo(VoiceModelFiles.LocalPath(Path.Combine(root, asset.Name)));
            return file.Exists && file.Length == asset.Bytes;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or VoiceFailure) { return false; }
    }

    public async Task<BaseVoice> IdentifyPiperAsync(string filename, CancellationToken token)
    {
        var file = VoiceModelFiles.LocalPath(filename);
        var config = VoiceModelFiles.LocalPath(filename + ".json");
        var bytes = new FileInfo(file).Length;
        var auxiliary = new FileInfo(config).Length;
        var candidates = Voices.Where(voice => voice.Engine == "piper" &&
            voice.Model.Bytes == bytes && voice.Auxiliary.Bytes == auxiliary);
        var eligible = candidates.ToArray();
        if (eligible.Length == 0)
            throw new VoiceFailure("model_not_verified");
        var modelHash = await HashAsync(file, token).ConfigureAwait(false);
        var configHash = await HashAsync(config, token).ConfigureAwait(false);
        return eligible.FirstOrDefault(voice => voice.Model.Sha256 == modelHash && voice.Auxiliary.Sha256 == configHash)
            ?? throw new VoiceFailure("model_not_verified");
    }

    public async Task InstallAsync(BaseVoice voice, string? localModel, IProgress<double>? progress, CancellationToken token)
    {
        var directory = VoiceModelFiles.LocalPath(root);
        Directory.CreateDirectory(directory);
        var pair = new[] { voice.Model, voice.Auxiliary };
        var total = pair.Sum(asset => asset.Bytes);
        long complete = 0;
        var pending = new List<(string Temp, string Destination)>();
        try
        {
            foreach (var asset in pair)
            {
                token.ThrowIfCancellationRequested();
                var destination = VoiceModelFiles.LocalPath(Path.Combine(directory, asset.Name));
                if (IsPresent(asset) && await HashAsync(destination, token).ConfigureAwait(false) == asset.Sha256)
                {
                    complete += asset.Bytes;
                    progress?.Report(100.0 * complete / total);
                    continue;
                }

                var drive = new DriveInfo(Path.GetPathRoot(directory)!);
                if (drive.AvailableFreeSpace < total - complete)
                    throw new VoiceFailure("disk_space");
                var temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".part");
                pending.Add((temp, destination));
                if (localModel is null)
                {
                    using var response = await RequestAsync(asset.Url, token).ConfigureAwait(false);
                    if (response.Content.Headers.ContentLength is { } length && length != asset.Bytes)
                        throw new VoiceFailure("model_not_verified");
                    await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                    await CopyVerifiedAsync(source, temp, asset, complete, total, progress, token).ConfigureAwait(false);
                }
                else
                {
                    var original = VoiceModelFiles.LocalPath(asset == voice.Model ? localModel : localModel + ".json");
                    await using var source = File.OpenRead(original);
                    await CopyVerifiedAsync(source, temp, asset, complete, total, progress, token).ConfigureAwait(false);
                }
                complete += asset.Bytes;
            }
            token.ThrowIfCancellationRequested();
            foreach (var (temp, destination) in pending)
                File.Move(temp, VoiceModelFiles.LocalPath(destination), overwrite: true);
            progress?.Report(100);
        }
        finally
        {
            foreach (var (temp, _) in pending)
                File.Delete(temp);
        }
    }

    private static async Task CopyVerifiedAsync(Stream source, string temp, VoiceAsset asset, long complete, long total,
        IProgress<double>? progress, CancellationToken token)
    {
        await using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        long copied = 0;
        double lastReported = -1;
        int read;
        while ((read = await source.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            copied += read;
            if (copied > asset.Bytes)
                throw new VoiceFailure("model_not_verified");
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            var percent = 100.0 * (complete + copied) / total;
            if (percent - lastReported >= 1)
            {
                progress?.Report(percent);
                lastReported = percent;
            }
        }
        if (copied != asset.Bytes || Convert.ToHexStringLower(hash.GetHashAndReset()) != asset.Sha256)
            throw new VoiceFailure("model_not_verified");
    }

    private static async Task<HttpResponseMessage> RequestAsync(string url, CancellationToken token)
    {
        var target = new Uri(url);
        for (var redirects = 0; redirects < 5; redirects++)
        {
            if (target.Scheme != Uri.UriSchemeHttps || !target.IsDefaultPort || target.UserInfo.Length != 0 ||
                !(target.IdnHost is "huggingface.co" or "hf.co" ||
                    target.IdnHost.EndsWith(".huggingface.co", StringComparison.Ordinal) ||
                    target.IdnHost.EndsWith(".hf.co", StringComparison.Ordinal)))
                throw new VoiceFailure("model_source");
            using var request = new HttpRequestMessage(HttpMethod.Get, target);
            var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
                return response;
            using (response)
            {
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) ||
                    response.Headers.Location is not { } destination)
                    throw new VoiceFailure("model_download");
                target = destination.IsAbsoluteUri ? destination : new Uri(target, destination);
            }
        }
        throw new VoiceFailure("model_download");
    }

    private static async Task<string> HashAsync(string path, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
    }

    private static IReadOnlyList<BaseVoice> ReadManifest(string manifest)
    {
        if (!File.Exists(manifest))
            return [];
        using var file = File.OpenRead(manifest);
        if (file.Length > 262144)
            throw new VoiceFailure("manifest_invalid");
        var data = JsonSerializer.Deserialize<PinnedManifest>(file, ManifestJson);
        if (data is not { Version: 1, Voices: not null, Assets: not null })
            throw new VoiceFailure("manifest_invalid");
        return data.Voices.Select(voice => new BaseVoice(voice.Id, voice.Engine, voice.Locale, voice.Gender,
            voice.License, voice.Source, voice.SampleRate, ReadAsset(voice.Model), ReadAsset(voice.Auxiliary))).ToArray();

        VoiceAsset ReadAsset(string name)
        {
            if (!Regex.IsMatch(name, @"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,99}\z", RegexOptions.CultureInvariant) ||
                !data.Assets.TryGetValue(name, out var asset) || asset.Bytes is <= 0 or > 400_000_000 ||
                !Regex.IsMatch(asset.Sha256, @"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant))
                throw new VoiceFailure("manifest_invalid");
            return new(name, asset.Url, asset.Sha256, asset.Bytes);
        }
    }

    private sealed record PinnedManifest(int Version, Dictionary<string, PinnedAsset> Assets, PinnedVoice[] Voices);
    private sealed record PinnedAsset(string Url, long Bytes, string Sha256);
    private sealed record PinnedVoice(string Id, string Engine, string Locale, string Gender, string License,
        string Source, int SampleRate, string Model, string Auxiliary);
}

internal static class VoiceModelFiles
{
    public static string LocalPath(string value)
    {
        var path = Path.GetFullPath(value);
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || Path.GetFileName(path).Contains(':'))
            throw new VoiceFailure("model_path");
        for (string? part = path; part is not null; part = Path.GetDirectoryName(part))
        {
            try
            {
                if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint))
                    throw new VoiceFailure("model_path");
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { }
        }
        return path;
    }
}
