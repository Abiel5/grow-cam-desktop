using System.Security.Cryptography;
using System.Text.Json;
using GrowCam.Core.Settings;

namespace GrowCam.Core.Sync;

/// <summary>What one run did, or in a dry run what it would do.</summary>
public sealed class SyncSummary
{
    /// <summary>Files copied from the Pi.</summary>
    public int Copied { get; internal set; }

    /// <summary>Copies whose SHA-256 matched the Pi's.</summary>
    public int Verified { get; internal set; }

    /// <summary>Records (or leftover photos) removed from the Pi.</summary>
    public int Deleted { get; internal set; }

    /// <summary>Files that were already in the archive with the same content.</summary>
    public int Skipped { get; internal set; }

    /// <summary>Complete records found on the Pi.</summary>
    public int Waiting { get; internal set; }

    public List<string> Would { get; } = [];
    public List<string> Errors { get; } = [];
}

/// <summary>
/// Moves photos from the camera Pi into the archive. The rule everything serves: a file leaves
/// the Pi only after a copy with the same SHA-256 is in the archive. It can be stopped at any
/// point and run again.
/// </summary>
public sealed class SyncEngine
{
    public const long FreeMargin = 1L << 30; // keep 1 GiB free on the drive

    private readonly IRemote _remote;
    private readonly DataFolder _folder;
    private readonly Func<string, long> _freeBytes;

    public SyncEngine(IRemote remote, DataFolder folder, Func<string, long>? freeBytes = null)
    {
        _remote = remote;
        _folder = folder;
        _freeBytes = freeBytes ?? (root => new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace);
    }

    private sealed record Item(string Stem, string Tent, string LightDay, IReadOnlyList<string> Names);

    private sealed record Plan(IReadOnlyList<Item> Items, IReadOnlyList<string> Orphans,
        IReadOnlyList<string> Problems, IReadOnlyDictionary<string, long> Sizes);

    public SyncSummary Run(bool dryRun, Action<string>? log = null)
    {
        log ??= _ => { };
        var summary = new SyncSummary();
        var plan = ReadOutbox();
        summary.Errors.AddRange(plan.Problems);
        summary.Waiting = plan.Items.Count;

        if (!dryRun)
        {
            CheckSpace(plan);
        }

        var wanted = plan.Items.SelectMany(item => item.Names).Concat(plan.Orphans).ToList();
        var hashes = wanted.Count > 0 ? _remote.Sha256(wanted) : new Dictionary<string, string>();

        CheckConflicts(plan, hashes);

        if (!dryRun)
        {
            DeleteStaleParts();
        }

        foreach (var item in plan.Items)
        {
            var folder = ArchiveFolder(item);
            try
            {
                foreach (var name in item.Names)
                {
                    BringOver(folder, name, HashOf(name, hashes), summary, dryRun, log);
                }
            }
            catch (Exception error) when (error is (SyncException and not SyncConflictException)
                                              or IOException or UnauthorizedAccessException)
            {
                summary.Errors.Add($"{item.Stem}: {error.Message}; left on the Pi");
                continue;
            }

            // Every file of the record is in the archive with a matching hash: the Pi's copy can
            // go. JSON first, so an interruption leaves a harmless orphan photo, never a record
            // pointing at a photo that is gone.
            if (dryRun)
            {
                summary.Would.Add($"delete {string.Join(", ", item.Names)} from the Pi");
            }
            else
            {
                _remote.Delete([.. item.Names.Reverse()]);
                summary.Deleted++;
                log($"  deleted from the Pi: {item.Stem}");
            }
        }

        foreach (var name in plan.Orphans)
        {
            RemoveOrphan(name, hashes, summary, dryRun, log);
        }
        return summary;
    }

    private Plan ReadOutbox()
    {
        var files = _remote.ListFiles();
        var names = files.Keys
            .Where(name => RemoteNames.IsSafeName(name)
                           && !name.EndsWith(".part", StringComparison.Ordinal)
                           && !name.EndsWith(".tmp", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
        var problems = files.Keys.Where(name => !RemoteNames.IsSafeName(name))
            .Order(StringComparer.Ordinal)
            .Select(name => $"{name}: odd file name, left alone")
            .ToList();

        var items = new List<Item>();
        var claimed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var json in names.Where(n => n.EndsWith(".json", StringComparison.Ordinal))
                     .Order(StringComparer.Ordinal))
        {
            var stem = json[..^5];
            (string Tent, string LightDay, string Status) record;
            try
            {
                record = ParseRecord(stem, _remote.Read(json));
            }
            catch (SyncException error)
            {
                problems.Add($"{json}: {error.Message}; left on the Pi");
                continue;
            }
            List<string> move = [json];
            if (record.Status == "ok")
            {
                var photo = stem + ".jpg";
                if (!names.Contains(photo))
                {
                    problems.Add($"{json}: its photo is not on the Pi; left alone");
                    continue;
                }
                move.Insert(0, photo);
                claimed.Add(photo);
            }
            items.Add(new Item(stem, record.Tent, record.LightDay, move));
        }

        var orphans = names.Where(n => n.EndsWith(".jpg", StringComparison.Ordinal) && !claimed.Contains(n))
            .Order(StringComparer.Ordinal)
            .ToList();
        return new Plan(items, orphans, problems, files);
    }

    /// <summary>Checks a record from the Pi. It chooses the archive path, so its parts are checked first.</summary>
    private static (string Tent, string LightDay, string Status) ParseRecord(string stem, byte[] raw)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(raw.AsMemory(raw is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0));
        }
        catch (JsonException error)
        {
            throw new SyncException($"{stem}.json is not valid JSON ({error.Message})", error);
        }

        using (document)
        {
            var record = document.RootElement;
            if (record.ValueKind != JsonValueKind.Object)
            {
                throw new SyncException($"{stem}.json is not a JSON object");
            }

            string Text(string key) =>
                record.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()!
                    : throw new SyncException($"{stem}.json is missing {key}");

            var photoId = Text("photo_id");
            var tent = Text("tent_id");
            var lightDay = Text("light_day");
            var status = Text("status");
            if (photoId != stem)
            {
                throw new SyncException($"{stem}.json has photo_id '{photoId}'");
            }
            if (!RemoteNames.IsSafePathPart(tent) || !RemoteNames.IsDay(lightDay))
            {
                throw new SyncException($"{stem}.json has an unusable tent_id or light_day");
            }
            if (status == "ok")
            {
                var file = record.TryGetProperty("file", out var value) ? value.ToString() : "";
                if (file != stem + ".jpg")
                {
                    throw new SyncException($"{stem}.json names the wrong photo file '{file}'");
                }
            }
            return (tent, lightDay, status);
        }
    }

    private void CheckSpace(Plan plan)
    {
        var needed = plan.Items.SelectMany(item => item.Names).Sum(name => plan.Sizes.GetValueOrDefault(name));
        var free = _freeBytes(_folder.Root);
        if (needed + FreeMargin > free)
        {
            throw new SyncException($"not enough space on the drive: need {needed / 1048576.0:0} MB plus a "
                                    + $"1 GB margin, {free / 1048576.0:0} MB free");
        }
    }

    /// <summary>
    /// Looks at every file before anything is copied or deleted, so a conflict stops the run
    /// with both sides exactly as they were.
    /// </summary>
    private void CheckConflicts(Plan plan, IReadOnlyDictionary<string, string> hashes)
    {
        foreach (var item in plan.Items)
        {
            foreach (var name in item.Names)
            {
                var destination = Path.Combine(ArchiveFolder(item), name);
                if (File.Exists(destination) && hashes.TryGetValue(name, out var hash) && Sha256(destination) != hash)
                {
                    throw Conflict(destination, name);
                }
            }
        }
    }

    private void BringOver(string folder, string name, string remoteHash, SyncSummary summary, bool dryRun,
        Action<string> log)
    {
        var destination = Path.Combine(folder, name);
        if (File.Exists(destination))
        {
            if (Sha256(destination) != remoteHash)
            {
                throw Conflict(destination, name);
            }
            summary.Skipped++;
            log($"  already archived: {name}");
            return;
        }
        if (dryRun)
        {
            summary.Would.Add($"copy {name} to {folder}");
            return;
        }

        Directory.CreateDirectory(folder);
        var part = destination + ".part";
        _remote.Fetch(name, part);
        summary.Copied++;
        if (Sha256(part) != remoteHash)
        {
            File.Delete(part);
            throw new SyncException($"{name} did not verify after copying");
        }
        FlushToDisk(part);
        File.Move(part, destination);
        summary.Verified++;
        log($"  copied and verified: {name}");
    }

    private void RemoveOrphan(string name, IReadOnlyDictionary<string, string> hashes, SyncSummary summary,
        bool dryRun, Action<string> log)
    {
        var archived = Ingest.Archive.Files(_folder, name).FirstOrDefault(entry => entry.Name == name);
        if (archived is null || !hashes.TryGetValue(name, out var hash) || Sha256(archived.FullPath) != hash)
        {
            summary.Errors.Add($"{name}: photo without a record and not archived; left on the Pi");
        }
        else if (dryRun)
        {
            summary.Would.Add($"delete {name} from the Pi (already archived)");
        }
        else
        {
            _remote.Delete([name]);
            summary.Deleted++;
            log($"  deleted leftover photo from the Pi: {name}");
        }
    }

    /// <summary>Files left by an interrupted run; the Pi still has each original.</summary>
    private void DeleteStaleParts()
    {
        foreach (var stale in Ingest.Archive.Files(_folder, ".part").ToList())
        {
            File.Delete(stale.FullPath);
        }
    }

    private string ArchiveFolder(Item item) => Path.Combine(_folder.Archive, item.Tent, item.LightDay);

    private static string HashOf(string name, IReadOnlyDictionary<string, string> hashes) =>
        hashes.TryGetValue(name, out var hash) ? hash : throw new SyncException($"the Pi gave no hash for {name}");

    private static SyncConflictException Conflict(string destination, string name) => new(
        $"{destination} already exists with different content than the Pi's {name}. "
        + "Stopping; nothing was deleted from the Pi.");

    /// <summary>Makes sure the copy is on the drive itself before the original may be deleted.</summary>
    private static void FlushToDisk(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        stream.Flush(flushToDisk: true);
    }

    private static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
