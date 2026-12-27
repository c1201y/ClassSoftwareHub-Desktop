using System;
using System.Collections.Generic;
using System.Linq;

namespace ClassSoftwareHub.Desktop.Core.Dictionary;

/// <summary>收藏的一条单词，带收藏时间（按天展示、按时间检索）。</summary>
public sealed class FavoriteWord
{
    public string Word { get; set; } = "";
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.Now;
}

/// <summary>收藏夹节点：根收藏夹可挂二级子夹，二级子夹只放单词。</summary>
public sealed class FavoriteFolder
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public List<FavoriteFolder> Children { get; set; } = new();
    public List<FavoriteWord> Words { get; set; } = new();
}

/// <summary>
/// 收藏夹存档。默认收藏夹固定在最前；用户未自建收藏夹时，单词全部进默认收藏夹，
/// 并按 A→Z 排序、同时显示收藏日期，避免堆成一团。
/// </summary>
public sealed class DictionaryFavoritesRoot
{
    public const string DefaultId = "default";

    public List<FavoriteFolder> Folders { get; set; } = new();

    public FavoriteFolder EnsureDefault()
    {
        var def = Folders.FirstOrDefault(f => f.Id == DefaultId);
        if (def is null)
        {
            def = new FavoriteFolder { Id = DefaultId, Name = "默认收藏夹" };
            Folders.Insert(0, def);
        }
        return def;
    }

    /// <summary>按 Id 找一级或二级收藏夹。</summary>
    public FavoriteFolder? Find(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var f in Folders)
        {
            if (f.Id == id) return f;
            foreach (var c in f.Children)
                if (c.Id == id) return c;
        }
        return null;
    }

    /// <summary>判断某节点是不是二级收藏夹（两级封顶）。</summary>
    public bool IsChild(string id) => Folders.Any(f => f.Children.Any(c => c.Id == id));

    /// <summary>遍历所有收藏单词，返回所在夹与条目。</summary>
    public IEnumerable<(FavoriteFolder Folder, FavoriteWord Word)> AllWords()
    {
        foreach (var folder in Folders)
        {
            foreach (var w in folder.Words) yield return (folder, w);
            foreach (var child in folder.Children)
                foreach (var w in child.Words) yield return (child, w);
        }
    }

    public bool Contains(string word)
        => AllWords().Any(x => string.Equals(x.Word.Word, word, StringComparison.OrdinalIgnoreCase));

    /// <summary>收藏单词；已收藏则保持原位置与时间，不重复添加。</summary>
    public FavoriteWord? Add(string word, string? folderId = null)
    {
        var trimmed = (word ?? "").Trim();
        if (trimmed.Length == 0) return null;

        var existing = AllWords()
            .FirstOrDefault(x => string.Equals(x.Word.Word, trimmed, StringComparison.OrdinalIgnoreCase));
        if (existing.Word is not null) return existing.Word;

        var target = Find(folderId) ?? EnsureDefault();
        var item = new FavoriteWord { Word = trimmed, AddedAt = DateTimeOffset.Now };
        target.Words.Add(item);
        return item;
    }

    /// <summary>把单词收藏到指定夹；已收藏则移动过去并保留原收藏时间。</summary>
    public bool Move(string word, string? folderId = null)
    {
        var trimmed = (word ?? "").Trim();
        if (trimmed.Length == 0) return false;

        var target = Find(folderId) ?? EnsureDefault();
        var existing = AllWords()
            .FirstOrDefault(x => string.Equals(x.Word.Word, trimmed, StringComparison.OrdinalIgnoreCase));

        if (existing.Word is not null)
        {
            if (ReferenceEquals(existing.Folder, target)) return true;
            existing.Folder.Words.Remove(existing.Word);
            target.Words.Add(existing.Word);
            return true;
        }

        target.Words.Add(new FavoriteWord { Word = trimmed, AddedAt = DateTimeOffset.Now });
        return true;
    }

    /// <summary>取消收藏（跨所有收藏夹）。</summary>
    public bool Remove(string word)
    {
        var removed = false;
        foreach (var folder in Folders)
        {
            removed |= folder.Words.RemoveAll(w => string.Equals(w.Word, word, StringComparison.OrdinalIgnoreCase)) > 0;
            foreach (var child in folder.Children)
                removed |= child.Words.RemoveAll(w => string.Equals(w.Word, word, StringComparison.OrdinalIgnoreCase)) > 0;
        }
        return removed;
    }

    /// <summary>新建收藏夹；parentId 为空建一级，否则在对应一级夹下建二级（两级封顶）。</summary>
    public FavoriteFolder? AddFolder(string name, string? parentId = null)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) return null;

        var folder = new FavoriteFolder
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = trimmed,
            CreatedAt = DateTimeOffset.Now,
        };

        if (string.IsNullOrEmpty(parentId))
        {
            Folders.Add(folder);
            return folder;
        }

        var parent = Folders.FirstOrDefault(f => f.Id == parentId);
        if (parent is null || IsChild(parentId)) return null;   // 二级下面不再建三级
        parent.Children.Add(folder);
        return folder;
    }

    /// <summary>删除收藏夹及其子夹；默认收藏夹不可删。</summary>
    public bool DeleteFolder(string id)
    {
        if (id == DefaultId) return false;
        var root = Folders.FirstOrDefault(f => f.Id == id);
        if (root is not null) return Folders.Remove(root);

        foreach (var f in Folders)
            if (f.Children.RemoveAll(c => c.Id == id) > 0) return true;
        return false;
    }

    /// <summary>默认夹按 A→Z，自建夹按收藏时间倒序。</summary>
    public static IEnumerable<FavoriteWord> Ordered(FavoriteFolder folder, bool newestFirst = false)
    {
        if (folder.Id == DefaultId)
            return folder.Words.OrderBy(w => w.Word, StringComparer.OrdinalIgnoreCase);
        return newestFirst
            ? folder.Words.OrderByDescending(w => w.AddedAt)
            : folder.Words.OrderBy(w => w.AddedAt);
    }
}
