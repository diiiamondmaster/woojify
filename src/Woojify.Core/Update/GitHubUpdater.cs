using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using Woojify.Core.Util;

namespace Woojify.Core.Update;

public sealed class ReleaseInfo
{
    public string Tag { get; init; } = "";
    public string Name { get; init; } = "";
    public string Notes { get; init; } = "";
    public DateTime PublishedAt { get; init; }
    public List<ReleaseAsset> Assets { get; init; } = new();
}

public sealed record ReleaseAsset(string Name, string Url, long SizeBytes);

public sealed class UpdateStageResult
{
    public bool Success { get; init; }
    public string StagedFolder { get; init; } = "";
    public string ApplyScriptPath { get; init; } = "";
    public string Message { get; init; } = "";
}

/// <summary>GitHub Releases client + version comparison + staging.
/// The HTTP layer is injectable so tests can serve a fake GitHub API.</summary>
public sealed class GitHubUpdater
{
    private readonly HttpClient _http;

    public string Owner { get; }
    public string Repo { get; }

    public GitHubUpdater(string owner, string repo, HttpClient? http = null, string userAgent = "Woojify-Updater")
    {
        Owner = owner;
        Repo = repo;
        _http = http ?? new HttpClient();
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
    }

    /// <summary>Fetch the latest (single, per repo policy) release.</summary>
    public async Task<ReleaseInfo?> FetchLatestReleaseAsync()
    {
        var url = $"https://api.github.com/repos/{Owner}/{Repo}/releases?per_page=10";
        using var resp = await _http.GetAsync(url);
        if (!resp.IsSuccessStatusCode)
        {
            Log.Warn($"Updater: GitHub API {(int)resp.StatusCode} for {url}");
            return null;
        }
        var json = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            return null;

        // Prefer the newest non-draft, non-prerelease entry.
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (el.TryGetProperty("draft", out var d) && d.GetBoolean()) continue;
            if (el.TryGetProperty("prerelease", out var pr) && pr.GetBoolean()) continue;
            return Decode(el);
        }
        return Decode(doc.RootElement[0]);
    }

    private static ReleaseInfo Decode(JsonElement el)
    {
        string S(string name) =>
            el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        var assets = new List<ReleaseAsset>();
        if (el.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in arr.EnumerateArray())
            {
                assets.Add(new ReleaseAsset(
                    Name: a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                    Url: a.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "",
                    SizeBytes: a.TryGetProperty("size", out var s) ? s.GetInt64() : 0));
            }
        }

        DateTime.TryParse(S("published_at"), out var pub);
        return new ReleaseInfo
        {
            Tag = S("tag_name"),
            Name = S("name"),
            Notes = S("body"),
            PublishedAt = pub,
            Assets = assets,
        };
    }

    public static bool IsNewer(string? candidateTag, string? currentTag)
    {
        var cand = SemVer.Parse(candidateTag);
        var cur = SemVer.Parse(currentTag);
        if (cand is null) return false;
        if (cur is null) return true;
        return cand.Value.CompareTo(cur.Value) > 0;
    }

    /// <summary>Download a release asset with progress reporting.</summary>
    public async Task DownloadAssetAsync(ReleaseAsset asset, string destPath,
        IProgress<(long received, long total)>? progress = null, CancellationToken ct = default)
    {
        using var resp = await _http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? asset.SizeBytes;
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
        var buf = new byte[64 * 1024];
        long received = 0;
        int read;
        while ((read = await src.ReadAsync(buf, ct)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, read), ct);
            received += read;
            progress?.Report((received, total));
        }
    }

    /// <summary>Stage an update: unzip the release into a versioned sibling
    /// folder of the app dir and write the PowerShell apply script that
    /// swaps folders after the app exits.</summary>
    public static UpdateStageResult StageUpdate(string zipPath, string currentAppDir, string newVersion)
    {
        try
        {
            var parent = Directory.GetParent(currentAppDir)?.FullName;
            if (parent == null) return new UpdateStageResult { Message = "cannot resolve app parent dir" };
            var stagingRoot = Path.Combine(parent, ".woojify-staging");
            Directory.CreateDirectory(stagingRoot);
            var versionDir = Path.Combine(stagingRoot, $"app-{newVersion}");
            if (Directory.Exists(versionDir)) Directory.Delete(versionDir, true);
            ZipFile.ExtractToDirectory(zipPath, versionDir, overwriteFiles: true);

            // The zip may contain a single top-level folder (Woojify/) - flatten if so.
            var entries = Directory.GetFileSystemEntries(versionDir);
            if (entries.Length == 1 && Directory.Exists(entries[0]))
            {
                var inner = entries[0];
                foreach (var e in Directory.GetFileSystemEntries(inner))
                {
                    var target = Path.Combine(versionDir, Path.GetFileName(e));
                    if (Directory.Exists(target)) Directory.Delete(target, true);
                    if (File.Exists(target)) File.Delete(target);
                    Directory.Move(e, target);
                }
                Directory.Delete(inner);
            }

            var hasExe = Directory.GetFiles(versionDir, "Woojify.exe", SearchOption.AllDirectories).Length > 0;
            if (!hasExe) return new UpdateStageResult { Message = "no Woojify.exe found inside release zip" };

            var scriptPath = Path.Combine(stagingRoot, "apply-update.ps1");
            var appExe = Path.Combine(versionDir, "Woojify.exe");
            File.WriteAllText(scriptPath, BuildApplyScript(currentAppDir, versionDir, appExe));
            return new UpdateStageResult
            {
                Success = true,
                StagedFolder = versionDir,
                ApplyScriptPath = scriptPath,
                Message = "staged",
            };
        }
        catch (Exception ex)
        {
            return new UpdateStageResult { Message = ex.Message };
        }
    }

    /// <summary>PowerShell script that waits for the old process to exit,
    /// swaps the app folder, relaunches. Written with CRLF line endings.</summary>
    public static string BuildApplyScript(string currentAppDir, string newAppDir, string newExePath)
    {
        string L(params string[] lines) => string.Join("\r\n", lines) + "\r\n";
        var pidToken = Environment.ProcessId;
        return L(
            "$ErrorActionPreference = 'Stop'",
            $"$oldPid = {pidToken}",
            "try {",
            "    $p = Get-Process -Id $oldPid -ErrorAction SilentlyContinue",
            "    if ($p) { Wait-Process -Id $oldPid -Timeout 30 -ErrorAction SilentlyContinue }",
            "    Start-Sleep -Milliseconds 800",
            $"    $backup = Join-Path (Split-Path -Parent '{currentAppDir.Replace("'", "''")}') 'Woojify-backup'",
            "    if (Test-Path $backup) { Remove-Item $backup -Recurse -Force }",
            $"    Move-Item '{currentAppDir.Replace("'", "''")}' $backup",
            $"    Move-Item '{newAppDir.Replace("'", "''")}' '{currentAppDir.Replace("'", "''")}'",
            $"    $finalExe = Join-Path '{currentAppDir.Replace("'", "''")}' 'Woojify.exe'",
            "    if (Test-Path $finalExe) { Start-Process $finalExe }",
            "    Start-Sleep -Seconds 3",
            "    if (Test-Path $backup) { Remove-Item $backup -Recurse -Force }",
            "} catch {",
            "    exit 1",
            "}");
    }
}
