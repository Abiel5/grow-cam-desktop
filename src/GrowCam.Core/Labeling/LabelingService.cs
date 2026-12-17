using GrowCam.Core.Data;
using GrowCam.Core.Settings;
using GrowCam.Core.Stats;

namespace GrowCam.Core.Labeling;

public enum PhotoFilter
{
    NeedsLabel,
    Labeled,
    LikelyDark,
    Everything,
}

/// <summary>A photo with its current labels, as the labeling screen shows it.</summary>
public sealed record PhotoView(
    string PhotoId,
    string TentId,
    double Ts,
    string LightDay,
    long? LightSeen,
    double? Brightness,
    string? File,
    string? Usable,
    string? Health,
    string? StressType,
    bool OldDamage,
    string? Note,
    IReadOnlyList<PhotoBox> Boxes)
{
    public bool IsBad => Usable == LabelText.Bad;
    public bool IsDark => LightSeen == 0;
}

/// <summary>The photos of a list, how many still need a label and how many are done.</summary>
public sealed record PhotoList(IReadOnlyList<PhotoView> Photos, int Left, int Done);

public sealed record Comparison(int DaysBack, PhotoView Photo);

/// <summary>A change that can no longer be made as asked: a stale count, or nothing to undo.</summary>
public sealed class LabelingConflictException(string message) : GrowCamException(message);

/// <summary>
/// The labeling rules, with undo. Each call opens the database and closes it again.
/// </summary>
public sealed class LabelingService
{
    public const double CompareToleranceSeconds = 2 * 3600;
    public static readonly IReadOnlyList<int> CompareDays = [1, 2, 3, 7];

    private readonly DataFolder _folder;
    private readonly Stack<UndoStep> _undo = new();

    public LabelingService(DataFolder folder) => _folder = folder;

    // One step: everything a single action changed, so that one undo takes it all back.
    private sealed record UndoStep(
        IReadOnlyList<long> Added,
        IReadOnlyList<LabelRow> Removed,
        IReadOnlyList<(string PhotoId, string? Previous)> Usable,
        IReadOnlyList<string> PhotoIds)
    {
        public IReadOnlyList<long> AddedBoxes { get; init; } = [];
        public IReadOnlyList<PhotoBox> RemovedBoxes { get; init; } = [];
    }

    public bool CanUndo => _undo.Count > 0;

    public PhotoList Photos(PhotoFilter filter = PhotoFilter.NeedsLabel, string? day = null)
    {
        CheckDay(day);
        using var dataset = Dataset.Open(_folder);
        var rows = filter switch
        {
            PhotoFilter.NeedsLabel => dataset.Photos.Queue(day),
            PhotoFilter.Labeled => dataset.Photos.Labeled(day),
            PhotoFilter.LikelyDark => dataset.Photos.Queue(day, darkOnly: true),
            PhotoFilter.Everything => dataset.Photos.Taken(day),
            _ => throw new ArgumentOutOfRangeException(nameof(filter)),
        };
        return new PhotoList([.. rows.Select(row => View(dataset, row))], dataset.Photos.Queue(day).Count,
            dataset.Photos.Labeled(day).Count);
    }

    /// <summary>How many photos still need a label, and how many are done.</summary>
    public (int Left, int Done) Counts(string? day = null)
    {
        CheckDay(day);
        using var dataset = Dataset.Open(_folder);
        return (dataset.Photos.Queue(day).Count, dataset.Photos.Labeled(day).Count);
    }

    public IReadOnlyList<DayStats> Days()
    {
        using var dataset = Dataset.Open(_folder);
        return DatasetStats.PerDay(dataset);
    }

    public PhotoView Photo(string photoId)
    {
        using var dataset = Dataset.Open(_folder);
        return View(dataset, Row(dataset, photoId));
    }

    /// <summary>
    /// The same time of day on earlier days, to judge whether damage is new or spreading. Days with
    /// no photo near that time are left out.
    /// </summary>
    public IReadOnlyList<Comparison> Compare(string photoId, IReadOnlyList<int>? daysBack = null)
    {
        using var dataset = Dataset.Open(_folder);
        var photo = Row(dataset, photoId);
        var found = new List<Comparison>();
        foreach (var days in (daysBack ?? CompareDays).Where(d => d > 0).Distinct().Order())
        {
            var near = dataset.Photos.Nearest(photo.TentId, photo.Ts - days * 86400, CompareToleranceSeconds);
            if (near is not null)
            {
                found.Add(new Comparison(days, View(dataset, near)));
            }
        }
        return found;
    }

    public PhotoView Label(string photoId, LabelKind kind, string value)
    {
        Apply([photoId], kind, value);
        return Photo(photoId);
    }

    public PhotoView SetUsable(string photoId, string? value)
    {
        SetUsable([photoId], value);
        return Photo(photoId);
    }

    /// <summary>
    /// Gives photos the same label, or with a null value takes that kind of label off. A photo
    /// that is no longer stressed also loses its stress type and stress boxes, and one that loses
    /// its old damage mark loses the old damage boxes. Photos already as asked are left alone,
    /// and one undo takes back the whole change.
    /// </summary>
    /// <returns>The photos that changed.</returns>
    public IReadOnlyList<string> Apply(IReadOnlyList<string> photoIds, LabelKind kind, string? value)
    {
        if (value is not null)
        {
            LabelText.CheckValue(kind, value);
        }
        var source = photoIds.Count > 1 ? LabelSource.Selected : LabelSource.Single;
        var added = new List<long>();
        var removed = new List<LabelRow>();
        var changed = new List<string>();
        var boxes = new List<PhotoBox>();

        using var dataset = Dataset.Open(_folder);
        dataset.Labels.InTransaction(() =>
        {
            foreach (var id in photoIds)
            {
                Row(dataset, id);
                var current = dataset.Labels.Current(id).GetValueOrDefault(kind);
                // Old damage that was never marked is already "no".
                if (current == value || (kind == LabelKind.OldDamage && current is null && value == LabelText.No))
                {
                    continue;
                }
                if (value is null)
                {
                    removed.AddRange(dataset.Labels.Remove(id, kind));
                }
                else
                {
                    added.Add(dataset.Labels.Add(id, kind, value, source));
                }
                if (kind == LabelKind.Health && value != LabelText.Stressed)
                {
                    removed.AddRange(dataset.Labels.Remove(id, LabelKind.StressType));
                    boxes.AddRange(RemoveBoxes(dataset, id, BoxKind.Stressed));
                }
                if (kind == LabelKind.OldDamage && value != LabelText.Yes)
                {
                    boxes.AddRange(RemoveBoxes(dataset, id, BoxKind.OldDamage));
                }
                changed.Add(id);
            }
        });
        if (changed.Count > 0)
        {
            _undo.Push(new UndoStep(added, removed, [], changed) { RemovedBoxes = boxes });
        }
        return changed;
    }

    /// <summary>
    /// Draws a box, and gives the photo the label that goes with it: stressed, or old damage.
    /// One undo takes back both.
    /// </summary>
    public PhotoView AddBox(string photoId, BoxKind kind, BoxArea area)
    {
        var (label, value) = kind == BoxKind.Stressed
            ? (LabelKind.Health, LabelText.Stressed)
            : (LabelKind.OldDamage, LabelText.Yes);
        var added = new List<long>();
        var boxes = new List<long>();

        using (var dataset = Dataset.Open(_folder))
        {
            dataset.Labels.InTransaction(() =>
            {
                Row(dataset, photoId);
                if (dataset.Labels.Current(photoId).GetValueOrDefault(label) != value)
                {
                    added.Add(dataset.Labels.Add(photoId, label, value));
                }
                boxes.Add(dataset.Boxes.Add(photoId, kind, area).Id);
            });
        }
        _undo.Push(new UndoStep(added, [], [], [photoId]) { AddedBoxes = boxes });
        return Photo(photoId);
    }

    /// <summary>Takes one box off a photo. The photo's labels stay as they are.</summary>
    public PhotoView RemoveBox(string photoId, long boxId)
    {
        using (var dataset = Dataset.Open(_folder))
        {
            var box = dataset.Boxes.Of(photoId).FirstOrDefault(b => b.Id == boxId)
                      ?? throw new GrowCamException("no such box");
            dataset.Boxes.Delete(box.Id);
            _undo.Push(new UndoStep([], [], [], [photoId]) { RemovedBoxes = [box] });
        }
        return Photo(photoId);
    }

    private static IReadOnlyList<PhotoBox> RemoveBoxes(Dataset dataset, string photoId, BoxKind kind)
    {
        var found = dataset.Boxes.Of(photoId).Where(box => box.Kind == kind).ToList();
        foreach (var box in found)
        {
            dataset.Boxes.Delete(box.Id);
        }
        return found;
    }

    /// <summary>Marks photos as bad or usable, as one step.</summary>
    /// <returns>The photos that changed.</returns>
    public IReadOnlyList<string> SetUsable(IReadOnlyList<string> photoIds, string? value)
    {
        var previous = new List<(string PhotoId, string? Previous)>();
        using var dataset = Dataset.Open(_folder);
        dataset.Labels.InTransaction(() =>
        {
            foreach (var id in photoIds)
            {
                var usable = Row(dataset, id).Usable;
                if (usable == value)
                {
                    continue;
                }
                dataset.Photos.SetUsable(id, value);
                previous.Add((id, usable));
            }
        });
        var changed = previous.Select(p => p.PhotoId).ToList();
        if (changed.Count > 0)
        {
            _undo.Push(new UndoStep([], [], previous, changed));
        }
        return changed;
    }

    /// <summary>How many photos labeling a whole day would change.</summary>
    public int BulkCount(string day)
    {
        using var dataset = Dataset.Open(_folder);
        return BulkRows(dataset, day).Count;
    }

    /// <summary>
    /// Gives every unlabeled, lit, usable photo of a light day the same health label. Refuses if
    /// the number of photos is no longer the one the user was shown.
    /// </summary>
    public int LabelDay(string day, string health, int expectedCount)
    {
        LabelText.CheckValue(LabelKind.Health, health);
        using var dataset = Dataset.Open(_folder);
        var ids = new List<long>();
        var photos = new List<string>();
        dataset.Labels.InTransaction(() =>
        {
            var rows = BulkRows(dataset, day);
            if (rows.Count != expectedCount)
            {
                throw new LabelingConflictException(
                    $"the count changed from {expectedCount} to {rows.Count}; nothing was labeled");
            }
            foreach (var row in rows)
            {
                ids.Add(dataset.Labels.Add(row.PhotoId, LabelKind.Health, health, LabelSource.BulkDay));
                photos.Add(row.PhotoId);
            }
        });
        if (ids.Count > 0)
        {
            _undo.Push(new UndoStep(ids, [], [], photos));
        }
        return ids.Count;
    }

    /// <summary>Takes back the last change and returns the photos it touched.</summary>
    public IReadOnlyList<string> Undo()
    {
        if (!_undo.TryPeek(out var step))
        {
            throw new LabelingConflictException("nothing to undo");
        }
        using (var dataset = Dataset.Open(_folder))
        {
            dataset.Labels.InTransaction(() =>
            {
                foreach (var id in step.Added)
                {
                    dataset.Labels.Delete(id);
                }
                foreach (var row in step.Removed)
                {
                    dataset.Labels.Restore(row);
                }
                foreach (var (photoId, usable) in step.Usable)
                {
                    dataset.Photos.SetUsable(photoId, usable);
                }
                foreach (var id in step.AddedBoxes)
                {
                    dataset.Boxes.Delete(id);
                }
                foreach (var box in step.RemovedBoxes)
                {
                    dataset.Boxes.Restore(box);
                }
            });
        }
        _undo.Pop(); // only now, so a busy database does not lose the step
        return step.PhotoIds;
    }

    private static IReadOnlyList<Photo> BulkRows(Dataset dataset, string day)
    {
        CheckDay(day ?? throw new GrowCamException("bad day"));
        // Likely-dark photos are never labeled in bulk.
        return [.. dataset.Photos.Queue(day).Where(photo => photo.LightSeen != 0)];
    }

    private static void CheckDay(string? day)
    {
        if (day is not null && !Sync.RemoteNames.IsDay(day))
        {
            throw new GrowCamException("bad day");
        }
    }

    private static Photo Row(Dataset dataset, string photoId) =>
        dataset.Photos.Find(photoId) ?? throw new GrowCamException("no such photo");

    private static PhotoView View(Dataset dataset, Photo photo)
    {
        var labels = dataset.Labels.Current(photo.PhotoId);
        return new PhotoView(photo.PhotoId, photo.TentId, photo.Ts, photo.LightDay, photo.LightSeen,
            photo.Brightness, photo.File, photo.Usable,
            labels.GetValueOrDefault(LabelKind.Health),
            labels.GetValueOrDefault(LabelKind.StressType),
            labels.GetValueOrDefault(LabelKind.OldDamage) == LabelText.Yes,
            labels.GetValueOrDefault(LabelKind.Note),
            dataset.Boxes.Of(photo.PhotoId));
    }
}
