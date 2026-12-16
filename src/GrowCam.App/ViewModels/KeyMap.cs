using System.Windows.Input;

namespace GrowCam.App.ViewModels;

/// <summary>The keys of the labeling screen, the same as the earlier browser tool's.</summary>
public static class KeyMap
{
    public static AppKey? Map(Key key, ModifierKeys modifiers)
    {
        // Shift is allowed so that "?" works; other combinations are left to Windows.
        if ((modifiers & ~ModifierKeys.Shift) != ModifierKeys.None)
        {
            return null;
        }
        return key switch
        {
            Key.H => AppKey.Healthy,
            Key.S => AppKey.Stressed,
            Key.U => AppKey.Unsure,
            Key.B => AppKey.Bad,
            Key.O => AppKey.OldDamage,
            Key.N => AppKey.Note,
            Key.Right or Key.Space => AppKey.Next,
            Key.Left => AppKey.Previous,
            Key.Z => AppKey.Undo,
            Key.D => AppKey.LabelDay,
            Key.I => AppKey.Context,
            Key.G => AppKey.Grid,
            Key.OemQuestion => AppKey.Guide,
            Key.Y => AppKey.Sync,
            Key.P => AppKey.Areas,
            Key.T => AppKey.Trends,
            Key.D1 or Key.NumPad1 => AppKey.Type1,
            Key.D2 or Key.NumPad2 => AppKey.Type2,
            Key.D3 or Key.NumPad3 => AppKey.Type3,
            Key.D4 or Key.NumPad4 => AppKey.Type4,
            Key.D5 or Key.NumPad5 => AppKey.Type5,
            Key.Escape => AppKey.Escape,
            _ => null,
        };
    }

    /// <summary>Whether holding the key down may repeat it. Labeling must not run on.</summary>
    public static bool Repeats(AppKey key) => key is AppKey.Next or AppKey.Previous;
}
