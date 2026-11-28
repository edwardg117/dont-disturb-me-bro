namespace DndTray.Core;

/// <summary>Passes a value through only when it differs from the previous one.</summary>
public class EdgeTrigger
{
    private bool? _last;

    /// <returns><paramref name="value"/> on the first call or a change; otherwise <c>null</c>.</returns>
    public bool? Update(bool value)
    {
        if (_last == value)
        {
            return null;
        }

        _last = value;
        return value;
    }

    /// <summary>Forgets the last value so the next <see cref="Update"/> emits.</summary>
    public void Reset() => _last = null;
}
