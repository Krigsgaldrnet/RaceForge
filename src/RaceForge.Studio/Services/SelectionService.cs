using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

public sealed class SelectionService
{
    public SelectionState Current { get; private set; } = new();
    public event Action? Changed;

    public void Select(SelectionState state)
    {
        Current = state;
        Changed?.Invoke();
    }

    public void Clear() => Select(new SelectionState());
}
