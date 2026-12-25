using System;
using System.Reflection;
using System.Text.Json.Serialization;

namespace SourceGit.Models
{
    public class Version
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("tag_name")]
        public string TagName { get; set; }

        [JsonPropertyName("published_at")]
        public DateTime PublishedAt { get; set; }

        [JsonPropertyName("body")]
        public string Body { get; set; }

        [JsonIgnore]
        public System.Version CurrentVersion { get; }

        [JsonIgnore]
        public string CurrentVersionStr => CurrentVersion.Build > 0 ? $"v{CurrentVersion.ToString(3)}" : $"v{CurrentVersion.Major}.{CurrentVersion.Minor:D2}";

        [JsonIgnore]
        public bool IsNewVersion
        {
            get
            {
                if (TagName is not { Length: > 1 } || TagName[0] != 'v' ||
                    !System.Version.TryParse(TagName[1..], out var releaseVersion))
                    return false;

                var normalized = new System.Version(releaseVersion.Major, releaseVersion.Minor,
                    Math.Max(releaseVersion.Build, 0), Math.Max(releaseVersion.Revision, 0));
                return CurrentVersion < normalized;
            }
        }

        [JsonIgnore]
        public string ReleaseDateStr => DateTimeFormat.Format(PublishedAt, true);

        public Version()
        {
            var assembly = Assembly.GetExecutingAssembly().GetName();
            CurrentVersion = assembly.Version ?? new System.Version();
        }
    }

    public class UpdateProgress;
    public class UpdateReady;
    public class AlreadyUpToDate;

    public class SelfUpdateFailed
    {
        public string Reason
        {
            get;
            private set;
        }

        public SelfUpdateFailed(Exception e)
        {
            if (e.InnerException is { } inner)
                Reason = inner.Message;
            else
                Reason = e.Message;
        }
    }
}
