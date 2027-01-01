using System;
using System.Collections.Generic;
using System.Linq;

namespace ClassSoftwareHub.Desktop.Core;

internal static class NumberDraw
{
    // 仅交换需要的 k 个位置。映射保存与初始排列不同的值，避免为整个区间分配列表。
    internal static List<int>? Draw(int low, int size, int k, IEnumerable<int>? used, Func<int, int> next)
    {
        if (size <= 0 || k > size) return null;
        if (k <= 0) return new();
        if (used is not null)
        {
            var blocked = new HashSet<int>(used);
            if (blocked.Count > 0)
            {
                var pool = Enumerable.Range(low, size).Where(n => !blocked.Contains(n)).ToList();
                if (pool.Count < k) return null;
                for (int i = 0; i < k; i++)
                {
                    int j = i + next(pool.Count - i);
                    (pool[i], pool[j]) = (pool[j], pool[i]);
                }
                pool.RemoveRange(k, pool.Count - k);
                return pool;
            }
        }

        var swaps = new Dictionary<int, int>();
        var result = new List<int>(k);
        for (int i = 0; i < k; i++)
        {
            int j = i + next(size - i);
            result.Add(checked(low + swaps.GetValueOrDefault(j, j)));
            swaps[j] = swaps.GetValueOrDefault(i, i);
        }
        return result;
    }
}
