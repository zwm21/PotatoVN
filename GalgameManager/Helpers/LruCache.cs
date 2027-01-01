namespace GalgameManager.Helpers;

internal sealed class LruCache<TKey, TValue> where TKey : notnull
{
    private sealed class Entry
    {
        public TKey Key { get; }
        public TValue Value { get; set; }

        public Entry(TKey key, TValue value)
        {
            Key = key;
            Value = value;
        }
    }

    private readonly int _capacity;
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _entries = new();
    private readonly LinkedList<Entry> _order = new();

    public LruCache(int capacity)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    public int Count => _entries.Count;

    public bool TryGet(TKey key, out TValue value)
    {
        if (!_entries.TryGetValue(key, out LinkedListNode<Entry>? node))
        {
            value = default!;
            return false;
        }

        _order.Remove(node);
        _order.AddFirst(node);
        value = node.Value.Value;
        return true;
    }

    public bool TryGetNoTouch(TKey key, out TValue value)
    {
        if (!_entries.TryGetValue(key, out LinkedListNode<Entry>? node))
        {
            value = default!;
            return false;
        }

        value = node.Value.Value;
        return true;
    }

    public void Touch(TKey key)
    {
        if (!_entries.TryGetValue(key, out LinkedListNode<Entry>? node)) return;
        _order.Remove(node);
        _order.AddFirst(node);
    }

    public void Add(TKey key, TValue value)
    {
        if (_entries.TryGetValue(key, out LinkedListNode<Entry>? existing))
        {
            existing.Value.Value = value;
            _order.Remove(existing);
            _order.AddFirst(existing);
            return;
        }

        if (_entries.Count >= _capacity)
        {
            LinkedListNode<Entry>? last = _order.Last;
            if (last is null) return;
            _order.RemoveLast();
            _entries.Remove(last.Value.Key);
        }

        Entry entry = new(key, value);
        _entries.Add(key, _order.AddFirst(entry));
    }

    public bool Remove(TKey key)
    {
        if (!_entries.TryGetValue(key, out LinkedListNode<Entry>? node)) return false;
        _order.Remove(node);
        _entries.Remove(key);
        return true;
    }

    public void Clear()
    {
        _entries.Clear();
        _order.Clear();
    }
}
