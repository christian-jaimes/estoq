namespace Estoq.Core.Feedback;

public enum SaveState
{
    /// <summary>Nothing to report: the button shows its normal label.</summary>
    Idle,

    /// <summary>A save is running: the button shows a spinner (after the loading delay) and ignores clicks.</summary>
    Saving,

    /// <summary>The save worked: the button shows a check and "Saved" until the next edit.</summary>
    Saved,
}

/// <summary>
/// The life of a save button (ui-implementation.md, "Save feedback"): Idle, Saving, Saved. An edit after a save, or a failed save, goes back to Idle.
/// </summary>
public sealed class SaveStateMachine
{
    public SaveState State { get; private set; }

    public bool IsSaving => State == SaveState.Saving;

    public bool IsSaved => State == SaveState.Saved;

    public event EventHandler? Changed;

    /// <summary>Starts a save. Returns false (and changes nothing) when one is already running.</summary>
    public bool Begin()
    {
        if (State == SaveState.Saving)
        {
            return false;
        }

        Set(SaveState.Saving);
        return true;
    }

    /// <summary>The save worked.</summary>
    public void Succeed()
    {
        if (State == SaveState.Saving)
        {
            Set(SaveState.Saved);
        }
    }

    /// <summary>The save failed: the button goes back to its label so the person can try again.</summary>
    public void Fail()
    {
        if (State == SaveState.Saving)
        {
            Set(SaveState.Idle);
        }
    }

    /// <summary>The person changed something: a Saved check no longer applies. A running save is not interrupted.</summary>
    public void Edit()
    {
        if (State == SaveState.Saved)
        {
            Set(SaveState.Idle);
        }
    }

    public void Reset() => Set(SaveState.Idle);

    private void Set(SaveState state)
    {
        if (State == state)
        {
            return;
        }

        State = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
