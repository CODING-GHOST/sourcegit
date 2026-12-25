using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public class Statistics : ObservableObject
    {
        public bool IsLoading
        {
            get => _isLoading;
            private set => SetProperty(ref _isLoading, value);
        }

        public List<Models.Branch> Branches
        {
            get => _branches;
            private set => SetProperty(ref _branches, value);
        }

        public Models.Branch SelectedBranch
        {
            get => _selectedBranch;
            set
            {
                if (SetProperty(ref _selectedBranch, value))
                    LoadStatistics();
            }
        }

        public Models.StatisticsMode ViewMode
        {
            get => _viewMode;
            set
            {
                var wasCustom = IsCustom;
                if (!SetProperty(ref _viewMode, value))
                    return;

                OnPropertyChanged(nameof(IsCustom));
                if (wasCustom != IsCustom)
                    LoadStatistics();
                else
                    RefreshReport();
            }
        }

        public bool IsCustom => ViewMode == Models.StatisticsMode.Custom;

        public DateTime? StartDate
        {
            get => _start;
            set => SetRange(value?.Date, _end, true);
        }

        public DateTime? EndDate
        {
            get => _end;
            set => SetRange(_start, value?.Date, false);
        }

        // 跨窗口记忆最后一次选择，日期交叉时同步调整另一端。
        private void SetRange(DateTime? start, DateTime? end, bool fromStart)
        {
            if (start.HasValue && end.HasValue && start.Value.Year > 1 && end.Value < DateTime.MaxValue.Date)
            {
                if (start > end)
                {
                    if (fromStart)
                        end = start;
                    else
                        start = end;
                }

                if (end < DateTime.MaxValue.Date && start.Value.Year > 1 && (_start != start || _end != end))
                {
                    s_range = (_start, _end) = (start.Value, end.Value);
                    if (IsCustom)
                        LoadStatistics();
                }
            }
            OnPropertyChanged(nameof(StartDate));
            OnPropertyChanged(nameof(EndDate));
        }

        public Models.StatisticsReport SelectedReport
        {
            get => _selectedReport;
            private set => SetProperty(ref _selectedReport, value);
        }

        public Models.StatisticsAuthor SelectedAuthor
        {
            get => _selectedAuthor;
        }

        public Models.StatisticsSamples Samples
        {
            get => _samples;
            private set => SetProperty(ref _samples, value);
        }

        public Statistics(string repo)
        {
            _repo = repo;
            (_start, _end) = s_range ?? (DateTime.Today.AddMonths(-1), DateTime.Today);
            LoadBranches();
            LoadStatistics();
        }

        public void ChangeAuthor(Models.StatisticsAuthor author)
        {
            if (SelectedReport == null || author == _selectedAuthor)
                return;

            _selectedAuthor = author;
            Samples = SelectedReport.GetSamples(author);
        }

        private void LoadBranches()
        {
            Task.Run(async () =>
            {
                var branches = await new Commands.QueryBranches(_repo)
                    .GetResultAsync()
                    .ConfigureAwait(false);

                branches.Insert(0, _selectedBranch);
                Dispatcher.UIThread.Post(() => Branches = branches);
            });
        }

        private void LoadStatistics()
        {
            IsLoading = true;
            var request = ++_request;
            var command = new Commands.Statistics(_repo, 200000, _selectedBranch,
                IsCustom ? _start : default, IsCustom ? _end : default);

            Task.Run(async () =>
            {
                var result = await command
                    .ReadAsync()
                    .ConfigureAwait(false);

                Dispatcher.UIThread.Post(() =>
                {
                    if (request != _request)
                        return;

                    _data = result;
                    RefreshReport();
                    IsLoading = false;
                });
            });
        }

        private void RefreshReport()
        {
            if (_data == null || (IsCustom != (_data.Custom != null)))
                return;

            _selectedAuthor = null;
            SelectedReport = _viewMode switch
            {
                Models.StatisticsMode.Custom => _data.Custom,
                Models.StatisticsMode.All => _data.All,
                Models.StatisticsMode.ThisMonth => _data.Month,
                _ => _data.Week,
            };

            Samples = SelectedReport.GetSamples(null);
        }

        private static (DateTime, DateTime)? s_range;
        private DateTime _start;
        private DateTime _end;
        private int _request;
        private string _repo = null;
        private bool _isLoading = true;
        private List<Models.Branch> _branches = new List<Models.Branch>();
        private Models.Branch _selectedBranch = new Models.Branch() { Name = "--- (All)", IsLocal = true, FullName = "", Head = "---" }; // Fake branch to represent all branches
        private Models.Statistics _data = null;
        private Models.StatisticsMode _viewMode = Models.StatisticsMode.All;
        private Models.StatisticsReport _selectedReport = null;
        private Models.StatisticsAuthor _selectedAuthor = null;
        private Models.StatisticsSamples _samples = null;
    }
}
