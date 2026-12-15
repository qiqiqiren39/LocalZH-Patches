using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Text;

const string manifest = "manifest/zh-Hans";
bool muvluv = args is ["mirror-muvluv"] or ["probe-muvluv"];
if (muvluv)
{
    Directory.CreateDirectory("games/muvluv");
    Directory.SetCurrentDirectory("games/muvluv");
    args = [args[0].Split('-')[0]];
}
string project = muvluv ? "muvluvgg" : "dotabyss";
string stories = muvluv ? "scenes/" : "novels/";
string manifestRoot = $"https://yaku.ntr.best/api/projects/{project}/manifest";
string dictionaryRoot = $"https://translation.ntr.best/{project}";
string home = Path.GetFullPath(".localzh/locale");
string active = Path.Combine(home, "current");
string cache = Path.Combine(home, "objects");
string edits = Path.Combine(home, "overrides");
string[] core = muvluv ? ["names", "static"] : ["names", "ui_texts", "static"];
using var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
{
    Timeout = TimeSpan.FromSeconds(45), MaxResponseContentBufferSize = 16 * 1024 * 1024
};
client.DefaultRequestHeaders.UserAgent.ParseAdd("LocalZH/0.1");

try
{
    if (args is not (["probe" or "sync" or "verify" or "rebuild" or "export" or "pack" or "pack-patcher" or "mirror"] or ["rollback" or "pack" or "pack-patcher" or "import", _]))
        throw new ArgumentException("Usage: probe|sync|verify|rebuild|rollback ID|export|import ZIP|pack|pack-patcher [OWNER/REPO]|mirror");
    Directory.CreateDirectory(home);
    using var guard = File.Open(Path.Combine(home, "sync.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    if (args[0] is "pack" or "pack-patcher")
    {
        Package(args.ElementAtOrDefault(1), args[0] == "pack-patcher");
        return 0;
    }
    string? previous = File.Exists(active) ? Snapshot(File.ReadAllText(active).Trim()) : null;
    string? priorManifest = previous == null ? null : Path.Combine(previous, manifest);
    bool mirror = args[0] == "mirror";
    if (mirror)
    {
        priorManifest = File.Exists(manifest) ? manifest : null;
        if (priorManifest == null && Directory.Exists("dictionaries"))
            throw new InvalidDataException("Mirror index missing; refusing to overwrite existing dictionaries");
        if (Directory.Exists(edits) && Directory.EnumerateFiles(edits, "*.json", SearchOption.AllDirectories).Any())
            throw new InvalidDataException("Use a clean mirror checkout without local overrides");
    }
    if (args[0] == "rollback")
    {
        string restored = Snapshot(args[1]);
        Verify(restored);
        AtomicWrite(active, Path.GetFileName(restored));
        Console.WriteLine($"Restored: {restored}");
        return 0;
    }
    if (args[0] is "verify" or "export")
    {
        if (previous == null) throw new InvalidDataException("No active snapshot");
        Verify(previous);
        if (args[0] == "export") Export(previous);
        return 0;
    }
    if (args[0] == "import" && previous != null)
        throw new InvalidDataException("Import requires an empty workspace. Use rollback for an existing snapshot.");
    using var backup = args[0] == "import" ? ZipFile.OpenRead(args[1]) : null;
    var index = args[0] switch
    {
        "rebuild" => ReadIndex(File.ReadAllText(Path.Combine(previous ?? throw new InvalidDataException("No snapshot"), "source.json"))),
        "import" => ReadIndex(ReadBackup(backup!, manifest)),
        _ => ReadIndex(await Fetch($"{manifestRoot}/zh-Hans"))
    };
    if (backup != null && (backup.Entries.Count != index.Count + 1 ||
        backup.Entries.Select(entry => entry.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != backup.Entries.Count))
        throw new InvalidDataException("Unexpected or duplicate backup entries");
    if (!core.All(index.ContainsKey) || !index.Keys.Any(key => key.StartsWith(stories)))
        throw new InvalidDataException("Incomplete manifest");
    Console.WriteLine($"Index: {index.Count} entries, {index.Count - core.Length} stories");
    if (args[0] == "probe")
        index = core.Append(index.Keys.First(key => key.StartsWith(stories)))
            .ToDictionary(key => key, key => index[key]);
    else if (priorManifest != null && ReadIndex(File.ReadAllText(priorManifest)).Keys.Except(index.Keys).Any())
        throw new InvalidDataException("Upstream removed entries. Keeping previous snapshot; review deletions manually.");

    Directory.CreateDirectory(cache);
    Directory.CreateDirectory(edits);
    int changed = 0;
    await Parallel.ForEachAsync(index, new ParallelOptions { MaxDegreeOfParallelism = backup == null ? 3 : 1 }, async (entry, token) =>
    {
        var (key, digest) = entry;
        string file = ObjectPath(key, digest);
        if (mirror && !File.Exists(file))
        {
            string prior = DictionaryPath(".", key);
            if (File.Exists(prior))
            {
                string saved = File.ReadAllText(prior);
                if (CheckedHash(key, saved) == digest)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    AtomicWrite(file, saved);
                    return;
                }
            }
        }
        if (backup == null && File.Exists(file))
        {
            try
            {
                if (CheckedHash(key, File.ReadAllText(file)) == digest) return;
            }
            catch (Exception error) when (error is JsonException or InvalidDataException)
            {
                Console.Error.WriteLine($"Damaged source: {key}");
            }
        }
        if (args[0] == "rebuild") throw new InvalidDataException($"Missing source: {key}");
        string text = backup == null ? await Fetch($"{dictionaryRoot}/zh-Hans/{key}.json", token) : ReadBackup(backup, $"dictionaries/zh-Hans/{key}.json");
        if (CheckedHash(key, text) != digest) throw new InvalidDataException($"Digest mismatch: {key}");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        AtomicWrite(file, text);
        if (Interlocked.Increment(ref changed) % 100 == 0) Console.WriteLine($"Added: {changed}");
    });
    Console.WriteLine($"Verified {index.Count}, added {changed}, reused {index.Count - changed}");
    if (args[0] == "probe") return 0;

    var unknown = Directory.EnumerateFiles(edits, "*.json", SearchOption.AllDirectories)
        .Select(path => Path.GetRelativePath(edits, path).Replace('\\', '/')[..^5])
        .Except(index.Keys, StringComparer.Ordinal).FirstOrDefault();
    if (unknown != null) throw new InvalidDataException($"Unmatched override: {unknown}");
    string id = Guid.NewGuid().ToString("N");
    string snapshot = Snapshot(id);
    var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
    foreach (var (key, digest) in index)
    {
        string text = File.ReadAllText(ObjectPath(key, digest));
        string edit = Path.Combine(edits, key + ".json");
        if (File.Exists(edit)) text = Merge(key, text, edit);
        result[key] = CheckedHash(key, text);
        string path = DictionaryPath(snapshot, key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
    Directory.CreateDirectory(Path.Combine(snapshot, "manifest"));
    File.WriteAllText(Path.Combine(snapshot, "source.json"), JsonSerializer.Serialize(index));
    File.WriteAllText(Path.Combine(snapshot, manifest), JsonSerializer.Serialize(result));
    Verify(snapshot);
    if (mirror)
    {
        foreach (string key in result.Keys)
        {
            string target = DictionaryPath(".", key);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            AtomicWrite(target, File.ReadAllText(DictionaryPath(snapshot, key)));
        }
        Directory.CreateDirectory("manifest");
        AtomicWrite(manifest, File.ReadAllText(Path.Combine(snapshot, manifest)));
    }
    AtomicWrite(active, id);
    Console.WriteLine($"Activated: {snapshot}");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"Stopped without switching snapshot: {error.Message}");
    return 1;
}

string Snapshot(string id) => Path.Combine(home, "snapshots", Guid.ParseExact(id, "N").ToString("N"));
string ObjectPath(string key, string digest) => Path.Combine(cache, key, digest + ".json");
static string DictionaryPath(string root, string key) => Path.Combine(root, "dictionaries/zh-Hans", key + ".json");

static string ReadBackup(ZipArchive backup, string name)
{
    var entry = backup.GetEntry(name) ?? throw new InvalidDataException($"Missing backup entry: {name}");
    if (entry.Length > 16 * 1024 * 1024) throw new InvalidDataException($"Oversized backup entry: {name}");
    using var reader = new StreamReader(entry.Open());
    return reader.ReadToEnd();
}

static void AtomicWrite(string path, string text)
{
    string pending = path + ".tmp";
    File.WriteAllText(pending, text);
    File.Move(pending, path, true);
}

Dictionary<string, string> ReadIndex(string raw)
{
    using var document = JsonDocument.Parse(raw);
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var entry in document.RootElement.EnumerateObject())
    {
        string hash = entry.Value.GetString() ?? "";
        if (!Regex.IsMatch(entry.Name, @"\A(names|static|ui_texts|" + stories + @"[A-Za-z0-9_-]{1,120})\z") ||
            !Regex.IsMatch(hash, @"\A[a-fA-F0-9]{32}\z") || !result.TryAdd(entry.Name, hash.ToLowerInvariant()))
            throw new InvalidDataException("Invalid or duplicate manifest entry");
    }
    return result;
}

string CheckedHash(string key, string text)
{
    using var document = JsonDocument.Parse(text);
    int depth = key switch { "static" => 3, "names" when muvluv => 3, "ui_texts" => 2, _ => 1 };
    using var digest = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
    Validate(document.RootElement, depth, "");
    return Convert.ToHexStringLower(digest.GetHashAndReset());

    void Validate(JsonElement element, int levels, string path)
    {
        if (levels == 0 && element.ValueKind is JsonValueKind.String or JsonValueKind.Null)
        {
            digest.AppendData(Encoding.UTF8.GetBytes($"{path}\0{element.GetString()}\0"));
            return;
        }
        if (levels == 0 || element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Wrong table structure: {key}");
        var names = new HashSet<string>();
        foreach (var item in element.EnumerateObject().OrderBy(
            item => Convert.ToHexString(Encoding.UTF8.GetBytes(item.Name)), StringComparer.Ordinal))
        {
            if (!names.Add(item.Name)) throw new InvalidDataException($"Duplicate field: {key}");
            Validate(item.Value, levels - 1, path.Length == 0 && levels == depth ? item.Name : $"{path}\u0001{item.Name}");
        }
    }
}

void Verify(string snapshot)
{
    var index = ReadIndex(File.ReadAllText(Path.Combine(snapshot, manifest)));
    var source = ReadIndex(File.ReadAllText(Path.Combine(snapshot, "source.json")));
    if (!core.All(index.ContainsKey)
        || !index.Keys.Any(key => key.StartsWith(stories)) || !index.Keys.ToHashSet().SetEquals(source.Keys))
        throw new InvalidDataException("Index mismatch");
    foreach (var (key, hash) in index)
        if (CheckedHash(key, File.ReadAllText(DictionaryPath(snapshot, key))) != hash)
            throw new InvalidDataException($"Damaged snapshot: {key}");
    Console.WriteLine($"Snapshot OK: {index.Count}");
}

void Export(string snapshot)
{
    string output = Path.GetFullPath(".localzh/translations.zip");
    var index = ReadIndex(File.ReadAllText(Path.Combine(snapshot, manifest)));
    using (var archive = new ZipArchive(File.Create(output + ".tmp"), ZipArchiveMode.Create))
    {
        archive.CreateEntryFromFile(Path.Combine(snapshot, manifest), manifest);
        foreach (string key in index.Keys)
            archive.CreateEntryFromFile(DictionaryPath(snapshot, key), $"dictionaries/zh-Hans/{key}.json");
    }
    File.Move(output + ".tmp", output, true);
    Console.WriteLine($"Local archive: {output}");
}

void Package(string? repository, bool patcher)
{
    string manifestUrl = manifestRoot;
    string dictionaryUrl = dictionaryRoot;
    if (repository != null)
    {
        if (!Regex.IsMatch(repository, @"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_-][A-Za-z0-9._-]{0,99}\z"))
            throw new ArgumentException("Expected GitHub OWNER/REPO, without a URL or credentials");
        string root = $"https://raw.githubusercontent.com/{repository}/main";
        manifestUrl = $"{root}/manifest";
        dictionaryUrl = $"{root}/dictionaries";
    }
    string config = $"""
        [General]
        EnableFloatingWindow = true
        DynamicMosaic = false
        HideNovelGlasses = false
        SoundCaution = false
        VoiceInterruption = false
        TitleMovie = true
        NovelLive2DScale = 1.0

        [Translation]
        Enabled = true
        Language = "zh_Hans"
        ManifestRootURL = "{manifestUrl}"
        DictionaryCDN = "{dictionaryUrl}"

        """;
    const string loader = "LemonLoader-runtime-android-arm64.zip";
    string runtime = Path.Combine(".localzh", loader);
    using var runtimeStream = File.OpenRead(runtime);
    if (Convert.ToHexStringLower(SHA256.HashData(runtimeStream)) != "f38fe2671e2c3de7dfdd445971ae5d816807433a05bf4192f0b04017b4b6b31f")
        throw new InvalidDataException("Unexpected loader checksum");

    string output = Path.Combine(Directory.CreateDirectory(patcher ? ".localzh/patcher" : ".localzh").FullName, "LocalZH.zip");
    using (var archive = new ZipArchive(File.Create(output + ".tmp"), ZipArchiveMode.Create))
    {
        foreach (string name in new[] { "AbyssMod.dll", "Utility.dll", "ttcuyuanj" })
        {
            string folder = name.EndsWith(".dll") ? "Mods" : "UserData";
            archive.CreateEntryFromFile(Path.Combine(".localzh/preview", name), $"{folder}/AbyssMod/{name}");
        }
        if (patcher)
        {
            using var defaults = archive.CreateEntry("Mods/AbyssMod/TranslationDefaults.json").Open();
            JsonSerializer.Serialize(defaults, new[] { manifestUrl, dictionaryUrl });
        }
        using var writer = new StreamWriter(archive.CreateEntry("UserData/AbyssMod.cfg").Open());
        writer.Write(config);
    }
    File.Move(output + ".tmp", output, true);
    if (patcher)
    {
        Console.WriteLine($"Patcher bundle: {output} ({repository ?? "original"})");
        return;
    }
    string assets = Directory.CreateDirectory("LemonManager/out/localzh").FullName;
    File.Copy(runtime, Path.Combine(assets, loader), true);
    File.Copy(output, Path.Combine(assets, "LocalZH.zip"), true);
    using var bundle = File.OpenRead(output);
    AtomicWrite(Path.Combine(assets, "LocalZH.sha256"), Convert.ToHexStringLower(SHA256.HashData(bundle)));
    Console.WriteLine($"Local archive: {output}");
    Console.WriteLine($"Translation source: {repository ?? "original"}");
}

static string Merge(string key, string text, string file)
{
    var root = JsonNode.Parse(text)!.AsObject();
    foreach (var edit in JsonNode.Parse(File.ReadAllText(file))!.AsArray())
    {
        var path = edit!["path"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
        var parent = root;
        foreach (string part in path.SkipLast(1)) parent = parent[part]!.AsObject();
        string before = edit["base"]!.GetValue<string>();
        string after = edit["value"]!.GetValue<string>();
        string? actual = parent[path[^1]]?.GetValue<string>();
        if (actual != before && actual != after)
            throw new InvalidDataException($"Conflict in {key} at {string.Join('/', path)}");
        if (!Tokens(before).SequenceEqual(Tokens(after))) throw new InvalidDataException($"Placeholder mismatch: {key}");
        parent[path[^1]] = after;
    }
    return root.ToJsonString();

    static IEnumerable<string> Tokens(string text) => Regex.Matches(text, @"\{\d+[^{}]*\}|<user>|%user%").Select(match => match.Value).Order();
}

async Task<string> Fetch(string url, CancellationToken token = default)
{
    for (int attempt = 0; ; attempt++)
    {
        try
        {
            using var response = await client.GetAsync(url, token);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(token);
        }
        catch (HttpRequestException error) when (attempt < 2 && (error.StatusCode == null || (int)error.StatusCode >= 500))
        {
            await Task.Delay(TimeSpan.FromSeconds(2 << attempt), token);
        }
    }
}
