using GrowCam.Core.Data;
using GrowCam.Core.Settings;

namespace GrowCam.Core.Measuring;

/// <summary>Drawing and removing plant areas on a photo.</summary>
public static class PlantAreas
{
    /// <summary>The areas that apply to a photo.</summary>
    public static IReadOnlyList<PlantArea> Of(DataFolder folder, string photoId)
    {
        using var dataset = Dataset.Open(folder);
        var photo = Find(dataset, photoId);
        return dataset.Areas.InEffect(photo.TentId, photo.Ts);
    }

    /// <summary>
    /// Adds an area to the set that applies to the photo. With <paramref name="newSet"/>, or when no
    /// set applies yet, a new set starts at this photo: earlier photos keep the set they had.
    /// </summary>
    public static PlantArea Add(DataFolder folder, string photoId, BoxArea area, bool newSet = false)
    {
        using var dataset = Dataset.Open(folder);
        var photo = Find(dataset, photoId);
        var current = dataset.Areas.InEffect(photo.TentId, photo.Ts);
        var fromTs = newSet || current.Count == 0 ? photo.Ts : current[0].FromTs;
        var taken = fromTs == (current.Count > 0 ? current[0].FromTs : double.NaN)
            ? current.Select(a => a.Name).ToHashSet(StringComparer.Ordinal)
            : [];
        var number = 1;
        while (taken.Contains($"Plant {number}"))
        {
            number++;
        }
        return dataset.Areas.Add(photo.TentId, $"Plant {number}", area, fromTs);
    }

    /// <summary>Removes an area and its measurements.</summary>
    public static void Remove(DataFolder folder, long areaId)
    {
        using var dataset = Dataset.Open(folder);
        using var transaction = dataset.Connection.BeginTransaction();
        dataset.Areas.Delete(areaId);
        transaction.Commit();
    }

    private static Photo Find(Dataset dataset, string photoId) =>
        dataset.Photos.Find(photoId) ?? throw new GrowCamException($"no photo {photoId}");
}
