using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.TextMate;

namespace SourceGit.Views
{
    public class UpdateInfoView : TextEditor
    {
        protected override Type StyleKeyOverride => typeof(TextEditor);

        public UpdateInfoView() : base(new TextArea(), new TextDocument())
        {
            IsReadOnly = true;
            ShowLineNumbers = false;
            WordWrap = true;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;

            TextArea.TextView.Margin = new Thickness(4, 0);
            TextArea.TextView.Options.EnableHyperlinks = false;
            TextArea.TextView.Options.EnableEmailHyperlinks = false;
        }

        protected override void OnLoaded(RoutedEventArgs e)
        {
            base.OnLoaded(e);

            if (_textMate == null)
            {
                _textMate = Models.TextMateHelper.CreateForEditor(this);
                Models.TextMateHelper.SetGrammarByFileName(_textMate, "README.md");
            }
        }

        protected override void OnUnloaded(RoutedEventArgs e)
        {
            base.OnUnloaded(e);

            if (_textMate != null)
            {
                _textMate.Dispose();
                _textMate = null;
            }

            GC.Collect();
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);

            if (DataContext is Models.Version ver)
                Text = ver.Body;
        }

        private TextMate.Installation _textMate = null;
    }

    public partial class SelfUpdate : ChromelessWindow
    {
        public SelfUpdate()
        {
            CloseOnESC = true;
            InitializeComponent();
        }

        private void CloseWindow(object _1, RoutedEventArgs _2)
        {
            Close();
        }

        // 下载并验证当前架构的更新，关闭窗口即延后安装。
        private async void DownloadUpdate(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (DataContext is not ViewModels.SelfUpdate { Data: Models.Version version } vm)
                return;

            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
            {
                Native.OS.OpenBrowser($"{Models.UpdatePackage.Releases}/latest");
                return;
            }

            vm.Data = new Models.UpdateProgress();
            try
            {
                var json = await Models.UpdatePackage.Client.GetStringAsync(Models.UpdatePackage.Latest);
                if (Models.UpdatePackage.Parse(json).Tag != version.TagName)
                    throw new InvalidOperationException("版本已变化，请重新检查更新。");
                await Models.UpdatePackage.Download(json);
                vm.Data = new Models.UpdateReady();
            }
            catch (Exception ex)
            {
                vm.Data = new Models.SelfUpdateFailed(ex);
            }
        }

        // 启动助手后按正常关闭流程保存工作区。
        private void InstallUpdate(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            try
            {
                Models.UpdatePackage.Launch(false);
                Close();
                App.Quit(0);
            }
            catch (Exception ex)
            {
                if (DataContext is ViewModels.SelfUpdate vm)
                    vm.Data = new Models.SelfUpdateFailed(ex);
            }
        }

        private void IgnoreThisVersion(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: Models.Version ver })
                ViewModels.Preferences.Instance.IgnoreUpdateTag = ver.TagName;

            Close();
            e.Handled = true;
        }
    }
}
