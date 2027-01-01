using System.Globalization;
using DependencyPropertyGenerator;
using GalgameManager.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace GalgameManager.Views.GalgamePagePanel;

[DependencyProperty<GameInsightsResult>("Insights")]
public partial class GameInsightsPanel
{
    private const string Dash = "—";
    private int _selectedHeatmapYear = DateTime.Today.Year;
    private bool _isWideLayout;
    private bool _layoutInitialized;
    private bool _renderPending;

    public GameInsightsPanel()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) =>
        {
            if (IsLoaded) Render();
        };
    }

    protected override void Update()
    {
        if (!IsLoaded) return;
        if (Insights is { HasRecords: true }) ScheduleRender();
        else Render();
    }

    partial void OnInsightsChanged()
    {
        if (Insights is not null)
            _selectedHeatmapYear = Insights.Heatmap.Year;
        if (!IsLoaded) return;
        if (Insights is { HasRecords: true }) ScheduleRender();
        else Render();
    }

    /// <summary>把较重的图表/热力图绘制延后到低优先级帧，避免阻塞详情页首帧。</summary>
    private void ScheduleRender()
    {
        if (_renderPending) return;
        _renderPending = true;
        bool enqueued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _renderPending = false;
            if (IsLoaded) Render();
        });
        if (!enqueued)
        {
            _renderPending = false;
            Render();
        }
    }

    private void Render()
    {
        if (Panel is null || BentoGrid is null || EmptyStateCard is null) return;
        if (Insights is null)
        {
            EmptyStateCard.Visibility = Visibility.Collapsed;
            BentoGrid.Visibility = Visibility.Collapsed;
            return;
        }
        if (!Insights.HasRecords)
        {
            EmptyStateCard.Visibility = Visibility.Visible;
            BentoGrid.Visibility = Visibility.Collapsed;
            return;
        }
        EmptyStateCard.Visibility = Visibility.Collapsed;
        BentoGrid.Visibility = Visibility.Visible;
        RenderOverview();
        RenderRecent14();
        RenderHeatmap();
        RenderCumulative();
        UpdateResponsiveLayout(BentoGrid.ActualWidth);
    }

    private void BentoGrid_OnSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateResponsiveLayout(e.NewSize.Width);

    private void UpdateResponsiveLayout(double width)
    {
        if (width <= 0) return;
        bool wide = width >= 960;
        if (_layoutInitialized && wide == _isWideLayout) return;
        _isWideLayout = wide;
        _layoutInitialized = true;
        if (wide)
        {
            SetCardLayout(OverviewCard, 0, 0, 1);
            SetCardLayout(Recent14Card, 0, 1, 1);
            SetCardLayout(HeatmapCard, 1, 0, 2);
            SetCardLayout(CumulativeCard, 2, 0, 2);
        }
        else
        {
            SetCardLayout(OverviewCard, 0, 0, 2);
            SetCardLayout(Recent14Card, 1, 0, 2);
            SetCardLayout(HeatmapCard, 2, 0, 2);
            SetCardLayout(CumulativeCard, 3, 0, 2);
        }
    }

    private static void SetCardLayout(FrameworkElement card, int row, int column, int columnSpan)
    {
        Grid.SetRow(card, row);
        Grid.SetColumn(card, column);
        Grid.SetColumnSpan(card, columnSpan);
    }

    private void RenderOverview()
    {
        GameInsightsResult result = Insights!;
        OverviewTotalText.Text = FormatMinutes(result.TotalMinutes);
        FirstPlayText.Text = result.FirstPlayDate is DateTime first ? FormatDate(first) : Dash;
        LastPlayText.Text = result.LastPlayDate is DateTime last ? FormatDate(last) : Dash;
        TotalPlayText.Text = FormatMinutes(result.TotalMinutes);
        ValidDaysText.Text = "GameInsights_Value_Days".GetLocalized(result.ValidPlayDays);
        AverageText.Text = FormatMinutes(result.AveragePerValidDayMinutes);
        BusiestDayText.Text = result.BusiestDay is DailyPlayRecord busiest
            ? $"{FormatShortDate(busiest.Date)} · {FormatMinutes(busiest.Minutes)}"
            : Dash;
        LongestStreakText.Text = result.LongestStreakDays > 0
            ? "GameInsights_Value_Days".GetLocalized(result.LongestStreakDays)
            : Dash;
        LongestGapText.Text = result.LongestGapDays > 0 &&
                              result.LongestGapStart is DateTime gapStart &&
                              result.LongestGapEnd is DateTime gapEnd
            ? "GameInsights_Value_Gap".GetLocalized(
                result.LongestGapDays, FormatShortDate(gapStart), FormatShortDate(gapEnd))
            : Dash;
        LibraryRankText.Text = result.LibraryRank > 0
            ? "GameInsights_Value_Rank".GetLocalized(result.LibraryRank, result.LibraryTotalWithRecords)
            : Dash;
        LibraryShareText.Text = result.LibrarySharePercent is double share
            ? "GameInsights_Value_Share".GetLocalized(share.ToString("0.#", CultureInfo.InvariantCulture))
            : Dash;
        Recent30Text.Text = FormatMinutes(result.Recent30DayMinutes);
        ChangeText.Text = result.ChangePercent is double percent
            ? $"{(percent >= 0 ? "+" : string.Empty)}{percent.ToString("0.#", CultureInfo.InvariantCulture)}%"
            : Dash;
    }

    private void RenderRecent14()
    {
        Recent14ChartHost.Children.Clear();
        if (Insights is null) return;
        IReadOnlyList<Recent14DayPoint> days = Insights.Recent14Days;
        if (days.Count == 0)
        {
            Recent14SummaryText.Text = "GameInsights_Recent14_NoPlay".GetLocalized();
            return;
        }

        const double chartHeight = 128;
        double average = Insights.AveragePerValidDayMinutes;
        int maxMinutes = days.Max(day => day.Minutes);
        double scaleMax = Math.Max(1, Math.Max(maxMinutes, average));

        Grid grid = new() { ColumnSpacing = 4, RowSpacing = 4 };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(chartHeight) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < days.Count; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        if (average > 0)
        {
            Border band = new()
            {
                Background = MutedBrushProbe.Fill,
                Opacity = 0.55,
                CornerRadius = new CornerRadius(2),
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Height = Math.Max(2, average / scaleMax * chartHeight),
            };
            Grid.SetRow(band, 0);
            Grid.SetColumn(band, 0);
            Grid.SetColumnSpan(band, days.Count);
            grid.Children.Add(band);
        }

        for (int i = 0; i < days.Count; i++)
        {
            Recent14DayPoint day = days[i];
            if (day.Minutes > 0)
            {
                Border bar = new()
                {
                    Background = day.Minutes > average ? PrimaryBrushProbe.Fill : PrimarySoftBrushProbe.Fill,
                    CornerRadius = new CornerRadius(3),
                    VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Height = Math.Max(2, day.Minutes / scaleMax * chartHeight),
                };
                ToolTipService.SetToolTip(bar, $"{day.Date:yyyy-MM-dd} · {FormatMinutes(day.Minutes)}");
                Grid.SetRow(bar, 0);
                Grid.SetColumn(bar, i);
                grid.Children.Add(bar);
            }

            TextBlock label = new()
            {
                Text = day.Date.ToString("M/d", CultureInfo.InvariantCulture),
                FontSize = 9,
                Foreground = MutedTextBrushProbe.Fill,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            Grid.SetRow(label, 1);
            Grid.SetColumn(label, i);
            grid.Children.Add(label);
        }

        Recent14ChartHost.Children.Add(grid);
        Recent14SummaryText.Text = Insights.PeakDay14 is DailyPlayRecord peak
            ? "GameInsights_Recent14_Summary".GetLocalized(
                Insights.DaysAboveAverage14, Insights.DaysBelowAverage14,
                FormatShortDate(peak.Date), FormatMinutes(peak.Minutes))
            : "GameInsights_Recent14_NoPlay".GetLocalized();
    }

    private void RenderHeatmap()
    {
        if (Insights is null) return;
        YearButtonsPanel.Children.Clear();
        foreach (int year in Insights.AvailableYears)
        {
            int capturedYear = year;
            ToggleButton button = new()
            {
                Content = year.ToString(CultureInfo.InvariantCulture),
                Tag = year,
                IsChecked = year == _selectedHeatmapYear,
                Style = (Style)Resources["GameInsightsYearButtonStyle"],
            };
            button.Click += (_, _) =>
            {
                _selectedHeatmapYear = capturedYear;
                RenderHeatmap();
            };
            YearButtonsPanel.Children.Add(button);
        }

        HeatmapYearData heatmap = Insights.Heatmap.Year == _selectedHeatmapYear
            ? Insights.Heatmap
            : GameInsightsHelper.BuildHeatmap(Game?.PlayedTime, _selectedHeatmapYear);

        HeatmapHost.Children.Clear();
        Grid grid = new() { ColumnSpacing = 2, RowSpacing = 2 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        for (int week = 0; week < heatmap.WeekCount; week++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int row = 0; row < 7; row++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int month = 1; month <= 12; month++)
        {
            HeatmapCell? firstCell = heatmap.Cells.FirstOrDefault(cell => cell.Date.Month == month && cell.Date.Day == 1);
            if (firstCell is null) continue;
            TextBlock monthLabel = new()
            {
                Text = CultureInfo.CurrentUICulture.DateTimeFormat.AbbreviatedMonthNames[month - 1],
                FontSize = 9,
                Foreground = MutedTextBrushProbe.Fill,
                Margin = new Thickness(1, 0, 0, 0),
            };
            Grid.SetRow(monthLabel, 0);
            Grid.SetColumn(monthLabel, 1 + firstCell.WeekColumn);
            Grid.SetColumnSpan(monthLabel, Math.Min(4, heatmap.WeekCount - firstCell.WeekColumn));
            grid.Children.Add(monthLabel);
        }

        DayOfWeek[] orderedDays =
        [
            DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
            DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday,
        ];
        for (int row = 0; row < 7; row++)
        {
            if (row % 2 != 0 && row != 6) continue;
            TextBlock label = new()
            {
                Text = CultureInfo.CurrentUICulture.DateTimeFormat.ShortestDayNames[(int)orderedDays[row]],
                FontSize = 9,
                Foreground = MutedTextBrushProbe.Fill,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(label, 1 + row);
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);
        }

        foreach (HeatmapCell cell in heatmap.Cells)
        {
            Border box = new()
            {
                Width = 12,
                Height = 12,
                CornerRadius = new CornerRadius(2),
                Background = HeatBrush(cell.Level),
            };
            ToolTipService.SetToolTip(box, $"{cell.Date:yyyy-MM-dd} · {FormatMinutes(cell.Minutes)}");
            Grid.SetRow(box, 1 + cell.WeekRow);
            Grid.SetColumn(box, 1 + cell.WeekColumn);
            grid.Children.Add(box);
        }
        HeatmapHost.Children.Add(grid);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (HeatmapScrollViewer is null) return;
            HeatmapScrollViewer.UpdateLayout();
            if (HeatmapScrollViewer.ScrollableWidth > 0.5)
                HeatmapScrollViewer.ChangeView(HeatmapScrollViewer.ScrollableWidth, null, null, true);
        });

        HeatmapSummaryText.Text = heatmap.PlayDays > 0 && heatmap.PeakDay is DailyPlayRecord peak
            ? "GameInsights_Heatmap_Summary".GetLocalized(
                heatmap.Year, heatmap.PlayDays, FormatMinutes(heatmap.TotalMinutes),
                heatmap.LongestStreakDays, FormatShortDate(peak.Date), FormatMinutes(peak.Minutes))
            : "GameInsights_Heatmap_Empty".GetLocalized(heatmap.Year);
    }

    private void CumulativeChartHost_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsLoaded && Insights is { HasRecords: true })
            RenderCumulative();
    }

    private void RenderCumulative()
    {
        CumulativeChartHost.Children.Clear();
        if (Insights is null) return;
        CumulativeComparisonData data = Insights.Cumulative;
        if (data.CurrentCumulativeMinutes.Count == 0)
        {
            CumulativeSummaryText.Text = string.Empty;
            return;
        }

        double width = CumulativeChartHost.ActualWidth;
        double height = CumulativeChartHost.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            width = 320;
            height = 160;
        }

        double max = Math.Max(1, Math.Max(data.CurrentTotalMinutes, data.PreviousSamePeriodMinutes));
        Canvas canvas = new() { Width = width, Height = height };
        for (int i = 1; i <= 3; i++)
        {
            double y = height * i / 4.0;
            canvas.Children.Add(new Line
            {
                X1 = 0,
                Y1 = y,
                X2 = width,
                Y2 = y,
                Stroke = CardBorderBrushProbe.Fill,
                StrokeThickness = 1,
                Opacity = 0.6,
            });
        }

        PointCollection previousPoints = BuildPoints(data.PreviousCumulativeMinutes, width, height, max);
        PointCollection currentPoints = BuildPoints(data.CurrentCumulativeMinutes, width, height, max);

        Polygon area = new() { Fill = PrimarySoftBrushProbe.Fill };
        area.Points.Add(new Point(0, height));
        foreach (Point point in currentPoints)
            area.Points.Add(point);
        area.Points.Add(new Point(width, height));
        canvas.Children.Add(area);

        canvas.Children.Add(new Polyline
        {
            Stroke = MutedTextBrushProbe.Fill,
            StrokeThickness = 1.5,
            Points = previousPoints,
            StrokeLineJoin = PenLineJoin.Round,
        });
        canvas.Children.Add(new Polyline
        {
            Stroke = PrimaryBrushProbe.Fill,
            StrokeThickness = 2,
            Points = currentPoints,
            StrokeLineJoin = PenLineJoin.Round,
        });

        if (currentPoints.Count > 0)
        {
            Point lastPoint = currentPoints[^1];
            Ellipse dot = new()
            {
                Width = 6,
                Height = 6,
                Fill = PrimaryBrushProbe.Fill,
            };
            Canvas.SetLeft(dot, lastPoint.X - 3);
            Canvas.SetTop(dot, lastPoint.Y - 3);
            canvas.Children.Add(dot);
        }
        CumulativeChartHost.Children.Add(canvas);

        double difference = data.DifferenceMinutes;
        if (difference > 0.5)
            CumulativeSummaryText.Text = "GameInsights_Cumulative_More".GetLocalized(
                FormatMinutes(data.CurrentTotalMinutes), FormatMinutes(difference));
        else if (difference < -0.5)
            CumulativeSummaryText.Text = "GameInsights_Cumulative_Less".GetLocalized(
                FormatMinutes(data.CurrentTotalMinutes), FormatMinutes(Math.Abs(difference)));
        else
            CumulativeSummaryText.Text = "GameInsights_Cumulative_Same".GetLocalized(
                FormatMinutes(data.CurrentTotalMinutes));
    }

    private static PointCollection BuildPoints(IReadOnlyList<double> values, double width, double height, double max)
    {
        PointCollection points = new();
        int count = values.Count;
        for (int i = 0; i < count; i++)
        {
            double x = count <= 1 ? 0 : i * width / (count - 1);
            double y = height - values[i] / max * height;
            points.Add(new Point(x, y));
        }
        return points;
    }

    private Brush HeatBrush(int level) => level switch
    {
        1 => Heat1BrushProbe.Fill,
        2 => Heat2BrushProbe.Fill,
        3 => Heat3BrushProbe.Fill,
        4 => Heat4BrushProbe.Fill,
        _ => Heat0BrushProbe.Fill,
    };

    private static string FormatMinutes(double minutes)
    {
        int total = (int)Math.Round(Math.Max(0, minutes), MidpointRounding.AwayFromZero);
        if (total <= 0) return "AnnualReportPage_Heatmap_ZeroMinutes".GetLocalized();
        if (total >= 60)
            return "AnnualReportPage_Heatmap_HoursMinutes".GetLocalized(total / 60, total % 60);
        return "AnnualReportPage_Heatmap_MinutesOnly".GetLocalized(total);
    }

    private static string FormatDate(DateTime date) => date.ToString("yyyy/M/d", CultureInfo.InvariantCulture);

    private static string FormatShortDate(DateTime date) => date.ToString("M/d", CultureInfo.InvariantCulture);
}
