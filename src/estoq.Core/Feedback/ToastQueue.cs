namespace Estoq.Core.Feedback;

public enum ToastKind
{
    Success,
    Info,
    Warning,
    Error,
}

/// <summary>One save toast. <see cref="Id"/> identifies it for dismissal.</summary>
public sealed record Toast(long Id, ToastKind Kind, string Message, TimeSpan Duration);

/// <summary>
/// The toasts on screen (ui-implementation.md, "Toasts"): newest last, at most <see cref="MaxVisible"/> (the oldest goes first), and the same
/// message shown again while it is still up renews that toast instead of stacking a copy. Timing is the UI's job; this only holds the list.
/// </summary>
public sealed class ToastQueue
{
    public const int MaxVisible = 3;

    public static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(4);

    /// <summary>Errors stay a little longer: they ask the person to do something.</summary>
    public static readonly TimeSpan ErrorDuration = TimeSpan.FromSeconds(7);

    private readonly List<Toast> _items = [];
    private long _nextId;

    public IReadOnlyList<Toast> Items => _items;

    public event EventHandler? Changed;

    public Toast Show(ToastKind kind, string message, TimeSpan? duration = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        var existing = _items.FindIndex(t => t.Kind == kind && t.Message == message);
        if (existing >= 0)
        {
            _items.RemoveAt(existing);
        }

        var toast = new Toast(++_nextId, kind, message, duration ?? (kind == ToastKind.Error ? ErrorDuration : DefaultDuration));
        _items.Add(toast);
        while (_items.Count > MaxVisible)
        {
            _items.RemoveAt(0);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return toast;
    }

    /// <summary>Removes one toast (its timer ran out or the person closed it). Unknown ids are ignored.</summary>
    public void Dismiss(long id)
    {
        if (_items.RemoveAll(t => t.Id == id) > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Removes every toast (sign-out).</summary>
    public void Clear()
    {
        if (_items.Count > 0)
        {
            _items.Clear();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
