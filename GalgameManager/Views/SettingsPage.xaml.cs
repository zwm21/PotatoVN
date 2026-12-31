using System.Collections.Generic;
using GalgameManager.Helpers;
using GalgameManager.ViewModels;
using GalgameManager.Views.Control;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace GalgameManager.Views;

public sealed partial class SettingsPage : Page
{
    private readonly Dictionary<string, Border> _sectionCards = new();
    private readonly Dictionary<string, ToggleButton> _sectionNavButtons = new();
    private readonly string[] _sectionOrder =
    [
        "appearance", "download", "game", "library", "start", "notification", "other", "about",
    ];
    private bool _scrollSpySuppressed;

    public SettingsViewModel ViewModel
    {
        get;
    }

    public SettingsPage()
    {
        ViewModel = App.GetService<SettingsViewModel>();
        InitializeComponent();

        _sectionCards["appearance"] = AppearanceSection;
        _sectionCards["download"] = DownloadSection;
        _sectionCards["game"] = GameSection;
        _sectionCards["library"] = LibrarySection;
        _sectionCards["start"] = StartSection;
        _sectionCards["notification"] = NotificationSection;
        _sectionCards["other"] = OtherSection;
        _sectionCards["about"] = AboutSection;

        _sectionNavButtons["appearance"] = NavAppearance;
        _sectionNavButtons["download"] = NavDownload;
        _sectionNavButtons["game"] = NavGame;
        _sectionNavButtons["library"] = NavLibrary;
        _sectionNavButtons["start"] = NavStart;
        _sectionNavButtons["notification"] = NavNotification;
        _sectionNavButtons["other"] = NavOther;
        _sectionNavButtons["about"] = NavAbout;

        Loaded += SettingsPage_OnLoaded;
    }

    private void SettingsPage_OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateResponsiveLayout();
        SetSelectedSection("appearance");
        ApplySearchFilter();
    }

    private void PageRoot_OnSizeChanged(object sender, SizeChangedEventArgs e) => UpdateResponsiveLayout();

    private void UpdateResponsiveLayout()
    {
        if (RightColumn is null || RightColumnDefinition is null) return;
        double width = XamlRoot?.Size.Width ?? ActualWidth;
        bool showRight = width >= 1080;
        RightColumn.Visibility = showRight ? Visibility.Visible : Visibility.Collapsed;
        GridLength target = showRight ? new GridLength(270) : new GridLength(0);
        if (RightColumnDefinition.Width != target)
            RightColumnDefinition.Width = target;
    }

    private void FocusSearchAccelerator_OnInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        SettingsSearchBox.Focus(FocusState.Programmatic);
        SettingsSearchBox.SelectAll();
        args.Handled = true;
    }

    private void SettingsSearchBox_OnTextChanged(object sender, TextChangedEventArgs e) => ApplySearchFilter();

    private void SettingsSearchBox_OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        SettingsSearchBox.Text = string.Empty;
        e.Handled = true;
    }

    private void ApplySearchFilter()
    {
        if (SettingsSearchBox is null || _sectionCards.Count == 0) return;
        string query = SettingsSearchBox.Text?.Trim() ?? string.Empty;
        bool anyVisible = false;
        foreach (string key in _sectionOrder)
        {
            Border card = _sectionCards[key];
            bool visible = query.Length == 0 || MatchesQuery(card, query);
            card.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (_sectionNavButtons.TryGetValue(key, out ToggleButton? navButton))
                navButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            anyVisible |= visible;
        }
        if (NoSearchResultsText is not null)
            NoSearchResultsText.Visibility = anyVisible ? Visibility.Collapsed : Visibility.Visible;
        if (!anyVisible) return;

        // 当前选中分区被过滤掉时，自动选中第一个仍可见的分区。
        string? selected = _sectionNavButtons.FirstOrDefault(pair => pair.Value.IsChecked == true).Key;
        if (selected is not null && _sectionCards[selected].Visibility == Visibility.Visible) return;
        string? firstVisible = _sectionOrder.FirstOrDefault(key => _sectionCards[key].Visibility == Visibility.Visible);
        if (firstVisible is not null) SetSelectedSection(firstVisible);
    }

    private static bool MatchesQuery(DependencyObject root, string query)
    {
        List<string> texts = [];
        CollectTexts(root, texts);
        foreach (string text in texts)
            if (text.Contains(query, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static void CollectTexts(DependencyObject node, List<string> results)
    {
        if (node is TextBlock textBlock && !string.IsNullOrWhiteSpace(textBlock.Text))
            results.Add(textBlock.Text);
        else if (node is HyperlinkButton { Content: string linkText } && !string.IsNullOrWhiteSpace(linkText))
            results.Add(linkText);
        else if (node is TextBox { Header: string header } && !string.IsNullOrWhiteSpace(header))
            results.Add(header);
        else if (node is SettingToggleSwitch toggle)
        {
            if (!string.IsNullOrWhiteSpace(toggle.Title)) results.Add(toggle.Title);
            if (!string.IsNullOrWhiteSpace(toggle.Description)) results.Add(toggle.Description);
        }
        else if (node is GalgameManager.Views.Control.Setting setting)
        {
            if (!string.IsNullOrWhiteSpace(setting.Title)) results.Add(setting.Title);
            if (!string.IsNullOrWhiteSpace(setting.Description)) results.Add(setting.Description);
        }
        else if (node is PalettePreviewCard palette && !string.IsNullOrWhiteSpace(palette.DisplayName))
            results.Add(palette.DisplayName);

        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
            CollectTexts(VisualTreeHelper.GetChild(node, i), results);
    }

    private void SectionNavButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string key }) return;
        SetSelectedSection(key);
        ScrollToSection(key);
    }

    private void SetSelectedSection(string key)
    {
        foreach ((string sectionKey, ToggleButton button) in _sectionNavButtons)
            button.IsChecked = string.Equals(sectionKey, key, StringComparison.Ordinal);
    }

    private void ScrollToSection(string key, bool animate = true)
    {
        if (!_sectionCards.TryGetValue(key, out Border? card) ||
            card.Visibility != Visibility.Visible ||
            MiddleScrollViewer is null || MiddleContentPanel is null)
            return;
        double y = card.TransformToVisual(MiddleContentPanel).TransformPoint(new Point(0, 0)).Y;
        double target = Math.Max(0, y - 4);
        _scrollSpySuppressed = true;
        bool changing = MiddleScrollViewer.ChangeView(null, target, null, disableAnimation: !animate);
        if (!changing) _scrollSpySuppressed = false;
    }

    private void MiddleScrollViewer_OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (_sectionCards.Count == 0 || MiddleScrollViewer is null || MiddleContentPanel is null) return;
        if (_scrollSpySuppressed)
        {
            if (!e.IsIntermediate) _scrollSpySuppressed = false;
            return;
        }
        double offset = MiddleScrollViewer.VerticalOffset + 32;
        string? current = null;
        foreach (string key in _sectionOrder)
        {
            Border card = _sectionCards[key];
            if (card.Visibility != Visibility.Visible) continue;
            double top = card.TransformToVisual(MiddleContentPanel).TransformPoint(new Point(0, 0)).Y;
            if (top <= offset) current = key;
        }
        if (current is not null) SetSelectedSection(current);
    }

    private void PaletteCard_OnPaletteSelected(object? sender, EventArgs e)
    {
        if (sender is PalettePreviewCard card)
            ViewModel.SelectedColorPalette = ThemePaletteCatalog.Get(card.PaletteId);
    }

    private void ExternalCacheLink_OnClick(object sender, RoutedEventArgs e)
    {
        bool clearedSearch = SettingsSearchBox.Text.Length > 0;
        if (clearedSearch)
            SettingsSearchBox.Text = string.Empty;
        SetSelectedSection("other");
        if (clearedSearch)
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                MiddleContentPanel.UpdateLayout();
                ScrollToSection("other");
            });
        else
            ScrollToSection("other");
    }
}
