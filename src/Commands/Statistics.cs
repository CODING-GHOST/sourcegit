using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public class Statistics : Command
    {
        public Statistics(string repo, int max, Models.Branch specBranch, DateTime start = default, DateTime end = default)
        {
            WorkingDirectory = repo;
            Context = repo;

            var builder = new StringBuilder();
            builder.Append("log --date-order ");
            _start = start;
            _end = end;
            if (end == default)
                builder.Append('-').Append(max);
            else
            {
                // 使用本地午夜作为边界，包含结束日全天，避免受总览提交数限制。
                var first = new DateTimeOffset(start).ToUnixTimeSeconds();
                var last = new DateTimeOffset(end.AddDays(1)).ToUnixTimeSeconds() - 1;
                builder.Append($"--since-as-filter=@{first} --until=@{last}");
            }
            builder.Append(" --format=%ct$%aN±%aE ");

            if (specBranch == null || string.IsNullOrEmpty(specBranch.FullName))
                builder.Append("--branches --remotes");
            else
                builder.Append(specBranch.FullName);

            Args = builder.ToString();
        }

        public async Task<Models.Statistics> ReadAsync()
        {
            var statistics = new Models.Statistics(_start, _end);
            var rs = await ReadToEndAsync().ConfigureAwait(false);
            if (!rs.IsSuccess)
                return statistics;

            var sr = new StringReader(rs.StdOut);
            while (sr.ReadLine() is { } line)
                ParseLine(statistics, line);

            statistics.Complete();
            return statistics;
        }

        private readonly DateTime _start;
        private readonly DateTime _end;

        private void ParseLine(Models.Statistics statistics, string line)
        {
            var parts = line.Split('$', 2);
            if (parts.Length == 2 && double.TryParse(parts[0], out var date))
                statistics.AddCommit(parts[1], date);
        }
    }
}
