using System.Text.Json;
using sutty.Command;

internal static class PackTests
{
    public static void Run(string scratch)
    {
        static void Reject<T>(Action operation) where T : Exception
        {
            try { operation(); }
            catch (T) { return; }
            throw new Exception($"Expected {typeof(T).Name}");
        }

        var samples = Path.Combine(AppContext.BaseDirectory, "extensions");
        var root = Path.Combine(scratch, "packs");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "pack-broken.json"), "{");
        var store = new ExtensionPacks(root);
        var entries = JsonSerializer.Deserialize<PackInfo[]>(File.ReadAllBytes(Path.Combine(samples, "catalog.json")))!;
        if (entries.Length < 2) throw new Exception("Missing independent samples");
        foreach (var entry in entries)
        {
            var bytes = File.ReadAllBytes(Path.Combine(samples, entry.Id + ".json"));
            var pack = ExtensionPacks.Parse(bytes, entry);
            store.Install(pack, default);
            Reject<InvalidDataException>(() => ExtensionPacks.Parse(bytes, entry with { Sha256 = "" }));
            Reject<InvalidDataException>(() => store.Install(pack with { Id = "../bad" }, default));
            Reject<InvalidDataException>(() => store.Install(pack with { Api = 2, Version = pack.Version + 1 }, default));
            Reject<InvalidDataException>(() => store.Install(pack with { Commands = ["date\npwd"], Version = pack.Version + 1 }, default));
            var newer = pack with { Version = pack.Version + 1 };
            Reject<OperationCanceledException>(() => store.Install(newer, new CancellationToken(true)));
            if (store.Installed().Single().Current.Version != pack.Version) throw new Exception("Changed after failure");
            store.Toggle(pack.Id);
            store.Install(newer, default);
            if (store.Installed().Single().Enabled || store.Installed().Single().Current.Version != newer.Version)
                throw new Exception("Update lost state");
            store.Restore(pack.Id);
            store.Toggle(pack.Id);
            if (store.Installed().Single().Current.Version != pack.Version || !store.Installed().Single().Enabled)
                throw new Exception("Restore failed");
            store.Remove(pack.Id);
            if (store.Installed().Any()) throw new Exception("Removal failed");
        }
    }
}
