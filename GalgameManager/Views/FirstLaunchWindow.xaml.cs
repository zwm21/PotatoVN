using GalgameManager.Helpers;
using GalgameManager.Services;
using Microsoft.UI.Xaml;

namespace GalgameManager.Views;

internal enum FirstLaunchAction
{
    Direct,
    Import,
    Cancel
}

public enum FirstLaunchResult
{
    StartDirectly,
    ImportSucceeded,
    Cancelled
}

public sealed partial class FirstLaunchWindow
{
    private TaskCompletionSource<FirstLaunchAction>? _choice;
    private bool _isBusy;
    private bool _allowClose;
    private bool _isClosed;

    public FirstLaunchWindow()
    {
        InitializeComponent();

        Title = "FirstLaunchWindow_Title".GetLocalized();
        TitleTextBlock.Text = "FirstLaunchWindow_Title".GetLocalized();
        DescriptionTextBlock.Text = "FirstLaunchWindow_Description".GetLocalized();
        HintTextBlock.Text = "FirstLaunchWindow_ImportHint".GetLocalized();
        DirectButton.Content = "FirstLaunchWindow_DirectButton".GetLocalized();
        ImportButton.Content = "FirstLaunchWindow_ImportButton".GetLocalized();
        CancelButton.Content = "FirstLaunchWindow_CancelButton".GetLocalized();
        ProgressTitleTextBlock.Text = "FullBackup_WindowTitle".GetLocalized();

        AppWindow.Closing += (_, args) =>
        {
            if (!_allowClose && (_isBusy || _choice is null)) args.Cancel = true;
        };
        Closed += (_, _) =>
        {
            _isClosed = true;
            TryCompleteChoice(FirstLaunchAction.Cancel);
        };
    }

    public Task<FirstLaunchResult> ShowAsync(
        Func<string, Action<string, string?>?, Task<FullBackupResult?>> restore)
    {
        ErrorTextBlock.Visibility = Visibility.Collapsed;
        _choice = CreateChoiceSource();
        Activate();
        return WaitForChoiceAsync(restore);
    }

    public void SetStarting()
    {
        if (_isClosed) return;
        _isBusy = true;
        ChoicePanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressRing.IsActive = true;
        ProgressTitleTextBlock.Text = "FirstLaunchWindow_Starting".GetLocalized();
        StatusTextBlock.Text = string.Empty;
    }

    public void CloseAfterStartup()
    {
        if (_isClosed) return;
        _allowClose = true;
        Close();
    }

    private async Task<FirstLaunchResult> WaitForChoiceAsync(
        Func<string, Action<string, string?>?, Task<FullBackupResult?>> restore)
    {
        while (true)
        {
            TaskCompletionSource<FirstLaunchAction> source = _choice ??= CreateChoiceSource();
            FirstLaunchAction choice = await source.Task;
            if (choice != FirstLaunchAction.Import)
                return choice == FirstLaunchAction.Direct
                    ? FirstLaunchResult.StartDirectly
                    : FirstLaunchResult.Cancelled;

            string? backupPath;
            try
            {
                backupPath = PickBackupFile();
            }
            catch (Exception e)
            {
                _choice = CreateChoiceSource();
                ShowError("SettingsPage_Other_FullRestore_Fail".GetLocalized(e.Message));
                continue;
            }

            if (backupPath is null)
            {
                _choice = CreateChoiceSource();
                continue;
            }

            if (!backupPath.EndsWith(FullBackupService.BackupFileExtension, StringComparison.OrdinalIgnoreCase))
            {
                _choice = CreateChoiceSource();
                ShowError("SettingsPage_Other_FullRestore_WrongFile".GetLocalized());
                continue;
            }

            SetBusy(true);
            ErrorTextBlock.Visibility = Visibility.Collapsed;
            FullBackupResult? result;
            try
            {
                result = await restore(backupPath, ReportProgress);
            }
            catch (Exception e)
            {
                result = FullBackupResult.Fail("SettingsPage_Other_FullRestore_Fail", e.Message);
            }

            if (result?.Success == true) return FirstLaunchResult.ImportSucceeded;

            SetBusy(false);
            _choice = CreateChoiceSource();
            ShowError(result?.GetLocalizedMessage() ?? "FirstLaunchWindow_ImportFailed".GetLocalized());
        }
    }

    private TaskCompletionSource<FirstLaunchAction> CreateChoiceSource()
    {
        SetBusy(false);
        return new TaskCompletionSource<FirstLaunchAction>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private bool TryCompleteChoice(FirstLaunchAction action)
    {
        TaskCompletionSource<FirstLaunchAction>? source = _choice;
        if (source is null) return false;
        _choice = null;
        return source.TrySetResult(action);
    }

    private void SetBusy(bool isBusy)
    {
        _isBusy = isBusy;
        ChoicePanel.Visibility = isBusy ? Visibility.Collapsed : Visibility.Visible;
        ProgressPanel.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
        ProgressRing.IsActive = isBusy;
    }

    private string? PickBackupFile()
    {
        using PvnFilePicker picker = new()
        {
            Title = "FirstLaunchWindow_SelectBackupTitle".GetLocalized(),
            Filters =
            [
                new PvnFilePicker.Filter
                {
                    Name = "SettingsPage_Other_FullRestore.Title".GetLocalized(),
                    Pattern = $"*{FullBackupService.BackupFileExtension}"
                }
            ]
        };
        nint owner = WinRT.Interop.WindowNative.GetWindowHandle(this);
        return picker.ShowDialog(owner) == PickerResult.OK ? picker.SelectedPath : null;
    }

    private void ReportProgress(string messageKey, string? messageArg)
    {
        if (_isClosed) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosed) return;
            ProgressTitleTextBlock.Text = "FullBackup_WindowTitle".GetLocalized();
            StatusTextBlock.Text = messageArg is null
                ? messageKey.GetLocalized()
                : messageKey.GetLocalized(messageArg);
        });
    }

    private void ShowError(string message)
    {
        ErrorTextBlock.Text = message;
        ErrorTextBlock.Visibility = Visibility.Visible;
    }

    private void DirectButton_Click(object sender, RoutedEventArgs e) =>
        TryCompleteChoice(FirstLaunchAction.Direct);

    private void ImportButton_Click(object sender, RoutedEventArgs e) =>
        TryCompleteChoice(FirstLaunchAction.Import);

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _allowClose = true;
        TryCompleteChoice(FirstLaunchAction.Cancel);
        Close();
    }
}
