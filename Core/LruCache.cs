using System;
using System.Collections.Generic;

namespace ClassSoftwareHub.Desktop.Core;

/// <summary>
/// 有上限的线程安全 LRU 缓存（2026-12-19，v1.3 清单 05）。
/// 供图标内存缓存等「读多写少、必须有上限」的场景使用；超出容量时淘汰最久未使用的项。
/// 纯 BCL 类型，不依赖 WinUI，可直接放进离线测试工程链接验证。
/// </summary>
public sealed class LruCache<TKey, TValue> where TKey : notnull
{
    private sealed class Entry
    {
        public TKey Key = default!;
        public TValue Value = default!;
    }

    private readonly object _gate = new();
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _map;
    private readonly LinkedList<Entry> _order = new();
    private readonly int _capacity;

    public LruCache(int capacity, IEqualityComparer<TKey>? comparer = null)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity), "容量必须大于 0");
        _capacity = capacity;
        _map = new Dictionary<TKey, LinkedListNode<Entry>>(comparer);
    }

    public int Capacity => _capacity;

    public int Count
    {
        get { lock (_gate) return _map.Count; }
    }

    public bool TryGet(TKey key, out TValue value)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node))
            {
                if (!ReferenceEquals(_order.First, node)) MoveToFront(node);
                value = node.Value.Value;
                return true;
            }
        }
        value = default!;
        return false;
    }

    public void Set(TKey key, TValue value)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                existing.Value.Value = value;
                if (!ReferenceEquals(_order.First, existing)) MoveToFront(existing);
                return;
            }

            var node = new LinkedListNode<Entry>(new Entry { Key = key, Value = value });
            _order.AddFirst(node);
            _map[key] = node;

            while (_map.Count > _capacity && _order.Last is { } last)
            {
                _order.RemoveLast();
                _map.Remove(last.Value.Key);
            }
        }
    }

    public bool Remove(TKey key)
    {
        lock (_gate)
        {
            if (!_map.TryGetValue(key, out var node)) return false;
            _order.Remove(node);
            _map.Remove(key);
            return true;
        }
    }

    /// <summary>删除所有满足条件的项，返回删除数量。</summary>
    public int RemoveWhere(Func<TKey, bool> predicate)
    {
        if (predicate is null) return 0;
        lock (_gate)
        {
            var victims = new List<TKey>();
            foreach (var kv in _map)
                if (predicate(kv.Key)) victims.Add(kv.Key);
            foreach (var key in victims)
            {
                if (!_map.TryGetValue(key, out var node)) continue;
                _order.Remove(node);
                _map.Remove(key);
            }
            return victims.Count;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _order.Clear();
        }
    }

    private void MoveToFront(LinkedListNode<Entry> node)
    {
        _order.Remove(node);
        _order.AddFirst(node);
    }
}
