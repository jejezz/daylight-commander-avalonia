using System.Collections.ObjectModel;

namespace DaylightCommander.Services;

/// <summary>화면에 물린 목록을 통째로 바꾸지 않고, 달라진 줄만 끼우고 뺀다 (보던 스크롤 자리와 선택이 남는다).</summary>
public static class ListPatch
{
    /// <summary>이보다 많이 달라졌으면 한 줄씩 고치는 것보다 통째로 바꾸는 편이 빠르다.</summary>
    public const int MaxChanges = 500;

    /// <summary>
    /// <paramref name="current"/>를 <paramref name="target"/>과 같게 만든다. 같은 줄인지는 객체가 같은지로 본다.
    /// 많이 달라졌거나 남는 줄끼리 순서가 바뀌었으면 아무것도 고치지 않고 false.
    /// </summary>
    public static bool TryApply<T>(ObservableCollection<T> current, IReadOnlyList<T> target) where T : class
    {
        var wanted = new HashSet<T>(target, ReferenceEqualityComparer.Instance);
        var kept = current.Where(wanted.Contains).ToList();
        var removed = current.Count - kept.Count;
        var added = target.Count - kept.Count;
        if (removed + added > MaxChanges) return false;

        var k = 0; // 남는 줄이 target에서도 같은 순서로 나오는가
        foreach (var item in target)
            if (k < kept.Count && ReferenceEquals(item, kept[k])) k++;
        if (k < kept.Count) return false;

        for (var i = current.Count - 1; i >= 0 && removed > 0; i--)
            if (!wanted.Contains(current[i])) { current.RemoveAt(i); removed--; }
        for (var i = 0; i < target.Count; i++)
            if (i >= current.Count || !ReferenceEquals(current[i], target[i])) current.Insert(i, target[i]);
        return true;
    }
}
