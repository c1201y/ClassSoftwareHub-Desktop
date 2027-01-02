using System;
using System.Collections.Generic;
using System.Linq;

namespace ClassSoftwareHub.Desktop.Core;

internal static class NumberDraw
{
    // 先在没有屏蔽项的候选序号上抽样，再映射回原号码。只存已抽号码和 k 个交换位置。
    internal static List<int>? Draw(int low, int size, int k, IEnumerable<int>? used, Func<int, int> next)
    {
        if (size <= 0 || k > size || (long)low + size - 1 > int.MaxValue) return null;
        if (k <= 0) return new();

        int[] blocked = used is null ? [] : used.Where(n => n >= low && (long)n - low < size)
            .Select(n => n - low).Distinct().Order().ToArray();
        var available = size - blocked.Length;
        if (k > available) return null;

        var swaps = new Dictionary<int, int>();
        var result = new List<int>(k);
        for (int i = 0; i < k; i++)
        {
            int j = i + next(available - i);
            var rank = swaps.GetValueOrDefault(j, j);
            result.Add(checked(low + UnblockedOffset(rank, blocked)));
            swaps[j] = swaps.GetValueOrDefault(i, i);
        }
        return result;
    }

    // blocked[i] - i 表示该屏蔽项之前有多少可选号码。
    // 找到 <= rank 的最后一项，跳过此前所有屏蔽项，保持候选原始顺序和均匀性。
    private static int UnblockedOffset(int rank, int[] blocked)
    {
        int left = 0, right = blocked.Length;
        while (left < right)
        {
            int middle = left + (right - left) / 2;
            if (blocked[middle] - middle <= rank) left = middle + 1;
            else right = middle;
        }
        return rank + left;
    }
}
