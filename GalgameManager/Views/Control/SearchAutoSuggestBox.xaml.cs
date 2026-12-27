using System.Collections.ObjectModel;
using System.Windows.Input;
using DependencyPropertyGenerator;
using GalgameManager.Helpers;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views.Control
{
    [DependencyProperty<string>("SearchKey")]
    [DependencyProperty<ICommand>("SearchCommand")]
    [DependencyProperty<ICommand>("SearchSubmitCommand")]
    [DependencyProperty<ISearchSuggestionsProvider>("SearchSuggestionsProvider")]
    [DependencyProperty<string>("PlaceholderText")]
    public sealed partial class SearchAutoSuggestBox: UserControl
    {
        public SearchAutoSuggestBox()
        {
            InitializeComponent();
            SuggestBox.MinWidth = MinWidth;
            MinWidth = 250; //兼容老代码写死在XAML里的MinWidth
        }

        private const int SearchDelay = 500;

        public readonly ObservableCollection<string> SearchSuggestions = new();
        private CancellationTokenSource? _searchCts;
        private async void AutoSuggestBox_OnTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            _searchCts?.Cancel();
            _searchCts?.Dispose();
            _searchCts = null;

            if (string.IsNullOrEmpty(SearchKey))
            {
                SearchCommand?.Execute(SearchKey);
                SearchSuggestions.Clear();
                return;
            }

            _searchCts = new CancellationTokenSource();
            CancellationToken token = _searchCts.Token;
            _ = DebounceSearchCommand(token);

            //更新建议
            if(args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
            SearchSuggestions.Clear();

            if (SearchKey == string.Empty)return;

            if (SearchSuggestionsProvider != null &&
                await SearchSuggestionsProvider.GetSearchSuggestionsAsync(SearchKey) is {} result &&
                !token.IsCancellationRequested)
            {
                foreach (var suggestion in result)
                    SearchSuggestions.Add(suggestion);
            }
        }

        private async Task DebounceSearchCommand(CancellationToken token)
        {
            try
            {
                await Task.Delay(SearchDelay, token);
                if (!token.IsCancellationRequested)
                    SearchCommand?.Execute(SearchKey);
            }
            catch (TaskCanceledException) { }
        }

        private void AutoSuggestBox_OnQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            _searchCts?.Cancel();
            _searchCts?.Dispose();
            _searchCts = null;

            // 更新 SearchKey 为用户提交的查询或选择的建议
            if (args.ChosenSuggestion != null)
            {
                // 如果是从建议中选择的项目
                SearchKey = args.ChosenSuggestion.ToString();
            }
            else
            {
                // 如果是直接提交的查询文本
                SearchKey = args.QueryText;
            }

            if (string.IsNullOrEmpty(SearchKey)) return;

            // 执行搜索命令
            SearchCommand?.Execute(SearchKey);
            SearchSubmitCommand?.Execute(SearchKey);
        }
    }
}

public interface ISearchSuggestionsProvider
{
    public Task<IEnumerable<string>?> GetSearchSuggestionsAsync(string key);
}
