using System;
using System.Collections.Generic;

namespace SourceGit.Models
{
    public sealed record HistoryAuthor(string Name, string Email)
    {
        public string Key => string.IsNullOrEmpty(Email) ? "name:" + Name : Email;

        // 与历史列表一致，按原始作者而非提交者筛选。
        public static HistoryAuthor From(User author) => new(author.Name, author.Email);
    }

    public sealed class AuthorHistory
    {
        public AuthorHistory(IEnumerable<HistoryAuthor> authors, int limit, bool firstParent)
        {
            foreach (var author in authors)
                _keys.Add(author.Key);
            _remaining = limit;
            _firstParent = firstParent;
        }

        // 读取时折叠未命中的普通提交，只保留尚未解析的边，避免稀疏作者占用整库内存。
        public bool Visit(Commit commit, List<Commit> candidates)
        {
            if (_merged.Remove(commit.SHA))
                commit.IsMerged = true;
            if (commit.IsMerged)
                _merged.UnionWith(commit.Parents);

            commit.IsAuthorContext = !_keys.Contains(HistoryAuthor.From(commit.Author).Key);
            _pending.Remove(commit.SHA, out var edges);
            if (commit.IsAuthorContext && (_firstParent || commit.Parents.Count <= 1))
            {
                if (edges != null && commit.Parents.Count > 0)
                {
                    var next = commit.Parents[0];
                    if (_pending.TryGetValue(next, out var existing))
                        existing.AddRange(edges);
                    else
                        _pending[next] = edges;
                }
                return false;
            }

            if (edges != null)
            {
                foreach (var (parents, index) in edges)
                    parents[index] = commit.SHA;
            }

            candidates.Add(commit);
            commit.DisplayParents = new List<string>(commit.Parents);
            for (var i = 0; i < commit.Parents.Count; i++)
            {
                var parent = commit.Parents[i];
                if (!_pending.TryGetValue(parent, out var waiting))
                    _pending[parent] = waiting = [];
                waiting.Add((commit.DisplayParents, i));
                if (_firstParent)
                    break;
            }

            return !commit.IsAuthorContext && --_remaining == 0;
        }

        // Git 按子提交在前的顺序返回。反向折叠隐藏路径，只保留连接不同可见祖先的合并点。
        public List<Commit> Project(List<Commit> commits)
        {
            var nearest = new Dictionary<string, string>();
            var visible = new List<Commit>();
            for (var i = commits.Count - 1; i >= 0; i--)
            {
                var commit = commits[i];
                var parents = new List<string>();
                foreach (var hash in commit.DisplayParents)
                {
                    if (nearest.TryGetValue(hash, out var target) && !parents.Contains(target))
                        parents.Add(target);
                    if (_firstParent)
                        break;
                }

                if (commit.IsAuthorContext && parents.Count < 2)
                {
                    if (parents.Count == 1)
                        nearest[commit.SHA] = parents[0];
                    continue;
                }

                commit.DisplayParents = parents;
                nearest[commit.SHA] = commit.SHA;
                visible.Add(commit);
            }
            visible.Reverse();
            return visible;
        }

        private readonly Dictionary<string, List<(List<string> Parents, int Index)>> _pending = new();
        private readonly HashSet<string> _merged = [];
        private readonly HashSet<string> _keys = new(StringComparer.OrdinalIgnoreCase);
        private readonly bool _firstParent;
        private int _remaining;
    }
}
