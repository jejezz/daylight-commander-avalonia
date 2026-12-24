using System.Collections.ObjectModel;
using DaylightCommander.Services;

namespace DaylightCommander.Services.Tests;

public class ListPatchTests
{
    sealed class Row(string name) { public override string ToString() => name; }

    static readonly Row A = new("a"), B = new("b"), C = new("c"), D = new("d"), E = new("e");

    [Fact]
    public void 달라진_줄만_끼우고_뺀다()
    {
        var list = new ObservableCollection<Row> { A, B, D };
        var changes = 0;
        list.CollectionChanged += (_, _) => changes++;
        Assert.True(ListPatch.TryApply(list, [A, C, D, E]));
        Assert.Equal([A, C, D, E], list);
        Assert.Equal(3, changes); // B 빼기, C·E 끼우기
    }

    [Fact]
    public void 빈_목록과도_오간다()
    {
        var list = new ObservableCollection<Row>();
        Assert.True(ListPatch.TryApply(list, [A, B]));
        Assert.Equal([A, B], list);
        Assert.True(ListPatch.TryApply(list, []));
        Assert.Empty(list);
    }

    [Fact]
    public void 남는_줄의_순서가_바뀌면_고치지_않는다()
    {
        var list = new ObservableCollection<Row> { A, B, C };
        Assert.False(ListPatch.TryApply(list, [C, A, B]));
        Assert.Equal([A, B, C], list);
    }

    [Fact]
    public void 너무_많이_달라지면_고치지_않는다()
    {
        var list = new ObservableCollection<Row> { A };
        Assert.False(ListPatch.TryApply(list, [A, .. Enumerable.Range(0, ListPatch.MaxChanges + 1).Select(i => new Row($"{i}"))]));
        Assert.Equal([A], list);
    }
}
