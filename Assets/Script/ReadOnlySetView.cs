using System.Collections.Generic;

// Read-only view of a static registry HashSet. foreach uses HashSet<T>.Enumerator (a struct),
// so per-frame/per-tick iteration does not box an enumerator the way IEnumerable<T> does.
// Iteration order and modification checks are those of the underlying HashSet.
public readonly struct ReadOnlySetView<T>
{
    private readonly HashSet<T> set;
    public ReadOnlySetView(HashSet<T> set) => this.set = set;
    public int Count => set.Count;
    public bool Contains(T item) => set.Contains(item);
    public HashSet<T>.Enumerator GetEnumerator() => set.GetEnumerator();
}
