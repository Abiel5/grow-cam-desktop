using GrowCam.Core.Data;
using GrowCam.Core.Settings;
using GrowCam.Core.Stats;

namespace GrowCam.Core.Labeling;

public enum PhotoFilter
{
    NeedsLabel,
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
    string? Note)
{
    public bool IsBad => Usable == LabelText.Bad;
    public bool IsDark => LightSeen == 0;
}

/// <summary>The photos of a list and how many still need a label.</summary>
public sealed record PhotoList(IReadOnlyList<PhotoView> Photos, int Left);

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
    private readonly Stack<UndoAction> _undo = new();

    public LabelingService(DataFolder folder) => _folder = folder;

    private abstract record UndoAction(IReadOnlyList<string> PhotoIds);

    private sealed record UndoLabels(IReadOnlyList<long> LabelIds, IReadOnlyList<string> PhotoIds)
        : UndoAction(PhotoIds);

    private sealed record UndoUsable(string PhotoId, string? Previous) : UndoAction([PhotoId]);

    public bool CanUndo => _undo.Count > 0;

    public PhotoList Photos(PhotoFilter filter = PhotoFilter.NeedsLabel, string? day = null)
    {
        CheckDay(day);
        using var dataset = Dataset.Open(_folder);
        var rows = filter switch
        {
            PhotoFilter.NeedsLabel => dataset.Photos.Queue(day),
            PhotoFilter.LikelyDark => dataset.Photos.Queue(day, darkOnly: true),
            PhotoFilter.Everything => dataset.Photos.Taken(day),
            _ => throw new ArgumentOutOfRangeException(nameof(filter)),
        };
        return new PhotoList([.. rows.Select(row => View(dataset, row))], dataset.Photos.Queue(day).Count);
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

    /// <summary>The same time of day on earlier days, to judge whether damage is new or spreading.</summary>
    public IReadOnlyList<Comparison> Compare(string photoId)
    {
        using var dataset = Dataset.Open(_folder);
        var photo = Row(dataset, photoId);
        var found = new List<Comparison>();
        foreach (var days in CompareDays)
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
        using var dataset = Dataset.Open(_folder);
        var photo = Row(dataset, photoId);
        var id = dataset.Labels.Add(photoId, kind, value);
        _undo.Push(new UndoLabels([id], [photoId]));
        return View(dataset, photo);
    }

    public PhotoView SetUsable(string photoId, string? value)
    {
        using var dataset = Dataset.Open(_folder);
        var previous = Row(dataset, photoId).Usable;
        dataset.Photos.SetUsable(photoId, value);
        _undo.Push(new UndoUsable(photoId, previous));
        return View(dataset, Row(dataset, photoId));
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
            _undo.Push(new UndoLabels(ids, photos));
        }
        return ids.Count;
    }

    /// <summary>Takes back the last change and returns the photos it touched.</summary>
    public IReadOnlyList<string> Undo()
    {
        if (!_undo.TryPeek(out var action))
        {
            throw new LabelingConflictException("nothing to undo");
        }
        using (var dataset = Dataset.Open(_folder))
        {
            switch (action)
            {
                case UndoLabels labels:
                    dataset.Labels.InTransaction(() =>
                    {
                        foreach (var id in labels.LabelIds)
                        {
                            dataset.Labels.Delete(id);
                        }
                    });
                    break;
                case UndoUsable usable:
                    dataset.Photos.SetUsable(usable.PhotoId, usable.Previous);
                    break;
            }
        }
        _undo.Pop(); // only now, so a busy database does not lose the step
        return action.PhotoIds;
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
            labels.GetValueOrDefault(LabelKind.Note));
    }
}
