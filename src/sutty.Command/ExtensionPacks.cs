using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace sutty.Command;

public sealed record PackInfo(string Id, string Name, int Version, int Api, string Permission, string Sha256);
public sealed record CommandPack(string Id, string Name, int Version, int Api, string Permission, string[] Commands);
public sealed record PackState(CommandPack Current, CommandPack? Previous, bool Enabled);

public sealed class ExtensionPacks(string directory)
{
    private const int Limit = 65536;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General)
    {
        AllowDuplicateProperties = false, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true, MaxDepth = 5,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("https://raw.githubusercontent.com/yongsoocho/sutty/main/extensions/"),
        MaxResponseContentBufferSize = Limit, Timeout = TimeSpan.FromSeconds(15)
    };

    private static void CheckId(string id)
    {
        if (!Regex.IsMatch(id, @"\A[a-z][a-z0-9-]{1,47}\z")) throw new InvalidDataException();
    }

    private static void Validate(CommandPack pack)
    {
        CheckId(pack.Id);
        if (pack.Api != 1 || pack.Permission != "preview" || pack.Version < 1 ||
            !Regex.IsMatch(pack.Name, @"\A[\p{L}0-9 ._-]{1,64}\z") || string.IsNullOrWhiteSpace(pack.Name) ||
            pack.Commands.Length is < 1 or > 32 || pack.Commands.Any(c =>
                string.IsNullOrWhiteSpace(c) || !Regex.IsMatch(c, @"\A[ -~]{1,256}\z")))
            throw new InvalidDataException();
    }

    public static async Task<PackInfo[]> CatalogAsync(CancellationToken token)
    {
        var bytes = await Client.GetByteArrayAsync("catalog.json", token);
        var entries = JsonSerializer.Deserialize<PackInfo[]>(bytes, Json) ?? throw new InvalidDataException();
        if (entries.Length > 100 || entries.Any(e => e is null) ||
            entries.Select(e => e.Id).Distinct().Count() != entries.Length) throw new InvalidDataException();
        foreach (var e in entries)
        {
            Validate(new(e.Id, e.Name, e.Version, e.Api, e.Permission, ["preview"]));
            if (!Regex.IsMatch(e.Sha256, @"\A[A-F0-9]{64}\z")) throw new InvalidDataException();
        }
        return entries;
    }

    public static async Task<CommandPack> DownloadAsync(PackInfo entry, CancellationToken token)
    {
        CheckId(entry.Id);
        return Parse(await Client.GetByteArrayAsync(entry.Id + ".json", token), entry);
    }

    public static CommandPack Parse(byte[] bytes, PackInfo? expected = null)
    {
        if (bytes.Length > Limit) throw new InvalidDataException();
        var pack = JsonSerializer.Deserialize<CommandPack>(bytes, Json) ?? throw new InvalidDataException();
        Validate(pack);
        if (expected != null && expected != new PackInfo(pack.Id, pack.Name, pack.Version, pack.Api,
            pack.Permission, Convert.ToHexString(SHA256.HashData(bytes)))) throw new InvalidDataException();
        return pack;
    }

    private string FileFor(string id)
    {
        CheckId(id);
        return Path.Combine(directory, $"pack-{id}.json");
    }

    private PackState? Read(string id)
    {
        var path = FileFor(id);
        if (!File.Exists(path)) return null;
        using var file = File.OpenRead(path);
        if (file.Length > 131072) throw new InvalidDataException();
        var state = JsonSerializer.Deserialize<PackState>(file, Json) ?? throw new InvalidDataException();
        Validate(state.Current);
        if (state.Previous != null) Validate(state.Previous);
        if (state.Current.Id != id || (state.Previous != null && state.Previous.Id != id))
            throw new InvalidDataException();
        return state;
    }

    public IEnumerable<PackState> Installed()
    {
        if (!Directory.Exists(directory)) yield break;
        foreach (var path in Directory.EnumerateFiles(directory, "pack-*.json"))
        {
            PackState? state;
            try { state = Read(Path.GetFileNameWithoutExtension(path)[5..]); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            { continue; }
            if (state != null) yield return state;
        }
    }

    private void Save(PackState state, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(directory);
        var path = FileFor(state.Current.Id);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(state, Json));
            token.ThrowIfCancellationRequested();
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public void Install(CommandPack pack, CancellationToken token)
    {
        Validate(pack);
        var old = Read(pack.Id);
        if (old != null && old.Current.Version >= pack.Version) throw new InvalidDataException();
        Save(new(pack, old?.Current, old?.Enabled ?? true), token);
    }

    public void Toggle(string id)
    {
        var state = Read(id) ?? throw new InvalidDataException();
        Save(state with { Enabled = !state.Enabled }, default);
    }

    public void Restore(string id)
    {
        var state = Read(id) ?? throw new InvalidDataException();
        Save(new(state.Previous ?? throw new InvalidDataException(), null, state.Enabled), default);
    }

    public void Remove(string id) => File.Delete(FileFor(id));
}
