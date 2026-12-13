using DependencyPropertyGenerator;
using GalgameManager.Models;

namespace GalgameManager.Views.Prefab;

[DependencyProperty<Category>("Category")]
[DependencyProperty<double>("ItemScale", DefaultValue = 1.0f)]
[DependencyProperty<double>("ImageWidth", DefaultValue = double.NaN)]
[DependencyProperty<double>("ImageHeight", DefaultValue = 55.0)]
[DependencyProperty<bool>("GameCntVisible", DefaultValue = true)]
public partial class CategoryPrefab
{
    public CategoryPrefab()
    {
        InitializeComponent();
    }
    
    public double CalcValue(double value) => value * ItemScale;
}