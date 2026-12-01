using System.Collections.ObjectModel;

namespace Estoq.App.Services;

/// <summary>
/// Updates a bound collection to a new list of values with the fewest changes (remove what is gone, move what moved, insert what is new) instead of
/// Clear + Add. A search results dropdown fed this way never flashes empty between keystrokes: rows that stay keep their place, so the list resizes
/// once, smoothly (see AccordionMotion). Items are compared with Equals, so records match by value.
/// </summary>
public static class CollectionSync
{
    public static void SyncWith<T>(this ObservableCollection<T> target, IEnumerable<T> values)
    {
        var desired = values.ToList();
        for (var index = target.Count - 1; index >= 0; index--)
        {
            if (!desired.Contains(target[index]))
            {
                target.RemoveAt(index);
            }
        }

        for (var index = 0; index < desired.Count; index++)
        {
            if (index < target.Count && Equals(target[index], desired[index]))
            {
                continue;
            }

            var current = -1;
            for (var scan = index + 1; scan < target.Count; scan++)
            {
                if (Equals(target[scan], desired[index]))
                {
                    current = scan;
                    break;
                }
            }

            if (current >= 0)
            {
                target.Move(current, index);
            }
            else
            {
                target.Insert(index, desired[index]);
            }
        }

        while (target.Count > desired.Count)
        {
            target.RemoveAt(target.Count - 1);
        }
    }
}
