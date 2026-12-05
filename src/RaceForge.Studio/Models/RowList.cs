using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace RaceForge.Studio.Models;

/// <summary>A list that can take thousands of rows at once with one change notice, so long lists fill fast.</summary>
public sealed class RowList<T> : ObservableCollection<T>
{
    public void AddRange(IEnumerable<T> items)
    {
        foreach (var item in items)
            Items.Add(item);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
