using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>The lists of a sheet that a plan has found anew.</summary>
internal static class SheetLists
{
    /// <summary>Notes that a list is replaced, when something in it is another object or stands in another place.</summary>
    public static void Note<T>(TrackedList<T> list, List<T> now, List<Action> changes)
    {
        var isSame = list.Count == now.Count;
        for (var i = 0; i < now.Count && isSame; i++)
        {
            isSame = typeof(T).IsValueType ? EqualityComparer<T>.Default.Equals(list[i], now[i]) : ReferenceEquals(list[i], now[i]);
        }

        if (!isSame)
        {
            changes.Add(() => list.Replace(now));
        }
    }
}
