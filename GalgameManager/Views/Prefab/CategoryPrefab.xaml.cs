using System.ComponentModel;
using DependencyPropertyGenerator;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using Microsoft.UI.Xaml;

namespace GalgameManager.Views.Prefab;

[DependencyProperty<Category>("Category")]
[DependencyProperty<double>("ItemScale", DefaultValue = 1.0f)]
[DependencyProperty<double>("ImageWidth", DefaultValue = double.NaN)]
[DependencyProperty<double>("ImageHeight", DefaultValue = 55.0)]
[DependencyProperty<bool>("GameCntVisible", DefaultValue = true)]
[DependencyProperty<string>("DisplayImagePath", DefaultBindingMode = DefaultBindingMode.OneWay)]
public partial class CategoryPrefab
{
    private Category? _subscribedCategory;
    private bool _isLoaded;
    private ICategoryService? _categoryService;

    public CategoryPrefab()
    {
        InitializeComponent();
        Loaded += CategoryPrefab_Loaded;
        Unloaded += CategoryPrefab_Unloaded;
        DisplayImagePath = string.Empty;
    }

    partial void OnCategoryChanged(Category? oldValue, Category? newValue)
    {
        UpdateCategorySubscription();
        QueueDisplayImageRefresh(Category);
    }

    private void CategoryPrefab_Loaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        UpdateCategorySubscription();
        QueueDisplayImageRefresh(Category);
    }

    private void CategoryPrefab_Unloaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = false;
        UpdateCategorySubscription();
    }

    private void UpdateCategorySubscription()
    {
        DetachCategory();
        if (!_isLoaded || Category is not { } category) return;

        _subscribedCategory = category;
        category.PropertyChanged += OnCategoryPropertyChanged;
        category.OnGalgamesChanged += OnCategoryGalgamesChanged;
    }

    private void DetachCategory()
    {
        if (_subscribedCategory is not { } category) return;
        category.PropertyChanged -= OnCategoryPropertyChanged;
        category.OnGalgamesChanged -= OnCategoryGalgamesChanged;
        _subscribedCategory = null;
    }

    private void OnCategoryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Category.ImagePath) && sender is Category category)
            QueueDisplayImageRefresh(category);
    }

    private void OnCategoryGalgamesChanged() => QueueDisplayImageRefresh(_subscribedCategory);

    private void QueueDisplayImageRefresh(Category? category)
    {
        if (DispatcherQueue is { HasThreadAccess: true })
            ApplyDisplayImagePath(category);
        else
            DispatcherQueue?.TryEnqueue(() => ApplyDisplayImagePath(category));
    }

    private void ApplyDisplayImagePath(Category? category)
    {
        if (!ReferenceEquals(Category, category)) return;

        bool allowRepresentativeFallback = false;
        if (category is not null && string.IsNullOrWhiteSpace(category.ImagePath))
        {
            _categoryService ??= App.GetService<ICategoryService>();
            allowRepresentativeFallback =
                _categoryService.IsInCategoryGroup(category, CategoryGroupType.Status) ||
                _categoryService.IsInCategoryGroup(category, CategoryGroupType.Engine);
        }

        string displayImagePath = CategoryDerivationHelper.ResolveDisplayImagePath(category, allowRepresentativeFallback);
        if (DisplayImagePath == displayImagePath) return;
        CategoryImage.Source = null;
        DisplayImagePath = displayImagePath;
    }

    public double CalcValue(double value) => value * ItemScale;
}
